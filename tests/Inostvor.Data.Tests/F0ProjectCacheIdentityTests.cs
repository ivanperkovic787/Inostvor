using System.Security.Cryptography;
using System.Text;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Data.Project;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Data.Tests;

/// <summary>
/// F0 (ADR-047 §5.4, plan F0 §4 T5b/T7): projektni (ADR-006) cache nosi identitet importera. Drukčiji identitet ili
/// njegov izostanak → cache se pri učitavanju ODBACUJE (ne koristi). Projekt bez DXF izvora se ne mijenja. Stari
/// .ino se otvara bez gubitka izvora, tehnologije i dijelova.
/// </summary>
public sealed class F0ProjectCacheIdentityTests : IDisposable
{
    private static readonly ImportIdentity A = new("DXF", "netDxf", 1, "3.0.1");
    private static readonly ImportIdentity NewPackage = new("DXF", "netDxf", 1, "3.0.2"); // isti RulesVersion
    private static readonly ImportIdentity NewRules = new("DXF", "netDxf", 2, "3.0.1");

    private readonly string _dir = Directory.CreateTempSubdirectory("inostvor_f0_").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static ProjectStore Store(ImportIdentity? identity)
        => new([], importIdentities: identity is null ? null : new FixedImportIdentityProvider(identity));

    private static ToolpathProgram Program()
    {
        var seq = new CutSequence(1, new Point2(0, 0),
            [new CutMove(new LineSeg(new Point2(0, 0), new Point2(10, 0)), MoveKind.Cut, 3000)]);
        return new ToolpathProgram([seq], [], TechnologySettings.Default, new ToolpathStatistics(seq.CutLength, 0, 1, 0, 0.6, 1));
    }

    private ProjectDocument DxfDocument()
    {
        var path = Path.Combine(_dir, "a.dxf");
        File.WriteAllText(path, "SADRZAJ");
        var source = ProjectDxfSource.Create("a.dxf", path, CacheKey.HashFile(path));
        return new ProjectDocument
        {
            Name = "F0",
            DxfSources = [source],
            Parts =
            [
                new Part
                {
                    Name = "D",
                    Source = PartSource.FromDxf(source.Id),
                    ThicknessMm = 2.0,
                    DeviationAcknowledgedFingerprint = "stara-potvrda",
                },
                new Part
                {
                    Name = "S",
                    Source = PartSource.FromShape("ring", new Dictionary<string, double> { ["d"] = 100.0 }),
                    ThicknessMm = 2.0,
                },
            ],
        };
    }

    private async Task<string> SaveWithCache(ProjectDocument doc, ImportIdentity identity)
    {
        var cache = new ToolpathCache(
            CacheKey.ComputeInputHash(doc.DxfSources, doc.Technology, new FixedImportIdentityProvider(identity)),
            CacheKey.PipelineVersion, Program());
        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".ino");
        await Store(identity).SaveAsync(doc, path, cache);
        return path;
    }

    [Fact] // kontrola: isti identitet → cache prihvaćen
    public async Task IstiIdentitet_CachePrihvacen()
        => (await Store(A).LoadAsync(await SaveWithCache(DxfDocument(), A))).Cache.ShouldNotBeNull();

    [Fact] // promjena paketa uz ISTI RulesVersion → odbačen
    public async Task NoviPaket_IstaPravila_CacheOdbacen()
        => (await Store(NewPackage).LoadAsync(await SaveWithCache(DxfDocument(), A))).Cache.ShouldBeNull();

    [Fact]
    public async Task NovaPravila_CacheOdbacen()
        => (await Store(NewRules).LoadAsync(await SaveWithCache(DxfDocument(), A))).Cache.ShouldBeNull();

    // R3 P-C (§12.16a C): stvarne verzije pravila DXF uvoza prije i poslije P-C (r4 → r5; par verzija provjerava
    // ArchitectureTests.Verzija_ParFiksiran). Cache iz jedne verzije nikad nije rezultat druge; projekt i izvori netaknuti.
    private static readonly ImportIdentity R4 = new("DXF", "netDxf", 4, "3.0.1");
    private static readonly ImportIdentity R5 = new("DXF", "netDxf", 5, "3.0.1");

    [Theory]
    [InlineData(4, 5)]
    [InlineData(5, 4)]
    public async Task R3PC_CacheJedneVerzijePravila_NijeRezultatDruge(int saved, int loaded)
    {
        var doc = DxfDocument();
        var result = await Store(loaded == 4 ? R4 : R5).LoadAsync(await SaveWithCache(doc, saved == 4 ? R4 : R5));

        result.Cache.ShouldBeNull();
        result.Document.DxfSources.Count.ShouldBe(1);
        result.Document.DxfSources[0].Sha256.ShouldBe(doc.DxfSources[0].Sha256);
        result.Document.Parts.Count.ShouldBe(2);
    }

    [Fact] // kontrola: ista verzija (r5) → cache prihvaćen
    public async Task R3PC_IstaVerzijaPravila_CachePrihvacen()
        => (await Store(R5).LoadAsync(await SaveWithCache(DxfDocument(), R5))).Cache.ShouldNotBeNull();

    [Fact] // bez identiteta ključ se ne može provjeriti → nikad prihvatiti
    public async Task BezProvidera_DxfProjekt_CacheOdbacen()
        => (await Store(null).LoadAsync(await SaveWithCache(DxfDocument(), A))).Cache.ShouldBeNull();

    [Fact] // uvjet 2: projekt bez DXF izvora — ključ isti kao prije F0, provider nije potreban
    public async Task BezDxfIzvora_CachePrihvacenIBezProvidera()
    {
        var doc = new ProjectDocument { Name = "Samo oblici" };
        var cache = new ToolpathCache(CacheKey.ComputeInputHash([], doc.Technology, null), CacheKey.PipelineVersion, Program());
        var path = Path.Combine(_dir, "oblici.ino");
        await Store(null).SaveAsync(doc, path, cache);

        (await Store(null).LoadAsync(path)).Cache.ShouldNotBeNull();
        (await Store(A).LoadAsync(path)).Cache.ShouldNotBeNull();
    }

    /// <summary>
    /// T7: .ino spremljen prije F0 — ključ projektnog cachea po STAROJ formuli (bez identiteta). Otvara se bez greške;
    /// izvori, tehnologija, dijelovi i spremljena G7 potvrda netaknuti; projektni cache odbačen; spremljeni base cache
    /// učitan (PipelineVersion isti) pa unos oblika i dalje pogađa, a CAD unos pod starim otiskom ne.
    /// </summary>
    [Fact]
    public async Task StariIno_OtvaraSeBezGubitka_CadCacheOdbacen_OblikZadrzan()
    {
        var doc = DxfDocument();
        var source = doc.DxfSources[0];
        var preF0Key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            source.FileName + "|" + source.Sha256 + "\n" + CacheKey.CanonicalTechnology(doc.Technology)))).ToLowerInvariant();
        var shapeFp = TestFingerprints.Create(A).Compute(doc.Parts[1], doc.DxfSources).Value;
        var oldCadFp = "otisak-cad-prije-f0";
        var baseSnapshot = new BaseToolpathCacheSnapshot(CacheKey.PipelineVersion,
            [new BaseToolpathEntry(shapeFp, Program()), new BaseToolpathEntry(oldCadFp, Program())]);
        var path = Path.Combine(_dir, "stari.ino");
        await Store(A).SaveAsync(doc, path, new ToolpathCache(preF0Key, CacheKey.PipelineVersion, Program()), baseToolpaths: baseSnapshot);

        var loaded = await Store(A).LoadAsync(path);

        loaded.Cache.ShouldBeNull();
        loaded.Document.DxfSources.ShouldHaveSingleItem().Sha256.ShouldBe(source.Sha256);
        CacheKey.CanonicalTechnology(loaded.Document.Technology).ShouldBe(CacheKey.CanonicalTechnology(doc.Technology));
        loaded.Document.Parts.Count.ShouldBe(2);
        loaded.Document.Parts[0].Id.ShouldBe(doc.Parts[0].Id);
        loaded.Document.Parts[0].DeviationAcknowledgedFingerprint.ShouldBe("stara-potvrda"); // nije migrirana, samo ne vrijedi

        var reloaded = new Inostvor.Core.Services.InMemoryBaseToolpathCache();
        loaded.BaseToolpaths.ShouldNotBeNull();
        reloaded.Seed(loaded.BaseToolpaths);
        var fingerprints = TestFingerprints.Create(A);
        reloaded.TryGet(fingerprints.Compute(loaded.Document.Parts[1], loaded.Document.DxfSources), out _).ShouldBeTrue();
        reloaded.TryGet(fingerprints.Compute(loaded.Document.Parts[0], loaded.Document.DxfSources), out _).ShouldBeFalse();
    }
}
