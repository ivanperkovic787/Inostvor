using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-035 Inc 1 (B2) — granica „process/validate → generate toolpath". Layer-1 cache oko SKUPOG koraka,
/// ključ <see cref="PartProcessingFingerprint"/>. Dokazuje da split stvarno preskače skupi rad na cache-hit
/// i da Machine/Material NE invalidiraju base putanju (a geometrija/tehnologija/isključenja DA).
/// </summary>
public sealed class Adr035BaseToolpathBoundaryTests
{
    private static readonly TechnologySettings Tech = TechnologySettings.Default with { Process = CutProcess.Plasma };

    private sealed class FakeResolver : IPartGeometryResolver
    {
        public IReadOnlyList<ImportedEntity> Resolve(PartSource source, IReadOnlyList<ProjectDxfSource> dxfSources) => [];
    }

    private sealed class FakePipeline(GeometryPipelineResult result) : IGeometryPipeline
    {
        public GeometryPipelineResult Process(IReadOnlyList<ImportedEntity> entities, ContourBuildSettings settings) => result;
    }

    private sealed class FakeLead : ILeadDiagnostics
    {
        public IReadOnlyList<ManufacturingFinding> Analyze(ToolpathProgram program, TechnologySettings technology, IReadOnlyList<Contour> contours) => [];
    }

    /// <summary>Broji pozive skupog koraka; svaki poziv daje raspoznatljiv program (PierceCount = redni broj).</summary>
    private sealed class CountingGenerator : IToolpathGenerator
    {
        public int Calls { get; private set; }

        public ToolpathProgram Generate(IReadOnlyList<Contour> contours, TechnologySettings technology)
        {
            Calls++;
            return new ToolpathProgram([], [], technology, new ToolpathStatistics(Calls, 0, 0, 0, 0, Calls));
        }
    }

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

    private static GeometryPipelineResult Geometry(params int[] ids)
        => new([.. ids.Select(Square)], [], new ValidationReport([]));

    private static Part Part(IReadOnlyDictionary<string, double>? shapeParams = null)
        => new()
        {
            Name = "P",
            Source = PartSource.FromShape("ring", shapeParams ?? new Dictionary<string, double> { ["d"] = 100.0 }),
            ThicknessMm = 2.0,
            Technology = Tech,
        };

    private static PartProcessor Processor(CountingGenerator generator, InMemoryBaseToolpathCache cache, GeometryPipelineResult? geometry = null)
        => new(new FakeResolver(), new FakePipeline(geometry ?? Geometry(0)), generator, [], new FakeLead(),
               new PartFingerprintService(), cache);

    [Fact] // #1 — cold: Generate pozvan; ponovni Process istog dijela: cache-hit, Generate NIJE pozvan, isti program
    public void SplitEkvivalencija_ColdGenerira_HitPreskace_IstiProgram()
    {
        var gen = new CountingGenerator();
        var cache = new InMemoryBaseToolpathCache();
        var proc = Processor(gen, cache);
        var part = Part();

        var r1 = proc.Process(part, []);
        gen.Calls.ShouldBe(1);

        var r2 = proc.Process(part, []);
        gen.Calls.ShouldBe(1); // skupi korak preskočen (cache-hit)
        r2.Toolpaths[0].Program.ShouldBeSameAs(r1.Toolpaths[0].Program);
        r2.HasToolpath.ShouldBeTrue();
    }

    [Fact] // #2 — pred-seedan cache (simulacija diska): Generate se NE poziva; koristi se seedani program
    public void SeedanCache_NeZoveGenerate()
    {
        var part = Part();
        var key = new PartFingerprintService().Compute(part, []);
        var seeded = new ToolpathProgram([], [], Tech, new ToolpathStatistics(42, 0, 0, 0, 0, 7));
        var cache = new InMemoryBaseToolpathCache();
        cache.Store(key, seeded);
        var gen = new CountingGenerator();

        var r = Processor(gen, cache).Process(part, []);

        gen.Calls.ShouldBe(0); // grunf preskočen
        r.Toolpaths[0].Program.ShouldBeSameAs(seeded);
    }

    [Fact] // #3 — miss: Generate pozvan jednom + program spremljen pod PartProcessingFingerprint
    public void Miss_GeneriraISprema()
    {
        var cache = new InMemoryBaseToolpathCache();
        var gen = new CountingGenerator();
        var part = Part();

        Processor(gen, cache).Process(part, []);

        gen.Calls.ShouldBe(1);
        var key = new PartFingerprintService().Compute(part, []);
        cache.TryGet(key, out var stored).ShouldBeTrue();
        stored.ShouldNotBeNull();
    }

    [Fact] // #4a — geometrija → INVALIDIRA
    public void Kljuc_Geometrija_Invalidira()
    {
        var gen = new CountingGenerator();
        var proc = Processor(gen, new InMemoryBaseToolpathCache());

        proc.Process(Part(new Dictionary<string, double> { ["d"] = 100.0 }), []);
        proc.Process(Part(new Dictionary<string, double> { ["d"] = 120.0 }), []);

        gen.Calls.ShouldBe(2);
    }

    [Fact] // #4b — tehnologija-snapshot → INVALIDIRA
    public void Kljuc_Tehnologija_Invalidira()
    {
        var gen = new CountingGenerator();
        var proc = Processor(gen, new InMemoryBaseToolpathCache());

        proc.Process(Part(), []);
        proc.Process(Part() with { Technology = Tech with { KerfWidth = 3.0 } }, []);

        gen.Calls.ShouldBe(2);
    }

    [Fact] // #4c — isključene konture → INVALIDIRA
    public void Kljuc_Iskljucenja_Invalidira()
    {
        var gen = new CountingGenerator();
        var proc = Processor(gen, new InMemoryBaseToolpathCache(), Geometry(0, 1));

        proc.Process(Part(), []);
        proc.Process(Part() with { ExcludedContourIds = [new ContourId(0)] }, []);

        gen.Calls.ShouldBe(2);
    }

    [Fact] // #4d — GUARD: Machine NE invalidira (nije u PartProcessingFingerprintu; ADR-034)
    public void Kljuc_Machine_NeInvalidira()
    {
        var gen = new CountingGenerator();
        var proc = Processor(gen, new InMemoryBaseToolpathCache());

        proc.Process(Part(), []);
        proc.Process(Part() with { Machine = new MachineProfile { Name = "M", PostProcessorId = "p" } }, []);

        gen.Calls.ShouldBe(1); // isti ključ → cache-hit
    }

    [Fact] // #4e — GUARD: Material NE invalidira (nije u PartProcessingFingerprintu; ADR-034)
    public void Kljuc_Material_NeInvalidira()
    {
        var gen = new CountingGenerator();
        var proc = Processor(gen, new InMemoryBaseToolpathCache());

        proc.Process(Part(), []);
        proc.Process(Part() with { Material = "Aluminij" }, []);

        gen.Calls.ShouldBe(1); // isti ključ → cache-hit
    }
}
