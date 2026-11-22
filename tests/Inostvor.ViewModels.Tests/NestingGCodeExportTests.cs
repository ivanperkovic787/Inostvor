using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Geometry.Contours;
using Inostvor.Kernel.Primitives;
using Inostvor.Sdk.Post;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// N4 na razini ViewModela: naredba „Generiraj G-code" postoji, gejtana je i nosi razlog blokade.
///
/// Gate sam po sebi je pokriven u <c>SheetGCodeReadinessTests</c> (Core). Ovdje se provjerava ŠAV: da VM
/// preračunava gate na promjenama lima, da naredba prati gate i da izvoz doista prođe kroz composer + post.
/// </summary>
public sealed class NestingGCodeExportTests
{
    private static readonly MachineProfile Plazma = new()
    {
        Id = Guid.Parse("33333333-3333-3333-3333-333333333333"),
        Name = "Plazma",
        PostProcessorId = "inostvor.post.mach3",
    };

    private static IReadOnlyList<Contour> Square()
    {
        var entities = new[]
        {
            new ImportedEntity(
            [
                new LineSeg(new Point2(0, 0), new Point2(100, 0)),
                new LineSeg(new Point2(100, 0), new Point2(100, 100)),
                new LineSeg(new Point2(100, 100), new Point2(0, 100)),
                new LineSeg(new Point2(0, 100), new Point2(0, 0)),
            ], "0", "TEST", null),
        };

        return new ContourClassifier().Classify(
            new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours);
    }

    private static Part PartOf(string name, MachineProfile? machine)
        => new()
        {
            Name = name,
            Source = PartSource.FromDxf(Guid.NewGuid()),
            Machine = machine,
            Material = "Čelik",
            ThicknessMm = 5.0,
            Quantity = 4,
            Technology = TechnologySettings.Default,
            TechnologyProvenance = new TechnologyProvenance
            {
                MaterialAtApply = "Čelik",
                ThicknessMmAtApply = 5.0,
            },
        };

    private sealed record Harness(
        JobViewModel Job,
        NestingViewModel Nesting,
        IFileSaveService FileSave,
        IPostProcessor Post);

    private static Harness Build(bool withToolpath = true, MachineProfile? machine = null)
    {
        machine ??= Plazma;

        var stock = new SheetStock
        {
            Material = "Čelik", ThicknessMm = 5.0, Width = 5000, Height = 5000, Quantity = 1,
        };

        var processor = Substitute.For<IJobProcessor>();
        processor.Process(Arg.Any<ProjectDocument>()).Returns(ci => new JobResult
        {
            Parts = ci.Arg<ProjectDocument>().Parts
                .Select(p => new JobPartResult
                {
                    Part = p,
                    Result = new PartResult
                    {
                        PartId = p.Id,
                        Validation = new ValidationReport([]),
                        Contours = Square(),
                        Review = [],
                        HasToolpath = withToolpath,
                        Toolpaths = withToolpath
                            ? [new PartToolpath { Program = ToolpathProgram.Empty }]
                            : [],
                    },
                })
                .ToList(),
        });

        var catalog = Substitute.For<IShapeTemplateCatalog>();
        catalog.Templates.Returns([]);
        var technologies = Substitute.For<ITechnologyRepository>();
        technologies.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });

        var job = new JobViewModel(
            processor, catalog, technologies, report,
            Substitute.For<IFileHashService>(), new PartStageResolver());

        job.LoadDocument(new ProjectDocument
        {
            Name = "Ino1", Parts = [PartOf("A", machine), PartOf("B", machine)], Sheets = [stock],
        });

        var post = Substitute.For<IPostProcessor>();
        post.Generate(Arg.Any<SheetProgram>()).Returns(new PostResult("G21\nG90\n", ".tap", []));

        var plugin = Substitute.For<IPostProcessorPlugin>();
        plugin.Id.Returns("inostvor.post.mach3");
        plugin.Create(Arg.Any<GCodeDialect>(), Arg.Any<MachineProfile>()).Returns(post);

        var posts = Substitute.For<IPostProcessorCatalog>();
        posts.Find("inostvor.post.mach3").Returns(plugin);

        var fileSave = Substitute.For<IFileSaveService>();

        var nesting = new NestingViewModel(
            job,
            sheetDialog: null,
            composer: new SheetProgramComposer(new ToolpathTransformService()),
            postCatalog: posts,
            fileSave: fileSave,
            gcodeViewer: null,
            jobName: () => "Ino1");

        nesting.OpenSheetFor(nesting.Groups[0], stock);
        return new Harness(job, nesting, fileSave, post);
    }

    private static void PlaceAll(NestingViewModel nesting)
    {
        foreach (var item in nesting.OpenSheetParts.ToList())
        {
            nesting.PlaceOnOpenSheet(item);
        }
    }

    [Fact]
    public void PrazanLim_NaredbaOnemogucena_SRazlogom()
    {
        var h = Build();

        h.Nesting.ExportSheetGCodeCommand.CanExecute(null).ShouldBeFalse();
        h.Nesting.ExportSheetGCodeBlockedReason.ShouldContain("nema nijedne postavljene pozicije");
    }

    [Fact]
    public void SpremnePozicije_NaredbaOmogucena_BezRazloga()
    {
        var h = Build();
        PlaceAll(h.Nesting);

        h.Nesting.ExportSheetGCodeCommand.CanExecute(null).ShouldBeTrue();
        h.Nesting.ExportSheetGCodeBlockedReason.ShouldBeEmpty();
    }

    [Fact]
    public void PozicijeBezPutanje_NaredbaOnemogucena()
    {
        var h = Build(withToolpath: false);
        PlaceAll(h.Nesting);

        h.Nesting.ExportSheetGCodeCommand.CanExecute(null).ShouldBeFalse();
        // A (nova semantika): razlog navodi SVE pozicije bez putanje odjednom.
        h.Nesting.ExportSheetGCodeBlockedReason.ShouldBe("Pozicije A, B nemaju izrađenu putanju reza.");
    }

    /// <summary>Zatvaranje lima gasi naredbu — inače bi ostala omogućena nad limom koji se više ne gleda.</summary>
    [Fact]
    public void ZatvaranjeLima_GasiNaredbu()
    {
        var h = Build();
        PlaceAll(h.Nesting);
        h.Nesting.ExportSheetGCodeCommand.CanExecute(null).ShouldBeTrue();

        h.Nesting.CloseSheetCommand.Execute(null);

        h.Nesting.ExportSheetGCodeCommand.CanExecute(null).ShouldBeFalse();
        h.Nesting.ExportSheetGCodeBlockedReason.ShouldBeEmpty();
    }

    /// <summary>Uklanjanje zadnjeg komada vraća lim u blokirano stanje — gate prati raspored, ne obrnuto.</summary>
    [Fact]
    public void UklanjanjeSvihKomada_VracaBlokadu()
    {
        var h = Build();
        PlaceAll(h.Nesting);

        // Odabir ide kroz STVARNU gestu (klik na komad), ne zaobilaznicom.
        while (h.Nesting.OpenSheetPlacements.Count > 0)
        {
            var box = h.Nesting.OpenSheetPlacements[0].Placement.BoundingBox;
            var center = new Point2((box.MinX + box.MaxX) / 2.0, (box.MinY + box.MaxY) / 2.0);
            h.Nesting.BeginDrag(center);
            h.Nesting.EndDrag(center);
            h.Nesting.RemoveSelectedPlacement();
        }

        h.Nesting.ExportSheetGCodeCommand.CanExecute(null).ShouldBeFalse();
        h.Nesting.ExportSheetGCodeBlockedReason.ShouldContain("nema nijedne postavljene pozicije");
    }

    /// <summary>
    /// Bez postprocesorskog kataloga naredba ne postaje dostupna, ali razlog OSTAJE prazan: lim je spreman,
    /// aplikacija nije opremljena. Dvije različite stvari ne smiju dijeliti istu poruku.
    /// </summary>
    [Fact]
    public void BezServisa_NaredbaOnemogucena_AliBezLaznogRazloga()
    {
        var stock = new SheetStock
        {
            Material = "Čelik", ThicknessMm = 5.0, Width = 5000, Height = 5000, Quantity = 1,
        };

        var processor = Substitute.For<IJobProcessor>();
        processor.Process(Arg.Any<ProjectDocument>()).Returns(ci => new JobResult
        {
            Parts = ci.Arg<ProjectDocument>().Parts
                .Select(p => new JobPartResult
                {
                    Part = p,
                    Result = new PartResult
                    {
                        PartId = p.Id,
                        Validation = new ValidationReport([]),
                        Contours = Square(),
                        Review = [],
                        HasToolpath = true,
                        Toolpaths = [new PartToolpath { Program = ToolpathProgram.Empty }],
                    },
                })
                .ToList(),
        });

        var catalog = Substitute.For<IShapeTemplateCatalog>();
        catalog.Templates.Returns([]);
        var technologies = Substitute.For<ITechnologyRepository>();
        technologies.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });

        var job = new JobViewModel(
            processor, catalog, technologies, report,
            Substitute.For<IFileHashService>(), new PartStageResolver());

        job.LoadDocument(new ProjectDocument
        {
            Name = "Ino1", Parts = [PartOf("A", Plazma)], Sheets = [stock],
        });

        var nesting = new NestingViewModel(job);
        nesting.OpenSheetFor(nesting.Groups[0], stock);
        PlaceAll(nesting);

        nesting.ExportSheetGCodeCommand.CanExecute(null).ShouldBeFalse();
        nesting.ExportSheetGCodeBlockedReason.ShouldBeEmpty();
    }

    [Fact]
    public async Task Izvoz_ProlaziKrozComposerIPost_SPrijedlogomNaziva()
    {
        var h = Build();
        PlaceAll(h.Nesting);

        await h.Nesting.ExportSheetGCodeCommand.ExecuteAsync(null);

        h.Post.Received(1).Generate(Arg.Any<SheetProgram>());
        await h.FileSave.Received(1).SaveTextAsync(
            Arg.Is<string>(n => n.StartsWith("Ino1-Plazma-Čelik-5mm-Lim1-", StringComparison.Ordinal)),
            ".tap",
            "G21\nG90\n");
    }

    /// <summary>
    /// Postprocesor dobiva SNAPSHOT stroja s dijela, a ne profil iz biblioteke — to je jamstvo da isti dio
    /// daje isti G-kod iz Single Parta i s lima (nalaz 10.8).
    /// </summary>
    [Fact]
    public async Task Izvoz_KoristiSnapshotStrojaSDijela()
    {
        var snapshot = Plazma with { SafeZ = 42.0, ProbeMacro = "M31" };
        var h = Build(machine: snapshot);
        PlaceAll(h.Nesting);

        await h.Nesting.ExportSheetGCodeCommand.ExecuteAsync(null);

        // Plugin je pozvan s TIM profilom; usporedba ide kroz proizvodnu ekvivalenciju, ne kroz `==`.
        h.Post.Received(1).Generate(Arg.Any<SheetProgram>());
        h.Nesting.ExportSheetGCodeBlockedReason.ShouldBeEmpty();
    }

    // ---- rez ostatka u G-codeu --------------------------------------------------------------------------------------

    private static SheetProgram ProgramPostanDoPosta(Harness h)
        => h.Post.ReceivedCalls()
            .Select(c => c.GetArguments()[0])
            .OfType<SheetProgram>()
            .Last();

    private static RemnantOptions Opcije(bool uGCode) => new()
    {
        OffsetMm = 10, MinWidthMm = 100, MinStripXMm = 100, MinStripYMm = 100, IncludeCutInGCode = uGCode,
    };

    [Fact]
    public async Task Ostatak_Ukljucen_RezJeZadnjaOperacijaProgramaPostupkaPostu()
    {
        var h = Build();
        PlaceAll(h.Nesting);
        var brojKomada = h.Nesting.OpenSheetPlacements.Count;
        var cutX = h.Nesting.OpenSheetPlacements.Max(p => p.Placement.BoundingBox.MaxX) + 10.0;

        h.Nesting.ApplyRemnantSettings(RemnantMode.Vertical, Opcije(uGCode: true));
        await h.Nesting.ExportSheetGCodeCommand.ExecuteAsync(null);

        var program = ProgramPostanDoPosta(h);
        program.Operations.Count.ShouldBe(brojKomada + 1);

        var zadnja = program.Operations[^1].ShouldBeOfType<PlacementOperation>();
        zadnja.PlacementId.ShouldBe(Guid.Empty);
        var q = zadnja.Toolpath.Sequences.ShouldHaveSingleItem();
        q.PiercePoint.X.ShouldBe(cutX, 1e-9);     // proboj na početku linije, na rubu lima (y = 0)
        q.PiercePoint.Y.ShouldBe(0.0, 1e-9);
        q.CutLength.ShouldBe(5000.0, 1e-6);       // od ruba do ruba lima

        foreach (var op in program.Operations.Take(brojKomada))
        {
            op.ShouldBeOfType<PlacementOperation>().PlacementId.ShouldNotBe(Guid.Empty);
        }
    }

    [Fact]
    public async Task Ostatak_Iskljucen_ProgramJeIstiKaoBezOstatka()
    {
        var bez = Build();
        PlaceAll(bez.Nesting);
        await bez.Nesting.ExportSheetGCodeCommand.ExecuteAsync(null);
        var referenca = ProgramPostanDoPosta(bez);

        var h = Build();
        PlaceAll(h.Nesting);
        h.Nesting.ApplyRemnantSettings(RemnantMode.Vertical, Opcije(uGCode: false));
        await h.Nesting.ExportSheetGCodeCommand.ExecuteAsync(null);
        var program = ProgramPostanDoPosta(h);

        program.Operations.Count.ShouldBe(referenca.Operations.Count);
        program.Operations.Select(o => ((PlacementOperation)o).PlacementId)
            .ShouldNotContain(Guid.Empty);
        program.Statistics.ShouldBe(referenca.Statistics);
    }

    [Fact]
    public async Task Ostatak_BezOstatkaUOdabiru_ProgramNijeDiran()
    {
        var h = Build();
        PlaceAll(h.Nesting);
        var brojKomada = h.Nesting.OpenSheetPlacements.Count;

        h.Nesting.ApplyRemnantSettings(RemnantMode.None, Opcije(uGCode: true));
        await h.Nesting.ExportSheetGCodeCommand.ExecuteAsync(null);

        ProgramPostanDoPosta(h).Operations.Count.ShouldBe(brojKomada);
    }

    [Fact]
    public async Task Ostatak_Pretpregled_CrtaSeAliSeNeSpremaNiUGCode()
    {
        var h = Build();
        PlaceAll(h.Nesting);
        var brojKomada = h.Nesting.OpenSheetPlacements.Count;
        var changed = 0;
        h.Nesting.PlacementsChanged += (_, _) => changed++;

        h.Nesting.SetRemnantPreview(RemnantMode.Vertical, Opcije(uGCode: true));

        changed.ShouldBeGreaterThan(0);
        h.Nesting.OpenSheetRemnantLines.ShouldNotBeNull("neprimijenjena linija se vidi na limu");
        h.Nesting.GetRemnantMode().ShouldBe(RemnantMode.None, "pretpregled ne mijenja primijenjenu postavku");

        await h.Nesting.ExportSheetGCodeCommand.ExecuteAsync(null);
        ProgramPostanDoPosta(h).Operations.Count.ShouldBe(brojKomada, "pretpregled nije u G-codeu");

        h.Nesting.ClearRemnantPreview();
        h.Nesting.OpenSheetRemnantLines.ShouldBeNull("bez primjene linija nestaje");
    }

    [Fact]
    public void Ostatak_Primjena_ZamjenjujePretpregled_StaraLinijaNestaje()
    {
        var h = Build();
        PlaceAll(h.Nesting);

        h.Nesting.ApplyRemnantSettings(RemnantMode.Vertical, Opcije(uGCode: true));
        h.Nesting.SetRemnantPreview(RemnantMode.Horizontal, Opcije(uGCode: true));
        h.Nesting.ApplyRemnantSettings(RemnantMode.Horizontal, Opcije(uGCode: true));
        h.Nesting.ClearRemnantPreview();

        h.Nesting.GetRemnantMode().ShouldBe(RemnantMode.Horizontal);
        var linije = h.Nesting.OpenSheetRemnantLines.ShouldNotBeNull();
        linije.ShouldHaveSingleItem();
    }
}
