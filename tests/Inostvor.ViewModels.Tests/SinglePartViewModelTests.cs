using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Inostvor.Sdk.Post;
using Inostvor.ViewModels;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// ADR-032 Single Part UI (VM sloj, test-first): 8 ponašanja — init, auto-prijedlog bez auto-Applya,
/// Apply→snapshot, Kreiraj putanju→Ready, rotacija→dirty→ponovno zeleno, promjena lima ne regenerira
/// putanju (placement invariant), Export samo iz Ready, auto-izostavljene konture nikad tihe.
/// </summary>
public sealed class SinglePartViewModelTests
{
    private static readonly MachineProfile Machine = new() { Name = "Parkside", PostProcessorId = "mach3" };

    private static TechnologyEntry Profile() => new()
    {
        Id = Guid.NewGuid(),
        Name = "Čelik 2 mm",
        Material = "S235JR",
        ThicknessMm = 2.0,
        Status = ProfileStatus.Tested,
        Version = 1,
        DefaultMachineProfileId = Machine.Id,
        Settings = TechnologySettings.Default,
    };

    private static Part NewPart() => new()
    {
        Name = "P01",
        Source = PartSource.FromShape("x", new Dictionary<string, double>()),
        Material = "S235JR",
        ThicknessMm = 2.0,
        Machine = Machine, // ADR-033 korak 5: stroj je na Partu (Single Part ga čita odatle)
    };

    private static Contour Square(int id)
    {
        var poly = new Polyline2(
        [
            new LineSeg(new Point2(0, 0), new Point2(10, 0)),
            new LineSeg(new Point2(10, 0), new Point2(10, 10)),
            new LineSeg(new Point2(10, 10), new Point2(0, 10)),
            new LineSeg(new Point2(0, 10), new Point2(0, 0)),
        ]);
        return new Contour(id, poly, "0", ContourKind.Outer, false);
    }

    private static ToolpathProgram Program(TechnologySettings tech)
    {
        var seq = new CutSequence(0, new Point2(0, 0),
            [new CutMove(new LineSeg(new Point2(0, 0), new Point2(10, 0)), MoveKind.Cut, tech.FeedRate)]);
        return new ToolpathProgram([seq], [new RapidMove(new Point2(0, 0), new Point2(0, 0))], tech,
            new ToolpathStatistics(0, 0, 0, 0, 0, 0));
    }

    private static IPartProcessor FakeProcessor(
        bool hasToolpath = true,
        IReadOnlyList<ManufacturingFinding>? review = null,
        IReadOnlyList<ValidationIssue>? issues = null)
    {
        var processor = Substitute.For<IPartProcessor>();
        processor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>()).Returns(ci =>
        {
            var p = ci.Arg<Part>();
            var withTech = p.Technology is not null;
            return new PartResult
            {
                PartId = p.Id,
                Validation = new ValidationReport(issues ?? []),
                Contours = [Square(0)],
                Review = withTech ? review ?? [] : [],
                Toolpaths = withTech && hasToolpath ? [new PartToolpath { Program = Program(p.Technology!) }] : [],
                HasToolpath = withTech && hasToolpath,
            };
        });
        return processor;
    }

    private static SinglePartViewModel Build(
        IPartProcessor processor,
        out IFileSaveService fileSave,
        out IPostProcessorCatalog catalog)
    {
        fileSave = Substitute.For<IFileSaveService>();
        catalog = Substitute.For<IPostProcessorCatalog>();
        return new SinglePartViewModel(
            NewPart(),
            dxfSources: [],
            processor,
            new PartFingerprintService(),
            new SheetProgramComposer(new ToolpathTransformService()),
            () => [Profile()],
            catalog,
            fileSave,
            jobName: "Ograda2026");
    }

    private static SinglePartViewModel Ready(IPartProcessor processor, out IFileSaveService fileSave, out IPostProcessorCatalog catalog)
    {
        var vm = Build(processor, out fileSave, out catalog);
        vm.ApplyProfileCommand.Execute(null);
        vm.CreateToolpathCommand.Execute(null);
        return vm;
    }

    // ADR-035 6b-2: VM za dani (dijeljeni) Part + Layer-2 callbackovi (session ga inače daje).
    private static SinglePartViewModel BuildWith(
        Part part,
        Func<Guid, string, PartToolpathEntry?>? findValidToolpath = null,
        Action<PartToolpathEntry>? storeToolpath = null)
        => new(part, [], FakeProcessor(), new PartFingerprintService(), new SheetProgramComposer(new ToolpathTransformService()),
            () => [Profile()], Substitute.For<IPostProcessorCatalog>(), Substitute.For<IFileSaveService>(), "Ograda2026",
            findValidToolpath: findValidToolpath, storeToolpath: storeToolpath);

    [Fact] // #4 — „Kreiraj putanju" preda Layer-2 entry sessionu (VM ne piše direktno u cache)
    public void KreirajPutanju_PredaEntrySessionu()
    {
        var part = TechnologyApplication.Apply(NewPart(), Profile(), DateTime.UtcNow); // dio s tehnologijom (kao nakon reloada)
        PartToolpathEntry? emitted = null;

        var vm = BuildWith(part, storeToolpath: e => emitted = e);
        vm.CreateToolpathCommand.Execute(null);

        emitted.ShouldNotBeNull();
        emitted!.PartId.ShouldBe(part.Id);
    }

    [Fact] // #2 — validan Layer-2 entry → VM restore na konstrukciji → Ready bez klika
    public void ValjanEntry_RestoreNaKonstrukciji_Ready()
    {
        var part = TechnologyApplication.Apply(NewPart(), Profile(), DateTime.UtcNow);
        PartToolpathEntry? emitted = null;
        BuildWith(part, storeToolpath: e => emitted = e).CreateToolpathCommand.Execute(null);
        emitted.ShouldNotBeNull();

        var reopened = BuildWith(part, findValidToolpath: (id, fp) => emitted!.PartId == id && emitted.ValidityFingerprint == fp ? emitted : null);

        reopened.ReadyForGCode.ShouldBeTrue(); // obnovljeno stanje (bez ponovnog „Kreiraj putanju")
    }

    // #3 — IZMIJENJEN ugovor (nalaz 7.1 → odluka C1).
    //
    // Stari test je tvrdio: „nema valjanog Layer-2 entryja → nije Ready". To je vrijedilo dok se
    // _toolpathCreated tretirao kao izvor istine o postojanju putanje. Ispalo je da je to bio dvostruki model:
    // Job je za isti dio u istom trenutku pisao „Spremno za rez" i crtao putanju, a Single Part „Nema putanje" —
    // iako oba čitaju ISTI PartResult. Klik na „Kreiraj putanju" u tom stanju izvodio je doslovno isti Compose
    // i nije proizvodio nijednu novu informaciju.
    //
    // Novi ugovor: Layer-2 promašaj NIJE razlog da putanje nema. Odlučuje kompatibilan rezultat.

    [Fact] // #3a — nema entryja, ALI rezultat nosi kompatibilan rez → preuzima se (C1)
    public void NemaEntryja_AliKompatibilanRezultat_Ready()
    {
        var part = TechnologyApplication.Apply(NewPart(), Profile(), DateTime.UtcNow);

        var vm = BuildWith(part, findValidToolpath: (_, _) => null);

        vm.ReadyForGCode.ShouldBeTrue();
    }

    [Fact] // #3b — nema ni entryja ni reza u rezultatu → i dalje „Potrebno ponovno izračunati"
    public void NemaEntryja_NiRezaURezultatu_NijeReady()
    {
        var part = TechnologyApplication.Apply(NewPart(), Profile(), DateTime.UtcNow);

        var vm = new SinglePartViewModel(
            part, [], FakeProcessor(hasToolpath: false), new PartFingerprintService(),
            new SheetProgramComposer(new ToolpathTransformService()),
            () => [Profile()], Substitute.For<IPostProcessorCatalog>(), Substitute.For<IFileSaveService>(),
            "Ograda2026", findValidToolpath: (_, _) => null);

        vm.ReadyForGCode.ShouldBeFalse();
    }

    // #5 — NAPOMENA (C1): nakon preuzimanja iz kompatibilnog rezultata ovaj test više ne dokazuje SAMO
    // valjanost Layer-2 otiska — Ready bi bio istinit i bez entryja. Zadržan je jer i dalje čuva ADR-034
    // invarijantu (Machine nije u fingerprintu), ali njegova dokazna snaga za Layer 2 je oslabjela.
    // Pravi dokaz da otisak preživljava promjenu stroja je SinglePartFingerprint test na razini Corea.
    [Fact] // promjena stroja NE invalidira Layer 2 (Machine nije u SinglePartFingerprintu; ADR-034)
    public void PromjenaMachine_Layer2OstajeValjan_Ready()
    {
        var part = TechnologyApplication.Apply(NewPart(), Profile(), DateTime.UtcNow);
        PartToolpathEntry? emitted = null;
        BuildWith(part, storeToolpath: e => emitted = e).CreateToolpathCommand.Execute(null);

        var drugiStroj = part with { Machine = new MachineProfile { Name = "Drugi", PostProcessorId = "post.x" } };
        var reopened = BuildWith(drugiStroj, findValidToolpath: (id, fp) => emitted!.PartId == id && emitted.ValidityFingerprint == fp ? emitted : null);

        reopened.ReadyForGCode.ShouldBeTrue(); // isti fingerprint → entry valjan usprkos promjeni stroja
    }

    [Fact]
    public void Init_Klasifikacija_Prijedlog_ReadyFalse()
    {
        var vm = Build(FakeProcessor(), out _, out _);

        vm.GeometryOk.ShouldBeTrue();
        vm.HasSuggestion.ShouldBeTrue();
        vm.SuggestedProfileName.ShouldBe("Čelik 2 mm");
        vm.SuggestedProfileMeta.ShouldBe("Tested · v1"); // status + verzija recepta (biblioteka)
        vm.HasTechnology.ShouldBeFalse(); // auto-prijedlog NIJE auto-primjena
        vm.ReadyForGCode.ShouldBeFalse();
    }

    [Fact]
    public void Apply_Snapshot_UITehnologija_PutanjaStale()
    {
        var vm = Build(FakeProcessor(), out _, out _);

        vm.ApplyProfileCommand.Execute(null);

        vm.HasTechnology.ShouldBeTrue();
        vm.AppliedTechnologyName.ShouldBe("Čelik 2 mm");
        vm.AppliedTechnologySummary.ShouldBe("Čelik 2 mm · v1"); // snapshot: naziv + verzija (proveniencija)
        vm.ReadyForGCode.ShouldBeFalse(); // snapshot da, ali putanja još nije napravljena (stale)
    }

    [Fact]
    public void Apply_PersistApplyCallback_PozvanSaEntryem()
    {
        // ADR-032: primjena u Single Partu MORA persistirati na stvarni Part (kroz Job), inače Save gubi tehnologiju.
        TechnologyEntry? persisted = null;
        var vm = new SinglePartViewModel(
            NewPart(),
            dxfSources: [],
            FakeProcessor(),
            new PartFingerprintService(),
            new SheetProgramComposer(new ToolpathTransformService()),
            () => [Profile()],
            Substitute.For<IPostProcessorCatalog>(),
            Substitute.For<IFileSaveService>(),
            jobName: "Ograda2026",
            persistApply: e => persisted = e);

        vm.ApplyProfileCommand.Execute(null);

        persisted.ShouldNotBeNull();
        persisted!.Name.ShouldBe("Čelik 2 mm");
    }

    [Fact]
    public void KreirajPutanju_SviGateovi_ReadyTrue()
    {
        var vm = Ready(FakeProcessor(), out _, out _);

        vm.HasToolpath.ShouldBeTrue();
        vm.ReadyForGCode.ShouldBeTrue();

        // Nalaz 7.5: 6 → 7 gate-ova (dodan G7 — odstupanje rezultata od DXF-a). FakeProcessor ne vraća
        // proizvodne nalaze, pa je G7 ovdje prolazan i ostatak scenarija je nepromijenjen.
        vm.Gates.Count.ShouldBe(7);
    }

    [Fact]
    public void Rotacija_PrljaPutanju_PaPonovniIzracunZeleni()
    {
        var vm = Ready(FakeProcessor(), out _, out _);
        vm.ReadyForGCode.ShouldBeTrue();

        vm.RotateLeftCommand.Execute(null); // ↶ CCW = +90
        vm.RotationDegrees.ShouldBe(90);
        vm.ReadyForGCode.ShouldBeFalse(); // placement invariant: rotacija → dirty

        vm.CreateToolpathCommand.Execute(null);
        vm.ReadyForGCode.ShouldBeTrue(); // ponovni izračun → zeleno
    }

    [Fact] // ADR-035 (P2): rotacija se seeda iz Parta — dio spremljen pod 90° otvara se pod 90°, ne 0°.
    public void Init_SeedaRotacijuIzParta()
    {
        var part = NewPart() with { RotationDegrees = 90 };

        var vm = new SinglePartViewModel(
            part, [], FakeProcessor(), new PartFingerprintService(),
            new SheetProgramComposer(new ToolpathTransformService()),
            () => [Profile()], Substitute.For<IPostProcessorCatalog>(), Substitute.For<IFileSaveService>(), "Job");

        vm.RotationDegrees.ShouldBe(90);
    }

    [Fact] // ADR-035 (P2) CIJELI LANAC: rotate → persist na Part → reopen → rotacija 90° I putanja i dalje valjana.
    public void Rotate_Persist_Reopen_RotacijaOcuvana_PutanjaValjana()
    {
        var part = TechnologyApplication.Apply(NewPart(), Profile(), DateTime.UtcNow); // dio s tehnologijom
        double? persistedRotation = null;
        PartToolpathEntry? emitted = null;

        // 1) Rotiraj na 90 (persist zapiše 90), pa kreiraj putanju → entry ključan na rotaciji 90.
        var vm = new SinglePartViewModel(
            part, [], FakeProcessor(), new PartFingerprintService(),
            new SheetProgramComposer(new ToolpathTransformService()),
            () => [Profile()], Substitute.For<IPostProcessorCatalog>(), Substitute.For<IFileSaveService>(), "Job",
            storeToolpath: e => emitted = e, persistRotation: d => persistedRotation = d);

        vm.RotateLeftCommand.Execute(null); // ↶ CCW = +90
        persistedRotation.ShouldBe(90);
        vm.CreateToolpathCommand.Execute(null);
        emitted.ShouldNotBeNull();

        // 2) „Save/Load": Part sad nosi rotaciju 90 (persist ju je zapisao). Simuliramo reopen istog dijela.
        var reloadedPart = part with { RotationDegrees = persistedRotation!.Value };
        var reopened = new SinglePartViewModel(
            reloadedPart, [], FakeProcessor(), new PartFingerprintService(),
            new SheetProgramComposer(new ToolpathTransformService()),
            () => [Profile()], Substitute.For<IPostProcessorCatalog>(), Substitute.For<IFileSaveService>(), "Job",
            findValidToolpath: (id, fp) => emitted!.PartId == id && emitted.ValidityFingerprint == fp ? emitted : null);

        reopened.RotationDegrees.ShouldBe(90);   // orijentacija očuvana pri ponovnom ulasku
        reopened.ReadyForGCode.ShouldBeTrue();   // putanja i dalje valjana (isti fingerprint na 90°)
    }

    [Fact] // ADR-035 (P2): Rotate zapisuje novu (relativnu, normaliziranu) vrijednost u živi Part preko callbacka.
    public void Rotate_PersistiraRelativnuRotaciju_PrekoCallbacka()
    {
        double? persisted = null;
        var vm = new SinglePartViewModel(
            NewPart(), [], FakeProcessor(), new PartFingerprintService(),
            new SheetProgramComposer(new ToolpathTransformService()),
            () => [Profile()], Substitute.For<IPostProcessorCatalog>(), Substitute.For<IFileSaveService>(), "Job",
            persistRotation: d => persisted = d);

        vm.RotateLeftCommand.Execute(null); // ↶ CCW = +90
        persisted.ShouldBe(90);

        vm.RotateLeftCommand.Execute(null);
        vm.RotationDegrees.ShouldBe(180); // relativno: 90 + 90
        persisted.ShouldBe(180);
    }

    [Fact] // ADR-035 (2·C-3b1d): 9-pozicijski picker računa i persistira novi OriginOffset (kroz živi Part).
    public void SetOriginAnchor_PersistiraNoviOffset()
    {
        Point2? persisted = null;
        var vm = new SinglePartViewModel(
            NewPart(), [], FakeProcessor(), new PartFingerprintService(),
            new SheetProgramComposer(new ToolpathTransformService()),
            () => [Profile()], Substitute.For<IPostProcessorCatalog>(), Substitute.For<IFileSaveService>(), "Job",
            persistOrigin: o => persisted = o);

        vm.HasGeometry.ShouldBeTrue();
        vm.SetOriginAnchorCommand.Execute("TopRight"); // Square (0,0)-(10,10), θ=0 → (10,10)

        persisted.ShouldNotBeNull();
        persisted!.Value.X.ShouldBe(10, 1e-9);
        persisted.Value.Y.ShouldBe(10, 1e-9);
    }

    [Fact] // Poseban slučaj: ručni pomak (X,Y) od trenutne nul-točke (θ=0 → izravno).
    public void ApplyOriginCoordinates_PomakOdTrenutne()
    {
        Point2? persisted = null;
        var vm = new SinglePartViewModel(
            NewPart(), [], FakeProcessor(), new PartFingerprintService(),
            new SheetProgramComposer(new ToolpathTransformService()),
            () => [Profile()], Substitute.For<IPostProcessorCatalog>(), Substitute.For<IFileSaveService>(), "Job",
            persistOrigin: o => persisted = o);

        vm.OriginXText = "3";
        vm.OriginYText = "4";
        vm.ApplyOriginCoordinatesCommand.Execute(null);

        persisted!.Value.X.ShouldBe(3, 1e-9);
        persisted.Value.Y.ShouldBe(4, 1e-9);
    }

    [Fact] // Prima negativne (obični TextBox + parse) — regresija: prije se ponašalo kao 0.
    public void ApplyOriginCoordinates_PrimaNegativne()
    {
        Point2? persisted = null;
        var vm = new SinglePartViewModel(
            NewPart(), [], FakeProcessor(), new PartFingerprintService(),
            new SheetProgramComposer(new ToolpathTransformService()),
            () => [Profile()], Substitute.For<IPostProcessorCatalog>(), Substitute.For<IFileSaveService>(), "Job",
            persistOrigin: o => persisted = o);

        vm.OriginXText = "-5";
        vm.OriginYText = "-7.5";
        vm.ApplyOriginCoordinatesCommand.Execute(null);

        persisted!.Value.X.ShouldBe(-5, 1e-9);
        persisted.Value.Y.ShouldBe(-7.5, 1e-9);
    }

    [Fact] // Zaštita: nevaljan/parcijalan tekst (npr. samo „-") NE smije doći do geometrije (crash).
    public void ApplyOriginCoordinates_NevaljanTekst_NePersistira()
    {
        Point2? persisted = null;
        var vm = new SinglePartViewModel(
            NewPart(), [], FakeProcessor(), new PartFingerprintService(),
            new SheetProgramComposer(new ToolpathTransformService()),
            () => [Profile()], Substitute.For<IPostProcessorCatalog>(), Substitute.For<IFileSaveService>(), "Job",
            persistOrigin: o => persisted = o);

        vm.OriginXText = "-"; // parcijalni unos
        vm.ApplyOriginCoordinatesCommand.Execute(null);

        persisted.ShouldBeNull(); // ignorirano bez persista/crasha
    }

    [Fact] // Reset vraća na izvornu (0,0) part-nul-točku.
    public void ResetOrigin_VracaNaIzvornu()
    {
        Point2? persisted = null;
        var part = NewPart() with { OriginOffset = new Point2(5, 5) };
        var vm = new SinglePartViewModel(
            part, [], FakeProcessor(), new PartFingerprintService(),
            new SheetProgramComposer(new ToolpathTransformService()),
            () => [Profile()], Substitute.For<IPostProcessorCatalog>(), Substitute.For<IFileSaveService>(), "Job",
            persistOrigin: o => persisted = o);

        vm.ResetOriginCommand.Execute(null);

        persisted.ShouldNotBeNull();
        persisted!.Value.ShouldBe(Point2.Origin);
    }

    [Fact] // Reset rotacije → 0°.
    public void ResetRotation_Na0()
    {
        var vm = Ready(FakeProcessor(), out _, out _);
        vm.RotateLeftCommand.Execute(null);
        vm.RotationDegrees.ShouldBe(90);

        vm.ResetRotationCommand.Execute(null);
        vm.RotationDegrees.ShouldBe(0);
        vm.RotationText.ShouldBe("0");
    }

    [Fact] // Proizvoljni apsolutni kut (ne samo ±90), normaliziran na [0, 360).
    public void ApplyRotationAngle_ProizvoljniKut_Normaliziran()
    {
        var vm = Build(FakeProcessor(), out _, out _);

        vm.RotationText = "45";
        vm.ApplyRotationAngleCommand.Execute(null);
        vm.RotationDegrees.ShouldBe(45);

        vm.RotationText = "450"; // → 90
        vm.ApplyRotationAngleCommand.Execute(null);
        vm.RotationDegrees.ShouldBe(90);

        vm.RotationText = "-90"; // → 270
        vm.ApplyRotationAngleCommand.Execute(null);
        vm.RotationDegrees.ShouldBe(270);
    }

    [Fact] // ADR-035 (2·C-3b1e): margina je uređiva i mijenja radni okvir; placement invariant → putanja ostaje.
    public void MarginMm_MijenjaOkvir_NePrljaPutanju()
    {
        var vm = Ready(FakeProcessor(), out _, out _);
        vm.ReadyForGCode.ShouldBeTrue();
        var w0 = vm.Layout!.Sheets[0].Width; // Square 10×10, margina 10 → 30

        vm.MarginMm = 30; // 10 → 30

        vm.Layout!.Sheets[0].Width.ShouldBe(w0 + 40.0, 1e-6); // +2×(30−10)
        vm.ReadyForGCode.ShouldBeTrue(); // margina ne prlja putanju (kao dimenzija lima)
    }

    [Fact]
    public void SamoLim_NeRegeneriraPutanju_SamoG4()
    {
        var processor = FakeProcessor();
        var vm = Ready(processor, out _, out _);
        vm.ReadyForGCode.ShouldBeTrue();

        processor.ClearReceivedCalls();
        vm.SetSheet(new SheetStock { Width = 1000, Height = 2000 }); // stane, isti placement
        vm.ReadyForGCode.ShouldBeTrue();
        processor.DidNotReceive().Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>()); // putanja NIJE regenerirana

        vm.SetSheet(new SheetStock { Width = 1, Height = 1 }); // ne stane → G4 pada
        vm.ReadyForGCode.ShouldBeFalse();
        vm.Gates.ShouldContain(g => g.Code == "G4" && !g.Passed);
    }

    [Fact]
    public async Task Export_SamoIzReady_AutoNaziv()
    {
        var vm = Ready(FakeProcessor(), out var fileSave, out var catalog);

        var plugin = Substitute.For<IPostProcessorPlugin>();
        var post = Substitute.For<IPostProcessor>();
        post.Generate(Arg.Any<SheetProgram>()).Returns(new PostResult("G0 X0 Y0", "nc", []));
        plugin.Create(Arg.Any<GCodeDialect>(), Arg.Any<MachineProfile>()).Returns(post);
        catalog.Find("mach3").Returns(plugin);
        fileSave.SaveTextAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>()).Returns("C:/out.nc");

        vm.ExportCommand.CanExecute(null).ShouldBeTrue();
        await vm.ExportCommand.ExecuteAsync(null);

        await fileSave.Received(1).SaveTextAsync(vm.SuggestedFileName, "nc", "G0 X0 Y0");
        vm.SuggestedFileName.ShouldContain("Ograda2026");
        vm.SuggestedFileName.ShouldContain("P01");

        // Nespreman dio → Export blokiran.
        Build(FakeProcessor(), out _, out _).ExportCommand.CanExecute(null).ShouldBeFalse();
    }

    [Fact]
    public async Task Export_PauzaUkljucena_IdeKrozGenerateSPausePolicy()
    {
        // ADR-027 kroz POSTOJEĆI postprocesorski put: kad je pauza uključena, Single Part (1/1/1) emitira
        // svoju jedinu operaciju kroz Generate(ToolpathProgram, PausePolicy) — M0 dolazi iz posta, ne iz UI-a.
        var fileSave = Substitute.For<IFileSaveService>();
        var catalog = Substitute.For<IPostProcessorCatalog>();
        var vm = new SinglePartViewModel(
            NewPart(), [], FakeProcessor(), new PartFingerprintService(),
            new SheetProgramComposer(new ToolpathTransformService()),
            () => [Profile()], catalog, fileSave, "Ograda2026",
            pausePolicy: () => new PausePolicy { Enabled = true, IntervalMinutes = 1 });
        vm.ApplyProfileCommand.Execute(null);
        vm.CreateToolpathCommand.Execute(null);

        var plugin = Substitute.For<IPostProcessorPlugin>();
        var post = Substitute.For<IPostProcessor>();
        // Stub oba overloada (default-metoda Generate(prog,policy) delegira na Generate(prog) ako je NSubstitute
        // ne presretne). SheetProgram put NAMJERNO ne stubamo — ako izvoz krivo ode onamo, vrati null → pad.
        post.Generate(Arg.Any<ToolpathProgram>(), Arg.Any<PausePolicy>()).Returns(new PostResult("G0", "nc", []));
        post.Generate(Arg.Any<ToolpathProgram>()).Returns(new PostResult("G0", "nc", []));
        plugin.Create(Arg.Any<GCodeDialect>(), Arg.Any<MachineProfile>()).Returns(post);
        catalog.Find("mach3").Returns(plugin);
        fileSave.SaveTextAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>()).Returns("C:/out.nc");

        vm.ReadyForGCode.ShouldBeTrue();
        await vm.ExportCommand.ExecuteAsync(null);

        await fileSave.Received(1).SaveTextAsync(Arg.Any<string>(), "nc", "G0"); // izvoz je proizveo G-kod
        post.DidNotReceive().Generate(Arg.Any<SheetProgram>()); // pauza → toolpath put, NE sheet put
    }

    [Fact]
    public void AutoExcluded_NikadTiho_AliRezPostoji_Ready()
    {
        var review = new[] { new ManufacturingFinding(ValidationSeverity.Error, "CONTOUR_SKIPPED_ERROR", "x", 3, null, []) };
        var vm = Ready(FakeProcessor(review: review), out _, out _);

        vm.AutoExcludedCount.ShouldBe(1);
        vm.AutoExcludedMessage.ShouldContain("auto-izostavljeno");
        vm.ReadyForGCode.ShouldBeTrue(); // rez postoji
        vm.Gates.ShouldContain(g => g.Code == "G6" && g.Message.Contains("auto-izostavljeno"));
    }

    [Fact]
    public void PromijeniProfil_SvjesnaZamjena_PrimijeniIPrljaPutanju()
    {
        // ADR-031/033: nema auto-promjene. Operater svjesno odabere DRUGI kandidat (ChosenProfile) →
        // primijeni se → snapshot nova verzija → putanja stale → Ready pada dok se ne izradi putanja.
        var p1 = Profile(); // Čelik 2 mm, Tested → sort prvi = prijedlog
        var p2 = new TechnologyEntry
        {
            Id = Guid.NewGuid(), Name = "Čelik 2 mm — brzi", Material = "S235JR", ThicknessMm = 2.0,
            Status = ProfileStatus.Experimental, Version = 1, DefaultMachineProfileId = Machine.Id,
            Settings = TechnologySettings.Default,
        };
        var vm = new SinglePartViewModel(
            NewPart(), [], FakeProcessor(), new PartFingerprintService(),
            new SheetProgramComposer(new ToolpathTransformService()),
            () => [p1, p2], Substitute.For<IPostProcessorCatalog>(), Substitute.For<IFileSaveService>(), "Job");

        vm.AvailableProfiles.Count.ShouldBe(2); // oba kandidata dostupna za zamjenu

        vm.ApplyProfileCommand.Execute(null);   // sretni put: primijeni prijedlog (p1)
        vm.CreateToolpathCommand.Execute(null);
        vm.ReadyForGCode.ShouldBeTrue();
        vm.AppliedTechnologySummary.ShouldBe("Čelik 2 mm · v1");

        vm.ChosenProfile = p2;                   // SVJESNA zamjena drugim profilom
        vm.HasTechnology.ShouldBeTrue();
        vm.AppliedTechnologyName.ShouldBe("Čelik 2 mm — brzi");
        vm.ReadyForGCode.ShouldBeFalse();        // zamjena → putanja stale → Ready pada
    }

    [Fact]
    public void BezValjanogReza_G6Pada_NijeSpremno()
    {
        var vm = Ready(FakeProcessor(hasToolpath: false), out _, out _);

        vm.ReadyForGCode.ShouldBeFalse();
        vm.Gates.ShouldContain(g => g.Code == "G6" && !g.Passed);
    }
}
