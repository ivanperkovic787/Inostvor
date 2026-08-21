using Inostvor.Core.Abstractions;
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
}
