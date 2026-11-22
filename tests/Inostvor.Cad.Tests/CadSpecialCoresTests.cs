using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

public sealed class CadSpecialCoresTests
{
    private static CadPolyline Rect(int id, double x0, double y0, double x1, double y1)
        => new(id, "0", [new CadVertex(x0, y0, 0), new CadVertex(x1, y0, 0), new CadVertex(x1, y1, 0), new CadVertex(x0, y1, 0)], true);

    private static CadLine Line(int id, double x0, double y0, double x1, double y1)
        => new(id, "0", new CadPoint(x0, y0), new CadPoint(x1, y1));

    [Fact]
    public void Groups_ClickOnMember_ExpandsWholeGroup_AndUngroupDissolves()
    {
        var g = new CadGroups();
        g.Group([1, 2, 3]).Count.ShouldBe(3);

        g.Expand([2]).OrderBy(x => x).ShouldBe([1, 2, 3]);
        g.Ungroup([1]).ShouldBe(1);
        g.Expand([2]).ShouldBe([2]);
    }

    [Fact]
    public void Groups_ObjectIsInAtMostOneGroup()
    {
        var g = new CadGroups();
        g.Group([1, 2, 3]);
        g.Group([3, 4]);

        g.Count.ShouldBe(2);
        g.Expand([3]).OrderBy(x => x).ShouldBe([3, 4]);
        g.Expand([1]).OrderBy(x => x).ShouldBe([1, 2]);
        g.UngroupAll().ShouldBe(2);
    }

    [Fact]
    public void Align_Center_MovesOthersToAnchorCenter()
    {
        var anchor = Rect(1, 0, 0, 10, 10);
        var other = Rect(2, 100, 100, 104, 104);

        var offsets = CadAlign.Offsets([anchor, other], anchor, CadAlignMode.Center);

        offsets.Count.ShouldBe(1);
        offsets[0].Dx.ShouldBe(5 - 102, 1e-9);
        offsets[0].Dy.ShouldBe(5 - 102, 1e-9);
    }

    [Fact]
    public void Align_GroupMovesAsOne()
    {
        var anchor = Rect(1, 0, 0, 10, 10);
        var a = Rect(2, 20, 0, 22, 2);
        var b = Rect(3, 30, 0, 32, 2);
        var g = new CadGroups();
        g.Group([2, 3]);

        var offsets = CadAlign.Offsets([anchor, a, b], anchor, CadAlignMode.Left, g.Snapshot());

        offsets.Count.ShouldBe(2);
        offsets.Select(o => o.Dx).Distinct().Count().ShouldBe(1);
        offsets[0].Dx.ShouldBe(-20, 1e-9);
    }

    [Fact]
    public void Align_GroupAnchor_UsesBoundsOfWholeGroup_NotClickedMember()
    {
        // Sidro je grupa {1,2}: član 1 je 0..10, član 2 je 20..30 → obuhvat grupe 0..30, središte 15.
        var a1 = Rect(1, 0, 0, 10, 10);
        var a2 = Rect(2, 20, 0, 30, 10);
        var b1 = Rect(3, 100, 0, 102, 2);
        var b2 = Rect(4, 110, 0, 112, 2); // grupa {3,4}: obuhvat 100..112, središte 106
        var g = new CadGroups();
        g.Group([1, 2]);
        g.Group([3, 4]);

        var offsets = CadAlign.Offsets([b1, b2], a1, CadAlignMode.CenterX, g.Snapshot(), [a1, a2, b1, b2]);

        offsets.Count.ShouldBe(2);
        offsets.ShouldAllBe(o => Math.Abs(o.Dx - (15 - 106)) < 1e-9);
    }

    [Fact]
    public void GroupGrips_BoxHasNinePositions_CenterAndCorners()
    {
        var box = CadGroupGrips.BoxOf([Rect(1, 0, 0, 10, 10), Rect(2, 20, 0, 30, 20)]); // 0..30 × 0..20

        CadGroupGrips.Count.ShouldBe(9);
        CadGroupGrips.Position(box, 0).ShouldBe(new CadPoint(15, 10));
        CadGroupGrips.Position(box, 1).ShouldBe(new CadPoint(0, 0));
        CadGroupGrips.Position(box, 5).ShouldBe(new CadPoint(30, 20));
        CadGroupGrips.Position(box, 8).ShouldBe(new CadPoint(0, 10));
    }

    [Fact]
    public void GroupGrips_CenterMovesWholeGroup()
    {
        var a = Rect(1, 0, 0, 10, 10);
        var b = Rect(2, 20, 0, 30, 10);
        var box = CadGroupGrips.BoxOf([a, b]);

        var moved = CadGroupGrips.Transform([a, b], box, 0, new CadPoint(115, 5)).ShouldNotBeNull();

        var after = CadGroupGrips.BoxOf(moved);
        after.MinX.ShouldBe(100, 1e-9);
        after.MaxX.ShouldBe(130, 1e-9);
        after.MinY.ShouldBe(0, 1e-9);
    }

    [Fact]
    public void GroupGrips_CornerScalesUniformlyAboutOppositeCorner()
    {
        var a = Rect(1, 0, 0, 10, 10);
        var b = Rect(2, 20, 0, 30, 10);
        var box = CadGroupGrips.BoxOf([a, b]); // 0..30 × 0..10, grip 5 = gore-desno (30,10), sidro (0,0)

        var scaled = CadGroupGrips.Transform([a, b], box, 5, new CadPoint(60, 20)).ShouldNotBeNull();

        var after = CadGroupGrips.BoxOf(scaled);
        after.MinX.ShouldBe(0, 1e-9);
        after.MinY.ShouldBe(0, 1e-9);
        after.MaxX.ShouldBe(60, 1e-9);
        after.MaxY.ShouldBe(20, 1e-9);
        CadGroupGrips.Transform([a, b], box, 5, new CadPoint(0, 0)).ShouldBeNull("razmjer nula nije valjan");
    }

    [Fact]
    public void Overkill_RemovesExactDuplicateAndMergesOverlappingLines()
    {
        var r = CadOverkill.Process([Line(1, 0, 0, 10, 0), Line(2, 10, 0, 0, 0), Line(3, 5, 0, 20, 0)]);

        r.Duplicates.ShouldBe(1);
        r.Merged.ShouldBe(1);
        r.Add.Count.ShouldBe(1);
        var l = (CadLine)r.Add[0];
        Math.Abs(l.End.X - l.Start.X).ShouldBe(20, 1e-9);
    }

    [Fact]
    public void Overkill_NothingToDo_NoChanges()
    {
        CadOverkill.Process([Line(1, 0, 0, 10, 0), Line(2, 0, 5, 10, 5)]).HasChanges.ShouldBeFalse();
    }

    [Fact]
    public void Corrector_JoinsChainWithTinyGaps_IntoClosedContour()
    {
        var r = CadCorrector.Repair(
            [Line(1, 0, 0, 10, 0), Line(2, 10.01, 0, 10, 10), Line(3, 10, 10.01, 0, 10), Line(4, 0, 10, 0, 0.01)],
            new CadCorrectorSettings(GapTolerance: 0.05));

        r.Joined.ShouldBe(4);
        r.Add.Count.ShouldBe(1);
        ((CadPolyline)r.Add[0]).Closed.ShouldBeTrue();
    }

    [Fact]
    public void Corrector_ClosesNearlyClosedPolyline()
    {
        var open = new CadPolyline(1, "0", [new CadVertex(0, 0, 0), new CadVertex(10, 0, 0), new CadVertex(10, 10, 0), new CadVertex(0, 10, 0), new CadVertex(0, 0.01, 0)], false);

        var r = CadCorrector.Repair([open]);

        r.Closed.ShouldBe(1);
        ((CadPolyline)r.Add[0]).Closed.ShouldBeTrue();
    }

    [Fact]
    public void Corrector_RemovesDegenerateLine()
    {
        var r = CadCorrector.Repair([Line(1, 3, 3, 3, 3)]);

        r.Remove.ShouldBe([1]);
        r.Degenerate.ShouldBe(1);
    }

    [Fact]
    public void Bridges_Auto_TwoBridgesSplitRingIntoTwoClosedRegions()
    {
        var outer = Rect(1, 0, 0, 100, 100);
        var hole = new CadCircle(2, "0", new CadPoint(50, 50), 20);

        var r = CadBridges.Apply([outer, hole], new CadBridgeSettings(Width: 2, Count: 2));

        r.HolesBridged.ShouldBe(1);
        r.Remove.OrderBy(x => x).ShouldBe([1, 2]);
        r.Add.Count.ShouldBe(2);
        r.Add.ShouldAllBe(p => p.Closed);

        // povrsina = kvadrat - krug - dva mosta (2 x 30 x 2)
        var area = r.Add.Sum(p => Math.Abs(CadHatchFill.Area(CadHatchFill.RingOf(p)!)));
        area.ShouldBe(10000 - (Math.PI * 400) - 120, 5);
    }

    [Fact]
    public void Bridges_Manual_OneBridgeMakesOneClosedContour()
    {
        var outer = Rect(1, 0, 0, 100, 100);
        var hole = new CadCircle(2, "0", new CadPoint(50, 50), 20);

        var r = CadBridges.BridgeAt([outer, hole], hole, new CadPoint(50, 70), 2);

        r.ShouldNotBeNull();
        r!.Remove.OrderBy(x => x).ShouldBe([1, 2]);
        r.Add.Count.ShouldBe(1);
        r.Add[0].Closed.ShouldBeTrue();
        Math.Abs(CadHatchFill.Area(CadHatchFill.RingOf(r.Add[0])!)).ShouldBe(10000 - (Math.PI * 400) - 60, 5);
    }

    [Fact]
    public void Corrector_TrimsOvershootOfFreeEnd_ButNotRealCross()
    {
        var r = CadCorrector.Repair([Line(1, 0, 5, 10.05, 5), Line(2, 10, 0, 10, 10)]);

        r.Trimmed.ShouldBe(1);
        r.Remove.ShouldBe([1]);
        var line = r.Add.OfType<CadLine>().Single();
        line.End.X.ShouldBe(10, 1e-9);

        // pravi križ: obje strane nastavljaju, prelazak je velik pa se ništa ne dira
        CadCorrector.Repair([Line(1, 0, 5, 12, 5), Line(2, 10, 0, 10, 10)]).HasChanges.ShouldBeFalse();
    }

    [Fact]
    public void Corrector_ExtendsShortLineToIntersection()
    {
        var r = CadCorrector.Repair([Line(1, 0, 5, 9.95, 5), Line(2, 10, 0, 10, 10)]);

        r.Extended.ShouldBe(1);
        r.Add.OfType<CadLine>().Single().End.X.ShouldBe(10, 1e-9);
    }

    [Fact]
    public void UndoHistory_IsPerDocument()
    {
        var a = new CadDocument("a.dxf");
        var b = new CadDocument("b.dxf");
        a.ApplyEdit([], [Line(0, 0, 0, 10, 0)], [], "crtanje");
        b.ApplyEdit([], [Line(0, 0, 0, 5, 5)], [], "crtanje");

        a.Undo();

        a.Entities.Count.ShouldBe(0);
        b.Entities.Count.ShouldBe(1);
        b.CanUndo.ShouldBeTrue();
        a.CanUndo.ShouldBeFalse();
    }

    [Fact]
    public void Overkill_RemovesShortLineLyingOnRectangleSide()
    {
        var r = CadOverkill.Process([Rect(1, 0, 0, 10, 10), Line(2, 2, 0, 4, 0)]);

        r.Remove.ShouldBe([2]);
    }
}
