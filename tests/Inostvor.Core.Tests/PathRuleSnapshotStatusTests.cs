using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-045 A-8.3.5a-dorada: <see cref="PathRuleSetApplication.CompareSnapshot"/> — odnos SNAPSHOT-a pravila u
/// tehnologiji prema izvornom rulesetu u biblioteci (ADR-031: kopija, ne živa veza). Bez provenance Id-a izvor je
/// NEDOKAZIV → <see cref="PathRuleSnapshotStatus.SourceMissing"/>, nikad lažni <c>InSync</c>.
/// </summary>
public sealed class PathRuleSnapshotStatusTests
{
    private static ConditionRuleDef Arc(double diameter, double feed) => new() { MaxArcDiameter = diameter, FeedFactor = feed };

    private static PathRuleSetEntry Library(Guid id, params ConditionRuleDef[] rules)
        => new() { Id = id, Name = "R", Rules = rules };

    private static PathRuleSet Snapshot(Guid? id, params ConditionRuleDef[] rules)
        => new() { Id = id?.ToString("D"), Name = "R", Rules = rules };

    [Fact]
    public void BezPravila_JeNoRules()
        => PathRuleSetApplication.CompareSnapshot(PathRuleSet.Empty, null)
            .ShouldBe(PathRuleSnapshotStatus.NoRules);

    [Fact]
    public void IstiIdIIstiSadrzaj_JeInSync()
    {
        var id = Guid.NewGuid();
        PathRuleSetApplication.CompareSnapshot(Snapshot(id, Arc(20, 0.6)), Library(id, Arc(20, 0.6)))
            .ShouldBe(PathRuleSnapshotStatus.InSync);
    }

    [Fact]
    public void IstiId_RazlicitSadrzaj_JeLibraryChanged()
    {
        var id = Guid.NewGuid();
        PathRuleSetApplication.CompareSnapshot(Snapshot(id, Arc(20, 0.6)), Library(id, Arc(15, 0.6)))
            .ShouldBe(PathRuleSnapshotStatus.LibraryChanged);
    }

    [Fact]
    public void IstiId_RazlicitBrojPravila_JeLibraryChanged()
    {
        var id = Guid.NewGuid();
        PathRuleSetApplication.CompareSnapshot(Snapshot(id, Arc(20, 0.6)), Library(id, Arc(20, 0.6), Arc(30, 0.8)))
            .ShouldBe(PathRuleSnapshotStatus.LibraryChanged);
    }

    [Fact]
    public void RulesetObrisanIzBiblioteke_JeSourceMissing()
        => PathRuleSetApplication.CompareSnapshot(Snapshot(Guid.NewGuid(), Arc(20, 0.6)), null)
            .ShouldBe(PathRuleSnapshotStatus.SourceMissing);

    [Fact]
    public void DrugiIdUBiblioteci_JeSourceMissing()
        => PathRuleSetApplication.CompareSnapshot(Snapshot(Guid.NewGuid(), Arc(20, 0.6)), Library(Guid.NewGuid(), Arc(20, 0.6)))
            .ShouldBe(PathRuleSnapshotStatus.SourceMissing);

    [Fact]
    public void BezProvenanceId_JeSourceMissing_CakIAkoJeSadrzajIsti()
    {
        // Ključno: bez Id-a NE MOŽEMO dokazati iz kojeg je ruleseta snapshot nastao → nikad InSync.
        PathRuleSetApplication.CompareSnapshot(Snapshot(null, Arc(20, 0.6)), Library(Guid.NewGuid(), Arc(20, 0.6)))
            .ShouldBe(PathRuleSnapshotStatus.SourceMissing);
    }

    [Fact]
    public void NeispravanId_JeSourceMissing()
        => PathRuleSetApplication.CompareSnapshot(
                new PathRuleSet { Id = "nije-guid", Rules = [Arc(20, 0.6)] }, Library(Guid.NewGuid(), Arc(20, 0.6)))
            .ShouldBe(PathRuleSnapshotStatus.SourceMissing);

    [Fact]
    public void NazivRulesetaNeUtjeceNaStatus()
    {
        // Status je o SADRŽAJU pravila (ono što mijenja rez), ne o nazivu.
        var id = Guid.NewGuid();
        var snapshot = new PathRuleSet { Id = id.ToString("D"), Name = "Staro ime", Rules = [Arc(20, 0.6)] };
        var library = new PathRuleSetEntry { Id = id, Name = "Novo ime", Rules = [Arc(20, 0.6)] };

        PathRuleSetApplication.CompareSnapshot(snapshot, library).ShouldBe(PathRuleSnapshotStatus.InSync);
    }
}
