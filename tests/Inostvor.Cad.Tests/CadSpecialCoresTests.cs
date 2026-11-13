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
    public void VectorDoctor_JoinsChainWithTinyGaps_IntoClosedContour()
    {
        var r = CadVectorDoctor.Repair(
            [Line(1, 0, 0, 10, 0), Line(2, 10.01, 0, 10, 10), Line(3, 10, 10.01, 0, 10), Line(4, 0, 10, 0, 0.01)],
            new CadVectorDoctorSettings(GapTolerance: 0.05));

        r.Joined.ShouldBe(4);
        r.Add.Count.ShouldBe(1);
        ((CadPolyline)r.Add[0]).Closed.ShouldBeTrue();
    }

    [Fact]
    public void VectorDoctor_ClosesNearlyClosedPolyline()
    {
        var open = new CadPolyline(1, "0", [new CadVertex(0, 0, 0), new CadVertex(10, 0, 0), new CadVertex(10, 10, 0), new CadVertex(0, 10, 0), new CadVertex(0, 0.01, 0)], false);

        var r = CadVectorDoctor.Repair([open]);

        r.Closed.ShouldBe(1);
        ((CadPolyline)r.Add[0]).Closed.ShouldBeTrue();
    }

    [Fact]
    public void VectorDoctor_RemovesDegenerateLine()
    {
        var r = CadVectorDoctor.Repair([Line(1, 3, 3, 3, 3)]);

        r.Remove.ShouldBe([1]);
        r.Degenerate.ShouldBe(1);
    }

    [Fact]
    public void Bridges_Auto_CutsHoleIntoPiecesWithGaps()
    {
        var outer = Rect(1, 0, 0, 100, 100);
        var hole = new CadCircle(2, "0", new CadPoint(50, 50), 20);

        var r = CadBridges.Apply([outer, hole], new CadBridgeSettings(Width: 2, Count: 2));

        r.HolesBridged.ShouldBe(1);
        r.Remove.ShouldBe([2]);
        r.Add.Count.ShouldBe(2);
        r.Add.ShouldAllBe(p => !p.Closed);
        var total = 2 * Math.PI * 20;
        r.Add.Sum(p => PolyLength(p)).ShouldBe(total - 4, 0.05);
    }

    [Fact]
    public void Bridges_ManualCut_ClosedContourBecomesOneOpenPiece()
    {
        var pieces = CadBridges.CutAt(Rect(1, 0, 0, 10, 10), new CadPoint(5, 0), 2);

        pieces.ShouldNotBeNull();
        pieces!.Count.ShouldBe(1);
        pieces[0].Closed.ShouldBeFalse();
        PolyLength(pieces[0]).ShouldBe(38, 1e-6);
    }

    private static double PolyLength(CadPolyline p)
    {
        var sum = 0.0;
        for (var i = 0; i + 1 < p.Vertices.Count; i++)
        {
            var a = p.Vertices[i];
            var b = p.Vertices[i + 1];
            var chord = Math.Sqrt(((b.X - a.X) * (b.X - a.X)) + ((b.Y - a.Y) * (b.Y - a.Y)));
            if (Math.Abs(a.Bulge) < 1e-12)
            {
                sum += chord;
            }
            else
            {
                var theta = 4 * Math.Atan(a.Bulge);
                sum += chord / (2 * Math.Abs(Math.Sin(theta / 2))) * Math.Abs(theta);
            }
        }

        return sum;
    }
}
