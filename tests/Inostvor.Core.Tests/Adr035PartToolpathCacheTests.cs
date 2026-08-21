using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-035 Inc 1 — per-part cache valjanost (<see cref="PartToolpathCache.FindValid"/>): jedino mjesto
/// per-part odluke „stored fingerprint == trenutni → VALID, inače ponovni izračun". Store je „glup".
/// </summary>
public sealed class Adr035PartToolpathCacheTests
{
    private static ToolpathProgram Program()
    {
        var seq = new CutSequence(1, new Point2(0, 0),
        [
            new CutMove(new LineSeg(new Point2(0, 0), new Point2(10, 0)), MoveKind.Cut, 3000),
        ]);
        var stats = new ToolpathStatistics(seq.CutLength, 0, 1, 0, 0.6, 1);
        return new ToolpathProgram([seq], [], TechnologySettings.Default, stats);
    }

    private static PartToolpathCache Cache(Guid partId, string fingerprint)
        => new(CacheKey.PipelineVersion,
            [new PartToolpathEntry(partId, fingerprint, Program(), new SheetStatistics(10, 0, 1, 0, 0.6, 1, 1))]);

    [Fact] // stored == current → VALID (postojeći toolpath se koristi, Ready smije ostati)
    public void FindValid_PodudaranFingerprint_VracaUnos()
    {
        var id = Guid.NewGuid();

        Cache(id, "fp-abc").FindValid(id, "fp-abc").ShouldNotBeNull();
    }

    [Fact] // stored != current → null → „Potrebno ponovno izračunati"
    public void FindValid_RazlicitFingerprint_Null()
    {
        var id = Guid.NewGuid();

        Cache(id, "fp-abc").FindValid(id, "fp-drukciji").ShouldBeNull();
    }

    [Fact] // unos pripada drugom Partu → null (ne posuđuje se tuđi toolpath)
    public void FindValid_DrugiPart_Null()
    {
        Cache(Guid.NewGuid(), "fp-abc").FindValid(Guid.NewGuid(), "fp-abc").ShouldBeNull();
    }
}
