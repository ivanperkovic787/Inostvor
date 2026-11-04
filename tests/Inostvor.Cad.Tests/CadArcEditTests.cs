using Inostvor.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>OFFSET i EXTEND za polilinije s lukovima, EXTEND i FILLET za elipse.</summary>
public sealed class CadArcEditTests
{
    private static CadPolyline DShape() => new(
        0,
        "0",
        [new CadVertex(0, 0, 0), new CadVertex(10, 0, 1), new CadVertex(10, 10, 0), new CadVertex(0, 10, 0)],
        false);

    [Fact]
    public void Offset_PolilinijaSLukom_VanjskaStrana_MijenjaPolumjerLuka()
    {
        var result = CadOffset.TryOffset(DShape(), new CadPoint(20, 5), 1, out var reason).ShouldBeOfType<CadPolyline>(reason);

        result.Vertices.Count.ShouldBe(4);
        result.Vertices[0].Y.ShouldBe(-1, 1e-6);
        result.Vertices[1].X.ShouldBe(10, 1e-6);
        result.Vertices[1].Y.ShouldBe(-1, 1e-6);
        result.Vertices[1].Bulge.ShouldBe(1, 1e-6);
        result.Vertices[2].X.ShouldBe(10, 1e-6);
        result.Vertices[2].Y.ShouldBe(11, 1e-6);
        result.Vertices[3].Y.ShouldBe(11, 1e-6);
    }

    [Fact]
    public void Offset_PolilinijaSLukom_PrevelikOdmakUnutra_Odbija()
    {
        var result = CadOffset.TryOffset(DShape(), new CadPoint(12, 5), 6, out var reason);

        result.ShouldBeNull();
        reason.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public void Extend_PolilinijaSLukom_ProduzujeKrajnjiLukDoRuba()
    {
        var doc = new CadDocument();
        var arcPolyline = new CadPolyline(0, "0", [new CadVertex(10, 0, Math.Tan(Math.PI / 8)), new CadVertex(0, 10, 0)], false);
        doc.Add(arcPolyline);
        doc.Add(new CadLine(0, "0", new CadPoint(-5, -20), new CadPoint(-5, 20)));
        var target = doc.Entities.OfType<CadPolyline>().Single();

        var result = CadTrim.Extend(doc, target, new CadPoint(0, 10));

        result.Success.ShouldBeTrue(result.Failure);
        var extended = result.Pieces.ShouldHaveSingleItem().ShouldBeOfType<CadPolyline>();
        extended.Vertices[1].X.ShouldBe(-5, 1e-6);
        extended.Vertices[1].Y.ShouldBe(Math.Sqrt(75), 1e-6);
        extended.Vertices[0].Bulge.ShouldBe(Math.Tan(Math.PI / 6), 1e-6);
    }

    [Fact]
    public void Extend_ElipticniLuk_ProduzujeKrajPoElipsiDoRuba()
    {
        var doc = new CadDocument();
        doc.Add(new CadEllipse(0, "0", new CadPoint(0, 0), new CadPoint(10, 0), 0.5, 0, Math.PI / 2));
        doc.Add(new CadLine(0, "0", new CadPoint(-5, -20), new CadPoint(-5, 20)));
        var target = doc.Entities.OfType<CadEllipse>().Single();

        var result = CadTrim.Extend(doc, target, new CadPoint(0, 5));

        result.Success.ShouldBeTrue(result.Failure);
        var extended = result.Pieces.ShouldHaveSingleItem().ShouldBeOfType<CadEllipse>();
        extended.StartParameter.ShouldBe(0, 1e-9);
        extended.EndParameter.ShouldBe(2 * Math.PI / 3, 0.01);
    }

    [Fact]
    public void Fillet_DuzinaIElipsa_DajeTangentniLukIZadrzavaPunuElipsu()
    {
        var line = new CadLine(1, "0", new CadPoint(0, -30), new CadPoint(0, 30));
        var ellipse = new CadEllipse(2, "0", new CadPoint(0, 0), new CadPoint(20, 0), 0.5, 0, 2 * Math.PI);

        var result = CadCorners.FilletLines(line, new CadPoint(0, 20), ellipse, new CadPoint(10, 8.66), 2, trim: true);

        result.Success.ShouldBeTrue(result.Failure);
        var arc = result.Add.ShouldHaveSingleItem().ShouldBeOfType<CadArc>();
        arc.Radius.ShouldBe(2, 1e-6);
        arc.Center.X.ShouldBe(2, 0.05);
        ellipse.DistanceTo(arc.Center).ShouldBe(2, 0.05);
        var trimmed = result.Replace.OfType<CadLine>().ShouldHaveSingleItem();
        Math.Min(trimmed.Start.Y, trimmed.End.Y).ShouldBe(arc.Center.Y, 0.05);
        result.Replace.OfType<CadEllipse>().ShouldBeEmpty();
    }
}
