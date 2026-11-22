using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.Core;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Sdk.Post;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

public sealed class MainViewModelTests : IDisposable
{
    /// <summary>
    /// Nalaz 6.2: sesija je od sada polje (testovi čitaju <c>IsDirty</c>), a <see cref="ProjectSession"/> je
    /// <see cref="IDisposable"/> — xUnit stvara instancu razreda po testu, pa je i oslobađa po testu.
    /// </summary>
    public void Dispose() => _session?.Dispose();

    private readonly IUndoService _undo = Substitute.For<IUndoService>();
    private readonly IDxfImporter _importer = Substitute.For<IDxfImporter>();
    private readonly IFilePickerService _picker = Substitute.For<IFilePickerService>();
    private readonly IPostProcessorCatalog _catalog = Substitute.For<IPostProcessorCatalog>();
    private readonly IFileSaveService _fileSave = Substitute.For<IFileSaveService>();
    private readonly IProjectStore _store = Substitute.For<IProjectStore>();
    private readonly IAutoSaveService _autoSave = Substitute.For<IAutoSaveService>();
    private readonly IFileHashService _fileHash = Substitute.For<IFileHashService>();
    private readonly SelectionService _selection = new();
    private readonly IPartProcessor _partProcessor = Substitute.For<IPartProcessor>();
    private readonly IMessageService _messages = Substitute.For<IMessageService>();
    private readonly IMarkerDxfExporter _markerExporter = Substitute.For<IMarkerDxfExporter>();
    private readonly ISinglePartPicker _singlePartPicker = Substitute.For<ISinglePartPicker>();
    private ProjectSession _session = null!; // postavlja Create()

    private ProjectViewModel _project = null!;
    private JobViewModel _job = null!;

    private MainViewModel Create(IBaseToolpathCache? baseCache = null)
    {
        // Realno: različit sadržaj → različit hash. Putanja kao hash (iste putanje = isti sadržaj),
        // da dedup po Sha256 ne spoji različite datoteke.
        _fileHash.HashFile(Arg.Any<string>()).Returns(ci => ci.Arg<string>());
        // Undo servis u testu STVARNO izvršava komande (kao pravi UndoRedoService).
        _undo.When(x => x.Execute(Arg.Any<IUndoableCommand>()))
            .Do(ci => ci.Arg<IUndoableCommand>().Execute());
        _project = new ProjectViewModel(_store, _autoSave, _fileHash);
        _job = CreateJob();
        // Nalaz 6.2: sesija je izvor istine za „ima nespremljenih promjena", pa je testovi moraju moći čitati.
        _session = new ProjectSession(new ProjectDocument { Name = "Test" });
        return new MainViewModel(_undo, _importer, _picker, _catalog, _fileSave, _project, _job, _session, _selection, _partProcessor, _messages, _markerExporter, NullLogger<MainViewModel>.Instance, new Inostvor.ViewModels.Cad.CadViewerViewModel(Substitute.For<Inostvor.Cad.ICadDocumentLoader>()), baseToolpaths: baseCache, singlePartPicker: _singlePartPicker);
    }

    /// <summary>ADR-035 6b-1: spy koji bilježi redoslijed Seed poziva radi invarijante „Seed prije Reprocess".</summary>
    private sealed class SeedSpyCache(List<string> log) : IBaseToolpathCache
    {
        public bool TryGet(PartProcessingFingerprint key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ToolpathProgram? program)
        {
            program = null;
            return false;
        }

        public void Store(PartProcessingFingerprint key, ToolpathProgram program) { }

        public BaseToolpathCacheSnapshot Snapshot() => new(CacheKey.PipelineVersion, []);

        public void Seed(BaseToolpathCacheSnapshot snapshot) => log.Add("seed");
    }

    [Fact]
    public async Task OpenProject_SeedBaseCache_PrijeReprocesa()
    {
        // ADR-035 6b-1 INVARIJANTA (ne optimizacija): Seed(BaseToolpaths) MORA se dogoditi PRIJE Reprocess()
        // (koji LoadDocument okida), inače reprocess regenerira putanje (grunf×N) umjesto cache-hita.
        var order = new List<string>();
        var snapshot = new BaseToolpathCacheSnapshot(CacheKey.PipelineVersion,
            [new BaseToolpathEntry("fp", new ToolpathProgram([], [], TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 0)))]);
        _store.LoadAsync(Arg.Any<string>())
            .Returns(new LoadedProject(new ProjectDocument { Name = "P" }, 1, null) { BaseToolpaths = snapshot });
        var vm = Create(new SeedSpyCache(order));
        _job.Reprocessed += (_, _) => order.Add("reprocess");

        await vm.OpenProjectAsync("C:\\proj.ino");

        order.ShouldContain("seed");
        order.ShouldContain("reprocess");
        order.IndexOf("seed").ShouldBeLessThan(order.IndexOf("reprocess")); // seed PRIJE prvog reprocesa
    }

    [Fact]
    public async Task SaveProject_ProslijediBaseSnapshot_Storeu()
    {
        // ADR-035 6b-1: Save prosljeđuje base-cache snapshot kroz 5-arg IProjectStore.SaveAsync.
        var vm = Create(new SeedSpyCache([]));
        _fileSave.PickSavePathAsync(Arg.Any<string>(), Arg.Any<string>()).Returns("C:\\out.ino");

        await vm.SaveProjectCommand.ExecuteAsync(null);

        await _store.Received().SaveAsync(
            Arg.Any<ProjectDocument>(), Arg.Any<string>(), Arg.Any<ToolpathCache?>(),
            Arg.Any<PartToolpathCache?>(), Arg.Is<BaseToolpathCacheSnapshot?>(s => s != null));
    }

    [Fact]
    public void OdabirDijela_PrikazePartNaCanvasu_IzRezultata()
    {
        var vm = Create();
        var program = new ToolpathProgram([], [], TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 0));
        var part = new Part { Name = "P", Source = PartSource.FromShape("s", new Dictionary<string, double>()) };
        _partProcessor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(new PartResult
            {
                PartId = part.Id,
                Validation = new ValidationReport([]),
                Contours = [],
                Review = [],
                Toolpaths = [new PartToolpath { Program = program }],
            });

        _selection.SelectItem(part);

        vm.LastToolpath.ShouldBe(program);
    }

    [Fact]
    public void NePartSelekcija_NeDiraCanvas()
    {
        var vm = Create();
        var program = new ToolpathProgram([], [], TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 0));
        var part = new Part { Name = "P", Source = PartSource.FromShape("s", new Dictionary<string, double>()) };
        _partProcessor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(new PartResult
            {
                PartId = part.Id,
                Validation = new ValidationReport([]),
                Contours = [],
                Review = [],
                Toolpaths = [new PartToolpath { Program = program }],
            });
        _selection.SelectItem(part);

        // Odabir sekcije/prazno → canvas ostaje kakav je bio (ne čisti se).
        _selection.SelectItem(null);

        vm.LastToolpath.ShouldBe(program);
    }

    [Fact]
    public void Reobrada_OsvjeziPrikazOdabranogDijela()
    {
        // ADR-017: promjena dimenzije ne mijenja selekciju, ali reobrada mora osvježiti canvas.
        var program = new ToolpathProgram([], [], TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 0));
        var part = new Part { Name = "P", Source = PartSource.FromShape("s", new Dictionary<string, double>()) };
        _partProcessor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(new PartResult
            {
                PartId = part.Id,
                Validation = new ValidationReport([]),
                Contours = [],
                Review = [],
                Toolpaths = [new PartToolpath { Program = program }],
                HasToolpath = true,
            });
        var vm = Create();
        _selection.SelectItem(part);
        _partProcessor.ClearReceivedCalls();

        _job.Reprocess(); // simulira promjenu dimenzije/tehnologije

        _partProcessor.Received().Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>());
    }

    [Fact]
    public void BrisanjePrikazanogDijela_OcistiCanvas()
    {
        // ADR-016: kad se prikazani dio obriše iz „Dijelovi", canvas se čisti (nema „duha").
        _partProcessor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(ci => new PartResult
            {
                PartId = ci.Arg<Part>().Id,
                Validation = new ValidationReport([]),
                Contours = [],
                Review = [],
                Toolpaths = [new PartToolpath { Program = new ToolpathProgram([], [], TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 0)) }],
                HasToolpath = true,
            });
        var vm = Create();
        var item = _job.AddDxfPart(@"C:\p\A.dxf");
        _selection.SelectItem(item.Part);
        vm.LastToolpath.ShouldNotBeNull(); // dio je prikazan (s putanjom)

        _job.RemovePart(item);

        vm.LastToolpath.ShouldBeNull(); // canvas očišćen
    }

    [Fact]
    public void NoviProjekt_ResetiraDijeloveCanvasIBazu()
    {
        _partProcessor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(ci => new PartResult
            {
                PartId = ci.Arg<Part>().Id,
                Validation = new ValidationReport([]),
                Contours = [],
                Review = [],
                Toolpaths = [new PartToolpath { Program = new ToolpathProgram([], [], TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 0)) }],
                HasToolpath = true,
            });
        var vm = Create();
        var item = _job.AddDxfPart(@"C:\p\A.dxf");
        _selection.SelectItem(item.Part);

        // Nalaz 6.2: „Novi projekt" je od sada DESTRUKTIVNA radnja i prolazi kroz čuvara nespremljenog rada.
        // Ranije se izvršavala bezuvjetno. Ovdje se svjesno odbacuje, da test i dalje provjerava ono zbog čega
        // postoji — da reset doista očisti sve. Sam čuvar pokriva UnsavedChangesGuardTests.
        _messages.AskUnsavedChangesAsync(Arg.Any<string>(), Arg.Any<string>())
            .Returns(Task.FromResult(UnsavedChangesChoice.Discard));

        vm.NewProjectCommand.Execute(null);

        _job.Parts.ShouldBeEmpty();
        _job.DxfSources.ShouldBeEmpty();
        vm.LastToolpath.ShouldBeNull();
        _project.FilePath.ShouldBeNull();
        _project.Name.ShouldBe("Bez naziva");
    }

    [Fact]
    public void OdabirDijela_ValidationPratiOdabraniDio()
    {
        // ADR-024: Validation kartica dolazi iz ODABRANOG dijela (Issues = Validation + Review),
        // ne iz legacy LastPipelinea — invarianta „isti PartId svugdje".
        var vm = Create();
        var part = new Part { Name = "B", Source = PartSource.FromShape("s", new Dictionary<string, double>()) };
        _partProcessor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(new PartResult
            {
                PartId = part.Id,
                Validation = new ValidationReport(
                    [new ValidationIssue(ValidationSeverity.Warning, "PART_B_ISSUE", "poruka dijela B", 1)]),
                Contours = [],
                Review = [],
                Toolpaths = [],
            });

        _selection.SelectItem(part);

        var issue = vm.Issues.ShouldHaveSingleItem();
        issue.Issue.Code.ShouldBe("PART_B_ISSUE");
    }

    [Fact]
    public void ToggleContourCut_IskljuciKonturuNaOdabranomDijelu()
    {
        // ADR-024 Faza 2: „Isključi iz reza" nad ODABRANIM dijelom → Part.ExcludedContourIds.
        _partProcessor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(ci => new PartResult
            {
                PartId = ci.Arg<Part>().Id,
                Validation = new ValidationReport(
                    [new ValidationIssue(ValidationSeverity.Warning, "LEAD_OMITTED", "poruka", 5)]),
                Contours = [],
                Review = [],
                Toolpaths = [],
            });
        var vm = Create();
        var item = _job.AddDxfPart(@"C:\p\A.dxf");
        _selection.SelectItem(item.Part);
        vm.SelectedIssue = vm.Issues.First(i => i.Issue.ContourId == 5);
        vm.CanToggleContourCut.ShouldBeTrue();

        vm.ToggleContourCutCommand.Execute(null);

        item.Part.ExcludedContourIds.Select(c => c.Value).ShouldContain(5);
        vm.ContourCutLabel.ShouldBe("Vrati u rez");
        vm.SelectedIssue.ShouldNotBeNull().IsExcludedFromCut.ShouldBeTrue(); // popis odmah označi „NE REZATI"
    }

    [Fact]
    public void ExcludeAllOpenContours_IskljuciSveOtvorene_NeDiraDruge()
    {
        // UX: jedan gumb isključi SVE otvorene konture; ostali tipovi nalaza (npr. KERF) ostaju u rezu.
        _partProcessor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(ci => new PartResult
            {
                PartId = ci.Arg<Part>().Id,
                Validation = new ValidationReport(
                [
                    new ValidationIssue(ValidationSeverity.Warning, "OPEN_CONTOUR", "o1", 3),
                    new ValidationIssue(ValidationSeverity.Warning, "OPEN_CONTOUR", "o2", 5),
                    new ValidationIssue(ValidationSeverity.Warning, "KERF_SPLITS_CONTOUR", "k", 9),
                ]),
                Contours = [],
                Review = [],
                Toolpaths = [],
            });
        var vm = Create();
        var item = _job.AddDxfPart(@"C:\p\A.dxf");
        _selection.SelectItem(item.Part);
        vm.CanExcludeAllOpenContours.ShouldBeTrue();
        vm.ExcludeAllOpenContoursLabel.ShouldContain("(2)");

        vm.ExcludeAllOpenContoursCommand.Execute(null);

        var excluded = item.Part.ExcludedContourIds.Select(c => c.Value).ToList();
        excluded.ShouldContain(3);
        excluded.ShouldContain(5);
        excluded.ShouldNotContain(9); // KERF nije otvorena kontura → ostaje u rezu
        vm.CanExcludeAllOpenContours.ShouldBeFalse(); // nema više neisključenih otvorenih
    }

    [Fact]
    public void ReturnAllOpenContours_VratiSveIskljuceneOtvorene_UjedanPotez()
    {
        // Inverz bulk-isključivanja: „Vrati sve otvorene u rez" vraća sve isključene otvorene odjednom.
        _partProcessor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(ci => new PartResult
            {
                PartId = ci.Arg<Part>().Id,
                Validation = new ValidationReport(
                [
                    new ValidationIssue(ValidationSeverity.Warning, "OPEN_CONTOUR", "o1", 3),
                    new ValidationIssue(ValidationSeverity.Warning, "OPEN_CONTOUR", "o2", 5),
                ]),
                Contours = [],
                Review = [],
                Toolpaths = [],
            });
        var vm = Create();
        var item = _job.AddDxfPart(@"C:\p\A.dxf");
        _selection.SelectItem(item.Part);
        vm.ExcludeAllOpenContoursCommand.Execute(null); // isključi 3 i 5
        item.Part.ExcludedContourIds.Select(c => c.Value).ShouldBe([3, 5], ignoreOrder: true);
        vm.CanReturnAllOpenContours.ShouldBeTrue();
        vm.ReturnAllOpenContoursLabel.ShouldContain("(2)");

        vm.ReturnAllOpenContoursCommand.Execute(null); // vrati sve

        item.Part.ExcludedContourIds.ShouldBeEmpty();
        vm.CanReturnAllOpenContours.ShouldBeFalse();
    }

    /// <summary>Postavi post-katalog lanac (plugin → post) i file-save; vrati mock posta za provjere.</summary>
    private IPostProcessor StubExport()
    {
        var post = Substitute.For<IPostProcessor>();
        post.Generate(Arg.Any<Core.Model.Toolpath.ToolpathProgram>(), Arg.Any<PausePolicy>())
            .Returns(new PostResult("G-CODE", ".tap", []));
        var plugin = Substitute.For<IPostProcessorPlugin>();
        plugin.DefaultDialect.Returns(new GCodeDialect { Name = "test" });
        plugin.Create(Arg.Any<GCodeDialect>(), Arg.Any<Core.Model.Machines.MachineProfile>()).Returns(post);
        _catalog.Find(Arg.Any<string>()).Returns(plugin);
        _fileSave.SaveTextAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>())
            .Returns(Task.FromResult<string?>("C:\\out.tap"));
        return post;
    }

    /// <summary>
    /// Nalaz 10.8: izvoz od sada traži ODABRAN dio sa strojem (<c>ToolpathPart()</c>), jer stroj više ne
    /// dolazi iz projektnog <c>ActiveMachine</c>. Testovi pauze (ADR-027) nisu o klasifikaciji, pa im ovdje
    /// samo postavljamo minimalan valjan kontekst.
    ///
    /// Redoslijed je bitan: selekcija kroz <c>ShowSelectedPart</c> SAMA piše <c>LastToolpath</c>, pa test
    /// svoju putanju (s traženim trajanjem) postavlja TEK NAKON ovog poziva.
    /// </summary>
    private void SelectExportablePart()
    {
        StubProcessorWithToolpath();
        _selection.SelectItem(PartAppliedAt(thicknessAtApply: 2.0, currentThickness: 2.0));
    }

    /// <summary>
    /// Nesting i Single Part nad PRAZNIM poslom nemaju što pokazati — Nesting prazan popis grupa, Single Part
    /// picker bez ijedne pozicije. Prije je oboje bilo dostupno i vodilo u prazan mod.
    ///
    /// Drugi dio testa je važniji od prvog: CanExecute se ne preračunava sam, pa bi bez obavijesti na
    /// <c>Parts.CollectionChanged</c> gumbi ostali zasivljeni i NAKON prvog uvoza — kvar koji je lakše
    /// napraviti nego primijetiti.
    /// </summary>
    // ---- Single Part s nesting lima ----

    private (MainViewModel Vm, Part Part) VmSOtvorenimLimom()
    {
        var vm = Create();
        var stock = new SheetStock { Material = "Čelik", ThicknessMm = 2.0, Width = 1000, Height = 500, Quantity = 1 };
        var part = new Part
        {
            Name = "P",
            Source = PartSource.FromShape("x", new Dictionary<string, double>()),
            Material = "Čelik",
            ThicknessMm = 2.0,
            Machine = TestMachine,
        };
        _job.LoadDocument(new ProjectDocument { Name = "T", Parts = [part], Sheets = [stock] });
        vm.EnterNestingModeCommand.Execute(null);
        vm.Nesting.OpenSheetFor(vm.Nesting.Groups[0], stock);
        vm.Nesting.OpenSheet.ShouldNotBeNull();
        return (vm, part);
    }

    [Fact]
    public void SinglePartSLima_NatragVracaNaIstiLim()
    {
        var (vm, part) = VmSOtvorenimLimom();
        var lim = vm.Nesting.OpenSheet!.Id;

        vm.OpenSinglePartFor(part, fromSheet: true);

        vm.IsSinglePartMode.ShouldBeTrue();
        (_selection.Current as Part)!.Id.ShouldBe(part.Id);
        vm.SinglePartBackTooltip.ShouldBe("Natrag na lim");

        vm.BackFromSinglePartCommand.Execute(null);

        vm.IsNestingMode.ShouldBeTrue();
        vm.Nesting.OpenSheet.ShouldNotBeNull("lim se ne zatvara — povratak je na njega, ne na popis grupa");
        vm.Nesting.OpenSheet!.Id.ShouldBe(lim);
        vm.SinglePartBackTooltip.ShouldBe("Natrag na Job");
    }

    [Fact]
    public void SinglePartObicniUlaz_NatragVodiUJob()
    {
        var (vm, part) = VmSOtvorenimLimom();
        vm.OpenSinglePartFor(part, fromSheet: true);
        vm.BackFromSinglePartCommand.Execute(null);
        vm.BackToJobCommand.Execute(null);          // obični ulaz iz Joba (ne iz Nestinga)

        vm.EnterSinglePartCommand.Execute(null);   // drugi, obični ulaz briše povratak na lim
        vm.SinglePartBackTooltip.ShouldBe("Natrag na Job");
        vm.BackFromSinglePartCommand.Execute(null);

        vm.IsJobMode.ShouldBeTrue();
    }

    [Fact]
    public void SinglePartIzNestinga_NatragVracaUNesting_NeUJob()
    {
        var (vm, _) = VmSOtvorenimLimom();
        vm.IsNestingMode.ShouldBeTrue();

        vm.EnterSinglePartCommand.Execute(null);   // ulaz iz Nestinga (Limovi) bez „fromSheet"
        vm.IsSinglePartMode.ShouldBeTrue();
        vm.BackFromSinglePartCommand.Execute(null);

        vm.IsNestingMode.ShouldBeTrue("povratak vodi tamo odakle se došlo, ne u Job");
    }

    [Fact]
    public void OtvoriUSinglePart_BezOdabranogKomada_Nedostupno()
    {
        var (vm, _) = VmSOtvorenimLimom();

        vm.Nesting.SelectedPlacementPart.ShouldBeNull();
        vm.OpenSinglePartFromSheetCommand.CanExecute(null).ShouldBeFalse();
    }

    [Fact]
    public void UlazUModove_ZakljucanDokNemaNijednePozicije_OtkljucanNakonUvoza()
    {
        var vm = Create();

        vm.HasParts.ShouldBeFalse();
        vm.EnterNestingModeCommand.CanExecute(null).ShouldBeFalse();
        vm.EnterSinglePartModeCommand.CanExecute(null).ShouldBeFalse();

        _job.AddDxfPart(@"C:\p\Nosac.dxf");

        vm.HasParts.ShouldBeTrue();
        vm.EnterNestingModeCommand.CanExecute(null).ShouldBeTrue();
        vm.EnterSinglePartModeCommand.CanExecute(null).ShouldBeTrue();
    }

    private static Core.Model.Toolpath.ToolpathProgram ProgramOfSeconds(double totalSeconds) =>
        new(
            [new Core.Model.Toolpath.CutSequence(0, new Kernel.Primitives.Point2(0, 0), [])],
            [new Core.Model.Toolpath.RapidMove(new Kernel.Primitives.Point2(0, 0), new Kernel.Primitives.Point2(0, 0))],
            TechnologySettings.Default,
            new Core.Model.Toolpath.ToolpathStatistics(0, 0, totalSeconds, 0, 0, 1));

    [Fact]
    public async Task ExportGCode_DugRezBezPauze_PonudiPauzu_KapNaSigurnomNizu()
    {
        // ~11.7 min: prijedlog = round(clamp(11.7/2, 1, 5)) = 5 (kapiran na sigurnom nizu).
        var vm = Create();
        var post = StubExport();
        SelectExportablePart(); // 10.8
        vm.LastToolpath = ProgramOfSeconds(700);
        _messages.ConfirmAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(Task.FromResult(true)); // operater prihvati

        await vm.ExportGCodeCommand.ExecuteAsync(null);

        await _messages.Received(1).ConfirmAsync(Arg.Is<string>(t => t.Contains("Dug rez")), Arg.Any<string>());
        vm.PauseEnabled.ShouldBeTrue();
        vm.PauseIntervalMinutes.ShouldBe(5);
        post.Received().Generate(Arg.Any<Core.Model.Toolpath.ToolpathProgram>(), Arg.Is<PausePolicy>(p => p.Enabled && p.IntervalMinutes == 5));
    }

    [Fact]
    public async Task ExportGCode_SrednjiRez_PredlaziPolaPosla()
    {
        // 6 min → prijedlog = round(clamp(3, 1, 5)) = 3 min (pauza na sredini).
        var vm = Create();
        StubExport();
        SelectExportablePart(); // 10.8
        vm.LastToolpath = ProgramOfSeconds(360);
        _messages.ConfirmAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(Task.FromResult(true));

        await vm.ExportGCodeCommand.ExecuteAsync(null);

        vm.PauseIntervalMinutes.ShouldBe(3);
    }

    [Fact]
    public async Task ExportGCode_KratakRez_BezUpozorenja()
    {
        var vm = Create();
        var post = StubExport();
        SelectExportablePart(); // 10.8
        vm.LastToolpath = ProgramOfSeconds(60); // 1 min < 5 min siguran niz → bez pitanja

        await vm.ExportGCodeCommand.ExecuteAsync(null);

        await _messages.DidNotReceive().ConfirmAsync(Arg.Any<string>(), Arg.Any<string>());
        post.Received().Generate(Arg.Any<Core.Model.Toolpath.ToolpathProgram>(), Arg.Is<PausePolicy>(p => !p.Enabled));
    }

    private static ImportResult OkImport() => ImportResult.Ok(
        entities:
        [
            new ImportedEntity(
                [new Kernel.Primitives.LineSeg(new Kernel.Primitives.Point2(0, 0), new Kernel.Primitives.Point2(10, 0))],
                "0", "LINE", "A1"),
        ],
        warnings: [], sourceUnits: "Millimeters", unitScaleToMm: 1.0, layers: ["0"]);

    private void StubPartProcessor() =>
        _partProcessor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(ci => new PartResult
            {
                PartId = ci.Arg<Part>().Id,
                Validation = new ValidationReport([]),
                Contours = [],
                Review = [],
                Toolpaths = [],
                HasToolpath = false,
            });

    // ==================== Nalaz 7.3b — acceptance set ====================
    //
    // NIJE UX nego correctness: `CanExportGCode` čita `LastToolpath`, pa je Job mogao IZVESTI G-kod izračunat
    // za prijašnju klasifikaciju. Dio dobije tehnologiju na 2 mm, korisnik promijeni debljinu na 8 mm — snimka
    // se time ne uklanja, samo postaje nekompatibilna, a Job je i dalje crtao i nudio izvoz te putanje.
    //
    // Jedan gate mora ugasiti troje odjednom: crtež (`LastToolpath`), legendu (`RuleLegend`) i izvoz
    // (`ExportGCodeCommand.CanExecute`). Testovi ispod dokazuju da nema alternativnog puta.

    /// <summary>
    /// Nalaz 10.8 — PROMJENA UGOVORA, ne kozmetika testa: izvoz/pregled G-koda od sada traže
    /// <c>Part.Machine</c> (prije se tiho posezalo za projektnim <c>ActiveMachine</c>, koji ima ugrađeni
    /// default, pa je izvoz bio moguć i za dio bez stroja). Dijelovi u testovima koji SMIJU izvoziti zato
    /// sada moraju nositi stroj; oni koji provjeravaju blokadu (nekompatibilnost) namjerno ostaju kakvi jesu.
    /// </summary>
    private static readonly Core.Model.Machines.MachineProfile TestMachine =
        new() { Name = "TEST-STROJ", PostProcessorId = "test" };

    private static Part PartAppliedAt(double thicknessAtApply, double currentThickness, string material = "Čelik")
        => new()
        {
            Name = "P",
            Source = PartSource.FromShape("x", new Dictionary<string, double>()),
            Material = material,
            ThicknessMm = currentThickness,
            Machine = TestMachine, // 10.8: stroj je dio klasifikacije; bez njega nema G-koda
            Technology = Core.Model.Toolpath.TechnologySettings.Default,
            TechnologyProvenance = new Core.Model.Library.TechnologyProvenance
            {
                ProfileId = Guid.NewGuid(),
                ProfileNameAtApply = "Čelik-2mm",
                ProfileVersion = 1,
                AppliedAtUtc = DateTime.UtcNow,
                MaterialAtApply = material,
                ThicknessMmAtApply = thicknessAtApply,
            },
        };

    /// <summary>Procesor koji vraća rez čim dio nosi tehnologiju — točno ono što je hranilo pogrešan izvoz.</summary>
    private void StubProcessorWithToolpath() =>
        _partProcessor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(ci => new PartResult
            {
                PartId = ci.Arg<Part>().Id,
                Validation = new ValidationReport([]),
                Contours = [],
                Review = [],
                Toolpaths = [new PartToolpath { Program = ProgramOfSeconds(60) }],
                HasToolpath = true,
            });

    [Fact] // 2 mm + Čelik-2mm → putanja postoji, izvoz moguć
    public void KompatibilnaKlasifikacija_PutanjaIIzvozDostupni()
    {
        var vm = Create();
        StubProcessorWithToolpath();

        _selection.SelectItem(PartAppliedAt(thicknessAtApply: 2.0, currentThickness: 2.0));

        vm.LastToolpath.ShouldNotBeNull();
        vm.ExportGCodeCommand.CanExecute(null).ShouldBeTrue();
        vm.ExportGCodeBlockedReason.ShouldBeEmpty();
    }

    [Fact] // 8 mm + Čelik-2mm → JEZGRA 7.3b: gasi se crtež, legenda I izvoz
    public void NekompatibilnaKlasifikacija_NemaPutanjeLegendeNiIzvoza()
    {
        var vm = Create();
        StubProcessorWithToolpath();

        _selection.SelectItem(PartAppliedAt(thicknessAtApply: 2.0, currentThickness: 8.0));

        vm.LastToolpath.ShouldBeNull();                        // crtež
        vm.RuleLegend.ShouldBeEmpty();                          // legenda
        vm.ExportGCodeCommand.CanExecute(null).ShouldBeFalse(); // izvoz — ovo je bio opasan put
        vm.ExportGCodeBlockedReason.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact] // razlog mora biti konkretan i uputiti što učiniti (obrazac iz 3.1 / 7.2)
    public void NekompatibilnaKlasifikacija_RazlogImenujeUzrokIRjesenje()
    {
        var vm = Create();
        StubProcessorWithToolpath();

        _selection.SelectItem(PartAppliedAt(2.0, 8.0));

        vm.ExportGCodeBlockedReason.ShouldContain("nije kompatibilna");
        vm.ExportGCodeBlockedReason.ShouldContain("profil");
    }

    [Fact] // legacy: dio s tehnologijom BEZ proveniencije se ne blokira (nema s čime usporediti)
    public void BezProveniencije_OstajeDostupno()
    {
        var vm = Create();
        StubProcessorWithToolpath();
        var legacy = new Part
        {
            Name = "P",
            Source = PartSource.FromShape("x", new Dictionary<string, double>()),
            Machine = TestMachine, // 10.8: „bez proveniencije" se i dalje ne blokira, ali stroj je sada uvjet izvoza
            Technology = Core.Model.Toolpath.TechnologySettings.Default,
        };

        _selection.SelectItem(legacy);

        vm.LastToolpath.ShouldNotBeNull();
        vm.ExportGCodeCommand.CanExecute(null).ShouldBeTrue();
    }

    /// <summary>Prelazak s nekompatibilnog na uredan dio mora OČISTITI razlog — poruka ne smije visjeti.</summary>
    [Fact]
    public void PrelazakNaKompatibilanDio_CistiRazlog()
    {
        var vm = Create();
        StubProcessorWithToolpath();
        _selection.SelectItem(PartAppliedAt(2.0, 8.0));
        vm.ExportGCodeBlockedReason.ShouldNotBeNullOrWhiteSpace(); // preduvjet

        _selection.SelectItem(PartAppliedAt(2.0, 2.0));

        vm.ExportGCodeBlockedReason.ShouldBeEmpty();
    }

    // ==================== Nalaz 6.2 (ispravak) — prljavost prati IZMJENU ====================
    //
    // Zatečeno: `_session.MarkDirty()` zvao se samo na `Parts.CollectionChanged` (dodavanje/brisanje dijela)
    // i ručno na par mjesta u Single Partu. Izmjena UNUTAR dijela reobrađivala je posao, a projekt je ostajao
    // „čist" — pa je otvaranje drugog projekta tiho odbacivalo rad, bez upita.
    //
    // Stvarni scenarij korisnika: otvori projekt → ukloni tehnologiju s dijela → otvori drugi projekt →
    // NIJE pitalo. Zaštita iz 6.2 bila je ispravna, ali joj je ulaz bio nepotpun.

    /// <summary>Otvaranje projekta ne smije samo po sebi proizvesti prljavo stanje (reobrada je dio učitavanja).</summary>
    [Fact]
    public void UcitavanjeDokumenta_NeProizvodiPrljavoStanje()
    {
        StubPartProcessor();
        var vm = Create();

        vm.NewProjectCommand.Execute(null); // NewProject → LoadDocument → Reprocess → MarkClean

        _session.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void IzmjenaDijela_ProglasavaProjektPrljavim()
    {
        StubPartProcessor();
        var vm = Create();
        var item = _job.AddDxfPart(@"C:\p\A.dxf");
        _session.MarkClean(); // kao da je upravo spremljeno

        item.ThicknessMm = 8.0; // izmjena UNUTAR dijela → reobrada

        _session.IsDirty.ShouldBeTrue();
    }

    /// <summary>
    /// Točan korisnikov scenarij: dio KOJI IMA tehnologiju, pa mu se ona ukloni → projekt mora postati prljav.
    ///
    /// Prvi pokušaj ovog testa nije primijenio tehnologiju, pa je `ClearTechnology()` bio no-op (dio iz
    /// `AddDxfPart` po ADR-016 nema tehnologiju) i test je pao — ispravno, jer se doista ništa nije promijenilo.
    /// </summary>
    [Fact]
    public void UklanjanjeTehnologije_ProglasavaProjektPrljavim()
    {
        StubPartProcessor();
        var vm = Create();
        var item = _job.AddDxfPart(@"C:\p\A.dxf");
        _job.ApplyTechnology(item, new Core.Model.Library.TechnologyEntry
        {
            Name = "Čelik 2 mm",
            Material = "čelik",
            ThicknessMm = 2.0,
        });
        _session.MarkClean(); // kao da je upravo spremljeno

        item.ClearTechnology();

        _session.IsDirty.ShouldBeTrue();
    }

    /// <summary>Suprotna strana: uklanjanje s dijela BEZ tehnologije ništa ne mijenja → ne smije prljati.</summary>
    [Fact]
    public void UklanjanjeNepostojeceTehnologije_NeProglasavaPrljavim()
    {
        StubPartProcessor();
        var vm = Create();
        var item = _job.AddDxfPart(@"C:\p\A.dxf");
        _session.MarkClean();

        item.ClearTechnology();

        _session.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public async Task Spremanje_CistiPrljavoStanje()
    {
        StubPartProcessor();
        var vm = Create();
        _job.AddDxfPart(@"C:\p\A.dxf");
        _session.IsDirty.ShouldBeTrue(); // preduvjet
        _fileSave.PickSavePathAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(Task.FromResult<string?>(@"C:\p\x.ino"));

        await vm.SaveProjectCommand.ExecuteAsync(null);

        _session.IsDirty.ShouldBeFalse();
    }

    private JobViewModel CreateJob()
    {
        var jobProcessor = Substitute.For<IJobProcessor>();
        jobProcessor.Process(Arg.Any<ProjectDocument>()).Returns(new JobResult());
        var catalog = Substitute.For<IShapeTemplateCatalog>();
        catalog.Templates.Returns([]);
        var techRepo = Substitute.For<ITechnologyRepository>();
        techRepo.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });
        return new JobViewModel(jobProcessor, catalog, techRepo, report, _fileHash, new Inostvor.Core.Services.PartStageResolver());
    }

    /// <summary>R3-E2b (R3-D21): MainViewModel je statusna traka i za uvoz kroz Explorer — isti sažetak kao alatna traka.</summary>
    [Fact]
    public void StatusSink_ExplorerUvoz_SazetakPreskocenihUStatusu()
    {
        var vm = Create();
        var result = ImportResult.Ok(
            [],
            [
                new ImportWarning(ImportWarningCodes.UnsupportedEntity, "razlog A"),
                new ImportWarning(ImportWarningCodes.UnsupportedEntity, "razlog A"),
            ],
            "Millimeters", 1.0, []);

        ((IImportStatusSink)vm).ReportImported([new ImportedDrawing(@"C:\p\a.dwg", result)]);
        vm.StatusText.ShouldBe("Učitano: a.dwg — preskočeno entiteta: 2 (nepodržano ili neispravno, razlozi u konzoli)");

        ((IImportStatusSink)vm).ReportImported(
        [
            new ImportedDrawing(@"C:\p\a.dwg", result),
            new ImportedDrawing(@"C:\p\b.dwg", result),
            new ImportedDrawing(@"C:\p\c.dwg", ImportResult.Fail("pokvarena")),
        ]);
        vm.StatusText.ShouldBe("Učitano crteža: 2 — preskočeno entiteta: 4 (nepodržano ili neispravno, razlozi u konzoli) · neuspješno: 1 (detalji u konzoli)");
    }

    [Fact]
    public async Task OpenDxf_KorisnikOdustao_ImporterSeNePoziva()
    {
        _picker.PickOpenFilesAsync(Arg.Any<IReadOnlyList<string>>()).Returns(Task.FromResult<IReadOnlyList<string>>([]));
        var vm = Create();

        await vm.OpenDxfCommand.ExecuteAsync(null);

        _importer.DidNotReceive().Import(Arg.Any<string>());
        vm.LastImport.ShouldBeNull();
        vm.StatusText.ShouldBe("Spremno");
    }

    [Fact]
    public async Task OpenDxf_ImportNeuspjesan_LastImportOstajeNull()
    {
        _picker.PickOpenFilesAsync(Arg.Any<IReadOnlyList<string>>()).Returns(Task.FromResult<IReadOnlyList<string>>(["C:\\test\\bad.dxf"]));
        _importer.Name.Returns("test");
        _importer.Import("C:\\test\\bad.dxf").Returns(ImportResult.Fail("pokvarena datoteka"));
        var vm = Create();

        await vm.OpenDxfCommand.ExecuteAsync(null);

        vm.LastImport.ShouldBeNull();
        vm.StatusText.ShouldContain("neuspješan");

        // REGRESIJA: neuspješan import NE SMIJE ostaviti fantomski izvor u projektu
        // (ranije se AddDxf zvao PRIJE importa, pa se pokvarena datoteka spremala u .ino).
        _project.DxfSources.ShouldBeEmpty();
        _project.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public async Task OpenDxf_Uspjeh_LastImportPostavljen_StatusSazetak()
    {
        var ok = ImportResult.Ok(
            entities:
            [
                new ImportedEntity(
                    [new Kernel.Primitives.LineSeg(new Kernel.Primitives.Point2(0, 0), new Kernel.Primitives.Point2(10, 0))],
                    "0", "LINE", "A1"),
            ],
            warnings: [new ImportWarning(ImportWarningCodes.UnitlessAssumedMm, "test upozorenje")],
            sourceUnits: "Millimeters",
            unitScaleToMm: 1.0,
            layers: ["0"]);

        _picker.PickOpenFilesAsync(Arg.Any<IReadOnlyList<string>>()).Returns(Task.FromResult<IReadOnlyList<string>>(["C:\\test\\dobar.dxf"]));
        _importer.Import("C:\\test\\dobar.dxf").Returns(ok);
        // ADR-016: dodani dio je bez tehnologije → PartProcessor daje rezultat BEZ putanje.
        _partProcessor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(new PartResult
            {
                PartId = Guid.NewGuid(),
                Validation = new ValidationReport([]),
                Contours = [],
                Review = [],
                Toolpaths = [],
                HasToolpath = false,
            });
        var vm = Create();

        await vm.OpenDxfCommand.ExecuteAsync(null);

        vm.LastImport.ShouldBeSameAs(ok);
        // ADR-016/024: nakon dodavanja dio se ODABERE i prikaže kroz Part-tok (IPartProcessor) —
        // putanje NEMA dok se ne dodijeli tehnologija; legacy _pipeline se VIŠE NE zove pri importu.
        vm.LastToolpath.ShouldBeNull();
        _partProcessor.Received().Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>());
        vm.StatusText.ShouldContain("dobar.dxf");

        // Ujedinjeno (odluka vlasnika): „Otvori DXF" ga ZAPAMTI kao dio u „Dijelovi"
        // (ne u legacy _project.DxfSources), s hashom kroz IFileHashService seam.
        _project.DxfSources.ShouldBeEmpty();
        _job.Parts.ShouldHaveSingleItem();
        _job.Parts[0].Name.ShouldBe("dobar");
        _job.DxfSources.ShouldHaveSingleItem();
        _job.DxfSources[0].FileName.ShouldBe("dobar.dxf");
        _job.DxfSources[0].Sha256.ShouldBe("C:\\test\\dobar.dxf");
    }

    [Fact]
    public async Task OtvoriDxf_Duplikat_JaviPopupObavijest()
    {
        // Toolbar tok mora dati ISTI pop-up kao Explorer „Dodaj DXF" kad dedup preskoči duplikat.
        var ok = ImportResult.Ok(
            entities:
            [
                new ImportedEntity(
                    [new Kernel.Primitives.LineSeg(new Kernel.Primitives.Point2(0, 0), new Kernel.Primitives.Point2(10, 0))],
                    "0", "LINE", "A1"),
            ],
            warnings: [],
            sourceUnits: "Millimeters",
            unitScaleToMm: 1.0,
            layers: ["0"]);
        _picker.PickOpenFilesAsync(Arg.Any<IReadOnlyList<string>>())
            .Returns(Task.FromResult<IReadOnlyList<string>>(["C:\\p\\A.dxf"]));
        _importer.Import("C:\\p\\A.dxf").Returns(ok);
        _partProcessor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(ci => new PartResult
            {
                PartId = ci.Arg<Part>().Id,
                Validation = new ValidationReport([]),
                Contours = [],
                Review = [],
                Toolpaths = [],
                HasToolpath = false,
            });
        var vm = Create();

        await vm.OpenDxfCommand.ExecuteAsync(null); // prvi uvoz
        await vm.OpenDxfCommand.ExecuteAsync(null); // isti DXF — duplikat

        _job.Parts.Count.ShouldBe(1);
        await _messages.Received(1).ShowAsync("Uvoz DXF-a", Arg.Is<string>(m => m.Contains("Preskočeno")));
    }

    [Fact]
    public async Task OpenDxf_ViseDatoteka_BulkUnos_SviIspravni_Ulaze()
    {
        // Višestruki odabir: svih N ISPRAVNIH DXF-ova uđe (bulk), svaki validiran importom (#74).
        _picker.PickOpenFilesAsync(Arg.Any<IReadOnlyList<string>>())
            .Returns(Task.FromResult<IReadOnlyList<string>>(["C:\\p\\A.dxf", "C:\\p\\B.dxf", "C:\\p\\C.dxf"]));
        _importer.Import(Arg.Any<string>()).Returns(OkImport());
        StubPartProcessor();
        var vm = Create();

        await vm.OpenDxfCommand.ExecuteAsync(null);

        _job.Parts.Count.ShouldBe(3);
        _job.Parts.Select(p => p.Name).ShouldBe(["A", "B", "C"]);
        vm.StatusText.ShouldContain("3");
    }

    // ===== #74: bulk uvoz je otporan na neispravan DXF (isti import-ugovor kao pojedinačni tok) =====

    [Fact]
    public async Task OpenDxf_Bulk_JedanNeispravan_OstaliUlaze_BezIznimke()
    {
        _picker.PickOpenFilesAsync(Arg.Any<IReadOnlyList<string>>())
            .Returns(Task.FromResult<IReadOnlyList<string>>(["C:\\p\\A.dxf", "C:\\p\\B.dxf", "C:\\p\\C.dxf"]));
        _importer.Name.Returns("test");
        _importer.Import("C:\\p\\A.dxf").Returns(OkImport());
        _importer.Import("C:\\p\\B.dxf").Returns(ImportResult.Fail("nepodržan format"));
        _importer.Import("C:\\p\\C.dxf").Returns(OkImport());
        StubPartProcessor();
        var vm = Create();

        await Should.NotThrowAsync(() => vm.OpenDxfCommand.ExecuteAsync(null));

        _job.Parts.Select(p => p.Name).ShouldBe(["A", "C"]); // neispravan B preskočen, redoslijed očuvan
        await _messages.Received(1).ShowAsync("Uvoz DXF-a", Arg.Is<string>(m => m.Contains("neispravnih")));
    }

    [Fact]
    public async Task OpenDxf_Bulk_ViseIspravnihJedanNeispravan_DeterministicanRedoslijed()
    {
        _picker.PickOpenFilesAsync(Arg.Any<IReadOnlyList<string>>())
            .Returns(Task.FromResult<IReadOnlyList<string>>(["C:\\p\\A.dxf", "C:\\p\\B.dxf", "C:\\p\\C.dxf", "C:\\p\\D.dxf"]));
        _importer.Name.Returns("test");
        _importer.Import("C:\\p\\B.dxf").Returns(ImportResult.Fail("loše"));
        _importer.Import(Arg.Is<string>(p => p != "C:\\p\\B.dxf")).Returns(OkImport());
        StubPartProcessor();
        var vm = Create();

        await Should.NotThrowAsync(() => vm.OpenDxfCommand.ExecuteAsync(null));

        _job.Parts.Select(p => p.Name).ShouldBe(["A", "C", "D"]);
    }

    [Fact]
    public async Task OpenDxf_Bulk_SviNeispravni_PosaoPrazan_KorisnikObavijesten()
    {
        _picker.PickOpenFilesAsync(Arg.Any<IReadOnlyList<string>>())
            .Returns(Task.FromResult<IReadOnlyList<string>>(["C:\\p\\A.dxf", "C:\\p\\B.dxf"]));
        _importer.Name.Returns("test");
        _importer.Import(Arg.Any<string>()).Returns(ImportResult.Fail("nepodržan format"));
        var vm = Create();

        await Should.NotThrowAsync(() => vm.OpenDxfCommand.ExecuteAsync(null));

        _job.Parts.ShouldBeEmpty();
        await _messages.Received(1).ShowAsync("Uvoz DXF-a", Arg.Is<string>(m => m.Contains("neispravnih")));
    }

    [Fact]
    public async Task OpenDxf_ValidanImport_OtvoreneKonture_NijeImportFailure_DioUlazi()
    {
        // Uspješan import je import USPJEH i kad geometrija ima OTVORENE konture — to je validacijski
        // nalaz, NE import failure. Dio mora ući; nalaz je vidljiv, ali datoteka se NE preskače.
        _picker.PickOpenFilesAsync(Arg.Any<IReadOnlyList<string>>())
            .Returns(Task.FromResult<IReadOnlyList<string>>(["C:\\p\\open.dxf"]));
        _importer.Import("C:\\p\\open.dxf").Returns(OkImport());
        _partProcessor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(ci => new PartResult
            {
                PartId = ci.Arg<Part>().Id,
                Validation = new ValidationReport(
                    [new ValidationIssue(ValidationSeverity.Warning, "OPEN_CONTOUR", "Otvorena kontura #1.", 1)]),
                Contours = [],
                Review = [],
                Toolpaths = [],
            });
        var vm = Create();

        await vm.OpenDxfCommand.ExecuteAsync(null);

        _job.Parts.ShouldHaveSingleItem(); // ušao unatoč otvorenoj konturi
        vm.Issues.ShouldContain(i => i.Issue.Code == "OPEN_CONTOUR");
    }

    [Fact]
    public async Task OpenDxf_NeispravanDxf_IstiUgovorPojedinacnoIBulk()
    {
        // #74 §5: OBA puta koriste ISTI import-validacijski ugovor (ProcessDxfAsync). Neispravan
        // DXF se u OBA slučaja NE dodaje kao dio — pojedinačno javi neuspjeh, u bulku ga preskoči.
        _importer.Name.Returns("test");
        _importer.Import("C:\\p\\bad.dxf").Returns(ImportResult.Fail("nepodržan format"));
        _importer.Import("C:\\p\\ok.dxf").Returns(OkImport());
        StubPartProcessor();
        var vm = Create();

        // Pojedinačno (1 datoteka): neispravan → NE dodaje se, status javlja neuspjeh.
        _picker.PickOpenFilesAsync(Arg.Any<IReadOnlyList<string>>())
            .Returns(Task.FromResult<IReadOnlyList<string>>(["C:\\p\\bad.dxf"]));
        await Should.NotThrowAsync(() => vm.OpenDxfCommand.ExecuteAsync(null));
        _job.Parts.ShouldBeEmpty();
        vm.StatusText.ShouldContain("neuspješan");

        // Bulk (isti neispravan uz jedan ispravan): neispravan preskočen, ispravan uđe — ISTA semantika.
        _picker.PickOpenFilesAsync(Arg.Any<IReadOnlyList<string>>())
            .Returns(Task.FromResult<IReadOnlyList<string>>(["C:\\p\\bad.dxf", "C:\\p\\ok.dxf"]));
        await Should.NotThrowAsync(() => vm.OpenDxfCommand.ExecuteAsync(null));
        _job.Parts.Select(p => p.Name).ShouldBe(["ok"]);
    }

    [Fact]
    public void ManufacturingReview_NalaziSeSpajajuUIssues_SPrijedlozima()
    {
        // ADR-007/024: review nalaz iz PartResulta ulazi u ISTI panel kao validacija, s prijedlozima.
        var finding = new Core.Model.Review.ManufacturingFinding(
            ValidationSeverity.Warning, "KERF_SPLITS_CONTOUR", "Kerf razdvaja konturu #5 na 2 reza.",
            5, new Kernel.Primitives.Point2(30, 30),
            [new Core.Model.Review.GeometryRepairSuggestion(Core.Model.Review.RepairKind.BridgeIslands, "Spoji otoke jednim rezom.")]);
        var part = new Part { Name = "P", Source = PartSource.FromShape("s", new Dictionary<string, double>()) };
        _partProcessor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(ci => new PartResult
            {
                PartId = ci.Arg<Part>().Id,
                Validation = new ValidationReport([]),
                Contours = [],
                Review = [finding],
                Toolpaths = [],
            });
        var vm = Create();

        _selection.SelectItem(part);

        var issue = vm.Issues.ShouldHaveSingleItem();
        issue.Issue.Code.ShouldBe("KERF_SPLITS_CONTOUR");
        issue.Issue.ContourId.ShouldBe(5);
        issue.HasSuggestions.ShouldBeTrue();
        issue.Suggestions.ShouldHaveSingleItem().Kind.ShouldBe(Core.Model.Review.RepairKind.BridgeIslands);
    }

    [Fact]
    public void OtvorenaKontura_NalazNosiPrijedlogIskljucivanjaIzReza()
    {
        // Pomoćne linije (savijanje, oznake) uvoze se kao otvorene konture i u V1 se REŽU po
        // središnjici — nalaz mora ponuditi izlaz. Validacija dolazi iz PartResulta (ADR-024).
        var part = new Part { Name = "P", Source = PartSource.FromShape("s", new Dictionary<string, double>()) };
        _partProcessor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(new PartResult
            {
                PartId = part.Id,
                Validation = new ValidationReport(
                    [new ValidationIssue(ValidationSeverity.Warning, "OPEN_CONTOUR", "Otvorena kontura #3.", 3)]),
                Contours = [],
                Review = [],
                Toolpaths = [],
            });
        var vm = Create();

        _selection.SelectItem(part);

        var issue = vm.Issues.ShouldHaveSingleItem();
        issue.Issue.Code.ShouldBe("OPEN_CONTOUR");
        issue.HasSuggestions.ShouldBeTrue();
        issue.Suggestions.ShouldHaveSingleItem().Kind.ShouldBe(Core.Model.Review.RepairKind.ExcludeFromCutting);
        issue.Suggestions[0].Description.ShouldContain("središnjici");
    }

    [Fact]
    public void NoviDio_BrisiOdabraniNalazStarogDijela()
    {
        // REGRESIJA (UI): nakon prikaza NOVOG dijela BEZ nalaza, Properties panel je i dalje
        // pokazivao nalaz STAROG dijela. Odabir se mora očistiti, HasSelectedIssue → false.
        var partA = new Part { Name = "A", Source = PartSource.FromShape("s", new Dictionary<string, double>()) };
        var partB = new Part { Name = "B", Source = PartSource.FromShape("s", new Dictionary<string, double>()) };
        _partProcessor.Process(partA, Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(new PartResult
            {
                PartId = partA.Id,
                Validation = new ValidationReport(
                    [new ValidationIssue(ValidationSeverity.Warning, "KERF_SPLITS_CONTOUR", "poruka", 1)]),
                Contours = [],
                Review = [],
                Toolpaths = [],
            });
        _partProcessor.Process(partB, Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(new PartResult
            {
                PartId = partB.Id,
                Validation = new ValidationReport([]),
                Contours = [],
                Review = [],
                Toolpaths = [],
            });
        var vm = Create();

        _selection.SelectItem(partA);
        vm.SelectedIssue = vm.Issues[0];
        vm.HasSelectedIssue.ShouldBeTrue();

        _selection.SelectItem(partB); // novi dio bez nalaza

        vm.SelectedIssue.ShouldBeNull();
        vm.HasSelectedIssue.ShouldBeFalse();
        vm.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void DefaultProfil_JeUc300EthUccncFloatingHead()
    {
        // Ivanov stroj: UC300ETH + UCCNC, floating head, M31 touch-off makro prije svakog probijanja.
        // Promjena defaulta je svjesna odluka, ne slučajnost.
        //
        // PROMJENA ODLUKE (2026-09-27): post je prebačen s `inostvor.post.mach3` na `inostvor.post.uccnc`.
        // Raniji komentar „Mach3 dijalekt" bio je točan i ostaje točan — UCCNC emitira isto, što je
        // izmjereno u SheetCamRepro eksperimentu. Ali identitet posta označava ciljnu PLATFORMU, ne jezik,
        // pa profil za UC300ETH+UCCNC ne smije nositi Mach3. Isti ispravak stoji i u
        // `PostArchitectureTests.Uc300Eth_JeUccncProfil`.
        var vm = Create();

        vm.ActiveMachine.ShouldBeSameAs(Inostvor.Post.BuiltInMachineProfiles.Uc300EthPlasma);
        vm.ActiveMachine.ProbeMacro.ShouldBe("M31");
        vm.ActiveMachine.PostProcessorId.ShouldBe("inostvor.post.uccnc");
    }

    [Fact]
    public void ReportRecoveryFailure_ProgutaIznimku_PostaviStatus()
    {
        // REGRESIJA: aplikacija se rušila na startu jer je oporavak autosavea (async
        // void event handler) puštao iznimku iz OpenProjectAsync. ReportRecoveryFailure
        // MORA proći bez bacanja — inače proces tvrdo pada prije prikaza prozora.
        var vm = Create();

        Should.NotThrow(() => vm.ReportRecoveryFailure(new InvalidOperationException("oštećen autosave")));

        vm.StatusText.ShouldContain("Oporavak nije uspio");
    }

    [Fact]
    public async Task OpenProjectAsync_StoreBaci_IznimkaSePropagira()
    {
        // Dokumentira zašto pozivatelj (recovery) MORA imati try/catch: OpenProjectAsync
        // namjerno propagira grešku učitavanja umjesto da je tiho proguta.
        _store.LoadAsync(Arg.Any<string>())
            .Returns(Task.FromException<Core.Model.Project.LoadedProject>(new IOException("nečitljiv .ino")));
        var vm = Create();

        await Should.ThrowAsync<IOException>(() => vm.OpenProjectAsync("C:\\test\\autosave.ino"));
    }

    // ===== ADR-037 §5: glavni ulaz u Single Part mode (pravilo po broju označenih pozicija) =====

    [Fact]
    public async Task EnterSinglePartMode_TocnoJednaOznacena_OdmahOtvara_BezPickera()
    {
        // Najčešći slučaj i mora biti brz: jedna označena pozicija → direktan ulaz, BEZ pickera/potvrde.
        StubPartProcessor();
        var vm = Create();
        var a = _job.AddDxfPart(@"C:\p\A.dxf");
        _job.AddDxfPart(@"C:\p\B.dxf");
        _selection.SetSelection([a.Part]);

        await vm.EnterSinglePartModeCommand.ExecuteAsync(null);

        vm.IsSinglePartMode.ShouldBeTrue();
        _selection.Current.ShouldBe(a.Part);
        await _singlePartPicker.DidNotReceive().PickAsync(Arg.Any<IReadOnlyList<Part>>(), Arg.Any<string>());
    }

    [Fact]
    public async Task EnterSinglePartMode_NistaOznaceno_Picker_NadSvimOtvorenimPozicijama()
    {
        // 0 označeno → picker VEĆ OTVORENIH pozicija (ne uvozi DXF); odabir otvara mode.
        StubPartProcessor();
        var vm = Create();
        var a = _job.AddDxfPart(@"C:\p\A.dxf");
        var b = _job.AddDxfPart(@"C:\p\B.dxf");
        _selection.Clear();
        _singlePartPicker.PickAsync(Arg.Any<IReadOnlyList<Part>>(), Arg.Any<string>())
            .Returns(Task.FromResult<Part?>(b.Part));

        await vm.EnterSinglePartModeCommand.ExecuteAsync(null);

        await _singlePartPicker.Received(1).PickAsync(
            Arg.Is<IReadOnlyList<Part>>(l => l.Count == 2 && l.Contains(a.Part) && l.Contains(b.Part)),
            Arg.Any<string>());
        vm.IsSinglePartMode.ShouldBeTrue();
        _selection.Current.ShouldBe(b.Part);
    }

    [Fact]
    public async Task EnterSinglePartMode_ViseOznaceno_Picker_PorukaOdaberiJednu_BezAutoPrve()
    {
        // >1 označeno → picker uz jasnu poruku; NIKAD auto-prva — korisnik EKSPLICITNO bira jednu.
        StubPartProcessor();
        var vm = Create();
        var a = _job.AddDxfPart(@"C:\p\A.dxf");
        var b = _job.AddDxfPart(@"C:\p\B.dxf");
        var c = _job.AddDxfPart(@"C:\p\C.dxf");
        _selection.SetSelection([a.Part, b.Part]);
        _singlePartPicker.PickAsync(Arg.Any<IReadOnlyList<Part>>(), Arg.Any<string>())
            .Returns(Task.FromResult<Part?>(c.Part)); // eksplicitan izbor C, ne auto-prva (A)

        await vm.EnterSinglePartModeCommand.ExecuteAsync(null);

        await _singlePartPicker.Received(1).PickAsync(
            Arg.Any<IReadOnlyList<Part>>(),
            Arg.Is<string>(s => s.Contains("jednu")));
        _selection.Current.ShouldBe(c.Part);
        vm.IsSinglePartMode.ShouldBeTrue();
    }

    [Fact]
    public async Task EnterSinglePartMode_PickerOdustao_OstajeUJobu()
    {
        // Odustani u pickeru → mode se NE mijenja (ostaje Job).
        StubPartProcessor();
        var vm = Create();
        _job.AddDxfPart(@"C:\p\A.dxf");
        _job.AddDxfPart(@"C:\p\B.dxf");
        _selection.Clear();
        _singlePartPicker.PickAsync(Arg.Any<IReadOnlyList<Part>>(), Arg.Any<string>())
            .Returns(Task.FromResult<Part?>(null));

        await vm.EnterSinglePartModeCommand.ExecuteAsync(null);

        vm.IsJobMode.ShouldBeTrue();
        vm.IsSinglePartMode.ShouldBeFalse();
    }

    [Fact]
    public async Task EnterSinglePartMode_NemaPozicija_NeOtvara_NitiPozivaPicker()
    {
        // Prazan projekt: nema što otvoriti → mode ostaje Job, picker se ne poziva.
        var vm = Create();
        _selection.Clear();

        await vm.EnterSinglePartModeCommand.ExecuteAsync(null);

        vm.IsJobMode.ShouldBeTrue();
        await _singlePartPicker.DidNotReceive().PickAsync(Arg.Any<IReadOnlyList<Part>>(), Arg.Any<string>());
    }

    // ---- Tooltip nad ↶ / ↷ -------------------------------------------------------------------------

    /// <summary>
    /// Tooltip mora doći IZ POVIJESTI, ne iz nečega što ViewModel izvede sam (odluka Ivana). Zato se ovdje
    /// mijenja `UndoDescription` NA SERVISU i provjerava da ga natpis doista prenosi — da test ne može ostati
    /// zelen nad lijepim tekstom dok povijest nosi nešto drugo.
    /// </summary>
    [Fact]
    public void Tooltip_PrenosiOpisIzPovijesti()
    {
        var vm = Create();
        _undo.UndoDescription.Returns("Zakretanje 90° ulijevo");
        _undo.RedoDescription.Returns("Nul-točka lima");

        vm.UndoTooltip.ShouldBe("Poništi: Zakretanje 90° ulijevo (Ctrl+Z)");
        vm.RedoTooltip.ShouldBe("Ponovi: Nul-točka lima (Ctrl+Y)");
    }

    /// <summary>Prazna povijest → sam prečac; gumb je tada ionako zasivljen, pa dvotočka bez sadržaja zbunjuje.</summary>
    [Fact]
    public void Tooltip_BezPovijesti_SamoPrecac()
    {
        var vm = Create();
        _undo.UndoDescription.Returns((string?)null);
        _undo.RedoDescription.Returns((string?)null);

        vm.UndoTooltip.ShouldBe("Poništi (Ctrl+Z)");
        vm.RedoTooltip.ShouldBe("Ponovi (Ctrl+Y)");
    }
}
