using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>OFFSET i TRIM na elipsi i eliptičnom luku.</summary>
public sealed class CadEllipseEditTests
{
    private static CadEllipse Ellipse(double startParameter = 0, double endParameter = 2 * Math.PI)
        => new(0, "0", new CadPoint(0, 0), new CadPoint(10, 0), 0.5, startParameter, endParameter);

    [Fact]
    public void Offset_ElipsaIzvana_PoveCavaObjePoluosi()
    {
        var result = CadOffset.TryOffset(Ellipse(), new CadPoint(30, 0), 2, out var reason).ShouldBeOfType<CadEllipse>();

        reason.ShouldBeEmpty();
        result.MajorRadius.ShouldBe(12, 1e-9);
        result.MinorRadius.ShouldBe(7, 1e-9);
        result.Center.ShouldBe(new CadPoint(0, 0));
    }

    [Fact]
    public void Offset_ElipsaIznutra_SmanjujeObjePoluosi_APrevelikOdmakSeOdbija()
    {
        var inside = CadOffset.TryOffset(Ellipse(), new CadPoint(1, 1), 2, out _).ShouldBeOfType<CadEllipse>();
        inside.MajorRadius.ShouldBe(8, 1e-9);
        inside.MinorRadius.ShouldBe(3, 1e-9);

        CadOffset.TryOffset(Ellipse(), new CadPoint(1, 1), 6, out var reason).ShouldBeNull();
        reason.ShouldNotBeEmpty();
    }

    [Fact]
    public void Trim_PunaElipsa_ZadrzavaLukSuprotnoOdKlika()
    {
        var doc = new CadDocument();
        var ellipse = doc.Add(Ellipse());
        doc.Add(new CadLine(0, "0", new CadPoint(0, -20), new CadPoint(0, 20)));

        var result = CadTrim.Trim(doc, ellipse, new CadPoint(10, 0));

        result.Success.ShouldBeTrue(result.Failure);
        var piece = result.Pieces.ShouldHaveSingleItem().ShouldBeOfType<CadEllipse>();
        piece.StartParameter.ShouldBe(Math.PI / 2, 1e-2);
        piece.SweepRadians.ShouldBe(Math.PI, 1e-2);
        piece.PointAt(Math.PI).X.ShouldBe(-10, 1e-6); // ostaje lijeva polovica
    }

    [Fact]
    public void Trim_ElipticniLuk_UklanjaDioDoSjecista()
    {
        var doc = new CadDocument();
        var arc = doc.Add(Ellipse(0, Math.PI));
        doc.Add(new CadLine(0, "0", new CadPoint(0, -20), new CadPoint(0, 20)));

        var result = CadTrim.Trim(doc, arc, new CadPoint(7.07, 3.54));

        result.Success.ShouldBeTrue(result.Failure);
        var piece = result.Pieces.ShouldHaveSingleItem().ShouldBeOfType<CadEllipse>();
        piece.StartParameter.ShouldBe(Math.PI / 2, 1e-2);
        piece.EndParameter.ShouldBe(Math.PI, 1e-2);
    }

    [Fact]
    public void Trim_ElipsaBezGranice_VracaRazlog()
    {
        var doc = new CadDocument();
        var ellipse = doc.Add(Ellipse());

        var result = CadTrim.Trim(doc, ellipse, new CadPoint(10, 0));

        result.Success.ShouldBeFalse();
        result.Failure.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public void Tangenta_DvaPravcaIPolumjer_BiraRjesenjeNajblizeKlikovima()
    {
        var horizontal = new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(100, 0));
        var vertical = new CadLine(2, "0", new CadPoint(50, -20), new CadPoint(50, 20));

        var center = CadTangent.CircleCenter(horizontal, new CadPoint(70, 0), vertical, new CadPoint(50, 10), 10).ShouldNotBeNull();

        center.X.ShouldBe(60, 1e-9);
        center.Y.ShouldBe(10, 1e-9);
    }

    [Fact]
    public void Tangenta_PravacIKruznica_NemaRjesenjaKadJeDaleko()
    {
        var line = new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(100, 0));
        var circle = new CadCircle(2, "0", new CadPoint(50, 100), 5);

        CadTangent.CircleCenter(line, new CadPoint(10, 0), circle, new CadPoint(50, 95), 1).ShouldBeNull();
    }

    [Fact]
    public void Luk_SredisteStartKraj_IKutITetiva()
    {
        var center = new CadPoint(0, 0);
        var start = new CadPoint(10, 0);

        var byEnd = CadShapes.ArcCenterStartEnd("0", center, start, new CadPoint(0, 5)).ShouldNotBeNull();
        byEnd.Radius.ShouldBe(10, 1e-9);
        byEnd.StartAngle.ShouldBe(0, 1e-9);
        byEnd.EndAngle.ShouldBe(90, 1e-9);

        var clockwise = CadShapes.ArcCenterStartAngle("0", center, start, -90).ShouldNotBeNull();
        clockwise.StartAngle.ShouldBe(270, 1e-9);
        clockwise.EndAngle.ShouldBe(0, 1e-9);

        var byChord = CadShapes.ArcCenterStartChord("0", center, start, 10 * Math.Sqrt(2)).ShouldNotBeNull();
        byChord.EndAngle.ShouldBe(90, 1e-6);
        CadShapes.ArcCenterStartChord("0", center, start, 21).ShouldBeNull();
    }

    [Fact]
    public void Luk_PocetakKrajPolumjer_ManjiIliVeciLuk()
    {
        var start = new CadPoint(10, 0);
        var end = new CadPoint(0, 10);

        var minor = CadShapes.ArcStartEndRadius("0", start, end, 10).ShouldNotBeNull();
        minor.Center.X.ShouldBe(0, 1e-9);
        minor.Center.Y.ShouldBe(0, 1e-9);

        var major = CadShapes.ArcStartEndRadius("0", start, end, -10).ShouldNotBeNull();
        major.Center.X.ShouldBe(10, 1e-9);
        major.Center.Y.ShouldBe(10, 1e-9);

        CadShapes.ArcStartEndRadius("0", start, end, 5).ShouldBeNull();
    }
}
