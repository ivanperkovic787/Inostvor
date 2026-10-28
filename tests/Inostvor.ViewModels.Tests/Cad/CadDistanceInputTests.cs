using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>DIST: točke se mogu upisati u naredbeni redak (X,Y · @dX,dY · @duljina&lt;kut), neovisno o osnapu.</summary>
public sealed class CadDistanceInputTests
{
    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private static CadViewerViewModel Open(bool command = true)
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 0)));
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        if (command)
        {
            vm.ToggleDistance();
        }

        return vm;
    }

    [Fact]
    public void Parser_Apsolutno_Relativno_Polarno()
    {
        CadInquiry.TryParsePoint("10,20", null, out var abs).ShouldBeTrue();
        abs.ShouldBe(new Point2(10, 20));

        CadInquiry.TryParsePoint(" -1.5 ; 2.25 ", null, out var sep).ShouldBeTrue();
        sep.ShouldBe(new Point2(-1.5, 2.25));

        CadInquiry.TryParsePoint("@5,-3", new Point2(10, 10), out var rel).ShouldBeTrue();
        rel.ShouldBe(new Point2(15, 7));

        CadInquiry.TryParsePoint("@10<90", new Point2(1, 1), out var polar).ShouldBeTrue();
        polar.X.ShouldBe(1, 1e-9);
        polar.Y.ShouldBe(11, 1e-9);
    }

    [Fact]
    public void Parser_Neispravno_IRelativnoBezPrethodneTocke_Odbija()
    {
        CadInquiry.TryParsePoint("abc", null, out _).ShouldBeFalse();
        CadInquiry.TryParsePoint("1,2,3", null, out _).ShouldBeFalse();
        CadInquiry.TryParsePoint("1", null, out _).ShouldBeFalse();
        CadInquiry.TryParsePoint("@5,5", null, out _).ShouldBeFalse();
        CadInquiry.TryParsePoint("NaN,1", null, out _).ShouldBeFalse();
    }

    [Fact]
    public void UpisaneDvijeTocke_DajuMjernuLinijuITekstUdaljenosti()
    {
        var vm = Open();

        vm.EnterCoordinates("0,0").ShouldBeTrue();
        vm.EnterCoordinates("30,40").ShouldBeTrue();

        vm.MeasureLine.ShouldBe(new SceneMeasureLine(new Point2(0, 0), new Point2(30, 40)));
        vm.InquiryText.ShouldContain("50");
        vm.CommandLineText.ShouldContain("30,40");
    }

    [Fact]
    public void RelativnaTocka_RacunaSeOdPrveTocke()
    {
        var vm = Open();

        vm.EnterCoordinates("10,10").ShouldBeTrue();
        vm.EnterCoordinates("@3,4").ShouldBeTrue();

        vm.MeasureLine.ShouldBe(new SceneMeasureLine(new Point2(10, 10), new Point2(13, 14)));
    }

    [Fact]
    public void UpisanaTocka_NeHvataSeOsnapom_IBlizuKrajaDuzine()
    {
        var vm = Open();
        vm.IsOsnapOn.ShouldBeTrue();

        vm.EnterCoordinates("99.9,0.1").ShouldBeTrue();

        vm.MeasureLine.ShouldNotBeNull().Start.ShouldBe(new Point2(99.9, 0.1));
    }

    [Fact]
    public void NeispravanUnos_Odbija_PisePorukuINePomicePrvuTocku()
    {
        var vm = Open();

        vm.EnterCoordinates("@5,5").ShouldBeFalse(); // nema prethodne točke
        vm.EnterCoordinates("gluposti").ShouldBeFalse();

        vm.MeasureLine.ShouldBeNull();
        vm.CommandLineText.ShouldContain("Neispravna točka");
        vm.EnterCoordinates("1,1").ShouldBeTrue(); // naredba je i dalje na prvoj točki
        vm.MeasureLine.ShouldNotBeNull().Start.ShouldBe(new Point2(1, 1));
    }

    [Fact]
    public void BezAktivneNaredbe_ILiPraznogUnosa_NemaUcinka()
    {
        var idle = Open(command: false);
        idle.EnterCoordinates("1,1").ShouldBeFalse();
        idle.MeasureLine.ShouldBeNull();

        var active = Open();
        active.EnterCoordinates("   ").ShouldBeFalse();
        active.EnterCoordinates(null).ShouldBeFalse();
        active.MeasureLine.ShouldBeNull();
    }
}
