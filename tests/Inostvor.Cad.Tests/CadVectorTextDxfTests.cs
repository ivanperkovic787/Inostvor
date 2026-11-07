using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using netDxf;
using netDxf.Entities;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Vector Text u DXF-u: konture + parametri (XDATA) pa se tekst nakon otvaranja vraća kao jedan uređiv objekt.</summary>
public sealed class CadVectorTextDxfTests : IDisposable
{
    private const double Tol = 1e-9;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-vtext-dxf-" + Guid.NewGuid().ToString("N"));

    public CadVectorTextDxfTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private sealed class SquareSource : ICadGlyphSource
    {
        public IReadOnlyList<string> Families { get; } = ["Fake"];

        public CadGlyphOutline? GetOutline(string family, char ch)
        {
            if (ch is not ('A' or '"' or ';' or '=' or ','))
            {
                return null;
            }

            IReadOnlyList<CadPoint> shape = [new(0, 0), new(0.6, 0), new(0.6, 1), new(0, 1), new(0, 0)];
            return new CadGlyphOutline([shape], 0.8);
        }
    }

    private static CadVectorTextSpec Spec(string text) => new(text, "Fake", 10, 1.0, CadVectorTextMode.Straight, CadTextAlignment.Left);

    private static CadVectorTextObject Make(CadVectorTextSpec spec)
        => CadVectorTextObject.Create(new SquareSource(), spec, "0", new CadPoint(5, 5), new CadPoint(1, 0), new CadPoint(0, 1), out var failure).ShouldNotBeNull(failure);

    private CadDocument RoundTrip(CadDocument doc, string name)
    {
        var path = Path.Combine(_dir, name);
        var written = CadDxfWriter.Write(doc, path, acknowledgeUnsupported: true);
        written.Success.ShouldBeTrue(written.Error);
        var read = CadDxfReader.Read(path);
        read.Success.ShouldBeTrue(read.Error);
        return read.Document!;
    }

    private static void ShouldMatch(CadVectorTextObject actual, CadVectorTextObject expected)
    {
        actual.Spec.ShouldBe(expected.Spec);
        actual.Origin.X.ShouldBe(expected.Origin.X, Tol);
        actual.Origin.Y.ShouldBe(expected.Origin.Y, Tol);
        actual.AxisX.X.ShouldBe(expected.AxisX.X, Tol);
        actual.AxisY.Y.ShouldBe(expected.AxisY.Y, Tol);
        actual.Contours.Count.ShouldBe(expected.Contours.Count);
        for (var i = 0; i < expected.Contours.Count; i++)
        {
            actual.Contours[i].Count.ShouldBe(expected.Contours[i].Count);
            for (var k = 0; k < expected.Contours[i].Count; k++)
            {
                actual.Contours[i][k].X.ShouldBe(expected.Contours[i][k].X, 1e-6);
                actual.Contours[i][k].Y.ShouldBe(expected.Contours[i][k].Y, 1e-6);
            }
        }
    }

    [Fact]
    public void Tekst_se_nakon_spremanja_vraca_kao_jedan_uredjiv_objekt()
    {
        var doc = new CadDocument();
        var text = Make(Spec("A A"));
        doc.Add(text);

        var back = RoundTrip(doc, "jedan.dxf");

        var read = back.Entities.OfType<CadVectorTextObject>().ShouldHaveSingleItem();
        back.Entities.Count.ShouldBe(1); // konture se ne smiju pojaviti i kao zasebne polilinije
        ShouldMatch(read, text);
    }

    [Fact]
    public void Viseredni_tekst_s_navodnicima_i_dugi_tekst_preživljavaju_zapis_u_dijelovima()
    {
        var doc = new CadDocument();
        var multi = Make(Spec("A \"A\"\nA;A=A,"));
        var longText = Make(Spec(string.Concat(Enumerable.Repeat("A", 200)))); // base64 ima više od 200 znakova pa se zapisuje u dva dijela
        doc.Add(multi);
        doc.Add(longText);

        var back = RoundTrip(doc, "dugi.dxf");

        var texts = back.Entities.OfType<CadVectorTextObject>().ToList();
        texts.Count.ShouldBe(2);
        texts[0].Spec.Text.ShouldBe(multi.Spec.Text);
        texts[1].Spec.Text.ShouldBe(longText.Spec.Text);
    }

    [Fact]
    public void Zakrenuti_i_pomaknuti_tekst_zadrzava_okvir_pa_se_moze_ponovno_izgraditi()
    {
        var doc = new CadDocument();
        var rotated = (CadVectorTextObject)CadTransforms.Rotate(Make(Spec("AA")), new CadPoint(0, 0), 0.5)!;
        doc.Add(rotated);

        var back = RoundTrip(doc, "zakret.dxf");

        var read = back.Entities.OfType<CadVectorTextObject>().ShouldHaveSingleItem();
        ShouldMatch(read, rotated);
        var rebuilt = read.Regenerate(new SquareSource(), read.Spec, out var failure).ShouldNotBeNull(failure);
        rebuilt.Bounds.MaxX.ShouldBe(read.Bounds.MaxX, 1e-6);
    }

    [Fact]
    public void Tekst_u_okviru_cuva_okvir_marginu_i_rastezanje()
    {
        var spec = Spec("AAA") with
        {
            Mode = CadVectorTextMode.Box,
            BoxWidth = 100,
            BoxHeight = 30,
            Margin = CadBoxMargin.Normal,
            VerticalStretch = CadBoxVerticalStretch.Characters,
            HorizontalStretch = CadBoxHorizontalStretch.Kerning,
            Alignment = CadTextAlignment.Middle,
        };
        var doc = new CadDocument();
        doc.Add(Make(spec));

        var read = RoundTrip(doc, "okvir.dxf").Entities.OfType<CadVectorTextObject>().ShouldHaveSingleItem();

        read.Spec.ShouldBe(spec);
    }

    [Fact]
    public void Tekst_na_splineu_cuva_krivulju_i_izvoz_ne_upozorava()
    {
        CadSplineFit.TryFit("0", [new CadPoint(0, 0), new CadPoint(50, 30), new CadPoint(100, 0), new CadPoint(150, -30), new CadPoint(200, 0)], false, null, null, out var spline, out var error)
            .ShouldBeTrue(error);
        var spec = Spec("AA") with { Mode = CadVectorTextMode.Curve, Curve = spline };
        var doc = new CadDocument();
        doc.Add(Make(spec));

        CadExportPolicy.Assess(doc, Path.Combine(_dir, "spline.dxf")).Warnings.ShouldNotContain(w => w.Contains("VTEXT na krivulji", StringComparison.Ordinal));

        var read = RoundTrip(doc, "spline.dxf").Entities.OfType<CadVectorTextObject>().ShouldHaveSingleItem();
        var back = read.Spec.Curve.ShouldBeOfType<CadSpline>();
        back.Degree.ShouldBe(spline!.Degree);
        back.ControlPoints.Count.ShouldBe(spline.ControlPoints.Count);
        back.ControlPoints[2].X.ShouldBe(spline.ControlPoints[2].X, Tol);
        back.Approximation.Count.ShouldBeGreaterThan(2);
    }

    [Fact]
    public void Tekst_na_dužini_cuva_krivulju()
    {
        var curve = new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(200, 0));
        var spec = Spec("AA") with { Mode = CadVectorTextMode.Curve, Curve = curve, Placement = CadTextPlacement.Below, Offset = 2, OtherSide = true, AlignToCurve = false };
        var doc = new CadDocument();
        doc.Add(Make(spec));

        var read = RoundTrip(doc, "krivulja.dxf").Entities.OfType<CadVectorTextObject>().ShouldHaveSingleItem();

        read.Spec.Mode.ShouldBe(CadVectorTextMode.Curve);
        var back = read.Spec.Curve.ShouldBeOfType<CadLine>();
        back.End.X.ShouldBe(200, Tol);
        read.Spec.Placement.ShouldBe(CadTextPlacement.Below);
        read.Spec.OtherSide.ShouldBeTrue();
        read.Spec.AlignToCurve.ShouldBeFalse();
    }

    [Fact]
    public void Tekst_na_nezapisivoj_krivulji_sprema_se_kao_konture_a_izvoz_to_prijavljuje()
    {
        var ellipse = new CadEllipse(0, "0", new CadPoint(0, 0), new CadPoint(100, 0), 0.5, 0, Math.PI * 2);
        var spec = Spec("AA") with { Mode = CadVectorTextMode.Curve, Curve = ellipse };
        var doc = new CadDocument();
        var text = new CadVectorTextObject(0, "0", spec, new CadPoint(0, 0), new CadPoint(1, 0), new CadPoint(0, 1), Make(Spec("AA")).Contours);
        doc.Add(text);

        var assessment = CadExportPolicy.Assess(doc, Path.Combine(_dir, "nezapisiva.dxf"));
        assessment.Warnings.ShouldContain(w => w.Contains("VTEXT na krivulji", StringComparison.Ordinal));
        assessment.RequiresAcknowledgement.ShouldBeTrue();

        var back = RoundTrip(doc, "nezapisiva.dxf");

        back.Entities.OfType<CadVectorTextObject>().ShouldBeEmpty();
        back.Entities.OfType<CadPolyline>().Count().ShouldBe(text.Contours.Count);
    }

    [Fact]
    public void Nepotpun_skup_kontura_ostaje_obicne_polilinije_uz_upozorenje()
    {
        // Skup tvrdi da ima 3 konture, a u datoteci su samo dvije (npr. jedna je obrisana u drugom CAD programu).
        var text = Make(Spec("AA"));
        var dxf = new DxfDocument();
        for (var i = 0; i < 2; i++)
        {
            var poly = new Polyline2D(text.Contours[i].Select(p => new Polyline2DVertex(p.X, p.Y)).ToList(), true);
            poly.XData.Add(CadVectorTextDxf.Encode(text, "7", i, 3));
            dxf.Entities.Add(poly);
        }

        var path = Path.Combine(_dir, "nepotpun.dxf");
        dxf.Save(path).ShouldBeTrue();

        var read = CadDxfReader.Read(path);

        read.Success.ShouldBeTrue(read.Error);
        read.Document!.Entities.OfType<CadVectorTextObject>().ShouldBeEmpty();
        read.Document.Entities.OfType<CadPolyline>().Count().ShouldBe(2);
        read.Document.Warnings.ShouldContain(w => w.Contains("nepotpun skup kontura", StringComparison.Ordinal));
    }

    [Fact]
    public void Crtez_bez_oznaka_cita_zatvorene_polilinije_kao_i_prije()
    {
        var text = Make(Spec("AA"));
        var dxf = new DxfDocument();
        dxf.Entities.Add(new Polyline2D(text.Contours[0].Select(p => new Polyline2DVertex(p.X, p.Y)).ToList(), true));
        var path = Path.Combine(_dir, "obicna.dxf");
        dxf.Save(path).ShouldBeTrue();

        var read = CadDxfReader.Read(path);

        read.Document!.Entities.OfType<CadPolyline>().ShouldHaveSingleItem().Closed.ShouldBeTrue();
        read.Document.Warnings.ShouldNotContain(w => w.Contains("Vector Text", StringComparison.Ordinal));
    }
}
