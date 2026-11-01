using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>ZOOM (opcije i povijest pogleda), LINE s odgođenom tangentom (zajednička tangenta) te DIMARC i osni križić (AXIS).</summary>
public sealed class CadZoomTangentDimTests
{
    private const double Tol = 1e-6;

    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private static CadViewerViewModel Open(Action<CadDocument>? fill = null)
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 0)));
        fill?.Invoke(doc);
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return vm;
    }

    private static void Type(CadViewerViewModel vm, string text) => vm.EnterCoordinates(text).ShouldBeTrue();

    private static void Click(CadViewerViewModel vm, double x, double y) => vm.PointerPressed(new Point2(x, y)).ShouldBeTrue();

    // ---------------------------------------------------------------------------------------------- ZOOM

    [Fact]
    public void Zoom_Faktor2_UdvostrucujeMjerilo_BezIzmjeneDokumenta()
    {
        var vm = Open();
        var before = vm.Viewport.Camera.Scale;

        vm.StartTool("ZOOM").ShouldBeTrue();
        Type(vm, "2");

        vm.Viewport.Camera.Scale.ShouldBe(before * 2, before * 1e-9);
        vm.IsToolActive.ShouldBeFalse();
        vm.IsDirty.ShouldBeFalse();
        vm.Document!.CanUndo.ShouldBeFalse();
    }

    [Fact]
    public void Zoom_Prozor_DvaKutaCentriraju_IPovecavaju()
    {
        var vm = Open();
        var before = vm.Viewport.Camera.Scale;

        vm.StartTool("ZOOM");
        Click(vm, 0, 0);
        Click(vm, 10, 10);

        vm.Viewport.Camera.Scale.ShouldBeGreaterThan(before * 4);
        vm.Viewport.Camera.Center.X.ShouldBe(5, Tol);
        vm.Viewport.Camera.Center.Y.ShouldBe(5, Tol);
        vm.IsToolActive.ShouldBeFalse();
    }

    [Fact]
    public void Zoom_ProzorBezPovrsine_ObavijestiINaredbaOstaje()
    {
        var vm = Open();
        var before = vm.Viewport.Camera.Scale;

        vm.StartTool("ZOOM");
        Click(vm, 0, 0);
        Click(vm, 10, 0); // ista Y: nema površine

        vm.IsToolActive.ShouldBeTrue();
        vm.Viewport.Camera.Scale.ShouldBe(before, 1e-12);
    }

    [Fact]
    public void Zoom_Previous_VracaPrethodniPogled()
    {
        var vm = Open();
        var scale = vm.Viewport.Camera.Scale;
        var center = vm.Viewport.Camera.Center;
        vm.StartTool("ZOOM");
        Type(vm, "4");

        vm.StartTool("ZOOM");
        Type(vm, "P");

        vm.Viewport.Camera.Scale.ShouldBe(scale, scale * 1e-9);
        vm.Viewport.Camera.Center.X.ShouldBe(center.X, Tol);
        vm.Viewport.Camera.Center.Y.ShouldBe(center.Y, Tol);
        vm.IsToolActive.ShouldBeFalse();
    }

    [Fact]
    public void Zoom_Previous_BezPovijesti_NaredbaOstajeAktivna()
    {
        var vm = Open();
        var scale = vm.Viewport.Camera.Scale;

        vm.StartTool("ZOOM");
        vm.EnterCoordinates("P");

        vm.IsToolActive.ShouldBeTrue();
        vm.Viewport.Camera.Scale.ShouldBe(scale, 1e-12);
    }

    [Fact]
    public void Zoom_Extents_VracaCijeliCrtez()
    {
        var vm = Open();
        var fit = vm.Viewport.Camera.Scale;
        vm.StartTool("ZOOM");
        Type(vm, "8");

        vm.StartTool("ZOOM");
        Type(vm, "E");

        vm.Viewport.Camera.Scale.ShouldBe(fit, fit * 1e-9);
        vm.IsToolActive.ShouldBeFalse();
    }

    [Fact]
    public void Zoom_Center_SredisteIVisina()
    {
        var vm = Open();
        vm.StartTool("ZOOM");
        Type(vm, "C");
        Click(vm, 20, 0);
        Type(vm, "50");

        vm.Viewport.Camera.Center.X.ShouldBe(20, Tol);
        vm.Viewport.Camera.Center.Y.ShouldBe(0, Tol);
        (vm.Viewport.Camera.ViewportHeight / vm.Viewport.Camera.Scale).ShouldBe(50, 1e-6);
        vm.IsToolActive.ShouldBeFalse();
    }

    [Fact]
    public void Zoom_NeispravanFaktor_NaredbaOstaje()
    {
        var vm = Open();
        var scale = vm.Viewport.Camera.Scale;
        vm.StartTool("ZOOM");

        vm.EnterCoordinates("-3");

        vm.IsToolActive.ShouldBeTrue();
        vm.Viewport.Camera.Scale.ShouldBe(scale, 1e-12);
    }

    [Fact]
    public void Zoom_Povijest_JeOgranicenaNa20Koraka()
    {
        var vm = Open();
        var fit = vm.Viewport.Camera.Scale;
        for (var i = 0; i < 25; i++)
        {
            vm.StartTool("ZOOM");
            Type(vm, "1.01");
        }

        var undone = 0;
        for (var i = 0; i < 30; i++)
        {
            vm.StartTool("ZOOM");
            vm.EnterCoordinates("P");
            if (!vm.IsToolActive)
            {
                undone++;
            }
            else
            {
                vm.CancelGesture();
                break;
            }
        }

        undone.ShouldBe(20);
        vm.Viewport.Camera.Scale.ShouldBeGreaterThan(fit); // 25 koraka naprijed, samo 20 nazad
    }

    // ----------------------------------------------------------------------- LINE + odgođena tangenta

    private static CadToolEnv Env(CadDocument doc) => new(doc, "0", () => []);

    [Fact]
    public void LineTool_PrvaTockaTanOdgadjaTangentu_DrugaDajeZajednickuTangentu()
    {
        var doc = new CadDocument();
        var a = (CadCircle)doc.Add(new CadCircle(0, "0", new CadPoint(0, 0), 10));
        var b = (CadCircle)doc.Add(new CadCircle(0, "0", new CadPoint(60, 0), 15));
        var env = Env(doc);
        var tool = new CadLineTool();

        tool.DefersTangent.ShouldBeTrue();
        tool.NoteSnap(env, CadSnapKinds.Tangent, a.Id);
        tool.Point(env, new Point2(0, 10)); // bilo koja točka na A
        tool.DefersTangent.ShouldBeFalse();
        tool.DeferredTangent.ShouldBe(a);

        // druga točka je točka dodira zajedničke tangente na B (gornja vanjska: y = 15 za r=15?) — uzmi stvarnu iz CommonTangents
        var target = CadTangent.CommonTangents(a.Center, a.Radius, b.Center, b.Radius)
            .Select(t => t.T2).OrderByDescending(p => p.Y).First();
        var outcome = tool.Point(env, new Point2(target.X, target.Y));

        var line = outcome.Edit.ShouldNotBeNull().Add.Single().ShouldBeOfType<CadLine>();
        // početak mora biti na A, kraj na B, a pravac tangentan na obje
        Math.Abs(Math.Sqrt((line.Start.X * line.Start.X) + (line.Start.Y * line.Start.Y)) - 10).ShouldBeLessThan(1e-6);
        Math.Abs(Math.Sqrt(Math.Pow(line.End.X - 60, 2) + (line.End.Y * line.End.Y)) - 15).ShouldBeLessThan(1e-6);
        var dx = line.End.X - line.Start.X;
        var dy = line.End.Y - line.Start.Y;
        ((line.Start.X * dx) + (line.Start.Y * dy)).ShouldBe(0, 1e-5);
        (((line.End.X - 60) * dx) + (line.End.Y * dy)).ShouldBe(0, 1e-5);
    }

    [Fact]
    public void LineTool_TanSDrugomTockomIzvanKruznice_TangentaIzTockeNaPrvuKruznicu()
    {
        var doc = new CadDocument();
        var a = (CadCircle)doc.Add(new CadCircle(0, "0", new CadPoint(0, 0), 10));
        var env = Env(doc);
        var tool = new CadLineTool();
        tool.NoteSnap(env, CadSnapKinds.Tangent, a.Id);
        tool.Point(env, new Point2(0, 10));

        var outcome = tool.Point(env, new Point2(40, 0));

        var line = outcome.Edit.ShouldNotBeNull().Add.Single().ShouldBeOfType<CadLine>();
        line.End.ShouldBe(new CadPoint(40, 0));
        Math.Sqrt((line.Start.X * line.Start.X) + (line.Start.Y * line.Start.Y)).ShouldBe(10, 1e-6);
        ((line.Start.X * (line.End.X - line.Start.X)) + (line.Start.Y * (line.End.Y - line.Start.Y))).ShouldBe(0, 1e-5);
    }

    [Fact]
    public void LineTool_ObicnaPrvaTocka_NemaOdgodeneTangente()
    {
        var doc = new CadDocument();
        var a = (CadCircle)doc.Add(new CadCircle(0, "0", new CadPoint(0, 0), 10));
        var env = Env(doc);
        var tool = new CadLineTool();
        tool.NoteSnap(env, CadSnapKinds.Endpoint, a.Id);
        tool.Point(env, new Point2(3, 3));

        tool.DeferredTangent.ShouldBeNull();
        var line = tool.Point(env, new Point2(40, 0)).Edit.ShouldNotBeNull().Add.Single().ShouldBeOfType<CadLine>();
        line.Start.ShouldBe(new CadPoint(3, 3));
    }

    // ------------------------------------------------------------------------------- DIMARC i AXIS

    [Fact]
    public void DimArc_OdabirLukaPaPolozaj_StvaraKotuDuljineLukaNaSlojuDimension()
    {
        var vm = Open(d => d.Add(new CadArc(0, "0", new CadPoint(0, 50), 10, 0, 90)));
        var onArc = 10 * Math.Cos(Math.PI / 4);

        vm.StartTool("DIMARC").ShouldBeTrue();
        Click(vm, onArc, 50 + onArc); // odabir luka
        Click(vm, 14, 64); // položaj kote

        var dim = vm.Document!.Entities.OfType<CadDimension>().Single();
        dim.Kind.ShouldBe(CadDimKind.Arc);
        dim.Layer.ShouldBe("DIMENSION");
        CadDimGeometry.Measure(dim).ShouldBe(10 * Math.PI / 2, 1e-6);
        vm.IsToolActive.ShouldBeFalse();
    }

    [Fact]
    public void DimArc_OdabirNijeLuk_PorukaINaredbaOstaje()
    {
        var vm = Open();

        vm.StartTool("DIMARC");
        Click(vm, 50, 0); // dužina, ne luk

        vm.IsToolActive.ShouldBeTrue();
        vm.Document!.Entities.OfType<CadDimension>().ShouldBeEmpty();
    }

    [Fact]
    public void DimCenter_KruznicaDajeDvijeDuzineNaSlojuAxis()
    {
        var vm = Open(d => d.Add(new CadCircle(0, "0", new CadPoint(30, 40), 5)));

        vm.StartTool("DIMCENTER").ShouldBeTrue();
        Click(vm, 35, 40); // točka na kružnici

        var onAxis = vm.Document!.Entities.OfType<CadLine>().Where(l => l.Layer == CadDimension.AxisLayerName).ToList();
        onAxis.Count.ShouldBe(2);
        vm.Document.FindLayer(CadDimension.AxisLayerName).ShouldNotBeNull();
        onAxis.ShouldAllBe(l => Math.Abs(((l.Start.X + l.End.X) / 2) - 30) < Tol && Math.Abs(((l.Start.Y + l.End.Y) / 2) - 40) < Tol);
    }
}
