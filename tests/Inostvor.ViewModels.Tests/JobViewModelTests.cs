using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.ViewModels;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// JobViewModel je JEDINA UI ulazna točka (ADR-010): dodavanje dijelova (DXF/oblik), uređivanje,
/// živi status iz backend rezultata (bez preračunavanja) i round-trip dokumenta (save/reopen).
/// Backend servisi su zamijenjeni (NSubstitute) — testira se ORKESTRACIJA, ne CAM (to pokrivaju
/// integracijski testovi jezgre).
/// </summary>
public sealed class JobViewModelTests
{
    private const string RingId = "inostvor.shape.ring";

    [Fact]
    public void AddShapePart_StvaraDioSDefaultParametrima_IObradjuje()
    {
        var vm = Build(out var job);

        var item = vm.AddShapePart(RingId);

        vm.Parts.Count.ShouldBe(1);
        item.Kind.ShouldBe(PartSourceKind.Shape);
        item.Name.ShouldBe("Prsten");
        item.TypeLabel.ShouldBe("Oblik");
        item.Part.Source.ShapeParameters["outer"].ShouldBe(100.0);
        item.Part.Source.ShapeParameters["inner"].ShouldBe(50.0);
        vm.SelectedPart.ShouldBe(item);
        job.Received().Process(Arg.Any<ProjectDocument>());
    }

    [Fact]
    public void AddDxfPart_HashiraDatoteku_IReferenciraIzvor()
    {
        var vm = Build(out _, hashService: h => h.HashFile(Arg.Any<string>()).Returns("cafe"));

        var item = vm.AddDxfPart(@"C:\parts\Nosac.dxf");

        item.Kind.ShouldBe(PartSourceKind.Dxf);
        item.Name.ShouldBe("Nosac");
        item.TypeLabel.ShouldBe("DXF");
        var doc = vm.ToDocument(new ProjectDocument { Name = "P" });
        doc.DxfSources.Count.ShouldBe(1);
        doc.DxfSources[0].Sha256.ShouldBe("cafe");
        item.Part.Source.DxfSourceId.ShouldBe(doc.DxfSources[0].Id);
    }

    [Fact]
    public void AddDxfPart_IstaDatoteka_NeDuplira_VracaPostojeciDio()
    {
        var vm = Build(out _);

        var prvi = vm.AddDxfPart(@"C:\p\Nosac.dxf");
        var drugi = vm.AddDxfPart(@"C:\p\Nosac.dxf"); // isti file — ne smije dodati drugi dio

        vm.Parts.Count.ShouldBe(1);
        drugi.ShouldBeSameAs(prvi);
        vm.DxfSources.Count.ShouldBe(1);
    }

    [Fact]
    public void AddDxfPart_IstiSadrzajRazlicitaPutanja_NeDuplira()
    {
        // Reotvoreni projekt: izvor je raspakiran na DRUGU putanju, ali sadržaj (Sha256) je isti
        // → dedup po sadržaju, ne po putanji.
        var vm = Build(out _, hashService: h => h.HashFile(Arg.Any<string>()).Returns("isti-sadrzaj"));

        var prvi = vm.AddDxfPart(@"C:\orig\Nosac.dxf");
        var drugi = vm.AddDxfPart(@"C:\temp\raspakirano\Nosac.dxf");

        vm.Parts.Count.ShouldBe(1);
        drugi.ShouldBeSameAs(prvi);
        vm.DxfSources.Count.ShouldBe(1);
    }

    [Fact]
    public void AddDxfParts_DodajeSveOdjednom_JednimReprocesom()
    {
        var vm = Build(out var job);
        job.ClearReceivedCalls();

        var items = vm.AddDxfParts([@"C:\p\A.dxf", @"C:\p\B.dxf", @"C:\p\C.dxf"]);

        items.Count.ShouldBe(3);
        vm.Parts.Select(p => p.Name).ShouldBe(["A", "B", "C"]);
        job.Received(1).Process(Arg.Any<ProjectDocument>()); // JEDAN reprocess za sve (brzo)
    }

    [Fact]
    public void RemovePart_BriseDio_ICistiNepovezaneDxfIzvore()
    {
        var vm = Build(out _);
        var a = vm.AddDxfPart(@"C:\p\A.dxf");
        vm.AddDxfPart(@"C:\p\B.dxf");

        vm.RemovePart(a);

        vm.Parts.Count.ShouldBe(1);
        var doc = vm.ToDocument(new ProjectDocument { Name = "P" });
        doc.DxfSources.Count.ShouldBe(1);
        doc.DxfSources[0].FileName.ShouldBe("B.dxf");
    }

    [Fact]
    public void RemoveParts_BriseViseOdjednom_JednimReprocesom_ICistiIzvore()
    {
        var vm = Build(out var job);
        var a = vm.AddDxfPart(@"C:\p\A.dxf");
        var b = vm.AddDxfPart(@"C:\p\B.dxf");
        vm.AddDxfPart(@"C:\p\C.dxf");
        job.ClearReceivedCalls();

        vm.RemoveParts([a, b]);

        vm.Parts.Count.ShouldBe(1);
        vm.Parts[0].Name.ShouldBe("C");
        var doc = vm.ToDocument(new ProjectDocument { Name = "P" });
        doc.DxfSources.Count.ShouldBe(1); // izvori A/B pročišćeni
        doc.DxfSources[0].FileName.ShouldBe("C.dxf");
        job.Received(1).Process(Arg.Any<ProjectDocument>()); // JEDNA reobrada za cijeli skup
    }

    [Fact]
    public void RemoveParts_PraznoIliNepostojece_NeReobradjuje()
    {
        var vm = Build(out var job);
        vm.AddShapePart(RingId);
        job.ClearReceivedCalls();

        vm.RemoveParts([]);

        vm.Parts.Count.ShouldBe(1);
        job.DidNotReceive().Process(Arg.Any<ProjectDocument>());
    }

    [Fact]
    public void PromjenaKolicine_OkidaPonovnuObradu()
    {
        var vm = Build(out var job);
        var item = vm.AddShapePart(RingId);
        job.ClearReceivedCalls();

        item.Quantity = 5;

        item.Part.Quantity.ShouldBe(5);
        job.Received(1).Process(Arg.Any<ProjectDocument>());
    }

    [Fact]
    public void ZivotniStatus_IzvedenIzBackendRezultata()
    {
        var vm = Build(out _, resultFor: p => p.Name switch
        {
            "greska" => ErrorResult(p.Id),
            "upozorenje" => WarningResult(p.Id),
            _ => CleanResult(p.Id),
        }, templates:
        [
            Template(RingId, "cist", []),
            Template("s.warn", "upozorenje", []),
            Template("s.err", "greska", []),
        ]);

        var ok = vm.AddShapePart(RingId);
        var warn = vm.AddShapePart("s.warn");
        var err = vm.AddShapePart("s.err");

        ok.Status.ShouldBe(PartStatus.Ready);
        ok.StatusLabel.ShouldBe("Ready");
        warn.Status.ShouldBe(PartStatus.Warning);
        err.Status.ShouldBe(PartStatus.Error);
    }

    [Fact]
    public void SelectedTechnology_DodijeliTehnologijuDijelu_Primjenjeno()
    {
        // ADR-025: birač u Properties → SelectedTechnology set → ApplyTechnology → dio dobije tehnologiju.
        var tech = new TechnologyEntry { Name = "Čelik 3 mm", Material = "S235", ThicknessMm = 3.0 };
        var vm = Build(out _, technologies: [tech]);
        var item = vm.AddShapePart(RingId);

        // ADR-033: profil se nudi TEK kad klasifikacija dijela odgovara (materijal + debljina).
        item.Material = "S235";
        item.ThicknessMm = 3.0;
        item.AvailableTechnologies.ShouldHaveSingleItem();
        item.SelectedTechnology.ShouldBeNull(); // Bez tehnologije

        item.SelectedTechnology = tech;

        item.Part.TechnologyId.ShouldBe(tech.Id);
        item.Part.Technology.ShouldNotBeNull();
        item.SelectedTechnology.ShouldBe(tech); // birač prati primijenjenu tehnologiju
    }

    [Fact]
    public void ThicknessPromjena_OsvjeziPonuduTehnologija_INotifikacija()
    {
        // ADR-034 (Properties bug): promjena debljine mora ODMAH osvježiti ponudu tehnologija. Birač je
        // computed getter → WinUI ga re-čita TEK na PropertyChanged. Prije: birač zapinjao na inicijalnoj debljini.
        var t2 = new TechnologyEntry { Name = "Čelik 2 mm", Material = "S235", ThicknessMm = 2.0 };
        var t5 = new TechnologyEntry { Name = "Čelik 5 mm", Material = "S235", ThicknessMm = 5.0 };
        var vm = Build(out _, technologies: [t2, t5]);
        var item = vm.AddShapePart(RingId);
        item.Material = "S235";
        item.ThicknessMm = 5.0;
        item.AvailableTechnologies.ShouldHaveSingleItem().Name.ShouldBe("Čelik 5 mm");

        var raised = false;
        item.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PartItemViewModel.AvailableTechnologies))
            {
                raised = true;
            }
        };

        item.ThicknessMm = 2.0;

        raised.ShouldBeTrue(); // notifikacija okinuta → ComboBox re-čita ItemsSource
        item.AvailableTechnologies.ShouldHaveSingleItem().Name.ShouldBe("Čelik 2 mm"); // ponuda osvježena
    }

    [Fact]
    public void SelectedTechnologyId_PromjenaTehnologije_Primjenjeno()
    {
        // ADR-025: birač po Id-u (robusno) — promjena s A na B primijeni B na dio.
        var a = new TechnologyEntry { Name = "A", Settings = TechnologySettings.Default with { KerfWidth = 1.0 } };
        var b = new TechnologyEntry { Name = "B", Settings = TechnologySettings.Default with { KerfWidth = 2.0 } };
        var vm = Build(out _, technologies: [a, b]);
        var item = vm.AddShapePart(RingId);

        item.SelectedTechnologyId = a.Id;
        item.Part.TechnologyId.ShouldBe(a.Id);

        item.SelectedTechnologyId = b.Id; // PROMJENA
        item.Part.TechnologyId.ShouldBe(b.Id);
        item.Part.Technology.ShouldNotBeNull().KerfWidth.ShouldBe(2.0);
    }

    [Fact]
    public void ClearTechnology_UkloniTehnologiju_NatragNaSirovuGeometriju()
    {
        // ADR-016: ukloni tehnologiju → dio bez tehnologije (sirova geometrija, bez cut-patha).
        var tech = new TechnologyEntry { Name = "Čelik 3 mm", Material = "S235", ThicknessMm = 3.0 };
        var vm = Build(out _, technologies: [tech]);
        var item = vm.AddShapePart(RingId);
        item.SelectedTechnology = tech;
        item.HasTechnology.ShouldBeTrue();

        item.ClearTechnology();

        item.HasTechnology.ShouldBeFalse();
        item.Part.TechnologyId.ShouldBe(Guid.Empty);
        item.Part.Technology.ShouldBeNull();
        item.SelectedTechnology.ShouldBeNull();
    }

    [Fact]
    public void DesniPanel_CitaStatistikuIzBackenda_NePreracunava()
    {
        var vm = Build(out _, resultFor: p => WithStats(p.Id, cutLength: 250.0, pierces: 4, totalSeconds: 125.0));

        var item = vm.AddShapePart(RingId);

        item.HasResult.ShouldBeTrue();
        item.PierceCount.ShouldBe(4);
        item.CutLengthMm.ShouldBe(250.0);
        item.EstimatedTime.ShouldBe("2 min 5 s");
    }

    [Fact]
    public void Findings_DolazeIzManufacturingReviewa()
    {
        var vm = Build(out _, resultFor: p => WarningResult(p.Id));

        var item = vm.AddShapePart(RingId);

        item.FindingCount.ShouldBe(1);
        item.Findings.ShouldContain("uski kanal");
    }

    [Fact]
    public void ApplyTechnology_NeMijenjaKlasifikaciju()
    {
        // ADR-033 (preokrenuta invarijanta): profil je RECEPT, Part je autoritet klasifikacije. Apply kopira
        // SAMO rezne parametre + provenance — NIKAD Material/Thickness/Machine dijela. (Ranije je pogrešno kopirao.)
        var tech = new TechnologyEntry { Id = Guid.NewGuid(), Name = "Čelik 3 mm", Material = "S235", ThicknessMm = 3.0 };
        var vm = Build(out var job, technologies: [tech]);
        var item = vm.AddShapePart(RingId);
        item.Material.ShouldBe("");     // početno neklasificirano
        item.ThicknessMm.ShouldBe(0.0);
        job.ClearReceivedCalls();

        vm.ApplyTechnology(item, tech);

        item.Part.TechnologyId.ShouldBe(tech.Id);
        item.Part.Technology.ShouldNotBeNull();
        item.Material.ShouldBe("");     // NE promijenjeno profilom (Čelik/2mm ne smije tiho prepisati dio)
        item.ThicknessMm.ShouldBe(0.0); // NE promijenjeno profilom
        item.TechnologyName.ShouldBe("Čelik 3 mm");
        job.Received(1).Process(Arg.Any<ProjectDocument>());
    }

    [Fact]
    public void Machine_Uredivo_UlaziUDio_PersistiraIReobradjuje()
    {
        // ADR-033 korak 6 (temelj): stroj je Part-level, uredivo svojstvo; promjena → dio + reobrada + persistencija.
        var vm = Build(out var job);
        var item = vm.AddShapePart(RingId);
        job.ClearReceivedCalls();
        var machine = new MachineProfile { Name = "Parkside", PostProcessorId = "inostvor.post.mach3" };

        item.Machine = machine;

        item.Part.Machine!.Name.ShouldBe("Parkside");
        item.MachineName.ShouldBe("Parkside");
        job.Received(1).Process(Arg.Any<ProjectDocument>());
        vm.ToDocument(new ProjectDocument { Name = "x" }).Parts.Single().Machine!.Name.ShouldBe("Parkside");
    }

    [Fact]
    public void AvailableTechnologies_NeoviseOStroju()
    {
        // ADR-034: stroj NIJE kriterij tehnologije — profil se nudi po materijalu+debljini, neovisno o stroju.
        var parkside = new MachineProfile { Name = "Parkside", PostProcessorId = "inostvor.post.mach3" };
        var profile = new TechnologyEntry { Name = "Parkside čelik 2", Material = "čelik", ThicknessMm = 2.0, DefaultMachineProfileId = parkside.Id };
        var part = new Part { Name = "P", Source = PartSource.FromShape(RingId, new Dictionary<string, double>()), Material = "čelik", ThicknessMm = 2.0 };
        var item = new PartItemViewModel(part, new Inostvor.Core.Services.PartStageResolver(),
            technologiesProvider: () => [profile], machinesProvider: () => [parkside]);

        item.AvailableMachines.ShouldHaveSingleItem();
        item.AvailableTechnologies.ShouldHaveSingleItem(); // bez stroja — svejedno ponuđen (materijal+debljina)

        item.Machine = parkside;

        item.AvailableTechnologies.ShouldHaveSingleItem().Name.ShouldBe("Parkside čelik 2"); // i sa strojem — isto
    }

    [Fact]
    public void MachineId_VezanjePoId_RazrijesiStrojIzBiblioteke()
    {
        // ComboBox u Properties veže po Id-u (robusno na record-jednakost MachineProfile). Postavljanje Id-a
        // razriješi stroj iz AvailableMachines i upiše ga u Part; getter vrati Id postavljenog stroja.
        var uc = new MachineProfile { Name = "UC300ETH", PostProcessorId = "inostvor.post.mach3" };
        var part = new Part { Name = "P", Source = PartSource.FromShape(RingId, new Dictionary<string, double>()) };
        var item = new PartItemViewModel(part, new Inostvor.Core.Services.PartStageResolver(), machinesProvider: () => [uc]);

        item.MachineId.ShouldBeNull();

        item.MachineId = uc.Id;

        item.Part.Machine!.Name.ShouldBe("UC300ETH");
        item.MachineId.ShouldBe(uc.Id);
    }

    [Fact]
    public void MachineId_ObavijestDolaziNakonAvailableMachines()
    {
        // Smoke D1: ComboBox traži dva klika. AvailableMachines daje svjež popis (ComboBox zamijeni ItemsSource i
        // izgubi odabir), pa MachineId mora stići NAKON njega — inače odabir ostaje prazan do drugog klika.
        var uc = new MachineProfile { Name = "UC300ETH", PostProcessorId = "inostvor.post.mach3" };
        var part = new Part { Name = "P", Source = PartSource.FromShape(RingId, new Dictionary<string, double>()) };
        var item = new PartItemViewModel(part, new Inostvor.Core.Services.PartStageResolver(), machinesProvider: () => [uc]);
        var redoslijed = new List<string?>();
        item.PropertyChanged += (_, e) => redoslijed.Add(e.PropertyName);

        item.MachineId = uc.Id;

        var zadnjiPopis = redoslijed.LastIndexOf(nameof(PartItemViewModel.AvailableMachines));
        var zadnjiId = redoslijed.LastIndexOf(nameof(PartItemViewModel.MachineId));
        zadnjiPopis.ShouldBeGreaterThanOrEqualTo(0);
        zadnjiId.ShouldBeGreaterThan(zadnjiPopis);
    }

    [Fact]
    public void ClassifyImportedParts_PrimijeniNaSve_JednimReprocesom()
    {
        // ADR-033 korak 4: batch klasifikacija (Stroj/Materijal/Debljina/Količina) na sve dijelove, JEDAN reprocess.
        var vm = Build(out var job);
        var a = vm.AddShapePart(RingId);
        var b = vm.AddShapePart(RingId);
        job.ClearReceivedCalls();
        var uc = new MachineProfile { Name = "UC300ETH", PostProcessorId = "inostvor.post.mach3" };

        vm.ClassifyImportedParts([a, b], new ImportClassification { Machine = uc, Material = "čelik", ThicknessMm = 3.0, Quantity = 4 });

        foreach (var item in new[] { a, b })
        {
            item.Part.Machine!.Name.ShouldBe("UC300ETH");
            item.Part.Material.ShouldBe("čelik");
            item.Part.ThicknessMm.ShouldBe(3.0);
            item.Part.Quantity.ShouldBe(4);
        }

        job.Received(1).Process(Arg.Any<ProjectDocument>()); // JEDAN reprocess za cijeli batch
    }

    [Fact]
    public void AvailableMaterials_DistinktniIzBiblioteke_BezPraznih()
    {
        // ADR-033 §6.1: materijal se bira iz distinktnih materijala prisutnih u biblioteci tehnologija.
        var profiles = new[]
        {
            new TechnologyEntry { Name = "A", Material = "čelik", ThicknessMm = 2.0 },
            new TechnologyEntry { Name = "B", Material = "čelik", ThicknessMm = 3.0 }, // isti materijal → jednom
            new TechnologyEntry { Name = "C", Material = "aluminij", ThicknessMm = 2.0 },
            new TechnologyEntry { Name = "D", Material = "  ", ThicknessMm = 2.0 },     // prazan → izostavljen
        };
        var part = new Part { Name = "P", Source = PartSource.FromShape(RingId, new Dictionary<string, double>()) };
        var item = new PartItemViewModel(part, new Inostvor.Core.Services.PartStageResolver(),
            technologiesProvider: () => profiles);

        item.AvailableMaterials.ShouldBe(["aluminij", "čelik"]); // distinkt + sortiran, bez praznog
    }

    [Fact]
    public void AvailableTechnologies_SamoKompatibilniProfili()
    {
        // Test B (ADR-033): za Čelik / 5 mm lista kandidata je PRAZNA jer postoje samo 2mm profili.
        var celik2 = new TechnologyEntry { Name = "Parkside Čelik 2mm", Material = "Čelik", ThicknessMm = 2.0 };
        var alu2 = new TechnologyEntry { Name = "Everlast Alu 2mm", Material = "Aluminij", ThicknessMm = 2.0 };
        var vm = Build(out _, technologies: [celik2, alu2]);
        var item = vm.AddShapePart(RingId);

        item.Material = "Čelik";
        item.ThicknessMm = 5.0;
        item.AvailableTechnologies.ShouldBeEmpty(); // nijedan 2mm profil nije kandidat za 5mm dio

        item.ThicknessMm = 2.0; // klasifikacija sada odgovara Čelik/2mm profilu
        item.AvailableTechnologies.ShouldHaveSingleItem().Name.ShouldBe("Parkside Čelik 2mm");
    }

    [Fact]
    public void ApplyTechnology_CopySemantics_BibliotekaZivaPosaoZamrznut()
    {
        // ADR-031 KLJUČNI test: snapshot je KOPIJA; uređivanje biblioteke NE mijenja posao; re-Apply ažurira
        // i pokreće reobradu (toolpath dirty→svjež). Biblioteka je živa, posao je zamrznut.
        var id = Guid.NewGuid();
        var v1 = new TechnologyEntry
        {
            Id = id, Name = "Čelik 2 mm — standard", Material = "S235JR", ThicknessMm = 2.0,
            Version = 1, Status = ProfileStatus.Tested,
            Settings = TechnologySettings.Default with { FeedRate = 1800.0 },
        };
        var vm = Build(out var job, technologies: [v1]);
        var item = vm.AddShapePart(RingId);

        // 1-2) Apply v1 → snapshot v1 + proveniencija v1
        vm.ApplyTechnology(item, v1);
        item.Part.Technology!.FeedRate.ShouldBe(1800.0);
        item.Part.TechnologyProvenance!.ProfileId.ShouldBe(id);
        item.Part.TechnologyProvenance.ProfileVersion.ShouldBe(1);
        item.Part.TechnologyProvenance.ProfileNameAtApply.ShouldBe("Čelik 2 mm — standard");
        item.Part.TechnologyProvenance.StatusAtApply.ShouldBe(ProfileStatus.Tested);

        // 3-5) Biblioteka uređena → v2 (isti Id, drugi feed). Posao OSTAJE na v1 (snapshot je kopija).
        var v2 = v1 with { Version = 2, Settings = TechnologySettings.Default with { FeedRate = 1700.0 } };
        item.Part.Technology.FeedRate.ShouldBe(1800.0);            // NEPROMIJENJENO
        item.Part.TechnologyProvenance.ProfileVersion.ShouldBe(1); // i dalje v1
        TechnologyProfileLookup.IsNewerAvailable(item.Part.TechnologyProvenance, [v2]).ShouldBeTrue(); // SOFT signal

        // 6-7) Eksplicitni Apply v2 → snapshot v2 + proveniencija v2 + reobrada (toolpath se regenerira).
        job.ClearReceivedCalls();
        vm.ApplyTechnology(item, v2);
        item.Part.Technology!.FeedRate.ShouldBe(1700.0);
        item.Part.TechnologyProvenance!.ProfileVersion.ShouldBe(2);
        job.Received(1).Process(Arg.Any<ProjectDocument>());
    }

    [Fact]
    public void Oblik_IzlaziUrediveDimenzije_PromjenaVrijednostiRegenerira()
    {
        // ADR-017 A4: parametarski oblik izlaže uredive dimenzije; promjena vrijednosti (commit)
        // prepiše parametre oblika i pokrene reobradu.
        var vm = Build(out var job);
        var item = vm.AddShapePart(RingId);
        job.ClearReceivedCalls();

        item.IsShape.ShouldBeTrue();
        item.ShapeParameters.Count.ShouldBe(2);
        var outer = item.ShapeParameters.Single(p => p.Key == "outer");
        outer.Value.ShouldBe(100); // RingParams default

        outer.Value = 150;

        item.Part.Source.ShapeParameters["outer"].ShouldBe(150);
        job.Received(1).Process(Arg.Any<ProjectDocument>()); // regeneracija na promjenu dimenzije
    }

    [Fact]
    public void Oblik_PromijenjeneDimenzije_PreziveSaveReopen()
    {
        // ADR-017 A3: uređene dimenzije oblika (Dictionary u PartSource) prežive ToDocument→LoadDocument.
        var vm = Build(out _);
        var item = vm.AddShapePart(RingId);
        item.ShapeParameters.Single(p => p.Key == "outer").Value = 175;

        var document = vm.ToDocument(new ProjectDocument { Name = "P" });
        var reopened = Build(out _);
        reopened.LoadDocument(document);

        var part = reopened.Parts.ShouldHaveSingleItem();
        part.Part.Source.ShapeParameters["outer"].ShouldBe(175);
        part.ShapeParameters.Single(p => p.Key == "outer").Value.ShouldBe(175); // editor pokazuje učitanu vrijednost
    }

    [Fact]
    public void Oblik_NevaljanaDimenzija_IzloziGresku()
    {
        // ADR-017: nevaljane dimenzije (npr. rupa prelazi rub) izlažu se kao ShapeErrors u Properties.
        var t = Substitute.For<IShapeTemplate>();
        t.Id.Returns(RingId);
        t.DisplayName.Returns("Prsten");
        t.Parameters.Returns(RingParams());
        t.Validate(Arg.Any<ShapeParameterSet>())
            .Returns(ci => ci.Arg<ShapeParameterSet>().Get("outer", 0) < 50 ? ["premalo"] : []);
        var vm = Build(out _, templates: [t]);
        var item = vm.AddShapePart(RingId);

        item.HasShapeErrors.ShouldBeFalse(); // default outer=100 → ispravno

        item.ShapeParameters.Single(p => p.Key == "outer").Value = 10;

        item.HasShapeErrors.ShouldBeTrue();
        item.ShapeErrors.ShouldContain("premalo");
    }

    [Fact]
    public void Faza_BezTehnologijeGeometryReady_NakonDodjeleToolpathReady()
    {
        // ADR-016: novi dio je bez tehnologije → GeometryReady; dodjela tehnologije → ToolpathReady.
        var tech = new TechnologyEntry { Id = Guid.NewGuid(), Name = "Čelik 3 mm", Material = "S235", ThicknessMm = 3.0 };
        var vm = Build(out _, technologies: [tech]);
        var item = vm.AddShapePart(RingId);

        item.Part.Technology.ShouldBeNull();
        item.Stage.ShouldBe(PartStage.GeometryReady);

        vm.ApplyTechnology(item, tech);

        item.Part.Technology.ShouldNotBeNull();
        item.Stage.ShouldBe(PartStage.ToolpathReady);
    }

    [Fact]
    public void PromjenaDebljine_UlaziUDioIDokument()
    {
        var vm = Build(out _);
        var item = vm.AddShapePart(RingId);

        item.ThicknessMm = 3.0;

        item.Part.ThicknessMm.ShouldBe(3.0);
        vm.ToDocument(new ProjectDocument { Name = "x" }).Parts.Single().ThicknessMm.ShouldBe(3.0);
    }

    [Fact]
    public void ViseDijelova_SvakiZadrzavaSvojuKolicinuIDebljinu()
    {
        var vm = Build(out _, templates:
        [
            Template(RingId, "A", []),
            Template("s.b", "B", []),
            Template("s.c", "C", []),
        ]);
        var a = vm.AddShapePart(RingId);
        var b = vm.AddShapePart("s.b");
        var c = vm.AddShapePart("s.c");

        a.Quantity = 2; a.ThicknessMm = 1;
        b.Quantity = 4; b.ThicknessMm = 3;
        c.Quantity = 6; c.ThicknessMm = 5;

        var parts = vm.ToDocument(new ProjectDocument { Name = "x" }).Parts;
        parts.Single(p => p.Name == "A").Quantity.ShouldBe(2);
        parts.Single(p => p.Name == "A").ThicknessMm.ShouldBe(1);
        parts.Single(p => p.Name == "B").Quantity.ShouldBe(4);
        parts.Single(p => p.Name == "B").ThicknessMm.ShouldBe(3);
        parts.Single(p => p.Name == "C").Quantity.ShouldBe(6);
        parts.Single(p => p.Name == "C").ThicknessMm.ShouldBe(5);
    }

    [Fact]
    public void SaveReopen_RoundTrip_StanjePrezivi()
    {
        // "Smoke test" na razini VM-a: 2 DXF + 1 oblik, promjene → ToDocument → LoadDocument u svjež VM.
        var vm = Build(out _);
        vm.ProjectName = "Šasija";
        var a = vm.AddDxfPart(@"C:\p\Nosac.dxf");
        vm.AddDxfPart(@"C:\p\Poklopac.dxf");
        var ring = vm.AddShapePart(RingId);
        a.Quantity = 4;
        ring.Quantity = 7;

        var document = vm.ToDocument(new ProjectDocument { Name = vm.ProjectName });

        var reopened = Build(out _);
        reopened.LoadDocument(document);

        reopened.ProjectName.ShouldBe("Šasija");
        reopened.Parts.Count.ShouldBe(3);
        reopened.Parts.Select(p => p.Name).ShouldBe(["Nosac", "Poklopac", "Prsten"]);
        reopened.Parts.Single(p => p.Name == "Nosac").Quantity.ShouldBe(4);
        reopened.Parts.Single(p => p.Name == "Prsten").Quantity.ShouldBe(7);
        reopened.ToDocument(new ProjectDocument { Name = "x" }).DxfSources.Count.ShouldBe(2);
    }

    [Fact]
    public void MultiMachine_PreziviSaveLoad_BezNormalizacije()
    {
        // ADR-033 obavezna invarijanta: Partovi s RAZLIČITIM strojevima prežive round-trip bez
        // implicitne normalizacije na jedan stroj. Part.Machine je autoritet, ne Document.Machine.
        var everlast = new MachineProfile { Name = "Everlast", PostProcessorId = "inostvor.post.mach3" };
        var parkside = new MachineProfile { Name = "Parkside", PostProcessorId = "inostvor.post.mach3" };
        var document = new ProjectDocument
        {
            Name = "Job",
            Machine = everlast,
            Parts =
            [
                new Part { Name = "P01", Source = PartSource.FromShape(RingId, new Dictionary<string, double>()), Machine = everlast },
                new Part { Name = "P02", Source = PartSource.FromShape(RingId, new Dictionary<string, double>()), Machine = parkside },
            ],
        };

        var vm = Build(out _);
        vm.LoadDocument(document);

        var round = vm.ToDocument(new ProjectDocument { Name = "Job" });
        round.Parts.Single(p => p.Name == "P01").Machine!.Name.ShouldBe("Everlast");
        round.Parts.Single(p => p.Name == "P02").Machine!.Name.ShouldBe("Parkside"); // NIJE normaliziran na Everlast
    }

    [Fact]
    public void StariProjekt_PartBezStroja_MigriraNaLoad()
    {
        // ADR-033 §9: dio bez stroja pri LoadDocument naslijedi legacy Document.Machine.
        var everlast = new MachineProfile { Name = "Everlast", PostProcessorId = "inostvor.post.mach3" };
        var document = new ProjectDocument
        {
            Name = "Job",
            Machine = everlast,
            Parts = [new Part { Name = "P01", Source = PartSource.FromShape(RingId, new Dictionary<string, double>()) /* Machine=null */ }],
        };

        var vm = Build(out _);
        vm.LoadDocument(document);

        vm.ToDocument(new ProjectDocument { Name = "Job" }).Parts.Single().Machine!.Name.ShouldBe("Everlast");
    }

    // ---- tvornice ----

    // ===== ADR-036 Inkrement 1 — Job batch seam (8 obaveznih testova) =====

    [Fact] // #1 — N odabranih Partova dobije novu vrijednost
    public void Batch_NTargeta_DobijuVrijednost()
    {
        var vm = Build(out _);
        var a = vm.AddShapePart(RingId);
        var b = vm.AddShapePart(RingId);
        var c = vm.AddShapePart(RingId);

        vm.BatchSetMaterial([a, b, c], "Čelik");

        a.Part.Material.ShouldBe("Čelik");
        b.Part.Material.ShouldBe("Čelik");
        c.Part.Material.ShouldBe("Čelik");
    }

    [Fact] // #2 — neodabrani Partovi ostaju netaknuti
    public void Batch_NeodabraniOstajuNetaknuti()
    {
        var vm = Build(out _);
        var a = vm.AddShapePart(RingId);
        var b = vm.AddShapePart(RingId);
        var c = vm.AddShapePart(RingId);
        c.Material = "Aluminij";

        vm.BatchSetMaterial([a, b], "Čelik");

        a.Part.Material.ShouldBe("Čelik");
        b.Part.Material.ShouldBe("Čelik");
        c.Part.Material.ShouldBe("Aluminij"); // izvan selekcije — netaknut
    }

    [Fact] // #3 — dogodi se TOČNO JEDAN Reprocessed
    public void Batch_TocnoJedanReprocessed()
    {
        var vm = Build(out _);
        var a = vm.AddShapePart(RingId);
        var b = vm.AddShapePart(RingId);
        var c = vm.AddShapePart(RingId);
        var count = 0;
        vm.Reprocessed += (_, _) => count++;

        vm.BatchSetMaterial([a, b, c], "Čelik");

        count.ShouldBe(1);
    }

    [Fact] // #4 — jedan reprocess za cijeli batch, NE N (dokaz transakcije, drugo polje)
    public void Batch_JedanReprocess_NeN()
    {
        var vm = Build(out _);
        var parts = new[] { vm.AddShapePart(RingId), vm.AddShapePart(RingId), vm.AddShapePart(RingId), vm.AddShapePart(RingId) };
        var count = 0;
        vm.Reprocessed += (_, _) => count++;

        vm.BatchSetThickness(parts, 5.0);

        count.ShouldBe(1); // 4 dijela → 1 reprocess (ne 4)
        foreach (var p in parts)
        {
            p.Part.ThicknessMm.ShouldBe(5.0);
        }
    }

    [Fact] // #5 — Technology snapshot svakog Parta ostaje NEPROMIJENJEN
    public void Batch_TechnologySnapshot_Nepromijenjen()
    {
        var tech = new TechnologyEntry { Id = Guid.NewGuid(), Name = "Čelik 2mm", Material = "Čelik", ThicknessMm = 2.0 };
        var vm = Build(out _, technologies: [tech]);
        var item = vm.AddShapePart(RingId);
        item.Material = "Čelik";
        item.ThicknessMm = 2.0;
        item.SelectedTechnology = tech;
        var snapshotPrije = item.Part.Technology;

        vm.BatchSetMaterial([item], "Aluminij");

        item.Part.Technology.ShouldBeSameAs(snapshotPrije); // batch klasifikacije ne dira tehnologiju
        item.Part.TechnologyId.ShouldBe(tech.Id);
    }

    [Fact] // #6 — nakon Material batcha kompatibilnost se PO DIJELU ponovno procijeni (ADR-034)
    public void Batch_Material_PreracunKompatibilnostiPoDijelu()
    {
        var tech = new TechnologyEntry { Id = Guid.NewGuid(), Name = "Čelik 2mm", Material = "Čelik", ThicknessMm = 2.0 };
        var vm = Build(out _, technologies: [tech]);
        var item = vm.AddShapePart(RingId);
        item.Material = "Čelik";
        item.ThicknessMm = 2.0;
        item.SelectedTechnology = tech;
        Inostvor.Core.Services.TechnologyCompatibility.IsCompatible(item.Part).ShouldBeTrue();

        vm.BatchSetMaterial([item], "Aluminij"); // klasifikacija se promijenila

        Inostvor.Core.Services.TechnologyCompatibility.IsCompatible(item.Part).ShouldBeFalse();
    }

    [Fact] // #7 — batch radi i kad je početno stanje Mixed (svi dobiju novu vrijednost)
    public void Batch_IzMixedStanja_SviDobijuVrijednost()
    {
        var vm = Build(out _);
        var a = vm.AddShapePart(RingId);
        var b = vm.AddShapePart(RingId);
        var c = vm.AddShapePart(RingId);
        a.Material = "Čelik";
        b.Material = "Aluminij";
        c.Material = "Bakar"; // Mixed

        vm.BatchSetMaterial([a, b, c], "Inox");

        a.Part.Material.ShouldBe("Inox");
        b.Part.Material.ShouldBe("Inox");
        c.Part.Material.ShouldBe("Inox");
    }

    [Fact] // #8 — batch Quantity NE dira Technology (nije u lookup ključu; ADR-034)
    public void Batch_Quantity_NeDiraTechnology()
    {
        var tech = new TechnologyEntry { Id = Guid.NewGuid(), Name = "Čelik 2mm", Material = "Čelik", ThicknessMm = 2.0 };
        var vm = Build(out _, technologies: [tech]);
        var item = vm.AddShapePart(RingId);
        item.Material = "Čelik";
        item.ThicknessMm = 2.0;
        item.SelectedTechnology = tech;
        var snapshotPrije = item.Part.Technology;

        vm.BatchSetQuantity([item], 5);

        item.Part.Quantity.ShouldBe(5);
        item.Part.Technology.ShouldBeSameAs(snapshotPrije);                                  // snapshot netaknut
        Inostvor.Core.Services.TechnologyCompatibility.IsCompatible(item.Part).ShouldBeTrue(); // i dalje kompatibilno
    }

    // ===== ADR-036 Inkrement 3 — PropertiesPanel razrješenje (0/1/>1) =====

    [Fact] // > 1 odabrani Part → Content je SelectionPropertiesViewModel (agregat)
    public void PropertiesPanel_ViseParova_SelectionProperties()
    {
        var vm = Build(out _);
        var a = vm.AddShapePart(RingId);
        var b = vm.AddShapePart(RingId);
        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel([], selection);
        var panel = new Inostvor.ViewModels.Workspace.PropertiesPanelViewModel(explorer, vm, selection, Substitute.For<IMachineProfileRepository>());

        selection.SetSelection([a.Part, b.Part]);

        panel.Content.ShouldBeOfType<SelectionPropertiesViewModel>();
    }

    [Fact] // 1 odabrani Part → NIJE agregat (fallback na primarni čvor)
    public void PropertiesPanel_JedanPart_NijeAgregat()
    {
        var vm = Build(out _);
        var a = vm.AddShapePart(RingId);
        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel([], selection);
        var panel = new Inostvor.ViewModels.Workspace.PropertiesPanelViewModel(explorer, vm, selection, Substitute.For<IMachineProfileRepository>());

        selection.SetSelection([a.Part]);

        panel.Content.ShouldNotBeOfType<SelectionPropertiesViewModel>();
    }

    [Fact] // promjena selekcije 2 → 1 → Content se preračuna (više nije agregat)
    public void PropertiesPanel_Selekcija2na1_Preracun()
    {
        var vm = Build(out _);
        var a = vm.AddShapePart(RingId);
        var b = vm.AddShapePart(RingId);
        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel([], selection);
        var panel = new Inostvor.ViewModels.Workspace.PropertiesPanelViewModel(explorer, vm, selection, Substitute.For<IMachineProfileRepository>());

        selection.SetSelection([a.Part, b.Part]);
        panel.Content.ShouldBeOfType<SelectionPropertiesViewModel>();

        selection.SetSelection([a.Part]);
        panel.Content.ShouldNotBeOfType<SelectionPropertiesViewModel>();
    }

    // ===== ADR-036 Inkrement 2 — SelectionPropertiesViewModel (agregat + Mixed) =====

    [Fact] // svi isti → stvarna vrijednost, nije Mixed
    public void Selection_SviIsti_VracaVrijednost()
    {
        var vm = Build(out _);
        var a = vm.AddShapePart(RingId);
        var b = vm.AddShapePart(RingId);
        a.Material = "Čelik";
        b.Material = "Čelik";

        var sel = new SelectionPropertiesViewModel(vm, [a, b]);

        sel.MaterialMixed.ShouldBeFalse();
        sel.Material.ShouldBe("Čelik");
    }

    [Fact] // različiti → Mixed (getter null)
    public void Selection_Razliciti_Mixed()
    {
        var vm = Build(out _);
        var a = vm.AddShapePart(RingId);
        var b = vm.AddShapePart(RingId);
        a.Material = "Čelik";
        b.Material = "Aluminij";

        var sel = new SelectionPropertiesViewModel(vm, [a, b]);

        sel.MaterialMixed.ShouldBeTrue();
        sel.Material.ShouldBeNull();
    }

    [Fact] // set Material → svi dobiju vrijednost (jedna batch transakcija), više nije Mixed
    public void Selection_SetMaterial_PrimjenjujeNaSve()
    {
        var vm = Build(out _);
        var a = vm.AddShapePart(RingId);
        var b = vm.AddShapePart(RingId);
        a.Material = "Čelik";
        b.Material = "Aluminij"; // Mixed
        var sel = new SelectionPropertiesViewModel(vm, [a, b]);

        sel.Material = "Inox";

        a.Part.Material.ShouldBe("Inox");
        b.Part.Material.ShouldBe("Inox");
        sel.MaterialMixed.ShouldBeFalse();
        sel.Material.ShouldBe("Inox");
    }

    [Fact] // Thickness Mixed → null; set → svi dobiju
    public void Selection_Thickness_MixedPaSet()
    {
        var vm = Build(out _);
        var a = vm.AddShapePart(RingId);
        var b = vm.AddShapePart(RingId);
        a.ThicknessMm = 2.0;
        b.ThicknessMm = 3.0;
        var sel = new SelectionPropertiesViewModel(vm, [a, b]);

        sel.ThicknessMixed.ShouldBeTrue();
        sel.ThicknessMm.ShouldBeNull();

        sel.ThicknessMm = 5.0;

        a.Part.ThicknessMm.ShouldBe(5.0);
        b.Part.ThicknessMm.ShouldBe(5.0);
        sel.ThicknessMixed.ShouldBeFalse();
    }

    [Fact] // set Quantity → svi dobiju + tehnologija netaknuta (ADR-034)
    public void Selection_SetQuantity_NeDiraTechnology()
    {
        var tech = new TechnologyEntry { Id = Guid.NewGuid(), Name = "Čelik 2mm", Material = "Čelik", ThicknessMm = 2.0 };
        var vm = Build(out _, technologies: [tech]);
        var a = vm.AddShapePart(RingId);
        a.Material = "Čelik";
        a.ThicknessMm = 2.0;
        a.SelectedTechnology = tech;
        var b = vm.AddShapePart(RingId);
        b.Material = "Čelik";
        b.ThicknessMm = 2.0;
        b.SelectedTechnology = tech;
        var snapshotA = a.Part.Technology;
        var sel = new SelectionPropertiesViewModel(vm, [a, b]);

        sel.Quantity = 7;

        a.Part.Quantity.ShouldBe(7);
        b.Part.Quantity.ShouldBe(7);
        a.Part.Technology.ShouldBeSameAs(snapshotA); // Quantity ne dira tehnologiju
    }

    // ---- N6.1: grupna dodjela tehnologije ---------------------------------------------------------------

    [Fact]
    public void Selection_Tehnologija_IstiMaterijalIDebljina_KompatibilnePrimijeniNaSve_JednaObrada()
    {
        var t2 = new TechnologyEntry { Id = Guid.NewGuid(), Name = "Čelik 2mm", Material = "Čelik", ThicknessMm = 2.0 };
        var t5 = new TechnologyEntry { Id = Guid.NewGuid(), Name = "Čelik 5mm", Material = "Čelik", ThicknessMm = 5.0 };
        var vm = Build(out _, technologies: [t2, t5]);
        var a = vm.AddShapePart(RingId);
        var b = vm.AddShapePart(RingId);
        foreach (var p in new[] { a, b })
        {
            p.Material = "Čelik";
            p.ThicknessMm = 2.0;
        }

        var sel = new SelectionPropertiesViewModel(vm, [a, b]);
        sel.CanSetTechnology.ShouldBeTrue();
        sel.TechnologyHint.ShouldBeEmpty();
        sel.AvailableTechnologies.ShouldHaveSingleItem().Id.ShouldBe(t2.Id, "samo kompatibilne s materijalom i debljinom");
        sel.TechnologyId.ShouldBeNull();

        var obrada = 0;
        vm.Reprocessed += (_, _) => obrada++;

        sel.TechnologyId = t2.Id;

        obrada.ShouldBe(1, "jedna obrada = jedan Undo korak za cijelu grupu");
        a.Part.TechnologyId.ShouldBe(t2.Id);
        b.Part.TechnologyId.ShouldBe(t2.Id);
        sel.TechnologyMixed.ShouldBeFalse();
        sel.TechnologyId.ShouldBe(t2.Id);
        a.Part.Material.ShouldBe("Čelik", "klasifikacija se ne mijenja");
        b.Part.ThicknessMm.ShouldBe(2.0);
    }

    [Fact]
    public void Selection_Tehnologija_RazlicitaDebljina_Onemogucena()
    {
        var t2 = new TechnologyEntry { Id = Guid.NewGuid(), Name = "Čelik 2mm", Material = "Čelik", ThicknessMm = 2.0 };
        var vm = Build(out _, technologies: [t2]);
        var a = vm.AddShapePart(RingId);
        var b = vm.AddShapePart(RingId);
        a.Material = "Čelik";
        a.ThicknessMm = 2.0;
        b.Material = "Čelik";
        b.ThicknessMm = 3.0;

        var sel = new SelectionPropertiesViewModel(vm, [a, b]);

        sel.CanSetTechnology.ShouldBeFalse();
        sel.TechnologyHint.ShouldNotBeEmpty();
        sel.AvailableTechnologies.ShouldBeEmpty();

        sel.TechnologyId = t2.Id;   // ni izravno postavljanje ne smije proći

        a.Part.TechnologyId.ShouldBe(Guid.Empty);
        b.Part.TechnologyId.ShouldBe(Guid.Empty);
    }

    [Fact]
    public void Selection_Tehnologija_Razlicite_Mixed()
    {
        var x = new TechnologyEntry { Id = Guid.NewGuid(), Name = "X", Material = "Čelik", ThicknessMm = 2.0 };
        var y = new TechnologyEntry { Id = Guid.NewGuid(), Name = "Y", Material = "Čelik", ThicknessMm = 2.0 };
        var vm = Build(out _, technologies: [x, y]);
        var a = vm.AddShapePart(RingId);
        var b = vm.AddShapePart(RingId);
        foreach (var p in new[] { a, b })
        {
            p.Material = "Čelik";
            p.ThicknessMm = 2.0;
        }

        a.SelectedTechnology = x;
        b.SelectedTechnology = y;

        var sel = new SelectionPropertiesViewModel(vm, [a, b]);

        sel.TechnologyMixed.ShouldBeTrue();
        sel.TechnologyId.ShouldBeNull();
        sel.CanSetTechnology.ShouldBeTrue("isti materijal i debljina — može se ujednačiti");

        sel.TechnologyId = y.Id;

        a.Part.TechnologyId.ShouldBe(y.Id);
        sel.TechnologyMixed.ShouldBeFalse();
    }

    [Fact]
    public void PreviewScena_NosiIzostavljeneKonture()
    {
        // Sličice i Nesting lim crtaju iz PreviewScene — izostavljena rupa mora i ondje biti metal (iscrtkana).
        static Inostvor.Kernel.Primitives.Point2 P(double x, double y) => new(x, y);
        var rupa = new Inostvor.Core.Model.Geometry.Contour(3, new Inostvor.Kernel.Primitives.Polyline2(
        [
            new Inostvor.Kernel.Primitives.LineSeg(P(0, 0), P(5, 0)),
            new Inostvor.Kernel.Primitives.LineSeg(P(5, 0), P(5, 5)),
            new Inostvor.Kernel.Primitives.LineSeg(P(5, 5), P(0, 5)),
            new Inostvor.Kernel.Primitives.LineSeg(P(0, 5), P(0, 0)),
        ]), "0", Inostvor.Core.Model.Geometry.ContourKind.Hole, false);
        var vm = Build(out _, resultFor: p => CleanResult(p.Id) with { Contours = [rupa] });
        var item = vm.AddShapePart(RingId);
        item.PreviewScene.IsExcluded(3).ShouldBeFalse();

        item.ExcludeContour(3);

        item.PreviewScene.IsExcluded(3).ShouldBeTrue();
    }

    [Fact]
    public void Selection_Tehnologija_PromjenaDebljinePoslije_NeMijenjaTehnologiju()
    {
        var t2 = new TechnologyEntry { Id = Guid.NewGuid(), Name = "Čelik 2mm", Material = "Čelik", ThicknessMm = 2.0 };
        var vm = Build(out _, technologies: [t2]);
        var a = vm.AddShapePart(RingId);
        var b = vm.AddShapePart(RingId);
        foreach (var p in new[] { a, b })
        {
            p.Material = "Čelik";
            p.ThicknessMm = 2.0;
        }

        var sel = new SelectionPropertiesViewModel(vm, [a, b]);
        sel.TechnologyId = t2.Id;

        sel.ThicknessMm = 5.0;

        a.Part.TechnologyId.ShouldBe(t2.Id, "promjena klasifikacije ne mijenja dodijeljenu tehnologiju (ADR-034)");
        b.Part.TechnologyId.ShouldBe(t2.Id);
    }

    private static JobViewModel Build(
        out IJobProcessor job,
        Func<Part, PartResult>? resultFor = null,
        IReadOnlyList<IShapeTemplate>? templates = null,
        IReadOnlyList<TechnologyEntry>? technologies = null,
        Action<IFileHashService>? hashService = null)
    {
        var jobProcessor = Substitute.For<IJobProcessor>();
        var mapper = resultFor ?? (p => CleanResult(p.Id));
        jobProcessor.Process(Arg.Any<ProjectDocument>()).Returns(ci =>
        {
            var doc = ci.Arg<ProjectDocument>();
            return new JobResult
            {
                Parts = doc.Parts
                    .Select(p => new JobPartResult { Part = p, Result = mapper(p) })
                    .ToList(),
            };
        });
        job = jobProcessor;

        var catalog = Substitute.For<IShapeTemplateCatalog>();
        var tmpls = templates ?? [Template(RingId, "Prsten", RingParams())];
        catalog.Templates.Returns(tmpls);
        catalog.Find(Arg.Any<string>()).Returns(ci => tmpls.FirstOrDefault(t => t.Id == ci.Arg<string>()));

        var techRepo = Substitute.For<ITechnologyRepository>();
        techRepo.GetAll().Returns(technologies ?? []);

        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });

        var hash = Substitute.For<IFileHashService>();
        if (hashService is null)
        {
            // Realno: različit sadržaj → različit hash. Modeliramo putanjom kao hashom (iste
            // putanje = isti sadržaj), da dedup po Sha256 ne spoji različite datoteke.
            hash.HashFile(Arg.Any<string>()).Returns(ci => ci.Arg<string>());
        }
        else
        {
            hashService(hash);
        }

        return new JobViewModel(jobProcessor, catalog, techRepo, report, hash, new Inostvor.Core.Services.PartStageResolver());
    }

    private static IShapeTemplate Template(string id, string name, IReadOnlyList<ShapeParameterDefinition> parameters)
    {
        var t = Substitute.For<IShapeTemplate>();
        t.Id.Returns(id);
        t.DisplayName.Returns(name);
        t.Parameters.Returns(parameters);
        return t;
    }

    private static ShapeParameterDefinition[] RingParams() =>
    [
        new() { Key = "outer", DisplayName = "Vanjski", Unit = "mm", Default = 100, Min = 10, Max = 500 },
        new() { Key = "inner", DisplayName = "Unutarnji", Unit = "mm", Default = 50, Min = 5, Max = 400 },
    ];

    private static PartResult CleanResult(Guid id) => WithStats(id, 0, 0, 0);

    private static PartResult WithStats(Guid id, double cutLength, int pierces, double totalSeconds)
    {
        // TotalTimeSeconds = cut+rapid+pierce → sve stavljamo u pierceTime radi jednostavnosti.
        var stats = new ToolpathStatistics(cutLength, 0, 0, 0, totalSeconds, pierces);
        var program = new ToolpathProgram([], [], TechnologySettings.Default, stats);
        return new PartResult
        {
            PartId = id,
            Validation = new ValidationReport([]),
            Review = [],
            Toolpaths = [new PartToolpath { Program = program }],
            HasToolpath = true,
        };
    }

    private static PartResult ErrorResult(Guid id) => new()
    {
        PartId = id,
        Validation = new ValidationReport([new ValidationIssue(ValidationSeverity.Error, "OPEN_CONTOUR", "otvorena kontura")]),
        Review = [],
        Toolpaths = [],
    };

    private static PartResult WarningResult(Guid id) => new()
    {
        PartId = id,
        Validation = new ValidationReport([]),
        Review = [new ManufacturingFinding(ValidationSeverity.Warning, "NARROW_CHANNEL", "uski kanal", 1, null, [])],
        Toolpaths = [new PartToolpath { Program = ToolpathProgram.Empty }],
        HasToolpath = true,
    };
}
