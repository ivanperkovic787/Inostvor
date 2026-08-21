using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-035 Inc 1 (6a) — Snapshot/Seed most perzistencije Layer-1 cachea (bez diska).
/// Snapshot stampa <see cref="CacheKey.PipelineVersion"/>; Seed vraća unose u svjež cache.
/// </summary>
public sealed class Adr035BaseToolpathSnapshotTests
{
    private static ToolpathProgram Program(int stat)
    {
        var seq = new CutSequence(1, new Point2(0, 0),
            [new CutMove(new LineSeg(new Point2(0, 0), new Point2(10, 0)), MoveKind.Cut, 3000)]);
        return new ToolpathProgram([seq], [], TechnologySettings.Default, new ToolpathStatistics(stat, 0, 0, 0, 0, stat));
    }

    [Fact] // Store → Snapshot → Seed u svjež cache → TryGet hit s istim unosima
    public void SnapshotSeed_RoundTrip_VracaUnose()
    {
        var src = new InMemoryBaseToolpathCache();
        var keyA = new PartProcessingFingerprint("fp-A");
        var keyB = new PartProcessingFingerprint("fp-B");
        src.Store(keyA, Program(1));
        src.Store(keyB, Program(2));

        var snapshot = src.Snapshot();
        snapshot.PipelineVersion.ShouldBe(CacheKey.PipelineVersion);
        snapshot.Entries.Count.ShouldBe(2);

        var dst = new InMemoryBaseToolpathCache();
        dst.Seed(snapshot);

        dst.TryGet(keyA, out var a).ShouldBeTrue();
        a!.Statistics.PierceCount.ShouldBe(1);
        dst.TryGet(keyB, out var b).ShouldBeTrue();
        b!.Statistics.PierceCount.ShouldBe(2);
    }

    [Fact] // prazan cache → prazan snapshot (uz aktualni PipelineVersion)
    public void PrazanCache_PrazanSnapshot()
    {
        var snapshot = new InMemoryBaseToolpathCache().Snapshot();

        snapshot.Entries.ShouldBeEmpty();
        snapshot.PipelineVersion.ShouldBe(CacheKey.PipelineVersion);
    }
}
