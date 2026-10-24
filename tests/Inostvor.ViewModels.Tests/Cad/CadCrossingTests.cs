using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Izrez 8b: Crossing po STVARNOJ geometriji (kontura iz CAD scene + ContourSelection.Touches), Window nepromijenjen.
/// Okvir se vuce izmedju DVA kuta u svjetskim koordinatama: Crossing = zdesna nalijevo (pritisak u gornjem desnom kutu),
/// Window = slijeva nadesno. Kutevi su uvijek daleko od geometrije, da pritisak ne pogodi entitet.
/// </summary>
public sealed class CadCrossingTests
{
    private sealed class FakeLoader(CadDocument doc) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => new(doc, null);
    }

    private static CadViewerViewModel Open(CadDocument doc)
    {
        var vm = new CadViewerViewModel(new FakeLoader(doc));
        vm.Open("x.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return vm;
    }

    private static void Drag(CadViewerViewModel vm, Point2 from, Point2 to)
    {
        vm.PointerPressed(from, ctrl: false, shift: false);
        vm.PointerMoved(to);
        vm.PointerReleased(to);
    }

    /// <summary>Crossing: povlacenje zdesna nalijevo preko okvira [minX..maxX] x [minY..maxY].</summary>
    private static int[] Crossing(CadViewerViewModel vm, double minX, double minY, double maxX, double maxY)
    {
        Drag(vm, new Point2(maxX, maxY), new Point2(minX, minY));
        return [.. vm.SelectedIds.OrderBy(x => x)];
    }

    /// <summary>Window: povlacenje slijeva nadesno.</summary>
    private static int[] Window(CadViewerViewModel vm, double minX, double minY, double maxX, double maxY)
    {
        Drag(vm, new Point2(minX, minY), new Point2(maxX, maxY));
        return [.. vm.SelectedIds.OrderBy(x => x)];
    }

    private static CadSpline Spline(IReadOnlyList<CadPoint> approx, bool closed = false)
        => new(0, "0", 1, [0.0, 0, 1, 1], [approx[0], approx[^1]], null, closed, approx, 0.005);

    private static CadPolyline Square(double x, double y, double s) => new(
        0, "0", [new CadVertex(x, y, 0), new CadVertex(x + s, y, 0), new CadVertex(x + s, y + s, 0), new CadVertex(x, y + s, 0)], Closed: true);

    // ---- Linija ----------------------------------------------------------------------------------------------------

    [Fact]
    public void Linija_Dijagonala_BoxSijeceProzor_LinijaNe_NijeOdabrana()
    {
        var doc = new CadDocument();
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 100)));
        var vm = Open(doc);

        // box linije pokriva prozor, ali linija y=x prolazi daleko od [60..90] x [10..30]
        Crossing(vm, 60, 10, 90, 30).ShouldBeEmpty();
    }

    [Fact]
    public void Linija_Dijagonala_StvarnoSijeceProzor_Odabrana()
    {
        var doc = new CadDocument();
        var line = doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 100)));
        var vm = Open(doc);

        Crossing(vm, 40, 40, 60, 50).ShouldBe([line.Id]);
    }

    // ---- Kruznica / luk / elipsa ------------------------------------------------------------------------------------

    [Fact]
    public void Kruznica_ProzorUSupljini_NijeOdabrana_ProzorNaPrstenu_Jest_CijelaUnutra_Jest()
    {
        var doc = new CadDocument();
        var circle = doc.Add(new CadCircle(0, "0", new CadPoint(50, 50), 40));
        var vm = Open(doc);

        Crossing(vm, 45, 45, 55, 55).ShouldBeEmpty();               // supljina, bez dodira
        Crossing(vm, 85, 45, 95, 55).ShouldBe([circle.Id]);          // sijece prsten (x = 90)
        Crossing(vm, 0, 0, 100, 100).ShouldBe([circle.Id]);          // cijela unutra
    }

    [Fact]
    public void Luk_ProzorPodLukom_Ne_ProzorNaLuku_Da()
    {
        var doc = new CadDocument();
        var arc = doc.Add(new CadArc(0, "0", new CadPoint(50, 0), 40, 0, 180)); // gornja polovica kruznice
        var vm = Open(doc);

        Crossing(vm, 45, 5, 55, 15).ShouldBeEmpty();                 // ispod luka, unutar njegovog boxa
        Crossing(vm, 45, 30, 55, 50).ShouldBe([arc.Id]);             // sijece vrh luka (50, 40)
    }

    [Fact]
    public void Elipsa_ProzorUSupljini_Ne_ProzorNaElipsi_Da()
    {
        var doc = new CadDocument();
        var ellipse = doc.Add(new CadEllipse(0, "0", new CadPoint(50, 50), new CadPoint(40, 0), 0.5, 0, 2 * Math.PI));
        var vm = Open(doc);

        Crossing(vm, 45, 45, 55, 55).ShouldBeEmpty();
        Crossing(vm, 85, 45, 95, 55).ShouldBe([ellipse.Id]);         // desni vrh elipse (90, 50)
    }

    // ---- Polilinija / SPLINE ----------------------------------------------------------------------------------------

    [Fact]
    public void ZatvorenaPolilinija_ProzorUSupljini_Ne_NaBridu_Da_Obuhvacena_Da_Vanjski_Ne()
    {
        var doc = new CadDocument();
        var square = doc.Add(Square(0, 0, 100));
        var vm = Open(doc);

        Crossing(vm, 40, 40, 60, 60).ShouldBeEmpty();                // supljina velike konture
        Crossing(vm, 90, 40, 110, 60).ShouldBe([square.Id]);         // sijece brid x = 100
        Crossing(vm, -10, -10, 110, 110).ShouldBe([square.Id]);      // potpuno unutra
    }

    [Fact]
    public void Polilinija_SBulgeom_ProzorUKonkavnojStrani_Ne()
    {
        var doc = new CadDocument();
        // dva vrha povezana polukruznicom (bulge -1): luk ide IZNAD tetive (0,0)-(100,0), vrh u (50, 50)
        var poly = doc.Add(new CadPolyline(0, "0", [new CadVertex(0, 0, -1), new CadVertex(100, 0, 0)], Closed: false));
        var vm = Open(doc);

        // box polilinije je [0..100] x [0..50]; prozor je unutar polukruga, daleko od luka
        Crossing(vm, 45, 10, 55, 20).ShouldBeEmpty();
        // prozor na vrhu luka
        Crossing(vm, 45, 40, 55, 60).ShouldBe([poly.Id]);
    }

    [Fact]
    public void Spline_ProzorIspodVala_Ne_NaValu_Da()
    {
        var doc = new CadDocument();
        var spline = doc.Add(Spline([new CadPoint(0, 0), new CadPoint(25, 40), new CadPoint(50, 0), new CadPoint(75, 40), new CadPoint(100, 0)]));
        var vm = Open(doc);

        Crossing(vm, 20, 5, 30, 15).ShouldBeEmpty();                 // u boxu, ali ispod luka vala
        Crossing(vm, 10, 30, 20, 45).ShouldBe([spline.Id]);          // sijece prvi segment
    }

    // ---- Dodir, unutra, vani, degenerirano, plosnati prozor, slojevi, Window -----------------------------------------

    [Fact]
    public void Dodir_KrajnjaTockaLinijeNaRubuProzora_OdabranaJe()
    {
        var doc = new CadDocument();
        var line = doc.Add(new CadLine(0, "0", new CadPoint(30, 10), new CadPoint(60, 10)));
        var vm = Open(doc);

        Crossing(vm, 0, 0, 30, 20).ShouldBe([line.Id]);              // krajnja tocka (30, 10) lezi tocno na rubu x = 30
    }

    [Fact]
    public void PotpunoUnutarnja_OdabranaJeUCrossingu_PotpunoVanjska_Nije()
    {
        var doc = new CadDocument();
        var inner = doc.Add(new CadCircle(0, "0", new CadPoint(20, 20), 5));
        doc.Add(new CadLine(0, "0", new CadPoint(200, 200), new CadPoint(210, 200)));
        var vm = Open(doc);

        Crossing(vm, 0, 0, 40, 40).ShouldBe([inner.Id]);
        Crossing(vm, 100, 100, 140, 140).ShouldBeEmpty();
    }

    [Fact]
    public void Degeneriran_EntitetBezKonture_ZadrzavaPonasanjePoBoxu()
    {
        var doc = new CadDocument();
        var point = doc.Add(new CadLine(0, "0", new CadPoint(50, 50), new CadPoint(50, 50)));
        doc.Add(new CadLine(0, "0", new CadPoint(200, 200), new CadPoint(220, 200)));
        var vm = Open(doc);

        vm.LastBuild!.SkippedDegenerate.ShouldBe(1);                 // nema konture za degeneriranu liniju
        Crossing(vm, 45, 45, 55, 55).ShouldBe([point.Id]);
        Crossing(vm, 100, 100, 120, 120).ShouldBeEmpty();
    }

    [Fact]
    public void PlosnatProzor_VodoravnoPovucen_RadiPoGeometriji()
    {
        var doc = new CadDocument();
        var diagonal = doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 100)));
        doc.Add(new CadCircle(0, "0", new CadPoint(50, 150), 20));
        var vm = Open(doc);

        Crossing(vm, 40, 50, 60, 50).ShouldBe([diagonal.Id]);        // plosnati prozor y = 50 sijece dijagonalu u (50, 50)
        Crossing(vm, 40, 150, 60, 150).ShouldBeEmpty();              // plosnati prozor u supljini kruznice
        Crossing(vm, 60, 10, 90, 10).ShouldBeEmpty();                // y = 10, daleko od dijagonale (x = 10)
    }

    [Fact]
    public void ZakljucaniSloj_NijeOdabranUCrossingu()
    {
        var doc = new CadDocument();
        doc.AddLayer(new CadLayer("LOCKED", Locked: true));
        var open = doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 100)));
        doc.Add(new CadLine(0, "LOCKED", new CadPoint(0, 100), new CadPoint(100, 0)));
        var vm = Open(doc);

        Crossing(vm, 40, 45, 60, 55).ShouldBe([open.Id]);            // obje dijagonale presijecaju, zakljucana se preskace
    }

    [Fact]
    public void Window_Nepromijenjen_SamoCijeleUnutra_BezObziraNaSupljinu()
    {
        var doc = new CadDocument();
        var circle = doc.Add(new CadCircle(0, "0", new CadPoint(50, 50), 40));
        var line = doc.Add(new CadLine(0, "0", new CadPoint(200, 0), new CadPoint(300, 100)));
        var vm = Open(doc);

        Window(vm, 45, 45, 55, 55).ShouldBeEmpty();                  // supljina, kruznica nije cijela unutra
        Window(vm, 0, 0, 100, 100).ShouldBe([circle.Id]);            // kruznica cijela unutra, linija izvan
        Window(vm, 150, -10, 310, 110).ShouldBe([line.Id]);
    }
}
