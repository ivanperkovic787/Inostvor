using Inostvor.Cad;
using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.ViewModels.Tests;

/// <summary>C1 izrez 2: most CAD model -> RenderScene (identitet, slojevi, degenerati, elipsa s tolerancijom).</summary>
public sealed class CadSceneBuilderTests(ITestOutputHelper output)
{
    private static CadDocument Doc() => new();

    [Fact]
    public void Entiteti_PostajuKonture_SIdomEntiteta_Neklasificirani()
    {
        var doc = Doc();
        var line = doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)));
        var arc = doc.Add(new CadArc(0, "0", new CadPoint(0, 0), 5, 0, 90));
        var circle = doc.Add(new CadCircle(0, "0", new CadPoint(20, 0), 3));
        var poly = doc.Add(new CadPolyline(0, "0", [new CadVertex(0, 10, 0), new CadVertex(10, 10, 0), new CadVertex(10, 20, 0)], Closed: false));

        var result = CadSceneBuilder.Build(doc);

        result.DrawnEntities.ShouldBe(4);
        result.SkippedDegenerate.ShouldBe(0);
        var contours = result.Scene.Contours;
        contours.Select(c => c.Id).ShouldBe(new[] { line.Id, arc.Id, circle.Id, poly.Id }, ignoreOrder: true);
        contours.ShouldAllBe(c => c.Kind == ContourKind.Unclassified);
    }

    [Fact]
    public void SkriveniIZamrznutiSlojevi_NisuUSceni()
    {
        var doc = Doc();
        doc.AddLayer(new CadLayer("HIDDEN", Visible: false));
        doc.AddLayer(new CadLayer("FROZEN", Frozen: true));
        doc.AddLayer(new CadLayer("LOCKED", Locked: true));
        doc.Add(new CadLine(0, "HIDDEN", new CadPoint(0, 0), new CadPoint(1, 0)));
        doc.Add(new CadLine(0, "FROZEN", new CadPoint(0, 1), new CadPoint(1, 1)));
        var locked = doc.Add(new CadLine(0, "LOCKED", new CadPoint(0, 2), new CadPoint(1, 2)));
        var visible = doc.Add(new CadLine(0, "0", new CadPoint(0, 3), new CadPoint(1, 3)));

        var result = CadSceneBuilder.Build(doc);

        // Zakljucan sloj se CRTA (samo se ne moze odabrati).
        result.Scene.Contours.Select(c => c.Id).ShouldBe(new[] { locked.Id, visible.Id }, ignoreOrder: true);
    }

    [Fact]
    public void DegeneriraniEntiteti_SePreskacu_IBroje_BezIznimke()
    {
        var doc = Doc();
        doc.Add(new CadLine(0, "0", new CadPoint(5, 5), new CadPoint(5, 5)));
        doc.Add(new CadCircle(0, "0", new CadPoint(0, 0), 0));
        var ok = doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 0)));

        var result = CadSceneBuilder.Build(doc);

        result.DrawnEntities.ShouldBe(1);
        result.SkippedDegenerate.ShouldBe(2);
        result.Scene.Contours.Single().Id.ShouldBe(ok.Id);
    }

    [Fact]
    public void Polilinija_SBulgeom_JeSpojenLanac_ZatvorenaKadJeZatvorena()
    {
        var doc = Doc();
        // Pravokutnik sa zaobljenim kutom (bulge = tan(90/4)).
        var b = Math.Tan(Math.PI / 8);
        var poly = doc.Add(new CadPolyline(
            0,
            "0",
            [new CadVertex(0, 0, 0), new CadVertex(10, 0, b), new CadVertex(15, 5, 0), new CadVertex(15, 15, 0), new CadVertex(0, 15, 0)],
            Closed: true));

        var result = CadSceneBuilder.Build(doc);

        result.SkippedDegenerate.ShouldBe(0);
        var c = result.Scene.Contours.Single();
        c.Id.ShouldBe(poly.Id);
        c.Polyline.IsClosed.ShouldBeTrue();
        c.Polyline.OfType<ArcSeg>().Count().ShouldBe(1);

        // Luk (10,0)->(15,5) s bulgeom tan(pi/8): sredisnja tocka luka je na (10,5)+r*(cos(-45),sin(-45)) ... okvir mora stati u model.
        var bounds = c.Bounds;
        bounds.MinX.ShouldBe(0, 1e-9);
        bounds.MaxX.ShouldBe(15, 1e-9);
        bounds.MinY.ShouldBe(0, 1e-9);
    }

    [Theory]
    [InlineData(100, 1.0)]
    [InlineData(100, 0.5)]
    [InlineData(500, 0.2)]
    [InlineData(10, 0.05)]
    [InlineData(5000, 1.0)]
    public void Elipsa_OdstupanjeLomljeneLinije_UnutarTolerancije_BezOgranicenja(double majorRadius, double ratio)
    {
        var e = new CadEllipse(1, "0", new CadPoint(30, -20), new CadPoint(majorRadius * Math.Cos(0.4), majorRadius * Math.Sin(0.4)), ratio, 0, 2 * Math.PI);

        var points = CadSceneBuilder.TessellateEllipse(e, CadSceneBuilder.EllipseChordTolerance, CadSceneBuilder.MaxEllipseSegments, out var capped);

        capped.ShouldBeFalse();
        var deviation = MaxChordDeviation(e, points);
        output.WriteLine($"a={majorRadius} omjer={ratio}: segmenata={points.Count - 1}, najvece odstupanje={deviation:0.#######} mm (tolerancija {CadSceneBuilder.EllipseChordTolerance})");

        // Mjereno u mm, dakle neovisno o zoomu: pri 200 px/mm to je i dalje < 1 px.
        deviation.ShouldBeLessThanOrEqualTo(CadSceneBuilder.EllipseChordTolerance * 1.05);
        points.Count.ShouldBeLessThanOrEqualTo(CadSceneBuilder.MaxEllipseSegments + 1);
    }

    [Fact]
    public void Elipsa_KojaNeStaneUGranicu_JeOgranicena_IPrijavljena()
    {
        var doc = Doc();
        doc.Add(new CadEllipse(0, "0", new CadPoint(0, 0), new CadPoint(20000, 0), 0.005, 0, 2 * Math.PI));

        var result = CadSceneBuilder.Build(doc);

        // Svjesno rukovanje: ogranicena elipsa se i dalje crta, ali se BROJI i vidi u upozorenju (nikad tiho).
        result.EllipsesOverCap.ShouldBe(1);
        result.DrawnEntities.ShouldBe(1);
        var points = CadSceneBuilder.TessellateEllipse(
            (CadEllipse)doc.Entities[0], CadSceneBuilder.EllipseChordTolerance, CadSceneBuilder.MaxEllipseSegments, out var capped);
        capped.ShouldBeTrue();
        (points.Count - 1).ShouldBe(CadSceneBuilder.MaxEllipseSegments);
    }

    [Fact]
    public void EliptickiLuk_ZnatnoManjiSegmenataOdPuneElipse_IKrajeviTocni()
    {
        var full = new CadEllipse(1, "0", new CadPoint(0, 0), new CadPoint(100, 0), 0.5, 0, 2 * Math.PI);
        var arc = full with { StartParameter = 0, EndParameter = Math.PI / 2 };

        var nFull = CadSceneBuilder.EllipseSegmentCount(full, CadSceneBuilder.EllipseChordTolerance, CadSceneBuilder.MaxEllipseSegments, out _);
        var nArc = CadSceneBuilder.EllipseSegmentCount(arc, CadSceneBuilder.EllipseChordTolerance, CadSceneBuilder.MaxEllipseSegments, out _);
        nArc.ShouldBeLessThan(nFull);

        var pts = CadSceneBuilder.TessellateEllipse(arc, CadSceneBuilder.EllipseChordTolerance, CadSceneBuilder.MaxEllipseSegments, out _);
        pts[0].X.ShouldBe(100, 1e-9);
        pts[0].Y.ShouldBe(0, 1e-9);
        pts[^1].X.ShouldBe(0, 1e-9);
        pts[^1].Y.ShouldBe(50, 1e-9);
    }

    [Fact]
    public void PunaElipsa_PostajeZatvorenaKontura()
    {
        var doc = Doc();
        doc.Add(new CadEllipse(0, "0", new CadPoint(0, 0), new CadPoint(30, 0), 0.4, 0, 2 * Math.PI));

        var result = CadSceneBuilder.Build(doc);

        result.Scene.Contours.Single().Polyline.IsClosed.ShouldBeTrue();
        result.Scene.Contours.Single().Kind.ShouldBe(ContourKind.Unclassified);
    }

    /// <summary>
    /// Najvece odstupanje sredista svake tetive od PRAVE elipse. Mjeri se NEOVISNO o <see cref="CadEllipse.DistanceTo"/>
    /// (ta je numericka i za jako tanke elipse precjenjuje udaljenost): najbliza tocka trazi se gustim uzorkovanjem
    /// parametra unutar raspona segmenta (64 uzorka po segmentu), sto je gornja ograda pravog odstupanja.
    /// </summary>
    private static double MaxChordDeviation(CadEllipse e, IReadOnlyList<Point2> points)
    {
        const int Samples = 64;
        var n = points.Count - 1;
        var t0 = e.StartParameter;
        var sweep = e.SweepRadians;
        var max = 0.0;
        for (var i = 1; i <= n; i++)
        {
            var mx = (points[i - 1].X + points[i].X) / 2.0;
            var my = (points[i - 1].Y + points[i].Y) / 2.0;
            var ta = t0 + (sweep * (i - 1) / n);
            var tb = t0 + (sweep * i / n);
            var best = double.PositiveInfinity;
            for (var k = 0; k <= Samples; k++)
            {
                var p = e.PointAt(ta + ((tb - ta) * k / Samples));
                var dx = p.X - mx;
                var dy = p.Y - my;
                best = Math.Min(best, Math.Sqrt((dx * dx) + (dy * dy)));
            }

            max = Math.Max(max, best);
        }

        return max;
    }

    /// <summary>
    /// Regresija (izrez 4a): fino tesselirana elipsa pri odzumiranju je nestajala jer je renderer odbacivao svaki
    /// segment kraci od 0,75 px. CAD konture su Unclassified i NIKAD se ne smiju preskakati po tom pragu — ni jedna od
    /// cetiri vrste iz test crteza (tanka 0,01, zakrenuta 0,05, obicna, luk 1,5 pi), ni pri velikom ni pri malom zoomu.
    /// </summary>
    [Fact]
    public void TankeElipseILuk_SegmentiSeNeOdbacujuPoSubPixelPragu_NiPriJednomZoomu()
    {
        var rot = 20.0 * Math.PI / 180.0;
        var doc = new CadDocument();
        doc.Add(new CadEllipse(0, "0", new CadPoint(0, 40), new CadPoint(40, 0), 0.01, 0, 2 * Math.PI));
        doc.Add(new CadEllipse(0, "0", new CadPoint(0, 0), new CadPoint(40 * Math.Cos(rot), 40 * Math.Sin(rot)), 0.05, 0, 2 * Math.PI));
        doc.Add(new CadEllipse(0, "0", new CadPoint(0, -40), new CadPoint(40, 0), 0.05, 0, 1.5 * Math.PI));
        doc.Add(new CadEllipse(0, "0", new CadPoint(0, -85), new CadPoint(30, 0), 0.5, 0, 2 * Math.PI));

        var scene = CadSceneBuilder.Build(doc).Scene;

        scene.Contours.Count.ShouldBe(4);
        var scales = new[] { 0.5, 3.0, 7.0, 200.0 }; // px/mm: jako odzumirano ... jako zumirano
        foreach (var contour in scene.Contours)
        {
            contour.Kind.ShouldBe(ContourKind.Unclassified);
            foreach (var scale in scales)
            {
                foreach (var segment in contour.Polyline)
                {
                    DisplayTessellation.ShouldCull(contour.Kind, segment, scale)
                        .ShouldBeFalse($"kontura {contour.Id}, mjerilo {scale} px/mm");
                }
            }
        }

        // Smisao testa: stari prag bi na tankoj elipsi (4096 kratkih segmenata) pri 3 px/mm odbacio segmente.
        scene.Contours[0].Polyline.Any(s => DisplayTessellation.IsSubPixel(s, 3.0)).ShouldBeTrue();
    }
}
