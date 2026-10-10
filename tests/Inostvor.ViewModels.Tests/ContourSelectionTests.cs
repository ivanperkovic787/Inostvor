using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Grafički odabir kontura (Single Part): pogađanje po stvarnoj geometriji, Ctrl, Window/Crossing, prag klika,
/// neovisnost o mjerilu, desni klik i „iste kružne rupe". Vanjski obris se NIKAD ne odabire.
/// </summary>
public sealed class ContourSelectionTests
{
    // Dio 100×100: Outer 0; kružne rupe A(1) i B(2) r=10; kvadratna rupa C(3); velika rupa E(4) s otokom (5, Outer)
    // i rupom F(6) u otoku; otvorena linija (7).
    private const int A = 1, B = 2, C = 3, E = 4, Island = 5, F = 6, Open = 7;

    private static ContourSelection Build()
    {
        var selection = new ContourSelection();
        selection.SetContours(
        [
            Rect(0, 0, 0, 100, 100, ContourKind.Outer),
            Circle(A, 30, 30, 10),
            Circle(B, 70, 30, 10),
            Rect(C, 60, 60, 90, 90, ContourKind.Hole),
            Rect(E, 10, 55, 50, 95, ContourKind.Hole),
            Rect(Island, 20, 65, 40, 85, ContourKind.Outer),
            Rect(F, 25, 70, 35, 80, ContourKind.Hole),
            new Contour(Open, new Polyline2([new LineSeg(new Point2(5, 5), new Point2(20, 5))]), "0", ContourKind.Open, false),
        ]);
        return selection;
    }

    private static void Click(ContourSelection s, double x, double y, bool ctrl = false, double scale = 10)
    {
        s.Press(new Point2(x, y), ctrl, scale);
        s.Release(new Point2(x, y));
    }

    private static void Drag(ContourSelection s, double x0, double y0, double x1, double y1, bool ctrl = false, double scale = 10)
    {
        s.Press(new Point2(x0, y0), ctrl, scale);
        s.Move(new Point2(x1, y1));
        s.Release(new Point2(x1, y1));
    }

    // ---- Pogađanje ----

    [Fact]
    public void Pogadjanje_UnutarRupe()
        => Build().HitTest(new Point2(30, 30), 0.5).ShouldBe(A);

    [Fact]
    public void Pogadjanje_UgnijezdeneKonture_NajmanjaRupa()
    {
        var s = Build();
        s.HitTest(new Point2(30, 75), 0.5).ShouldBe(F, "unutar E i F → najmanja");
        s.HitTest(new Point2(15, 60), 0.5).ShouldBe(E);
    }

    [Fact]
    public void Pogadjanje_OtvorenaKontura_PoBlizini()
    {
        var s = Build();
        s.HitTest(new Point2(10, 5.5), 1.0).ShouldBe(Open);
        s.HitTest(new Point2(10, 8.0), 1.0).ShouldBeNull();
    }

    [Fact]
    public void Pogadjanje_VanjskiObrisIOtokNikad()
    {
        var s = Build();
        s.HitTest(new Point2(55, 50), 0.5).ShouldBeNull("metal");
        s.HitTest(new Point2(0, 50), 1.0).ShouldBeNull("linija vanjskog obrisa");
        s.HitTest(new Point2(20, 75), 0.5).ShouldBe(E, "linija otoka nije odabirljiva — pogađa se rupa oko njega");
    }

    // ---- Klik i Ctrl ----

    [Fact]
    public void Klik_ZamjenjujeOdabir()
    {
        var s = Build();
        Click(s, 30, 30);
        s.SelectedIds.ShouldBe([A]);
        Click(s, 70, 30);
        s.SelectedIds.ShouldBe([B]);
    }

    [Fact]
    public void CtrlKlik_DodajePaUklanja()
    {
        var s = Build();
        Click(s, 30, 30);
        Click(s, 70, 30, ctrl: true);
        s.SelectedIds.ShouldBe([A, B], ignoreOrder: true);
        Click(s, 30, 30, ctrl: true);
        s.SelectedIds.ShouldBe([B]);
    }

    [Fact]
    public void KlikUPrazno_Ponistava_CtrlKlikUPrazno_Cuva()
    {
        var s = Build();
        Click(s, 30, 30);
        Click(s, 55, 50, ctrl: true);
        s.SelectedIds.ShouldBe([A], "Ctrl+klik u prazno ne briše odabir");
        Click(s, 55, 50);
        s.Count.ShouldBe(0);
    }

    // ---- Okvir ----

    [Fact]
    public void Window_SamoCijeleUnutra()
    {
        var s = Build();
        Drag(s, 15, 15, 85, 45);   // udesno = Window
        s.SelectedIds.ShouldBe([A, B], ignoreOrder: true);
    }

    [Fact]
    public void Crossing_HvataPresjeceneIDodirnute_WindowIstogOkviraNista()
    {
        var s = Build();
        Drag(s, 85, 45, 35, 25);   // ulijevo = Crossing; okvir 35..85 × 25..45 siječe A i B
        s.SelectedIds.ShouldBe([A, B], ignoreOrder: true);

        Drag(s, 35, 25, 85, 45);   // isti okvir udesno = Window → ni jedna nije cijela unutra
        s.Count.ShouldBe(0);
    }

    [Fact]
    public void Okvir_VanjskiObrisIOtokNikad()
    {
        var s = Build();
        Drag(s, -10, -10, 110, 110);
        s.SelectedIds.ShouldBe([A, B, C, E, F, Open], ignoreOrder: true);
    }

    [Fact]
    public void CtrlOkvir_PrebacujeOdabir_ObicniZamjenjuje()
    {
        var s = Build();
        Click(s, 30, 30);
        Drag(s, 15, 15, 85, 45, ctrl: true);   // A se uklanja, B dodaje
        s.SelectedIds.ShouldBe([B]);

        Drag(s, 55, 55, 95, 95);   // obični okvir zamjenjuje
        s.SelectedIds.ShouldBe([C]);
    }

    [Fact]
    public void MaliPomak_NijeOkvir_NegoKlik()
    {
        var s = Build();
        s.Press(new Point2(30, 30), false, 10);   // 10 px/mm → prag 0,4 mm
        s.Move(new Point2(30.1, 30));               // 1 px
        s.Band.ShouldBeNull();
        s.Release(new Point2(30.1, 30));
        s.SelectedIds.ShouldBe([A]);
    }

    [Fact]
    public void Okvir_NeovisanOMjerilu()
    {
        var a = Build();
        var b = Build();
        Drag(a, 85, 45, 35, 25, scale: 0.5);
        Drag(b, 85, 45, 35, 25, scale: 80);
        a.SelectedIds.ShouldBe(b.SelectedIds, ignoreOrder: true);
    }

    [Fact]
    public void Okvir_PrikazujeSeDokTraje_ISmjerOdredjujeVrstu()
    {
        var s = Build();
        s.Press(new Point2(85, 45), false, 10);
        s.Move(new Point2(35, 25));
        s.Band.ShouldNotBeNull();
        s.Band!.IsCrossing.ShouldBeTrue();
        s.Release(new Point2(35, 25));
        s.Band.ShouldBeNull();
    }

    // ---- Desni klik ----

    [Fact]
    public void DesniKlik_NeodabranaKontura_PostajeJediniOdabir()
    {
        var s = Build();
        Click(s, 30, 30);
        s.PrepareContextMenu(new Point2(70, 30), 10).ShouldBeTrue();
        s.SelectedIds.ShouldBe([B]);
    }

    [Fact]
    public void DesniKlik_OdabranaKontura_CuvaVisestrukiOdabir()
    {
        var s = Build();
        Drag(s, 15, 15, 85, 45);
        s.PrepareContextMenu(new Point2(30, 30), 10).ShouldBeTrue();
        s.SelectedIds.ShouldBe([A, B], ignoreOrder: true);
    }

    [Fact]
    public void DesniKlik_Prazno_SOdabiromOtvara_BezOdabiraNista()
    {
        var s = Build();
        s.PrepareContextMenu(new Point2(55, 50), 10).ShouldBeFalse();
        Click(s, 30, 30);
        s.PrepareContextMenu(new Point2(55, 50), 10).ShouldBeTrue();
        s.SelectedIds.ShouldBe([A]);
    }

    // ---- Iste kružne rupe ----

    [Fact]
    public void IsteKruzneRupe_SamoKruzne_UnutarTolerancije()
    {
        var s = Build();
        Click(s, 30, 30);
        s.HasSelectedCircularHole.ShouldBeTrue();
        s.SelectSameSizeCircularHoles();
        s.SelectedIds.ShouldBe([A, B], ignoreOrder: true);

        Click(s, 75, 75);   // kvadratna rupa C
        s.HasSelectedCircularHole.ShouldBeFalse();
    }

    [Fact]
    public void IsteKruzneRupe_RazlicitPolumjer_NeUlazi()
    {
        var s = new ContourSelection();
        s.SetContours([Circle(1, 10, 10, 5), Circle(2, 30, 10, 5.005), Circle(3, 50, 10, 5.02)]);
        Click(s, 10, 10);
        s.SelectSameSizeCircularHoles();
        s.SelectedIds.ShouldBe([1, 2], ignoreOrder: true, "±0,01 mm");
    }

    // ---- Promjena kontura ----

    [Fact]
    public void SetContours_ZadrzavaSamoPostojece()
    {
        var s = Build();
        Drag(s, 15, 15, 85, 45);
        s.SetContours([Circle(B, 70, 30, 10)]);
        s.SelectedIds.ShouldBe([B]);
    }

    // ---- pomoćno ----

    private static Contour Rect(int id, double x0, double y0, double x1, double y1, ContourKind kind)
        => new(id, new Polyline2(
        [
            new LineSeg(new Point2(x0, y0), new Point2(x1, y0)),
            new LineSeg(new Point2(x1, y0), new Point2(x1, y1)),
            new LineSeg(new Point2(x1, y1), new Point2(x0, y1)),
            new LineSeg(new Point2(x0, y1), new Point2(x0, y0)),
        ]), "0", kind, false);

    private static Contour Circle(int id, double cx, double cy, double r)
        => new(id, new Polyline2(
        [
            new ArcSeg(new Point2(cx, cy), r, 0.0, Math.PI),
            new ArcSeg(new Point2(cx, cy), r, Math.PI, Math.PI),
        ]), "0", ContourKind.Hole, false);
}
