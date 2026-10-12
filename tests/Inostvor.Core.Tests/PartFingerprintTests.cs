using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-014: otisak CAM-ulaza je deterministički i NE ovisi o metapodacima (količina/materijal/
/// naziv/boja); mijenjaju ga geometrija, tehnologija, debljina i sadržaj DXF-a (Sha256).
/// </summary>
public sealed class PartFingerprintServiceTests
{
    private readonly PartFingerprintService _service = TestFingerprints.Create();
    private static readonly ProjectDxfSource[] NoSources = [];

    private static Part ShapePart(double thickness = 3.0) => new()
    {
        Name = "P",
        Source = PartSource.FromShape("inostvor.shape.ring",
            new Dictionary<string, double> { ["outer"] = 100, ["inner"] = 50 }),
        ThicknessMm = thickness,
        Technology = TechnologySettings.Default,
    };

    [Fact]
    public void IstiUlazi_IstiOtisak()
        => _service.Compute(ShapePart(), NoSources).ShouldBe(_service.Compute(ShapePart(), NoSources));

    [Fact]
    public void Metapodaci_NeMijenjajuOtisak()
    {
        var a = ShapePart();
        var b = a with { Quantity = 99, Material = "S235", Name = "Drugi", Color = "#FF0000", TechnologyId = Guid.NewGuid() };

        _service.Compute(a, NoSources).ShouldBe(_service.Compute(b, NoSources));
    }

    [Fact]
    public void Debljina_MijenjaOtisak()
        => _service.Compute(ShapePart(3.0), NoSources)
            .ShouldNotBe(_service.Compute(ShapePart(5.0), NoSources));

    [Fact]
    public void Tehnologija_MijenjaOtisak()
    {
        var a = ShapePart();
        var b = a with { Technology = a.Technology! with { KerfWidth = a.Technology!.KerfWidth + 1.0 } };

        _service.Compute(a, NoSources).ShouldNotBe(_service.Compute(b, NoSources));
    }

    [Fact]
    public void BezTehnologije_MijenjaOtisakUOdnosuNaSTehnologijom()
    {
        // ADR-016: geometrija-only otisak (null) ≠ otisak s tehnologijom, ali geometrija ista.
        var raw = ShapePart() with { Technology = null };

        _service.Compute(raw, NoSources).ShouldNotBe(_service.Compute(ShapePart(), NoSources));
    }

    [Fact]
    public void DvaBezTehnologije_IstaGeometrija_IstiOtisak()
    {
        var a = ShapePart() with { Technology = null };
        var b = ShapePart() with { Technology = null };

        _service.Compute(a, NoSources).ShouldBe(_service.Compute(b, NoSources));
    }

    [Fact]
    public void OriginOffset_MijenjaOtisak()
    {
        var a = ShapePart();
        var b = a with { OriginOffset = new Point2(10.0, 20.0) };

        _service.Compute(a, NoSources).ShouldNotBe(_service.Compute(b, NoSources));
    }

    [Fact]
    public void ExcludedContourIds_MijenjaOtisak()
    {
        // ADR-024: „NE REZATI" mijenja putanju → mora mijenjati otisak (reprocess).
        var a = ShapePart();
        var b = a with { ExcludedContourIds = [new Core.Model.Geometry.ContourId(2)] };

        _service.Compute(a, NoSources).ShouldNotBe(_service.Compute(b, NoSources));
    }

    [Fact]
    public void RotationDegrees_NeMijenjaOtisak()
    {
        // ADR-035: rotacija je placement-invariant za Job pipeline (primjenjuje se tek u Single Part layoutu).
        // Svježina se prati zasebno (_freshRotation), a toolpath-validnost preko placementa — NE u part-otisku.
        var a = ShapePart();
        var b = a with { RotationDegrees = 90 };

        _service.Compute(a, NoSources).ShouldBe(_service.Compute(b, NoSources));
    }

    [Fact]
    public void ParametarOblika_MijenjaOtisak()
    {
        var a = ShapePart();
        var b = a with
        {
            Source = PartSource.FromShape("inostvor.shape.ring",
                new Dictionary<string, double> { ["outer"] = 120, ["inner"] = 50 }),
        };

        _service.Compute(a, NoSources).ShouldNotBe(_service.Compute(b, NoSources));
    }

    [Fact]
    public void DxfSadrzaj_Sha256_MijenjaOtisak()
    {
        var id = Guid.NewGuid();
        var part = new Part { Name = "D", Source = PartSource.FromDxf(id) };
        ProjectDxfSource[] a = [new(id, "a.dxf", "a.dxf", "aaa")];
        ProjectDxfSource[] b = [new(id, "a.dxf", "a.dxf", "bbb")];

        _service.Compute(part, a).ShouldNotBe(_service.Compute(part, b));
    }
}

/// <summary>
/// ADR-014: CachingPartProcessor reprocesira SAMO kad se otisak promijeni; metapodaci daju cache
/// pogodak; identična geometrija različitih dijelova dijeli rezultat uz re-bind PartId-a.
/// </summary>
public sealed class CachingPartProcessorTests
{
    private sealed class SpyPartProcessor : IPartProcessor
    {
        public int Calls { get; private set; }

        public PartResult Process(Part part, IReadOnlyList<ProjectDxfSource> dxfSources)
        {
            Calls++;
            return new PartResult
            {
                PartId = part.Id,
                Validation = new ValidationReport([]),
                Contours = [],
                Review = [],
                Toolpaths = [],
            };
        }
    }

    private static readonly ProjectDxfSource[] NoSources = [];

    private static Part Shape() => new()
    {
        Name = "P",
        Source = PartSource.FromShape("inostvor.shape.ring", new Dictionary<string, double> { ["outer"] = 100 }),
        ThicknessMm = 3.0,
        Technology = TechnologySettings.Default,
    };

    private static CachingPartProcessor Build(out SpyPartProcessor spy)
    {
        spy = new SpyPartProcessor();
        return new CachingPartProcessor(spy, TestFingerprints.Create());
    }

    [Fact]
    public void IstiFingerprint_UnutarnjiProcesorPozvanJednom()
    {
        var caching = Build(out var spy);
        var part = Shape();

        caching.Process(part, NoSources);
        caching.Process(part, NoSources);

        spy.Calls.ShouldBe(1);
    }

    [Fact]
    public void PromjenaMetapodataka_NePozivaPonovnuObradu()
    {
        var caching = Build(out var spy);
        var part = Shape();

        caching.Process(part, NoSources);
        caching.Process(part with { Quantity = 5, Material = "S235", Name = "X", Color = "#123456" }, NoSources);

        spy.Calls.ShouldBe(1);
    }

    [Fact]
    public void PromjenaTehnologije_PonovnaObrada()
    {
        var caching = Build(out var spy);
        var part = Shape();

        caching.Process(part, NoSources);
        caching.Process(part with { Technology = part.Technology! with { KerfWidth = 2.5 } }, NoSources);

        spy.Calls.ShouldBe(2);
    }

    [Fact]
    public void PromjenaOblikaParametra_PonovnaObrada()
    {
        var caching = Build(out var spy);
        var part = Shape();

        caching.Process(part, NoSources);
        caching.Process(
            part with { Source = PartSource.FromShape("inostvor.shape.ring", new Dictionary<string, double> { ["outer"] = 200 }) },
            NoSources);

        spy.Calls.ShouldBe(2);
    }

    [Fact]
    public void IdenticnaGeometrijaDrugogDijela_CachePogodak_UzReBindPartId()
    {
        var caching = Build(out var spy);
        var a = Shape();
        var b = Shape() with { Quantity = 9 }; // ista geometrija+tehnologija, DRUGI Id

        caching.Process(a, NoSources);
        var resultB = caching.Process(b, NoSources);

        spy.Calls.ShouldBe(1);
        resultB.PartId.ShouldBe(b.Id);
    }
}
