using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Data.Project;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Data.Tests;

/// <summary>
/// ADR-035 Inc 1 (6a) — Layer-1 base-toolpath cache preživljava Save/Load (stvarni <see cref="ProjectStore"/>,
/// <c>cache/base-toolpaths.json</c>). Ključ = PartProcessingFingerprint string; vrijednost = ToolpathProgram.
/// PipelineVersion gatea CIJELI snapshot (ADR-006). Odvojeno od legacy i od Layer-2 per-part cachea.
/// </summary>
public sealed class BaseToolpathCacheRoundTripTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("inostvor_base_").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static ToolpathProgram Program()
    {
        var seq = new CutSequence(1, new Point2(0, 0),
        [
            new CutMove(new LineSeg(new Point2(0, 0), new Point2(10, 0)), MoveKind.Cut, 3000),
            new CutMove(new ArcSeg(new Point2(10, 5), 5, -Math.PI / 2, Math.PI), MoveKind.Cut, 3000),
        ]);
        return new ToolpathProgram([seq], [], TechnologySettings.Default, new ToolpathStatistics(seq.CutLength, 0, 1, 0, 0.6, 1));
    }

    private static ProjectDocument Doc() => new() { Name = "Base RT" };

    [Fact] // round-trip Layer 1 (uklj. polimorfizam luk/linija kroz JSON)
    public async Task RoundTrip_BaseCache_Ocuvan()
    {
        var snapshot = new BaseToolpathCacheSnapshot(CacheKey.PipelineVersion,
            [new BaseToolpathEntry("fp-A", Program())]);
        var path = Path.Combine(_dir, "b.ino");

        await new ProjectStore([]).SaveAsync(Doc(), path, null, null, snapshot);
        var loaded = await new ProjectStore([]).LoadAsync(path);

        loaded.BaseToolpaths.ShouldNotBeNull();
        var entry = loaded.BaseToolpaths.Entries.ShouldHaveSingleItem();
        entry.Fingerprint.ShouldBe("fp-A");
        var moves = entry.Program.Sequences.ShouldHaveSingleItem().Moves;
        moves.Count.ShouldBe(2);
        moves[1].Geometry.ShouldBeOfType<ArcSeg>().Radius.ShouldBe(5); // segment polimorfizam preživio JSON
    }

    [Fact] // PipelineVersion mismatch → cijeli snapshot odbačen (ADR-006 „nikad možda-valjan")
    public async Task PipelineVersionMismatch_SnapshotOdbacen()
    {
        var snapshot = new BaseToolpathCacheSnapshot(CacheKey.PipelineVersion + 1,
            [new BaseToolpathEntry("fp-A", Program())]);
        var path = Path.Combine(_dir, "b.ino");

        await new ProjectStore([]).SaveAsync(Doc(), path, null, null, snapshot);

        (await new ProjectStore([]).LoadAsync(path)).BaseToolpaths.ShouldBeNull();
    }
}
