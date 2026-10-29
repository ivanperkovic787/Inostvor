using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Jezgra crtanja i izmjene: ApplyEdit (jedan korak povijesti), transformacije, OFFSET, TRIM, oblici i GEO snap.</summary>
public sealed class CadEditTests
{
    private const double Tol = 1e-6;

    private static CadLine Line(double x1, double y1, double x2, double y2) => new(0, "0", new CadPoint(x1, y1), new CadPoint(x2, y2));

    [Fact]
    public void ApplyEdit_JedanKorak_UndoIRedoVracajuCijeluRadnju()
    {
        var doc = new CadDocument();
        var original = (CadLine)doc.Add(Line(0, 0, 10, 0));
        doc.MarkSaved(doc.Revision);

        var added = doc.ApplyEdit([], [Line(0, 5, 10, 5)], [original with { End = new CadPoint(20, 0) }], "test");

        added.Count.ShouldBe(1);
        doc.Entities.Count.ShouldBe(2);
        ((CadLine)doc.FindEntity(original.Id)!).End.X.ShouldBe(20, Tol);
        doc.IsDirty.ShouldBeTrue();

        doc.Undo();

        doc.Entities.Count.ShouldBe(1);
        doc.FindEntity(original.Id).ShouldBe(original);
        doc.CanUndo.ShouldBeFalse(); // radnja je bila JEDAN korak

        doc.Redo();

        doc.Entities.Count.ShouldBe(2);
        ((CadLine)doc.FindEntity(original.Id)!).End.X.ShouldBe(20, Tol);
    }

    [Fact]
    public void ApplyEdit_NepostojeciSloj_BacaIzmjenomNistaNeMijenja()
    {
        var doc = new CadDocument();
        doc.Add(Line(0, 0, 10, 0));
        doc.MarkSaved(doc.Revision);

        Should.Throw<InvalidOperationException>(
            () => doc.ApplyEdit([], [new CadLine(0, "NEMA", new CadPoint(0, 0), new CadPoint(1, 1))], [], "test"));

        doc.Entities.Count.ShouldBe(1);
        doc.CanUndo.ShouldBeFalse();
        doc.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void Move_Linija_PomicaObaKraja()
    {
        var moved = (CadLine)CadTransforms.Move(Line(0, 0, 10, 0), 3, -2)!;

        moved.Start.ShouldBe(new CadPoint(3, -2));
        moved.End.ShouldBe(new CadPoint(13, -2));
    }

    [Fact]
    public void Rotate_Linija_Za90StupnjevaOkoIshodista()
    {
        var rotated = (CadLine)CadTransforms.Rotate(Line(10, 0, 20, 0), new CadPoint(0, 0), Math.PI / 2)!;

        rotated.Start.X.ShouldBe(0, Tol);
        rotated.Start.Y.ShouldBe(10, Tol);
        rotated.End.X.ShouldBe(0, Tol);
        rotated.End.Y.ShouldBe(20, Tol);
    }

    [Fact]
    public void Mirror_Luk_ZamjenjujeKutoveJerLukOstajeSuprotnoOdKazaljke()
    {
        var arc = new CadArc(0, "0", new CadPoint(0, 0), 5, 0, 90);

        var mirrored = (CadArc)CadTransforms.Mirror(arc, new CadPoint(0, 0), new CadPoint(1, 0))!;

        mirrored.StartAngle.ShouldBe(270, Tol);
        mirrored.EndAngle.ShouldBe(0, Tol);
    }

    [Fact]
    public void Mirror_Polilinija_NegiraBulge()
    {
        var poly = new CadPolyline(0, "0", [new CadVertex(0, 0, 0.5), new CadVertex(10, 0, 0)], false);

        var mirrored = (CadPolyline)CadTransforms.Mirror(poly, new CadPoint(0, 0), new CadPoint(1, 0))!;

        mirrored.Vertices[0].Bulge.ShouldBe(-0.5, Tol);
        mirrored.Vertices[1].Y.ShouldBe(0, Tol);
    }

    [Fact]
    public void Offset_Linija_PomicaNaStranuKlika()
    {
        var result = CadOffset.TryOffset(Line(0, 0, 10, 0), new CadPoint(5, 3), 2, out var reason);

        reason.ShouldBeNullOrEmpty();
        var line = result.ShouldBeOfType<CadLine>();
        line.Start.Y.ShouldBe(2, Tol);
        line.End.Y.ShouldBe(2, Tol);
        line.End.X.ShouldBe(10, Tol);
    }

    [Fact]
    public void Offset_Kruznica_VaniPovecavaUnutraSmanjuje()
    {
        var circle = new CadCircle(0, "0", new CadPoint(0, 0), 5);

        CadOffset.TryOffset(circle, new CadPoint(20, 0), 2, out _).ShouldBeOfType<CadCircle>().Radius.ShouldBe(7, Tol);
        CadOffset.TryOffset(circle, new CadPoint(1, 0), 2, out _).ShouldBeOfType<CadCircle>().Radius.ShouldBe(3, Tol);
    }

    [Fact]
    public void Offset_Elipsa_JeOdbijenaSRazlogom()
    {
        var ellipse = new CadEllipse(0, "0", new CadPoint(0, 0), new CadPoint(10, 0), 0.5, 0, 2 * Math.PI);

        CadOffset.TryOffset(ellipse, new CadPoint(30, 0), 1, out var reason).ShouldBeNull();

        reason.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Trim_Linija_UklanjaDioDoSjecista()
    {
        var doc = new CadDocument();
        var horizontal = doc.Add(Line(0, 0, 10, 0));
        doc.Add(Line(5, -5, 5, 5));

        var result = CadTrim.Trim(doc, horizontal, new CadPoint(8, 0));

        result.Success.ShouldBeTrue();
        var piece = result.Pieces.ShouldHaveSingleItem().ShouldBeOfType<CadLine>();
        piece.Start.X.ShouldBe(0, Tol);
        piece.End.X.ShouldBe(5, Tol);
    }

    [Fact]
    public void Trim_BezGranice_NeUspijevaIJasnoKazeZasto()
    {
        var doc = new CadDocument();
        var only = doc.Add(Line(0, 0, 10, 0));

        var result = CadTrim.Trim(doc, only, new CadPoint(5, 0));

        result.Success.ShouldBeFalse();
        result.Failure.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Shapes_LukKrozTriTocke_SmjerOdredujeSrednjaTocka()
    {
        var ccw = CadShapes.ArcThroughPoints("0", new CadPoint(10, 0), new CadPoint(0, 10), new CadPoint(-10, 0)).ShouldNotBeNull();
        ccw.Radius.ShouldBe(10, Tol);
        ccw.StartAngle.ShouldBe(0, Tol);
        ccw.EndAngle.ShouldBe(180, Tol);

        var cw = CadShapes.ArcThroughPoints("0", new CadPoint(10, 0), new CadPoint(0, -10), new CadPoint(-10, 0)).ShouldNotBeNull();
        cw.StartAngle.ShouldBe(180, Tol);
        cw.EndAngle.ShouldBe(0, Tol);

        CadShapes.ArcThroughPoints("0", new CadPoint(0, 0), new CadPoint(5, 0), new CadPoint(10, 0)).ShouldBeNull();
    }

    [Fact]
    public void Shapes_Pravokutnik_JeZatvorenaPolilinijaADegeneriranSeOdbija()
    {
        var rect = CadShapes.Rectangle("0", new CadPoint(0, 0), new CadPoint(10, 6)).ShouldNotBeNull();

        rect.Closed.ShouldBeTrue();
        rect.Vertices.Count.ShouldBe(4);
        CadShapes.Rectangle("0", new CadPoint(0, 0), new CadPoint(10, 0)).ShouldBeNull();
    }

    [Fact]
    public void Shapes_Elipsa_DrugaOsDuljaPostajeVelika()
    {
        var normal = CadShapes.Ellipse("0", new CadPoint(-10, 0), new CadPoint(10, 0), new CadPoint(0, 5)).ShouldNotBeNull();
        normal.MajorRadius.ShouldBe(10, Tol);
        normal.Ratio.ShouldBe(0.5, Tol);

        var swapped = CadShapes.Ellipse("0", new CadPoint(-10, 0), new CadPoint(10, 0), new CadPoint(0, 20)).ShouldNotBeNull();
        swapped.MajorRadius.ShouldBe(20, Tol);
        swapped.Ratio.ShouldBe(0.5, Tol);
    }

    [Fact]
    public void GeometricCenter_KruznicaITezisteZatvorenePolilinije()
    {
        var doc = new CadDocument();
        doc.Add(new CadCircle(0, "0", new CadPoint(50, 60), 5));
        doc.Add(new CadPolyline(0, "0", [new CadVertex(0, 0, 0), new CadVertex(10, 0, 0), new CadVertex(10, 6, 0), new CadVertex(0, 6, 0)], true));

        var circleHit = CadSnap.Find(doc, new CadPoint(50.2, 60.1), 1.0, CadSnapKinds.GeometricCenter).ShouldNotBeNull();
        circleHit.Kind.ShouldBe(CadSnapKinds.GeometricCenter);
        circleHit.Point.X.ShouldBe(50, Tol);
        circleHit.Point.Y.ShouldBe(60, Tol);

        var rectHit = CadSnap.Find(doc, new CadPoint(5.2, 3.1), 1.0, CadSnapKinds.GeometricCenter).ShouldNotBeNull();
        rectHit.Point.X.ShouldBe(5, Tol);
        rectHit.Point.Y.ShouldBe(3, Tol);
    }
}
