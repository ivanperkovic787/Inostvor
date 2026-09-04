using System.Linq;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Data.Project;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Data.Tests;

/// <summary>
/// ADR-035 Inc 1 — per-part toolpath cache preživljava Save/Load (stvarni <see cref="ProjectStore"/>).
/// Odvojen od legacy <c>cache/toolpath.json</c>; ToolpathProgram + SheetStatistics serijalizabilni
/// (SheetProgram/ISheetOperation se NE spremaju). PipelineVersion mismatch → cijeli cache odbačen.
/// </summary>
public sealed class PartToolpathCacheRoundTripTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("inostvor_pt_").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static ToolpathProgram Program()
    {
        var seq = new CutSequence(1, new Point2(0, 0),
        [
            new CutMove(new LineSeg(new Point2(0, 0), new Point2(10, 0)), MoveKind.Cut, 3000),
            new CutMove(new ArcSeg(new Point2(10, 5), 5, -Math.PI / 2, Math.PI), MoveKind.Cut, 3000),
        ]);
        var stats = new ToolpathStatistics(seq.CutLength, 0, 1, 0, 0.6, 1);
        return new ToolpathProgram([seq], [], TechnologySettings.Default, stats);
    }

    private static ProjectDocument Doc() => new() { Name = "PT round-trip" };

    [Fact] // #1 (Save/Load oblik) — valjan per-part cache preživi round-trip (uklj. polimorfizam segmenata)
    public async Task RoundTrip_PerPartCache_Ocuvan()
    {
        var partId = Guid.NewGuid();
        var cache = new PartToolpathCache(CacheKey.PipelineVersion,
            [new PartToolpathEntry(partId, "fp-abc", Program(), new SheetStatistics(10, 0, 1, 0, 0.6, 2, 1))]);
        var path = Path.Combine(_dir, "p.ino");

        await new ProjectStore([]).SaveAsync(Doc(), path, null, cache, null);
        var loaded = await new ProjectStore([]).LoadAsync(path);

        loaded.PartToolpaths.ShouldNotBeNull();
        var entry = loaded.PartToolpaths.Entries.ShouldHaveSingleItem();
        entry.PartId.ShouldBe(partId);
        entry.ValidityFingerprint.ShouldBe("fp-abc");
        entry.Statistics.PierceCount.ShouldBe(2);
        var moves = entry.Program.Sequences.ShouldHaveSingleItem().Moves;
        moves.Count.ShouldBe(2);
        moves[1].Geometry.ShouldBeOfType<ArcSeg>().Radius.ShouldBe(5); // polimorfizam segmenata preživio JSON

        loaded.PartToolpaths.FindValid(partId, "fp-abc").ShouldNotBeNull();   // stored == current → valjan
        loaded.PartToolpaths.FindValid(partId, "fp-drukciji").ShouldBeNull(); // != → ponovni izračun
    }

    [Fact] // #2 (Save/Load oblik) — PipelineVersion mismatch → cijeli cache odbačen (ADR-006 „nikad možda-valjan")
    public async Task PipelineVersionMismatch_CijeliCacheOdbacen()
    {
        var cache = new PartToolpathCache(CacheKey.PipelineVersion + 1,
            [new PartToolpathEntry(Guid.NewGuid(), "fp-abc", Program(), new SheetStatistics(10, 0, 1, 0, 0.6, 1, 1))]);
        var path = Path.Combine(_dir, "p.ino");

        await new ProjectStore([]).SaveAsync(Doc(), path, null, cache, null);

        (await new ProjectStore([]).LoadAsync(path)).PartToolpaths.ShouldBeNull();
    }

    // ---- ADR-045 A-8.3.7: PathRuleTag.Definition je ADITIVAN ----

    [Fact] // #3 — novi tag s definicijom preživi round-trip (legenda mora imati što opisati nakon reloada)
    public async Task RoundTrip_PathRuleTag_SDefinicijom_Ocuvan()
    {
        var def = new ConditionRuleDef
        {
            Kind = ContourKind.Hole,
            Shape = ContourShape.Circular,
            MaxSize = 20.0,
            FeedFactor = 0.4,
        };
        var tag = new PathRuleTag(PathRuleKind.SmallHole, 20.0, 0.4, "Male rupe") { Definition = def };
        var path = Path.Combine(_dir, "tag.ino");

        await new ProjectStore([]).SaveAsync(Doc(), path, null, CacheWith(tag), null);
        var loaded = await new ProjectStore([]).LoadAsync(path);

        var restored = loaded.PartToolpaths!.Entries[0].Program.Sequences[0].Moves[0].Rule;
        restored.ShouldNotBeNull();
        restored!.Definition.ShouldBe(def);
        restored.RuleSetName.ShouldBe("Male rupe");
    }

    /// <summary>
    /// GRANICA koju ne smijemo pretpostaviti: projekt spremljen PRIJE uvođenja `Definition` nema to polje u JSON-u.
    /// Mora se učitati bez greške, s `Definition == null`, i legenda tada pada na legacy formatiranje.
    /// Simulira se stvarnim brisanjem polja iz zapisanog JSON-a (ne konstruiranjem objekta u memoriji).
    /// </summary>
    [Fact] // #4
    public async Task LegacyJson_BezDefinition_UcitavaSe_ISlaviNull()
    {
        var tag = new PathRuleTag(PathRuleKind.SmallCircle, 5.0, 0.6, "Stari")
        {
            Definition = new ConditionRuleDef { MaxArcDiameter = 5.0, FeedFactor = 0.6 },
        };
        var path = Path.Combine(_dir, "legacy.ino");
        await new ProjectStore([]).SaveAsync(Doc(), path, null, CacheWith(tag), null);

        StripDefinitionFromArchive(path);

        var loaded = await new ProjectStore([]).LoadAsync(path);

        var restored = loaded.PartToolpaths!.Entries[0].Program.Sequences[0].Moves[0].Rule;
        restored.ShouldNotBeNull();
        restored!.Definition.ShouldBeNull(); // polja nema u JSON-u → null, bez iznimke
        restored.Kind.ShouldBe(PathRuleKind.SmallCircle); // legacy polja i dalje nose podatak
        restored.Threshold.ShouldBe(5.0);
    }

    private static PartToolpathCache CacheWith(PathRuleTag tag)
    {
        var move = new CutMove(new LineSeg(new Point2(0, 0), new Point2(10, 0)), MoveKind.Cut, 3000) { Rule = tag };
        var seq = new CutSequence(1, new Point2(0, 0), [move]);
        var program = new ToolpathProgram(
            [seq], [], TechnologySettings.Default, new ToolpathStatistics(seq.CutLength, 0, 1, 0, 0.6, 1));

        return new PartToolpathCache(CacheKey.PipelineVersion,
            [new PartToolpathEntry(Guid.NewGuid(), "fp", program, new SheetStatistics(10, 0, 1, 0, 0.6, 1, 1))]);
    }

    /// <summary>Ukloni svojstvo „Definition" iz svih zapisa cachea unutar .ino arhive (simulacija starog formata).</summary>
    private static void StripDefinitionFromArchive(string path)
    {
        using var archive = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Update);
        var entry = archive.Entries.Single(e => e.FullName.Contains("part-toolpaths", StringComparison.Ordinal));

        string json;
        using (var reader = new StreamReader(entry.Open()))
        {
            json = reader.ReadToEnd();
        }

        var node = System.Text.Json.Nodes.JsonNode.Parse(json)!;
        RemoveDefinition(node);

        var name = entry.FullName;
        entry.Delete();
        var replacement = archive.CreateEntry(name);
        using var writer = new StreamWriter(replacement.Open());
        writer.Write(node.ToJsonString());
    }

    private static void RemoveDefinition(System.Text.Json.Nodes.JsonNode node)
    {
        switch (node)
        {
            case System.Text.Json.Nodes.JsonObject obj:
                obj.Remove("Definition");
                obj.Remove("definition");
                foreach (var child in obj.Select(p => p.Value).Where(v => v is not null).ToList())
                {
                    RemoveDefinition(child!);
                }

                break;

            case System.Text.Json.Nodes.JsonArray array:
                foreach (var child in array.Where(v => v is not null).ToList())
                {
                    RemoveDefinition(child!);
                }

                break;
        }
    }
}
