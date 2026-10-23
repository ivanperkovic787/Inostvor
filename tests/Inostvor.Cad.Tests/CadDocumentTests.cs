using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

public class CadDocumentTests
{
    [Fact]
    public void Add_DodjeljujeStabilneIdeve_ISlojMoraPostojati()
    {
        var doc = new CadDocument();
        var a = doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 1)));
        var b = doc.Add(new CadCircle(0, "0", new CadPoint(0, 0), 2));
        a.Id.ShouldNotBe(b.Id);
        doc.IsDirty.ShouldBeTrue();
        Should.Throw<InvalidOperationException>(() => doc.Add(new CadLine(0, "NEMA", new CadPoint(0, 0), new CadPoint(1, 1))));
    }

    [Fact]
    public void Remove_NeKoristiIdPonovno()
    {
        var doc = new CadDocument();
        var a = doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 1)));
        doc.Remove(a.Id).ShouldBeTrue();
        doc.Remove(a.Id).ShouldBeFalse();
        var b = doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 1)));
        b.Id.ShouldNotBe(a.Id);
    }

    [Fact]
    public void Slojevi_UpdateLayer_MijenjaSvojstva_IPostojiSloj0()
    {
        var doc = new CadDocument();
        doc.FindLayer("0").ShouldNotBeNull();
        doc.AddLayer(new CadLayer("REZ", 3));
        doc.UpdateLayer(new CadLayer("rez", 5, Visible: false, Locked: true));
        var l = doc.FindLayer("REZ")!;
        l.Name.ShouldBe("REZ");
        l.ColorIndex.ShouldBe(5);
        l.Visible.ShouldBeFalse();
        l.Locked.ShouldBeTrue();
        Should.Throw<InvalidOperationException>(() => doc.UpdateLayer(new CadLayer("NEMA")));
    }

    [Fact]
    public void DrawnBounds_IgnoriraSkriveniISlojZamrznut()
    {
        var doc = new CadDocument();
        doc.AddLayer(new CadLayer("SKRIVEN", Visible: false));
        doc.AddLayer(new CadLayer("ZAMRZNUT", Frozen: true));
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 10)));
        doc.Add(new CadLine(0, "SKRIVEN", new CadPoint(-100, -100), new CadPoint(-50, -50)));
        doc.Add(new CadLine(0, "ZAMRZNUT", new CadPoint(100, 100), new CadPoint(200, 200)));
        doc.DrawnBounds().ShouldBe(new CadBounds(0, 0, 10, 10));
        new CadDocument().DrawnBounds().ShouldBeNull();
    }

    [Fact]
    public void UnsupportedSummary_GrupiraPoTipu_IBrojiSve()
    {
        var doc = new CadDocument();
        doc.RegisterUnsupported(new UnsupportedEntity("REGION", "0", "A", "x"));
        doc.RegisterUnsupported(new UnsupportedEntity("REGION", "0", "B", "x"));
        doc.RegisterUnsupported(new UnsupportedEntity("SPLINE", "0", "C", "x"));
        doc.HasUnsupported.ShouldBeTrue();
        doc.IsDirty.ShouldBeFalse(); // evidencija nije izmjena crteža
        var s = doc.UnsupportedSummary();
        s.Count.ShouldBe(2);
        s[0].ShouldBe(new UnsupportedTypeCount("REGION", 2));
        s[1].ShouldBe(new UnsupportedTypeCount("SPLINE", 1));
    }

    [Fact]
    public void Selection_Toggle_Prune()
    {
        var doc = new CadDocument();
        var a = doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 1)));
        var sel = new CadSelection();
        sel.Toggle(a.Id);
        sel.Contains(a.Id).ShouldBeTrue();
        doc.Remove(a.Id);
        sel.Prune(doc);
        sel.Count.ShouldBe(0);
        sel.Toggle(7);
        sel.Toggle(7);
        sel.Count.ShouldBe(0);
    }

    [Fact]
    public void HitTester_Pick_NajbliziUnutarTolerancije_ZakljucanSlojSeNeOdabire()
    {
        var doc = new CadDocument();
        doc.AddLayer(new CadLayer("LOCK", Locked: true));
        var near = doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)));
        doc.Add(new CadLine(0, "LOCK", new CadPoint(0, 0.1), new CadPoint(10, 0.1)));
        CadHitTester.Pick(doc, new CadPoint(5, 0.05), 0.5)!.Id.ShouldBe(near.Id);
        CadHitTester.Pick(doc, new CadPoint(5, 5), 0.5).ShouldBeNull();
    }

    [Fact]
    public void HitTester_Window_Naspram_Crossing()
    {
        var doc = new CadDocument();
        var inside = doc.Add(new CadLine(0, "0", new CadPoint(1, 1), new CadPoint(2, 2)));
        var crossing = doc.Add(new CadLine(0, "0", new CadPoint(5, 5), new CadPoint(20, 20)));
        var window = new CadBounds(0, 0, 10, 10);
        var win = CadHitTester.PickWindow(doc, window, crossing: false);
        win.Count.ShouldBe(1);
        win[0].Id.ShouldBe(inside.Id);
        CadHitTester.PickWindow(doc, window, crossing: true).Select(e => e.Id).ShouldBe([inside.Id, crossing.Id]);
    }
}
