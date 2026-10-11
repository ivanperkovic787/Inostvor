using System.IO.Compression;
using System.Text.Json;
using Inostvor.Core.Model.Project;
using Inostvor.Data.Project;
using Shouldly;
using Xunit;

namespace Inostvor.Data.Tests;

/// <summary>
/// G1 (identitet izvora po Id-u, P5), G2 (radno spremište sesije) i G3 (podrijetlo) na razini <c>.ino</c> formata.
/// </summary>
public sealed class GeometryIdentityTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("inostvor_g1_").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string subDir, string name, string content)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_dir, subDir)).FullName;
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static ProjectDxfSource Source(string path)
        => ProjectDxfSource.Create(Path.GetFileName(path), path, CacheKey.HashFile(path));

    private static ProjectDocument DocumentWith(params ProjectDxfSource[] sources) => new()
    {
        Name = "G1",
        DxfSources = sources,
        Parts = sources.Select(s => new Part { Name = s.FileName, Source = PartSource.FromDxf(s.Id) }).ToList(),
    };

    // ---------------------------------------------------------------- G1

    [Fact]
    public async Task G1_DvaIzvoraIstogImena_RazlicitSadrzaj_PreziviSpremiUcitaj()
    {
        var a = Source(Write("a", "Ploca.dxf", "SADRZAJ-A"));
        var b = Source(Write("b", "Ploca.dxf", "SADRZAJ-B"));
        var path = Path.Combine(_dir, "g1.ino");
        var store = new ProjectStore([]);

        await store.SaveAsync(DocumentWith(a, b), path);
        var loaded = (await store.LoadAsync(path)).Document;

        File.ReadAllText(loaded.DxfSources.Single(s => s.Id == a.Id).SourcePath).ShouldBe("SADRZAJ-A");
        File.ReadAllText(loaded.DxfSources.Single(s => s.Id == b.Id).SourcePath).ShouldBe("SADRZAJ-B");
        loaded.DxfSources.Single(s => s.Id == a.Id).Sha256.ShouldBe(a.Sha256);
        loaded.DxfSources.Single(s => s.Id == b.Id).Sha256.ShouldBe(b.Sha256);
    }

    [Fact]
    public async Task G1_Spremanje_UnosPoIduIzvora()
    {
        var a = Source(Write("a", "Ploca.dxf", "SADRZAJ-A"));
        var path = Path.Combine(_dir, "g1-unos.ino");

        await new ProjectStore([]).SaveAsync(DocumentWith(a), path);

        using var zip = ZipFile.OpenRead(path);
        zip.GetEntry("dxf/" + a.Id.ToString("N") + "/Ploca.dxf").ShouldNotBeNull();
        zip.GetEntry("dxf/Ploca.dxf").ShouldBeNull();
    }

    [Fact]
    public async Task G1_StariFormat_DvaUnosaIstogImena_SvakiIzvorDobivaSvojSadrzaj()
    {
        // Stari Inostvor je pisao dxf/<ime>; ZipArchive je dopuštao dva unosa istog imena. Raspakiranje s
        // overwrite davalo je obama izvorima ISTI sadržaj — sada se unosi troše redom kojim su zapisani.
        var a = ProjectDxfSource.Create("Ploca.dxf", "dxf/Ploca.dxf", "sha-a");
        var b = ProjectDxfSource.Create("Ploca.dxf", "dxf/Ploca.dxf", "sha-b");
        var path = WriteLegacyProject(DocumentWith(a, b), ("dxf/Ploca.dxf", "SADRZAJ-A"), ("dxf/Ploca.dxf", "SADRZAJ-B"));

        var loaded = (await new ProjectStore([]).LoadAsync(path)).Document;

        File.ReadAllText(loaded.DxfSources.Single(s => s.Id == a.Id).SourcePath).ShouldBe("SADRZAJ-A");
        File.ReadAllText(loaded.DxfSources.Single(s => s.Id == b.Id).SourcePath).ShouldBe("SADRZAJ-B");
    }

    [Fact]
    public async Task G1_StariFormat_JedanUnos_OtvaraSe_IPonovnoSpremaPoIdu()
    {
        var a = ProjectDxfSource.Create("Stari.dxf", "dxf/Stari.dxf", "sha-a");
        var legacy = WriteLegacyProject(DocumentWith(a), ("dxf/Stari.dxf", "STARI SADRZAJ"));
        var store = new ProjectStore([]);

        var loaded = (await store.LoadAsync(legacy)).Document;
        File.ReadAllText(loaded.DxfSources.ShouldHaveSingleItem().SourcePath).ShouldBe("STARI SADRZAJ");

        var resaved = Path.Combine(_dir, "ponovno.ino");
        await store.SaveAsync(loaded, resaved);
        var reloaded = (await store.LoadAsync(resaved)).Document;
        File.ReadAllText(reloaded.DxfSources.ShouldHaveSingleItem().SourcePath).ShouldBe("STARI SADRZAJ");
    }

    private string WriteLegacyProject(ProjectDocument document, params (string Entry, string Content)[] entries)
    {
        var path = Path.Combine(_dir, "stari_" + Guid.NewGuid().ToString("N")[..6] + ".ino");
        using var stream = File.Create(path);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        using (var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
        {
            writer.Write("{\n  \"formatVersion\": 3\n}\n");
        }

        foreach (var (entry, content) in entries)
        {
            using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
            writer.Write(content);
        }

        using (var writer = new StreamWriter(zip.CreateEntry("project.json").Open()))
        {
            writer.Write(JsonSerializer.Serialize(document, ProjectJson.Options));
        }

        return path;
    }

    // ---------------------------------------------------------------- G2

    [Fact]
    public void G2_RadnoSpremiste_SvakaKopijaJedinstvena_IzvorSeNeDira()
    {
        var original = Write("izvor", "Nosac.dxf", "VERZIJA-1");
        using var store = new DxfWorkingCopyStore(Path.Combine(_dir, "radno"));

        var first = store.CopyIn(original);
        var second = store.CopyIn(original);
        File.WriteAllText(original, "IZMIJENJENO");

        first.ShouldNotBe(second);
        Path.GetFileName(first).ShouldBe("Nosac.dxf");
        File.ReadAllText(first).ShouldBe("VERZIJA-1");
        File.ReadAllText(second).ShouldBe("VERZIJA-1");
    }

    [Fact]
    public async Task G2_Ucitavanje_RaspakiravaURadnoSpremisteSesije()
    {
        var a = Source(Write("a", "Ploca.dxf", "SADRZAJ-A"));
        var path = Path.Combine(_dir, "g2.ino");
        using var workingCopies = new DxfWorkingCopyStore(Path.Combine(_dir, "radno"));
        var store = new ProjectStore([], workingCopies);

        await store.SaveAsync(DocumentWith(a), path);
        var loaded = (await store.LoadAsync(path)).Document;

        loaded.DxfSources.ShouldHaveSingleItem().SourcePath.ShouldStartWith(workingCopies.Root);
    }

    [Fact]
    public void G2_CiscenjeStarihDirektorija_PreskaceZivuSesiju_BriseNapustene()
    {
        var root = Path.Combine(_dir, "projects");
        using var live = new DxfWorkingCopyStore(root);
        live.CopyIn(Write("izvor", "Nosac.dxf", "ZIVO"));
        var abandoned = Directory.CreateDirectory(Path.Combine(root, "stari_projekt_1234")).FullName;
        File.WriteAllText(Path.Combine(abandoned, "x.dxf"), "STARO");

        var old = DateTime.UtcNow.AddDays(-3);
        Directory.SetLastWriteTimeUtc(live.Root, old);
        Directory.SetLastWriteTimeUtc(abandoned, old);

        ProjectStore.CleanupStaleExtractions(root);

        Directory.Exists(live.Root).ShouldBeTrue();   // brava zauzeta → kopije sesije ostaju
        Directory.Exists(abandoned).ShouldBeFalse();  // bez brave i staro → obrisano kao i prije
    }

    // ---------------------------------------------------------------- G3

    [Fact]
    public async Task G3_PodrijetloPreziviSpremiUcitaj()
    {
        var a = Source(Write("a", "Nosac.dxf", "SADRZAJ"));
        var recordedAt = new DateTime(2026, 10, 11, 8, 30, 0, DateTimeKind.Utc);
        var provenance = new GeometryProvenance
        {
            OriginalPath = @"D:\Crteži\Nosac.dxf",
            Format = "DXF",
            Sha256 = a.Sha256,
            RecordedAtUtc = recordedAt,
        };
        var document = DocumentWith(a) with
        {
            Parts = [new Part { Name = "Nosac", Source = PartSource.FromDxf(a.Id), Provenance = provenance }],
        };
        var path = Path.Combine(_dir, "g3.ino");
        var store = new ProjectStore([]);

        await store.SaveAsync(document, path);
        var loaded = (await store.LoadAsync(path)).Document;

        loaded.Parts.ShouldHaveSingleItem().Provenance.ShouldBe(provenance);
    }

    [Fact]
    public async Task G3_StariProjektBezPodrijetla_UcitavaSeKaoNepoznat()
    {
        var a = ProjectDxfSource.Create("Stari.dxf", "dxf/Stari.dxf", "sha-a");
        var legacy = WriteLegacyProject(DocumentWith(a), ("dxf/Stari.dxf", "STARO"));

        var loaded = (await new ProjectStore([]).LoadAsync(legacy)).Document;

        loaded.Parts.ShouldHaveSingleItem().Provenance.ShouldBeNull();
    }
}
