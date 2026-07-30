using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Project;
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
    public void ApplyTechnology_KopiraParametreMaterijalDebljinu()
    {
        var tech = new TechnologyEntry { Id = Guid.NewGuid(), Name = "Čelik 3 mm", Material = "S235", ThicknessMm = 3.0 };
        var vm = Build(out var job, technologies: [tech]);
        var item = vm.AddShapePart(RingId);
        job.ClearReceivedCalls();

        vm.ApplyTechnology(item, tech);

        item.Part.TechnologyId.ShouldBe(tech.Id);
        item.Material.ShouldBe("S235");
        item.ThicknessMm.ShouldBe(3.0);
        item.TechnologyName.ShouldBe("Čelik 3 mm");
        job.Received(1).Process(Arg.Any<ProjectDocument>()); // reobrada jednom, ne po svojstvu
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

    // ---- tvornice ----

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
            hash.HashFile(Arg.Any<string>()).Returns("hash");
        }
        else
        {
            hashService(hash);
        }

        return new JobViewModel(jobProcessor, catalog, techRepo, report, hash);
    }

    private static IShapeTemplate Template(string id, string name, IReadOnlyList<ShapeParameter> parameters)
    {
        var t = Substitute.For<IShapeTemplate>();
        t.Id.Returns(id);
        t.DisplayName.Returns(name);
        t.Parameters.Returns(parameters);
        return t;
    }

    private static ShapeParameter[] RingParams() =>
    [
        new("outer", "Vanjski", "mm", 100, 10, 500),
        new("inner", "Unutarnji", "mm", 50, 5, 400),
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
    };
}
