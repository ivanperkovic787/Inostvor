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
/// Promjena materijala, debljine ili stroja dijela koji stoji na limu: dio se SAM skida s lima, ostali ostaju
/// gdje jesu, „POTREBNO PRESLAGIVANJE" ostaje vidljivo, a G-kod je blokiran. Promjena koja ne mijenja ključ
/// (<c>Stroj · Materijal · Debljina</c>) ništa ne uklanja. Učitavanje dokumenta ništa ne uklanja.
/// </summary>
public sealed class NestingRearrangeRequiredTests
{
    private static readonly MachineProfile Plazma = new()
    {
        Id = Guid.Parse("33333333-3333-3333-3333-333333333333"),
        Name = "Plazma",
        PostProcessorId = "inostvor.post.mach3",
    };

    private static readonly MachineProfile Drugi = new()
    {
        Id = Guid.Parse("44444444-4444-4444-4444-444444444444"),
        Name = "Drugi",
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

    private static Part PartOf(string name)
        => new()
        {
            Name = name,
            Source = PartSource.FromDxf(Guid.NewGuid()),
            Machine = Plazma,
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

    private sealed record Harness(JobViewModel Job, NestingViewModel Nesting);

    private static Harness Build()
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
            Name = "Ino1", Parts = [PartOf("A"), PartOf("B"), PartOf("C")], Sheets = [stock],
        });

        var post = Substitute.For<IPostProcessor>();
        post.Generate(Arg.Any<SheetProgram>()).Returns(new PostResult("G21\nG90\n", ".tap", []));

        var plugin = Substitute.For<IPostProcessorPlugin>();
        plugin.Id.Returns("inostvor.post.mach3");
        plugin.Create(Arg.Any<GCodeDialect>(), Arg.Any<MachineProfile>()).Returns(post);

        var posts = Substitute.For<IPostProcessorCatalog>();
        posts.Find("inostvor.post.mach3").Returns(plugin);

        var nesting = new NestingViewModel(
            job,
            sheetDialog: null,
            composer: new SheetProgramComposer(new ToolpathTransformService()),
            postCatalog: posts,
            fileSave: Substitute.For<IFileSaveService>(),
            gcodeViewer: null,
            jobName: () => "Ino1");

        nesting.OpenSheetFor(nesting.Groups[0], stock);
        foreach (var item in nesting.OpenSheetParts.ToList())
        {
            nesting.PlaceOnOpenSheet(item);
        }

        return new Harness(job, nesting);
    }

    private static IReadOnlyList<Placement> Placed(Harness h) => h.Job.NestingLayout!.Sheets[0].Placements;

    private static Guid IdOf(Harness h, string name) => h.Job.Parts.Single(p => p.Part.Name == name).Part.Id;

    [Fact]
    public void Polazno_TriKomadaNaLimu_BezUpozorenja_GKodMoguc()
    {
        var h = Build();

        Placed(h).Count.ShouldBe(3);
        h.Nesting.HasRearrangeWarning.ShouldBeFalse();
        h.Nesting.ExportSheetGCodeCommand.CanExecute(null).ShouldBeTrue();
    }

    [Fact]
    public void PromjenaDebljine_SkidaTajDioSLima_OstaliOstajuNaMjestu()
    {
        var h = Build();
        var before = Placed(h).Where(p => p.PartId != IdOf(h, "A")).ToList();

        h.Job.Parts.Single(p => p.Part.Name == "A").ThicknessMm = 2.0;

        Placed(h).Select(p => p.PartId).ShouldNotContain(IdOf(h, "A"));
        Placed(h).ToList().ShouldBe(before);                    // isti komadi, isti položaji: nema ponovnog slaganja
        h.Job.RearrangeRequiredPieces.ShouldBe(1);
    }

    [Fact]
    public void PromjenaDebljine_UpozorenjeSBrojem_IGKodBlokiran()
    {
        var h = Build();

        h.Job.Parts.Single(p => p.Part.Name == "A").ThicknessMm = 2.0;

        h.Nesting.HasRearrangeWarning.ShouldBeTrue();
        h.Nesting.RearrangeWarningText.ShouldStartWith("POTREBNO PRESLAGIVANJE");
        h.Nesting.RearrangeWarningText.ShouldContain("Preostale dijelove potrebno je ponovno presložiti.");
        h.Nesting.RearrangeWarningText.ShouldContain("1");
        h.Nesting.ExportSheetGCodeCommand.CanExecute(null).ShouldBeFalse();
        h.Nesting.ExportSheetGCodeBlockedReason.ShouldContain("reslagivanje");
    }

    [Fact]
    public void Upozorenje_NeNestajeSamoZatoStoJePrikazano_NitiNaDrugojIzmjeni()
    {
        var h = Build();
        h.Job.Parts.Single(p => p.Part.Name == "A").ThicknessMm = 2.0;

        h.Job.Reprocess();
        h.Nesting.Refresh();
        h.Job.Parts.Single(p => p.Part.Name == "B").Quantity = 2;   // nepovezana izmjena

        h.Nesting.HasRearrangeWarning.ShouldBeTrue();
        h.Nesting.ExportSheetGCodeCommand.CanExecute(null).ShouldBeFalse();
    }

    [Fact]
    public void ViseUklonjenih_BrojSeZbraja()
    {
        var h = Build();

        h.Job.Parts.Single(p => p.Part.Name == "A").ThicknessMm = 2.0;
        h.Job.Parts.Single(p => p.Part.Name == "B").ThicknessMm = 3.0;

        h.Job.RearrangeRequiredPieces.ShouldBe(2);
        Placed(h).Single().PartId.ShouldBe(IdOf(h, "C"));
    }

    [Fact]
    public void PromjenaMaterijala_SkidaDioSLima()
    {
        var h = Build();

        h.Job.Parts.Single(p => p.Part.Name == "A").Material = "Inox";

        Placed(h).Select(p => p.PartId).ShouldNotContain(IdOf(h, "A"));
        h.Nesting.HasRearrangeWarning.ShouldBeTrue();
    }

    [Fact]
    public void PromjenaStroja_NaDrugiStroj_SkidaDioSLima()
    {
        var h = Build();

        h.Job.Parts.Single(p => p.Part.Name == "A").Machine = Drugi;

        Placed(h).Select(p => p.PartId).ShouldNotContain(IdOf(h, "A"));
        h.Nesting.HasRearrangeWarning.ShouldBeTrue();
    }

    [Fact]
    public void IzmjenaProfilaStroja_BezPromjeneId_NeUklanjaNista()
    {
        var h = Build();

        // Isti stroj (isti Id), promijenjen naziv/parametar profila: kompatibilnost s limom se ne mijenja.
        h.Job.Parts.Single(p => p.Part.Name == "A").Machine = Plazma with { Name = "Plazma (preimenovana)" };

        Placed(h).Count.ShouldBe(3);
        h.Job.RearrangeRequiredPieces.ShouldBe(0);
        h.Nesting.HasRearrangeWarning.ShouldBeFalse();
        h.Nesting.ExportSheetGCodeBlockedReason.ShouldNotContain("reslagivanje");   // moguci razlog je postojeci gate (snapshoti stroja), ne ovaj popravak
    }

    [Fact]
    public void PromjenaKolicine_NeUklanjaNista()
    {
        var h = Build();

        h.Job.Parts.Single(p => p.Part.Name == "A").Quantity = 9;

        Placed(h).Count.ShouldBe(3);
        h.Nesting.HasRearrangeWarning.ShouldBeFalse();
    }

    [Fact]
    public void Uklanjanje_OznacavaProjektIzmijenjenim()
    {
        var h = Build();
        var raised = 0;
        h.Job.NestingLayoutChanged += (_, _) => raised++;

        h.Job.Parts.Single(p => p.Part.Name == "A").ThicknessMm = 2.0;

        raised.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void UcitavanjeDokumenta_NeUklanjaNista_AliNesukladanLimJeIDaljeBlokiran()
    {
        var h = Build();
        var doc = h.Job.ToDocument(new ProjectDocument { Name = "Ino1" });
        var mismatched = doc with
        {
            Parts = [doc.Parts[0] with { ThicknessMm = 2.0 }, .. doc.Parts.Skip(1)],
        };

        h.Job.LoadDocument(mismatched);
        h.Nesting.Refresh();

        h.Job.NestingLayout!.Sheets[0].Placements.Count.ShouldBe(3);   // učitavanje (Undo/Redo/otvaranje) ne mijenja raspored
        h.Job.RearrangeRequiredPieces.ShouldBe(0);
        h.Nesting.HasRearrangeWarning.ShouldBeFalse();
        h.Nesting.ExportSheetGCodeCommand.CanExecute(null).ShouldBeFalse();
        h.Nesting.ExportSheetGCodeBlockedReason.ShouldNotBeEmpty();   // blokira postojeci gate (tehnologija) ili nova provjera lim/dio
    }

    [Fact]
    public void UcitavanjeDokumenta_BriseUpozorenje()
    {
        var h = Build();
        h.Job.Parts.Single(p => p.Part.Name == "A").ThicknessMm = 2.0;
        h.Nesting.HasRearrangeWarning.ShouldBeTrue();

        h.Job.LoadDocument(h.Job.ToDocument(new ProjectDocument { Name = "Ino1" }));

        h.Job.RearrangeRequiredPieces.ShouldBe(0);
    }

    // ---- čista provjera kompatibilnosti ----------------------------------------------------------------------------

    private static readonly SheetStock Stock5 = new() { Material = "Čelik", ThicknessMm = 5.0, Width = 100, Height = 100 };

    private static NestedSheet SheetOf(Guid machineId, params Guid[] partIds) => new()
    {
        SheetStockId = Stock5.Id,
        MachineId = machineId,
        Placements = [.. partIds.Select(id => new Placement { PartId = id, SheetId = Guid.Empty })],
    };

    [Fact]
    public void Kompatibilnost_IstiKljuc_PrimaDio_MaterijalSeTrimaOrdinalno()
    {
        var part = PartOf("A") with { Material = "  Čelik " };

        SheetCompatibility.IsPartCompatible(SheetOf(Plazma.Id), Stock5, part).ShouldBeTrue();
        SheetCompatibility.IsPartCompatible(SheetOf(Plazma.Id), Stock5, part with { Material = "čelik" }).ShouldBeFalse();
    }

    [Fact]
    public void Kompatibilnost_LimBezStrojaIliZalihe_NeProsudjuje()
    {
        var part = PartOf("A") with { ThicknessMm = 1.0 };

        SheetCompatibility.IsPartCompatible(SheetOf(Guid.Empty), Stock5, part).ShouldBeTrue();
        SheetCompatibility.IsPartCompatible(SheetOf(Plazma.Id), null, part).ShouldBeTrue();
    }

    [Fact]
    public void Kompatibilnost_DioBezStroja_NijeKompatibilan()
    {
        SheetCompatibility.IsPartCompatible(SheetOf(Plazma.Id), Stock5, PartOf("A") with { Machine = null })
            .ShouldBeFalse();
    }

    [Fact]
    public void Uklanjanje_PozicijaKojeVišeNemaUPoslu_NeDira()
    {
        var ok = PartOf("A");
        var layout = new NestingLayout { Sheets = [SheetOf(Plazma.Id, ok.Id, Guid.NewGuid())] };

        var result = SheetCompatibility.RemoveIncompatible(layout, [ok], [Stock5]);

        result.RemovedPieces.ShouldBe(0);
        ReferenceEquals(result.Layout, layout).ShouldBeTrue();
    }

    [Fact]
    public void Uklanjanje_BezNekompatibilnih_VracaIstiRaspored()
    {
        var a = PartOf("A");
        var layout = new NestingLayout { Sheets = [SheetOf(Plazma.Id, a.Id)] };

        var result = SheetCompatibility.RemoveIncompatible(layout, [a], [Stock5]);

        ReferenceEquals(result.Layout, layout).ShouldBeTrue();
    }
}
