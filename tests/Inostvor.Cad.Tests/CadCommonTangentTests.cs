using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>TAN: zajednička tangenta dviju kružnica i odgođena tangenta u snapu (prva točka LINE-a).</summary>
public sealed class CadCommonTangentTests
{
    private const double Tol = 1e-9;

    private static double Dot(CadPoint a, CadPoint b, CadPoint c, CadPoint d)
        => ((b.X - a.X) * (d.X - c.X)) + ((b.Y - a.Y) * (d.Y - c.Y));

    private static double Dist(CadPoint a, CadPoint b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    private static void ShouldBeTangent(CadPoint c1, double r1, CadPoint c2, double r2, CadPoint t1, CadPoint t2)
    {
        Dist(c1, t1).ShouldBe(r1, 1e-7);
        Dist(c2, t2).ShouldBe(r2, 1e-7);
        Dot(c1, t1, t1, t2).ShouldBe(0, 1e-6); // polumjer u dodiru okomit na tangentu
        Dot(c2, t2, t1, t2).ShouldBe(0, 1e-6);
    }

    [Theory]
    [InlineData(0, 0, 10, 50, 0, 10)] // jednake, razmaknute
    [InlineData(0, 0, 10, 40, 25, 4)] // različite, razmaknute
    [InlineData(-5, 3, 2, 30, -20, 15)]
    public void CommonTangents_RazmaknuteKruznice_SveSuTangentneNaObje(double x1, double y1, double r1, double x2, double y2, double r2)
    {
        var c1 = new CadPoint(x1, y1);
        var c2 = new CadPoint(x2, y2);

        var tangents = CadTangent.CommonTangents(c1, r1, c2, r2);

        tangents.Count.ShouldBeGreaterThanOrEqualTo(4); // 2 vanjske + 2 unutarnje (rješenja se mogu ponavljati obrnutim smjerom)
        foreach (var (t1, t2) in tangents)
        {
            ShouldBeTangent(c1, r1, c2, r2, t1, t2);
        }
    }

    [Fact]
    public void CommonTangents_Koncentricne_NemaRjesenja()
        => CadTangent.CommonTangents(new CadPoint(0, 0), 5, new CadPoint(0, 0), 8).ShouldBeEmpty();

    [Fact]
    public void CommonTangents_JednaUnutarDruge_NemaRjesenja()
        => CadTangent.CommonTangents(new CadPoint(0, 0), 20, new CadPoint(2, 0), 3).ShouldBeEmpty();

    [Fact]
    public void CommonTangents_NultiPolumjer_NemaRjesenja()
        => CadTangent.CommonTangents(new CadPoint(0, 0), 0, new CadPoint(30, 0), 3).ShouldBeEmpty();

    [Fact]
    public void CommonTangents_Vanjska_JednakeKruzniceDajuVodoravnuTangentu()
    {
        var tangents = CadTangent.CommonTangents(new CadPoint(0, 0), 10, new CadPoint(50, 0), 10);

        tangents.ShouldContain(t => Math.Abs(t.T1.Y - 10) < Tol && Math.Abs(t.T2.Y - 10) < Tol && Math.Abs(t.T1.X) < Tol && Math.Abs(t.T2.X - 50) < Tol);
    }

    private static CadDocument TwoCircles(out CadCircle a, out CadCircle b)
    {
        var doc = new CadDocument();
        a = (CadCircle)doc.Add(new CadCircle(0, "0", new CadPoint(0, 0), 10));
        b = (CadCircle)doc.Add(new CadCircle(0, "0", new CadPoint(60, 0), 15));
        return doc;
    }

    [Fact]
    public void Snap_OdgodjenaTangenta_PrvaTockaNudiNajblizuTockuKruznice()
    {
        var doc = TwoCircles(out var a, out _);

        var hit = CadSnap.Find(doc, new CadPoint(7.5, 7.5), 3, CadSnapKinds.Tangent, deferTangent: true).ShouldNotBeNull();

        hit.Kind.ShouldBe(CadSnapKinds.Tangent);
        hit.EntityId.ShouldBe(a.Id);
        Dist(a.Center, hit.Point).ShouldBe(a.Radius, 1e-7);
    }

    [Fact]
    public void Snap_BezOdgodeNaPrvojTocki_TanNemaPonude()
    {
        var doc = TwoCircles(out _, out _);

        CadSnap.Find(doc, new CadPoint(7.5, 7.5), 3, CadSnapKinds.Tangent).ShouldBeNull();
    }

    [Fact]
    public void Snap_DrugaTocka_DajeTockuDodiraZajednickeTangenteNaDrugojKruznici()
    {
        var doc = TwoCircles(out var a, out var b);

        // pokazivač blizu gornjeg dijela druge kružnice, prva kružnica je odgođena
        var hit = CadSnap.Find(
            doc, new CadPoint(60, 14), 4, CadSnapKinds.Tangent, basePoint: new CadPoint(0, 10), deferredTangent: a).ShouldNotBeNull();

        hit.Kind.ShouldBe(CadSnapKinds.Tangent);
        hit.EntityId.ShouldBe(b.Id);
        Dist(b.Center, hit.Point).ShouldBe(b.Radius, 1e-7);

        // točka mora biti kraj prave zajedničke tangente: postoji par (T1 na A, T2 = točka)
        var tangents = CadTangent.CommonTangents(a.Center, a.Radius, b.Center, b.Radius);
        tangents.ShouldContain(t => Dist(t.T2, hit.Point) < 1e-7);
    }

    [Fact]
    public void Snap_DrugaTocka_NeNudiTangentuNaIstuKruznicu()
    {
        var doc = TwoCircles(out var a, out _);

        // pokazivač je uz PRVU (odgođenu) kružnicu: zajednička tangenta s njom samom ne postoji
        var hit = CadSnap.Find(doc, new CadPoint(0, 10), 2, CadSnapKinds.Tangent, basePoint: new CadPoint(0, 10), deferredTangent: a);

        hit.ShouldBeNull();
    }

    [Fact]
    public void TouchFrom_VracaTockuDodiraTangenteIzVanjskeTocke()
    {
        var circle = new CadCircle(1, "0", new CadPoint(0, 0), 10);
        var from = new CadPoint(30, 0);

        var touch = CadTangent.TouchFrom(circle, from, new CadPoint(5, 10)).ShouldNotBeNull();

        Dist(circle.Center, touch).ShouldBe(10, 1e-7);
        Dot(circle.Center, touch, touch, from).ShouldBe(0, 1e-6);
        touch.Y.ShouldBeGreaterThan(0); // bliža pokazivaču (gornje rješenje)
    }

    [Fact]
    public void TouchFrom_TockaUnutarKruznice_NemaTangente()
        => CadTangent.TouchFrom(new CadCircle(1, "0", new CadPoint(0, 0), 10), new CadPoint(2, 0), new CadPoint(0, 0)).ShouldBeNull();

    [Fact]
    public void TouchFrom_Dužina_NijePodrzana()
        => CadTangent.TouchFrom(new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(5, 0)), new CadPoint(2, 5), new CadPoint(0, 0)).ShouldBeNull();
}
