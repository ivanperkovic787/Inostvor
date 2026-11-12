using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

public sealed class CadPartSplitterTests
{
    private static CadPolyline Rect(int id, double x0, double y0, double x1, double y1)
        => new(id, "0", [new CadVertex(x0, y0, 0), new CadVertex(x1, y0, 0), new CadVertex(x1, y1, 0), new CadVertex(x0, y1, 0)], true);

    [Fact]
    public void TwoSeparateShapes_GiveTwoParts_LeftToRight()
    {
        var split = CadPartSplitter.Split([Rect(1, 20, 0, 30, 10), Rect(2, 0, 0, 10, 10)]);

        split.Parts.Count.ShouldBe(2);
        split.Parts[0].Bounds.MinX.ShouldBe(0, 1e-9);
        split.Parts[1].Bounds.MinX.ShouldBe(20, 1e-9);
        split.Parts.ShouldAllBe(p => p.Holes.Count == 0);
    }

    [Fact]
    public void ContourInsideContour_IsHoleOfThatPart()
    {
        var outer = Rect(1, 0, 0, 100, 100);
        var hole = new CadCircle(2, "0", new CadPoint(50, 50), 10);

        var split = CadPartSplitter.Split([hole, outer]);

        split.Parts.Count.ShouldBe(1);
        split.Parts[0].Outer.Id.ShouldBe(1);
        split.Parts[0].Holes.Select(h => h.Id).ShouldBe([2]);
    }

    [Fact]
    public void IslandInsideHole_IsNewPartNotHole()
    {
        var outer = Rect(1, 0, 0, 100, 100);
        var hole = Rect(2, 10, 10, 90, 90);
        var island = Rect(3, 40, 40, 60, 60);

        var split = CadPartSplitter.Split([outer, hole, island]);

        split.Parts.Count.ShouldBe(2);
        var big = split.Parts.Single(p => p.Outer.Id == 1);
        big.Holes.Select(h => h.Id).ShouldBe([2]);
        split.Parts.Single(p => p.Outer.Id == 3).Holes.ShouldBeEmpty();
    }

    [Fact]
    public void OpenLinesFormingClosedLoop_BecomeOnePart()
    {
        var lines = new CadEntity[]
        {
            new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(10, 0)),
            new CadLine(2, "0", new CadPoint(10, 0), new CadPoint(10, 10)),
            new CadLine(3, "0", new CadPoint(10, 10), new CadPoint(0, 10)),
            new CadLine(4, "0", new CadPoint(0, 10), new CadPoint(0, 0)),
        };

        var split = CadPartSplitter.Split(lines);

        split.Parts.Count.ShouldBe(1);
        split.SkippedOpen.ShouldBe(0);
        split.Parts[0].Bounds.Width.ShouldBe(10, 1e-9);
    }

    [Fact]
    public void OpenChainThatDoesNotClose_IsSkipped()
    {
        var split = CadPartSplitter.Split(
        [
            new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(10, 0)),
            new CadLine(2, "0", new CadPoint(10, 0), new CadPoint(10, 10)),
            Rect(3, 50, 50, 60, 60),
        ]);

        split.Parts.Count.ShouldBe(1);
        split.SkippedOpen.ShouldBe(2);
    }

    [Fact]
    public void RowsAreOrderedTopToBottom_ThenLeftToRight()
    {
        var split = CadPartSplitter.Split(
        [
            Rect(1, 30, 0, 40, 10),
            Rect(2, 0, 0, 10, 10),
            Rect(3, 15, 50, 25, 60),
        ]);

        split.Parts.Select(p => p.Outer.Id).ShouldBe([3, 2, 1]);
    }

    [Fact]
    public void ExactDuplicateContour_IsKeptOnce()
    {
        var split = CadPartSplitter.Split([Rect(1, 0, 0, 10, 10), Rect(2, 0, 0, 10, 10)]);

        split.Parts.Count.ShouldBe(1);
        split.SkippedDuplicates.ShouldBe(1);
    }

    [Fact]
    public void SeparateButIdenticalShapes_ElsewhereAreAllKept()
    {
        // Dva slova "L" na različitim mjestima nisu duplikati.
        var split = CadPartSplitter.Split([Rect(1, 0, 0, 10, 10), Rect(2, 20, 0, 30, 10)]);

        split.Parts.Count.ShouldBe(2);
        split.SkippedDuplicates.ShouldBe(0);
    }

    [Fact]
    public void LetterWithHole_RoundShape_Works()
    {
        var o = new CadCircle(1, "0", new CadPoint(0, 0), 10);
        var inner = new CadCircle(2, "0", new CadPoint(0, 0), 5);

        var split = CadPartSplitter.Split([o, inner]);

        split.Parts.Count.ShouldBe(1);
        split.Parts[0].Entities.Count().ShouldBe(2);
        split.Parts[0].Bounds.Width.ShouldBe(20, 1e-6);
    }
}
