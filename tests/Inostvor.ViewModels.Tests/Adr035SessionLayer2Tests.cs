using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// ADR-035 6b-2 — <see cref="ProjectSession"/> drži Layer-2 (Single Part) toolpath cache. Round-trip
/// Store → Snapshot → (novi session) Seed → FindValid; valjanost je isključivo fingerprint (Machine izvan).
/// </summary>
public sealed class Adr035SessionLayer2Tests
{
    private static PartToolpathEntry Entry(Guid partId, string fingerprint)
    {
        var seq = new CutSequence(0, new Point2(0, 0),
            [new CutMove(new LineSeg(new Point2(0, 0), new Point2(10, 0)), MoveKind.Cut, 3000)]);
        var program = new ToolpathProgram([seq], [], TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 0));
        return new PartToolpathEntry(partId, fingerprint, program, new SheetStatistics(0, 0, 0, 0, 0, 0, 0));
    }

    [Fact] // #1 — Store → Snapshot → Seed u novi session → FindValid vraća isti entry
    public void PartToolpaths_SnapshotSeed_RoundTrip_FindValid()
    {
        var session = new ProjectSession(new ProjectDocument { Name = "P" });
        var partId = Guid.NewGuid();
        session.StoreToolpath(Entry(partId, "fp-A"));

        var snapshot = session.SnapshotPartToolpaths();
        snapshot.ShouldNotBeNull();

        var reopened = new ProjectSession(new ProjectDocument { Name = "P" });
        reopened.SeedPartToolpaths(snapshot);

        reopened.FindValidToolpath(partId, "fp-A").ShouldNotBeNull();      // podudaran fingerprint → entry
        reopened.FindValidToolpath(partId, "fp-drukciji").ShouldBeNull();  // mismatch → null (ponovni izračun)
        reopened.FindValidToolpath(Guid.NewGuid(), "fp-A").ShouldBeNull(); // drugi part → null
    }

    [Fact] // prazan session → snapshot je null (ništa za spremiti)
    public void PraznaSesija_SnapshotNull()
        => new ProjectSession(new ProjectDocument { Name = "P" }).SnapshotPartToolpaths().ShouldBeNull();
}
