using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Object snap (<see cref="CadSnap"/>): sve vrste, prvenstvo, tolerancija, slojevi.</summary>
public sealed class CadSnapTests
{
    private const double Tol = 0.5;
    private const double Eps = 1e-9;

    private static CadDocument Doc(params CadEntity[] entities)
    {
        var d = new CadDocument();
        foreach (var e in entities)
        {
            d.Add(e);
        }

        return d;
    }

    private static CadLine Line(double x1, double y1, double x2, double y2) => new(0, "0", new CadPoint(x1, y1), new CadPoint(x2, y2));

    private static CadSnapResult Snap(CadDocument d, double x, double y, CadSnapKinds kinds, CadPoint? basePoint = null)
        => CadSnap.Find(d, new CadPoint(x, y), Tol, kinds, basePoint).ShouldNotBeNull();

    [Fact]
    public void Endpoint_HvataKrajDuzine()
    {
        var r = Snap(Doc(Line(0, 0, 10, 0)), 9.8, 0.2, CadSnapKinds.Endpoint);

        r.Kind.ShouldBe(CadSnapKinds.Endpoint);
        r.Point.ShouldBe(new CadPoint(10, 0));
    }

    [Fact]
    public void Midpoint_HvataSredinuDuzine()
    {
        var r = Snap(Doc(Line(0, 0, 10, 0)), 5.2, 0.1, CadSnapKinds.Midpoint);

        r.Kind.ShouldBe(CadSnapKinds.Midpoint);
        r.Point.ShouldBe(new CadPoint(5, 0));
    }

    [Fact]
    public void Center_KruznicaIKadaJePokazivacNaKruznici()
    {
        var d = Doc(new CadCircle(0, "0", new CadPoint(20, 10), 5));

        var atCenter = Snap(d, 20.1, 10.1, CadSnapKinds.Center);
        var onCircle = Snap(d, 25.1, 10, CadSnapKinds.Center);

        atCenter.Point.ShouldBe(new CadPoint(20, 10));
        onCircle.Point.ShouldBe(new CadPoint(20, 10));
        onCircle.Kind.ShouldBe(CadSnapKinds.Center);
    }

    [Fact]
    public void Quadrant_KruznicaDajeCetiriTocke_LukSamoUnutarRaspona()
    {
        var circle = Doc(new CadCircle(0, "0", new CadPoint(0, 0), 5));
        var arc = Doc(new CadArc(0, "0", new CadPoint(0, 0), 5, 10, 80)); // ne sadrži 0° ni 90°

        Snap(circle, 0.1, 5.1, CadSnapKinds.Quadrant).Point.Y.ShouldBe(5, Eps);
        Snap(circle, -4.9, 0.1, CadSnapKinds.Quadrant).Point.X.ShouldBe(-5, Eps);
        CadSnap.Find(arc, new CadPoint(5, 0), Tol, CadSnapKinds.Quadrant).ShouldBeNull();
    }

    [Fact]
    public void Intersection_DvijeDuzineISjecisteDuzineIKruznice()
    {
        var lines = Doc(Line(0, 0, 10, 10), Line(0, 10, 10, 0));
        var lineCircle = Doc(Line(-10, 0, 10, 0), new CadCircle(0, "0", new CadPoint(0, 0), 5));

        var a = Snap(lines, 5.2, 4.9, CadSnapKinds.Intersection);
        var b = Snap(lineCircle, 5.1, 0.2, CadSnapKinds.Intersection);

        a.Point.X.ShouldBe(5, Eps);
        a.Point.Y.ShouldBe(5, Eps);
        b.Point.X.ShouldBe(5, 1e-6);
        b.Point.Y.ShouldBe(0, 1e-6);
    }

    [Fact]
    public void Intersection_DvijeKruznice()
    {
        var d = Doc(new CadCircle(0, "0", new CadPoint(0, 0), 5), new CadCircle(0, "0", new CadPoint(6, 0), 5));

        var r = Snap(d, 3.1, 3.9, CadSnapKinds.Intersection);

        r.Point.X.ShouldBe(3, 1e-6);
        r.Point.Y.ShouldBe(4, 1e-6);
    }

    [Fact]
    public void Perpendicular_NozisteIzBazneTocke()
    {
        var d = Doc(Line(0, 0, 10, 0));

        var r = Snap(d, 4.8, 0.1, CadSnapKinds.Perpendicular, new CadPoint(5, 7));

        r.Kind.ShouldBe(CadSnapKinds.Perpendicular);
        r.Point.X.ShouldBe(5, Eps);
        r.Point.Y.ShouldBe(0, Eps);
    }

    [Fact]
    public void Perpendicular_IzvanDuzine_DajeNozisteNaProduzetku()
    {
        var d = Doc(Line(0, 0, 10, 0));

        // Pokazivač mora biti uz sam nožište (unutar tolerancije), ne samo negdje na produžetku.
        var r = Snap(d, 14.8, 0.1, CadSnapKinds.Perpendicular, new CadPoint(15, 7));

        r.Kind.ShouldBe(CadSnapKinds.Perpendicular);
        r.Point.X.ShouldBe(15, Eps);
        r.Point.Y.ShouldBe(0, Eps);
    }

    [Fact]
    public void Perpendicular_NozisteDalekoOdPokazivacaNaProduzetku_NeNudiSe()
    {
        var d = Doc(Line(0, 0, 10, 0));

        // Pokazivač je na produžetku pravca, ali nožište okomice je 2 jedinice dalje (tolerancija 0,5): ne nudi se.
        CadSnap.Find(d, new CadPoint(13, 0.1), Tol, CadSnapKinds.Perpendicular, new CadPoint(15, 7)).ShouldBeNull();
    }

    [Fact]
    public void Perpendicular_PokazivacNaDuzini_NozisteIzvanDuzineDaleko_Nudi()
    {
        var d = Doc(Line(0, 0, 0, 10)); // okomita linija x=0, y 0..10

        // Pokazivač je na liniji (y=9), a baza je ispod nje (20,-30): nožište (0,-30) je izvan dužine i daleko od miša, ali se nudi.
        var r = CadSnap.Find(d, new CadPoint(0.1, 9), Tol, CadSnapKinds.Perpendicular, new CadPoint(20, -30));

        var hit = r.ShouldNotBeNull();
        hit.Kind.ShouldBe(CadSnapKinds.Perpendicular);
        hit.Point.X.ShouldBe(0, Eps);
        hit.Point.Y.ShouldBe(-30, Eps);
    }

    [Fact]
    public void Perpendicular_PokazivacDalekOdLinijeIPoduzetka_NeNudiSe()
    {
        var d = Doc(Line(0, 0, 10, 0));

        // Pokazivač je 10 jedinica iznad linije (tolerancija 0,5): prije je PER nudio nožište "negdje" na pravcu.
        CadSnap.Find(d, new CadPoint(4.8, 10), Tol, CadSnapKinds.Perpendicular, new CadPoint(5, 7)).ShouldBeNull();
    }

    [Fact]
    public void PerpendicularITangent_BezBazneTocke_NeRade()
    {
        var d = Doc(Line(0, 0, 10, 0), new CadCircle(0, "0", new CadPoint(0, 20), 5));

        CadSnap.Find(d, new CadPoint(4.8, 0.1), Tol, CadSnapKinds.Perpendicular | CadSnapKinds.Tangent).ShouldBeNull();
    }

    [Fact]
    public void Tangent_DiralisteIzVanjskeTocke()
    {
        // Baza (10,0), kružnica r=5 u ishodištu: d=10, kut dirališta = ±acos(0.5)=±60° → (2.5, ±4.330127).
        var d = Doc(new CadCircle(0, "0", new CadPoint(0, 0), 5));

        var r = Snap(d, 2.6, 4.2, CadSnapKinds.Tangent, new CadPoint(10, 0));

        r.Kind.ShouldBe(CadSnapKinds.Tangent);
        r.Point.X.ShouldBe(2.5, 1e-6);
        r.Point.Y.ShouldBe(4.330127018922193, 1e-6);
    }

    [Fact]
    public void Nearest_NajbliziNaDuzini_AliEndImaPrvenstvo()
    {
        var d = Doc(Line(0, 0, 10, 0));

        var mid = Snap(d, 3.3, 0.3, CadSnapKinds.Nearest);
        var both = Snap(d, 9.9, 0.2, CadSnapKinds.Nearest | CadSnapKinds.Endpoint);

        mid.Kind.ShouldBe(CadSnapKinds.Nearest);
        mid.Point.X.ShouldBe(3.3, Eps);
        mid.Point.Y.ShouldBe(0, Eps);
        both.Kind.ShouldBe(CadSnapKinds.Endpoint);
    }

    [Fact]
    public void Polilinija_VrhoviSredineISredisteLuka()
    {
        // Polilinija s lukom (bulge 1 = polukrug) na segmentu (10,0)-(10,10): središte (10,5), polumjer 5 (luk ide desno do (15,5)).
        var p = new CadPolyline(0, "0", [new CadVertex(0, 0, 0), new CadVertex(10, 0, 1), new CadVertex(10, 10, 0), new CadVertex(0, 10, 0)], true);
        var d = Doc(p);

        Snap(d, 0.1, 0.1, CadSnapKinds.Endpoint).Point.ShouldBe(new CadPoint(0, 0));
        Snap(d, 5.1, 0.1, CadSnapKinds.Midpoint).Point.ShouldBe(new CadPoint(5, 0));
        var c = Snap(d, 14.9, 5, CadSnapKinds.Center); // pokazivač NA luku → središte luka
        c.Point.X.ShouldBe(10, 1e-6);
        c.Point.Y.ShouldBe(5, 1e-6);
    }

    [Fact]
    public void Center_PolilinijaSDvaLuka_BiraLukNajblizePokazivacu()
    {
        // „Stadion": polukrugovi lijevo (središte (10,5)) i desno (središte (40,5)), oba polumjera 5.
        var p = new CadPolyline(0, "0", [new CadVertex(10, 0, 0), new CadVertex(40, 0, 1), new CadVertex(40, 10, 0), new CadVertex(10, 10, 1)], true);
        var d = Doc(p);

        Snap(d, 5.2, 5, CadSnapKinds.Center).Point.X.ShouldBe(10, 1e-6);
        Snap(d, 44.8, 5, CadSnapKinds.Center).Point.X.ShouldBe(40, 1e-6);
    }

    [Fact]
    public void Elipsa_SredisteIKrajeviOsi()
    {
        var e = new CadEllipse(0, "0", new CadPoint(0, 0), new CadPoint(10, 0), 0.5, 0, 2 * Math.PI);
        var d = Doc(e);

        Snap(d, 0.1, 0.1, CadSnapKinds.Center).Point.ShouldBe(new CadPoint(0, 0));
        var q = Snap(d, 10.1, 0.1, CadSnapKinds.Quadrant);
        q.Point.X.ShouldBe(10, 1e-9);
        q.Point.Y.ShouldBe(0, 1e-9);
    }

    [Fact]
    public void IzvanTolerancije_NemaHvatanja_IVrstaMoraBitiUkljucena()
    {
        var d = Doc(Line(0, 0, 10, 0));

        CadSnap.Find(d, new CadPoint(9, 0), Tol, CadSnapKinds.Endpoint).ShouldBeNull();
        CadSnap.Find(d, new CadPoint(9.9, 0.1), Tol, CadSnapKinds.Midpoint).ShouldBeNull();
        CadSnap.Find(d, new CadPoint(9.9, 0.1), Tol, CadSnapKinds.None).ShouldBeNull();
    }

    [Fact]
    public void SkrivenSloj_SeNeHvata()
    {
        var d = new CadDocument();
        d.AddLayer(new CadLayer("HID", Visible: false));
        d.Add(new CadLine(0, "HID", new CadPoint(0, 0), new CadPoint(10, 0)));

        CadSnap.Find(d, new CadPoint(9.9, 0.1), Tol, CadSnapKinds.All).ShouldBeNull();
    }

    [Fact]
    public void Extension_PolupravacPreesKrajaDuzine_NeIZaKrajem()
    {
        var d = Doc(Line(0, 0, 10, 0));
        var guides = CadSnap.ExtensionGuides(d, new CadPoint(10, 0));

        var beyond = CadSnap.Find(d, new CadPoint(15, 0.2), Tol, CadSnapKinds.Extension, null, guides).ShouldNotBeNull();
        var behind = CadSnap.Find(d, new CadPoint(5, 0.2), Tol, CadSnapKinds.Extension, null, guides);

        guides.Count.ShouldBe(1);
        beyond.Kind.ShouldBe(CadSnapKinds.Extension);
        beyond.Point.X.ShouldBe(15, Eps);
        beyond.Point.Y.ShouldBe(0, Eps);
        behind.ShouldBeNull();
    }

    [Fact]
    public void Parallel_SmjerDuzineKrozBaznuTocku()
    {
        var d = Doc(Line(0, 0, 10, 0));
        var dir = CadSnap.LineDirectionAt(d, new CadPoint(5, 0.1), Tol).ShouldNotBeNull();
        var guide = new CadSnapGuide(new CadPoint(0, 5), dir, false, CadSnapKinds.Parallel);

        var r = CadSnap.Find(d, new CadPoint(20, 5.2), Tol, CadSnapKinds.Parallel, new CadPoint(0, 5), [guide]).ShouldNotBeNull();

        r.Kind.ShouldBe(CadSnapKinds.Parallel);
        r.Point.X.ShouldBe(20, Eps);
        r.Point.Y.ShouldBe(5, Eps);
        CadSnap.LineDirectionAt(d, new CadPoint(5, 3), Tol).ShouldBeNull();
    }

    [Fact]
    public void ApparentIntersection_ProduzeniPravciDvijeDuzineKojeSeNeDodiruju()
    {
        var d = Doc(Line(0, 0, 4, 0), Line(6, -3, 6, -1));

        var r = Snap(d, 6.1, 0.1, CadSnapKinds.ApparentIntersection);

        r.Kind.ShouldBe(CadSnapKinds.ApparentIntersection);
        r.Point.X.ShouldBe(6, Eps);
        r.Point.Y.ShouldBe(0, Eps);
    }

    [Fact]
    public void ApparentIntersection_StvarnoSjecisteJeInt_NeApp()
    {
        var d = Doc(Line(0, 0, 10, 10), Line(0, 10, 10, 0));

        CadSnap.Find(d, new CadPoint(5.1, 5.1), Tol, CadSnapKinds.ApparentIntersection).ShouldBeNull();
        Snap(d, 5.1, 5.1, CadSnapKinds.Intersection).Kind.ShouldBe(CadSnapKinds.Intersection);
    }
}
