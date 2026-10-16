using System.Security.Cryptography;
using System.Text;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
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
/// F0 (ADR-047 §5.4, plan F0 §4): identitet importera (format, importer, naša pravila, verzija paketa) ulazi u otisak
/// CAD dijela i u ključ projektnog cachea. Dokazuje se da se STARI cache NE KORISTI (generator ponovno pozvan, FindValid
/// null), ne samo da je otisak drukčiji — i da dijelovi iz kataloga oblika ostaju netaknuti.
/// </summary>
public sealed class F0ImportIdentityTests
{
    private static readonly ImportIdentity V1 = new("DXF", "netDxf", 1, "3.0.1");
    private static readonly ImportIdentity NewPackage = new("DXF", "netDxf", 1, "3.0.2");   // isti RulesVersion!
    private static readonly ImportIdentity NewRules = new("DXF", "netDxf", 2, "3.0.1");     // isti paket
    private static readonly ImportIdentity Dwg = new("DWG", "netDxf", 1, "3.0.1");          // samo format drukčiji

    private static readonly ProjectDxfSource Source = new(Guid.Parse("11111111-2222-3333-4444-555555555555"), "a.dxf", "C:/x/a.dxf", "abc123");

    private static readonly TechnologySettings Tech = TechnologySettings.Default with { Process = CutProcess.Plasma };

    public static TheoryData<string> ChangedIdentities => new() { "paket", "pravila", "format" };

    private static ImportIdentity Changed(string what) => what switch
    {
        "paket" => NewPackage,
        "pravila" => NewRules,
        "format" => Dwg,
        _ => throw new ArgumentOutOfRangeException(nameof(what)),
    };

    private static Part DxfPart() => new()
    {
        Name = "D",
        Source = PartSource.FromDxf(Source.Id),
        ThicknessMm = 2.0,
        Technology = Tech,
    };

    private static Part ShapePart(double d = 100.0) => new()
    {
        Name = "S",
        Source = PartSource.FromShape("ring", new Dictionary<string, double> { ["d"] = d }),
        ThicknessMm = 2.0,
        Technology = Tech,
    };

    /// <summary>Provider koji pada ako ga se pozove — dokaz da grana oblika ne dodiruje importere.</summary>
    private sealed class ThrowingProvider : IImportIdentityProvider
    {
        public ImportIdentity GetIdentity(ProjectDxfSource source)
            => throw new InvalidOperationException("Oblik ne smije tražiti identitet importera (" + source.FileName + ").");
    }

    // ---- T1 / T4: otisak ----

    [Theory] // T1 (paket, pravila) + T4 (format): svaka komponenta identiteta zasebno mijenja otisak
    [MemberData(nameof(ChangedIdentities))]
    public void PromjenaIdentiteta_MijenjaOtisakCadDijela(string what)
        => TestFingerprints.Create(Changed(what)).Compute(DxfPart(), [Source])
            .ShouldNotBe(TestFingerprints.Create(V1).Compute(DxfPart(), [Source]));

    [Fact]
    public void IstiIdentitet_IstiOtisak()
        => TestFingerprints.Create(V1).Compute(DxfPart(), [Source])
            .ShouldBe(TestFingerprints.Create(new ImportIdentity("DXF", "netDxf", 1, "3.0.1")).Compute(DxfPart(), [Source]));

    [Fact] // T4: DXF i DWG s istim bajtovima nikad isti pečat
    public void DxfIDwg_NikadIstiKanonskiRedak()
        => Dwg.Canonical().ShouldNotBe(V1.Canonical());

    [Fact]
    public void KanonskiRedak_Format()
        => V1.Canonical().ShouldBe("import=DXF:netDxf@r1+3.0.1");

    [Theory] // separatori u dijelovima bi omogućili da dva različita identiteta daju isti redak
    [InlineData("DX:F", "netDxf")]
    [InlineData("DXF", "net@Dxf")]
    [InlineData("DXF", "net+Dxf")]
    [InlineData("DXF", "net\nDxf")]
    public void Separator_UDijelu_Odbijen(string format, string importer)
        => Should.Throw<ArgumentException>(() => new ImportIdentity(format, importer, 1, "3.0.1"));

    [Fact]
    public void RulesVersion_ManjiOdJedan_Odbijen()
        => Should.Throw<ArgumentOutOfRangeException>(() => new ImportIdentity("DXF", "netDxf", 0, "3.0.1"));

    [Fact]
    public void BezProvidera_Odbijeno()
        => Should.Throw<ArgumentNullException>(() => new PartFingerprintService(null!));

    // ---- T2: oblici netaknuti ----

    /// <summary>
    /// Zlatni otisak dijela iz kataloga — izračunat iz kanonskog teksta koda PRIJE F0
    /// (<c>kind=Shape / shape=inostvor.shape.ring / inner=50 / outer=100 / thickness=3 / origin=0,0 / excluded= / tech=none</c>).
    /// Mora ostati identičan.
    /// </summary>
    [Fact]
    public void Oblik_ZlatniOtisak_NepromijenjenIProviderNikadPozvan()
    {
        var part = new Part
        {
            Name = "P",
            Source = PartSource.FromShape("inostvor.shape.ring",
                new Dictionary<string, double> { ["outer"] = 100, ["inner"] = 50 }),
            ThicknessMm = 3.0,
            Technology = null,
        };

        new PartFingerprintService(new ThrowingProvider()).Compute(part, [Source]).Value
            .ShouldBe("f24e8dfd338c27b24751d69eb5d6c7cf3a83c49f17d8edc6d9808b872f700758");
    }

    [Theory]
    [MemberData(nameof(ChangedIdentities))]
    public void Oblik_NeOvisiOIdentitetu(string what)
        => TestFingerprints.Create(Changed(what)).Compute(ShapePart(), [Source])
            .ShouldBe(TestFingerprints.Create(V1).Compute(ShapePart(), [Source]));

    // ---- T3 / T8: base-toolpath cache se stvarno ne koristi ----

    private sealed class FakeResolver : IPartGeometryResolver
    {
        public IReadOnlyList<ImportedEntity> Resolve(PartSource source, IReadOnlyList<ProjectDxfSource> dxfSources) => [];
    }

    private sealed class FakePipeline : IGeometryPipeline
    {
        public GeometryPipelineResult Process(IReadOnlyList<ImportedEntity> entities, ContourBuildSettings settings)
            => new([Square()], [], new ValidationReport([]));
    }

    private sealed class FakeLead : ILeadDiagnostics
    {
        public IReadOnlyList<ManufacturingFinding> Analyze(ToolpathProgram program, TechnologySettings technology, IReadOnlyList<Contour> contours) => [];
    }

    private sealed class CountingGenerator : IToolpathGenerator
    {
        public int Calls { get; private set; }

        public ToolpathProgram Generate(IReadOnlyList<Contour> contours, TechnologySettings technology)
        {
            Calls++;
            return new ToolpathProgram([], [], technology, new ToolpathStatistics(Calls, 0, 0, 0, 0, Calls));
        }
    }

    private static Contour Square()
    {
        var poly = new Polyline2(
        [
            new LineSeg(new Point2(0, 0), new Point2(10, 0)),
            new LineSeg(new Point2(10, 0), new Point2(10, 10)),
            new LineSeg(new Point2(10, 10), new Point2(0, 10)),
            new LineSeg(new Point2(0, 10), new Point2(0, 0)),
        ]);
        return new Contour(0, poly, "0", ContourKind.Outer, false);
    }

    private static PartProcessor Processor(ImportIdentity identity, CountingGenerator generator, InMemoryBaseToolpathCache cache)
        => new(new FakeResolver(), new FakePipeline(), generator, [], new FakeLead(), TestFingerprints.Create(identity), cache);

    /// <summary>Cache popunjen pod V1 pa prenesen kroz snapshot (kao Save/Open .ino-a).</summary>
    private static InMemoryBaseToolpathCache WarmedAndReloaded(IReadOnlyList<Part> parts, IReadOnlyList<ProjectDxfSource> sources)
    {
        var warm = new InMemoryBaseToolpathCache();
        var proc = Processor(V1, new CountingGenerator(), warm);
        foreach (var part in parts)
        {
            proc.Process(part, sources);
        }

        var reloaded = new InMemoryBaseToolpathCache();
        reloaded.Seed(warm.Snapshot());
        return reloaded;
    }

    [Fact] // kontrola: isti identitet → stari unos se koristi (generator 0×)
    public void IstiIdentitet_SpremljenaPutanjaSeKoristi()
    {
        var cache = WarmedAndReloaded([DxfPart()], [Source]);
        var gen = new CountingGenerator();

        Processor(V1, gen, cache).Process(DxfPart(), [Source]);

        gen.Calls.ShouldBe(0);
    }

    /// <summary>
    /// T3: promjena paketa (uz ISTI RulesVersion), pravila ili formata → stari unos se ne koristi: generator pozvan
    /// točno jednom, bez iznimke, novi unos spremljen pod novim otiskom.
    /// </summary>
    [Theory]
    [MemberData(nameof(ChangedIdentities))]
    public void PromjenaIdentiteta_StaraPutanjaSeNeKoristi(string what)
    {
        var cache = WarmedAndReloaded([DxfPart()], [Source]);
        var gen = new CountingGenerator();
        var identity = Changed(what);

        var result = Processor(identity, gen, cache).Process(DxfPart(), [Source]);

        gen.Calls.ShouldBe(1);
        result.HasToolpath.ShouldBeTrue();
        cache.TryGet(TestFingerprints.Create(identity).Compute(DxfPart(), [Source]), out _).ShouldBeTrue();
    }

    /// <summary>
    /// R3 P-C (§12.16a C): stvarne verzije pravila DXF uvoza r4 → r5. Različit otisak dijela; Layer-1 cache napunjen pod r4
    /// (i prenesen kroz snapshot) pod r5 je promašaj — generator točno jednom, novi unos pod otiskom r5.
    /// </summary>
    [Fact]
    public void R3PC_R4CacheNeKoristiSePodR5()
    {
        var r4 = new ImportIdentity("DXF", "netDxf", 4, "3.0.1");
        var r5 = new ImportIdentity("DXF", "netDxf", 5, "3.0.1");
        TestFingerprints.Create(r4).Compute(DxfPart(), [Source])
            .ShouldNotBe(TestFingerprints.Create(r5).Compute(DxfPart(), [Source]));

        var warm = new InMemoryBaseToolpathCache();
        Processor(r4, new CountingGenerator(), warm).Process(DxfPart(), [Source]);
        var reloaded = new InMemoryBaseToolpathCache();
        reloaded.Seed(warm.Snapshot());

        var control = new CountingGenerator();
        Processor(r4, control, reloaded).Process(DxfPart(), [Source]);
        control.Calls.ShouldBe(0); // kontrola: ista verzija koristi spremljeno

        var gen = new CountingGenerator();
        var result = Processor(r5, gen, reloaded).Process(DxfPart(), [Source]);
        gen.Calls.ShouldBe(1);
        result.HasToolpath.ShouldBeTrue();
        reloaded.TryGet(TestFingerprints.Create(r5).Compute(DxfPart(), [Source]), out _).ShouldBeTrue();
    }

    /// <summary>T8: mješoviti posao (3 DXF + 2 oblika) nakon promjene identiteta → točno 3 ponovna izračuna.</summary>
    [Fact]
    public void MjesovitiPosao_PreracunavajuSeSamoCadDijelovi()
    {
        var sources = Enumerable.Range(0, 3)
            .Select(i => new ProjectDxfSource(Guid.NewGuid(), $"p{i}.dxf", $"C:/x/p{i}.dxf", $"sha{i}"))
            .ToList();
        var parts = sources.Select(s => DxfPart() with { Source = PartSource.FromDxf(s.Id) })
            .Concat([ShapePart(100), ShapePart(120)])
            .ToList();
        var cache = WarmedAndReloaded(parts, sources);
        var gen = new CountingGenerator();
        var proc = Processor(NewPackage, gen, cache);

        foreach (var part in parts)
        {
            proc.Process(part, sources);
        }

        gen.Calls.ShouldBe(3);
    }

    // ---- T5a: per-part cache Single Parta ----

    private static string Validity(ImportIdentity identity, Part part)
    {
        var placement = new Placement
        {
            PartId = part.Id,
            SheetId = Guid.Empty,
            Position = new Point2(0, 0),
            RotationDegrees = 0,
            Mirror = MirrorMode.None,
        };
        var partFp = TestFingerprints.Create(identity).Compute(part, [Source]).Value;
        return SinglePartFingerprint.ToolpathValidity(SinglePartFingerprint.SheetProgram(partFp, placement), part.Material, CacheKey.PipelineVersion);
    }

    [Theory]
    [MemberData(nameof(ChangedIdentities))]
    public void PerPartCache_PromjenaIdentiteta_UnosSeNeKoristi(string what)
    {
        var part = DxfPart();
        var program = new ToolpathProgram([], [], Tech, new ToolpathStatistics(0, 0, 0, 0, 0, 0));
        var cache = new PartToolpathCache(CacheKey.PipelineVersion,
            [new PartToolpathEntry(part.Id, Validity(V1, part), program, new SheetStatistics(0, 0, 0, 0, 0, 0, 1))]);

        cache.FindValid(part.Id, Validity(V1, part)).ShouldNotBeNull(); // kontrola
        cache.FindValid(part.Id, Validity(Changed(what), part)).ShouldBeNull();
    }

    // ---- Projektni (ADR-006) ključ ----

    [Fact] // uvjet 2: projekt bez DXF izvora → hash identičan formuli prije F0 (samo kanonska tehnologija)
    public void InputHash_BezIzvora_IdenticanFormuliPrijeF0_IProviderNijePotreban()
    {
        var expected = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(CacheKey.CanonicalTechnology(Tech)))).ToLowerInvariant();

        CacheKey.ComputeInputHash([], Tech, null).ShouldBe(expected);
        CacheKey.ComputeInputHash([], Tech, new ThrowingProvider()).ShouldBe(expected);
    }

    [Fact]
    public void InputHash_SIzvorima_BezProvidera_Baca()
        => Should.Throw<InvalidOperationException>(() => CacheKey.ComputeInputHash([Source], Tech, null));

    [Theory]
    [MemberData(nameof(ChangedIdentities))]
    public void InputHash_PromjenaIdentiteta_MijenjaHash(string what)
        => CacheKey.ComputeInputHash([Source], Tech, new FixedImportIdentityProvider(Changed(what)))
            .ShouldNotBe(CacheKey.ComputeInputHash([Source], Tech, new FixedImportIdentityProvider(V1)));
}
