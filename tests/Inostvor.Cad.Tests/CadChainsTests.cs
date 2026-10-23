using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>C1 izrez 2 (Shift+klik): lanac spojenih entiteta u modelu.</summary>
public sealed class CadChainsTests
{
    private static CadLine L(CadDocument d, double x1, double y1, double x2, double y2, string layer = "0")
        => (CadLine)d.Add(new CadLine(0, layer, new CadPoint(x1, y1), new CadPoint(x2, y2)));

    [Fact]
    public void Pravokutnik_IzCetiriLinije_JeJedanLanac_SeparatnaLinijaNije()
    {
        var d = new CadDocument();
        var a = L(d, 0, 0, 10, 0);
        var b = L(d, 10, 0, 10, 10);
        var c = L(d, 10, 10, 0, 10);
        var e = L(d, 0, 10, 0, 0);
        var far = L(d, 50, 50, 60, 50);

        var chain = CadChains.ConnectedIds(d, c.Id);

        chain.ShouldBe(new[] { a.Id, b.Id, c.Id, e.Id });
        chain.ShouldNotContain(far.Id);
    }

    [Fact]
    public void LinijaILuk_SeSpajaju_PoKrajevima()
    {
        var d = new CadDocument();
        var line = L(d, 5, 0, 10, 0);
        // Luk radijusa 5 sa sredistem (5,0): od 0 do 180 stupnjeva; pocetak (10,0), kraj (0,0).
        var arc = d.Add(new CadArc(0, "0", new CadPoint(5, 0), 5, 0, 180));

        CadChains.ConnectedIds(d, line.Id).ShouldBe(new[] { line.Id, arc.Id });
    }

    [Fact]
    public void ZatvoreniEntiteti_SuSamostalniLanci()
    {
        var d = new CadDocument();
        var circle = d.Add(new CadCircle(0, "0", new CadPoint(0, 0), 5));
        var line = L(d, 5, 0, 20, 0); // dodiruje kruznicu, ali kruznica nema krajeva
        var closedPoly = d.Add(new CadPolyline(0, "0", [new CadVertex(0, 0, 0), new CadVertex(5, 0, 0), new CadVertex(5, 5, 0)], Closed: true));
        var fullEllipse = d.Add(new CadEllipse(0, "0", new CadPoint(30, 0), new CadPoint(5, 0), 0.5, 0, 2 * Math.PI));

        CadChains.ConnectedIds(d, circle.Id).ShouldBe(new[] { circle.Id });
        CadChains.ConnectedIds(d, closedPoly.Id).ShouldBe(new[] { closedPoly.Id });
        CadChains.ConnectedIds(d, fullEllipse.Id).ShouldBe(new[] { fullEllipse.Id });
        CadChains.ConnectedIds(d, line.Id).ShouldBe(new[] { line.Id });
    }

    [Fact]
    public void OtvorenaPolilinija_SeSpajaNaKrajevima()
    {
        var d = new CadDocument();
        var poly = d.Add(new CadPolyline(0, "0", [new CadVertex(0, 0, 0), new CadVertex(5, 0, 0), new CadVertex(5, 5, 0)], Closed: false));
        var tail = L(d, 5, 5, 0, 5);

        CadChains.ConnectedIds(d, tail.Id).ShouldBe(new[] { poly.Id, tail.Id });
    }

    [Fact]
    public void Tolerancija_RazlikujeBlizuIDaleko()
    {
        var d = new CadDocument();
        var a = L(d, 0, 0, 10, 0);
        var near = L(d, 10.04, 0, 20, 0); // procjep 0,04 < 0,05
        var far = L(d, 20.2, 0, 30, 0);   // procjep 0,2 > 0,05

        var chain = CadChains.ConnectedIds(d, a.Id);

        chain.ShouldBe(new[] { a.Id, near.Id });
        chain.ShouldNotContain(far.Id);
        CadChains.ConnectedIds(d, a.Id, 0.3).ShouldBe(new[] { a.Id, near.Id, far.Id });
    }

    [Fact]
    public void ZakljucaniISkriveniSlojevi_NisuUChainu_INijeMoguciPocetak()
    {
        var d = new CadDocument();
        d.AddLayer(new CadLayer("LOCKED", Locked: true));
        d.AddLayer(new CadLayer("HIDDEN", Visible: false));
        var a = L(d, 0, 0, 10, 0);
        var locked = L(d, 10, 0, 20, 0, "LOCKED");
        var hidden = L(d, 0, 0, -10, 0, "HIDDEN");

        CadChains.ConnectedIds(d, a.Id).ShouldBe(new[] { a.Id });
        CadChains.ConnectedIds(d, locked.Id).ShouldBeEmpty();
        CadChains.ConnectedIds(d, hidden.Id).ShouldBeEmpty();
        CadChains.ConnectedIds(d, 9999).ShouldBeEmpty();
    }
}
