using Inostvor.Core.Model.Import;
using Inostvor.Kernel;
using Shouldly;
using Xunit;

namespace Inostvor.Import.Common.Tests;

/// <summary>
/// R3-C (odluka R3-D13): izričita jedinica kuta za ARC i INSERT te razlog na <see cref="CadUnsupported"/>.
/// Isti luk/INSERT zadan u stupnjevima (netDxf) i u radijanima (ACadSharp) mora dati istu geometriju; stupnjevi idu
/// doslovno istim putem kao prije (zaštita DXF izlaza dodatno: R0 i karakterizacija).
/// </summary>
public sealed class R3cAngleUnitTests
{
    private const double Eps = 1e-12;
    private static readonly CadPoint3 Up = new(0, 0, 1);

    private static ImportResult Convert(params CadEntity[] entities)
        => CadConversion.Convert(new CadDocument(CadUnits.Millimeters, "Millimeters", entities), ImportSettings.Default);

    private static CadArc Arc(double start, double end, CadAngleUnit unit)
        => new("A1", "0", false, true, Up, "Arc", new CadPoint3(3, -4, 0), 7.5, start, end, unit);

    private static void ShouldMatch(ImportResult a, ImportResult b)
    {
        a.Success.ShouldBeTrue();
        b.Success.ShouldBeTrue();
        a.Warnings.Select(w => w.Code + "|" + w.Message).ShouldBe(b.Warnings.Select(w => w.Code + "|" + w.Message));
        a.Entities.Count.ShouldBe(b.Entities.Count);
        for (var i = 0; i < a.Entities.Count; i++)
        {
            a.Entities[i].SourceType.ShouldBe(b.Entities[i].SourceType);
            var sa = a.Entities[i].Segments;
            var sb = b.Entities[i].Segments;
            sa.Count.ShouldBe(sb.Count);
            for (var j = 0; j < sa.Count; j++)
            {
                sa[j].GetType().ShouldBe(sb[j].GetType());
                foreach (var t in new[] { 0.0, 0.25, 0.5, 0.75, 1.0 })
                {
                    sa[j].PointAt(t).DistanceTo(sb[j].PointAt(t)).ShouldBeLessThanOrEqualTo(Eps);
                }
            }
        }
    }

    public static TheoryData<double, double> ArcCases => new()
    {
        { 0, 90 },
        { 90, 0 },        // preko 0°: 270° luk
        { -45, 45 },      // negativan početak
        { 350, 10 },      // prelazi 360°
        { -270, -180 },   // oba negativna
        { 0, 360 },       // granica punog kruga
        { 123.4, 123.4 }, // jednaki kutovi → puni krug + upozorenje
        { 720, 45 },      // više okreta
    };

    [Theory]
    [MemberData(nameof(ArcCases))]
    public void Arc_StupnjeviIRadijani_IstaGeometrija(double startDeg, double endDeg)
    {
        var degrees = Convert(Arc(startDeg, endDeg, CadAngleUnit.Degrees));
        var radians = Convert(Arc(MathUtil.DegToRad(startDeg), MathUtil.DegToRad(endDeg), CadAngleUnit.Radians));
        ShouldMatch(degrees, radians);
    }

    [Fact]
    public void Arc_ZadanaJedinicaJeStupanj()
        => new CadArc("A", "0", false, true, Up, "Arc", new CadPoint3(0, 0, 0), 1, 0, 90).AngleUnit.ShouldBe(CadAngleUnit.Degrees);

    [Fact]
    public void Arc_Radijani_KrajeviTocnoNaKrugu()
    {
        var seg = Convert(Arc(0, Math.PI / 2, CadAngleUnit.Radians)).Entities.ShouldHaveSingleItem().Segments.ShouldHaveSingleItem();
        seg.StartPoint.X.ShouldBe(10.5, Eps);
        seg.StartPoint.Y.ShouldBe(-4, Eps);
        seg.EndPoint.X.ShouldBe(3, Eps);
        seg.EndPoint.Y.ShouldBe(3.5, Eps);
    }

    public static TheoryData<double, double, double> InsertCases => new()
    {
        { 0, 1, 1 },
        { 30, 2, 2 },
        { -90, 1, -1 },   // zrcaljenje + negativan kut
        { 270, -2, 0.5 }, // neuniformna skala
        { 405, 1.5, 1.5 },
    };

    [Theory]
    [MemberData(nameof(InsertCases))]
    public void Insert_StupnjeviIRadijani_IstaTransformacija(double rotationDeg, double sx, double sy)
    {
        CadBlock Block() => new("B", new CadPoint3(1, 2, 0),
        [
            new CadLine("L", "0", false, true, Up, "Line", new CadPoint3(1, 2, 0), new CadPoint3(11, 2, 0)),
            new CadArc("A", "0", false, true, Up, "Arc", new CadPoint3(5, 5, 0), 3, 10, 200),
        ]);

        var degrees = Convert(new CadInsert("I", "0", false, true, Up, "Insert", new Lazy<CadBlock>(Block), new CadPoint3(100, 50, 0), sx, sy, rotationDeg));
        var radians = Convert(new CadInsert("I", "0", false, true, Up, "Insert", new Lazy<CadBlock>(Block), new CadPoint3(100, 50, 0), sx, sy,
            MathUtil.DegToRad(rotationDeg), CadAngleUnit.Radians));
        degrees.Entities.Count.ShouldBe(2);
        ShouldMatch(degrees, radians);
    }

    [Fact]
    public void Insert_Radijani90_TockaRotiranaOkoPolozaja()
    {
        var block = new CadBlock("B", new CadPoint3(0, 0, 0), [new CadLine("L", "0", false, true, Up, "Line", new CadPoint3(0, 0, 0), new CadPoint3(10, 0, 0))]);
        var result = Convert(new CadInsert("I", "0", false, true, Up, "Insert", new Lazy<CadBlock>(() => block), new CadPoint3(100, 50, 0), 1, 1,
            Math.PI / 2, CadAngleUnit.Radians));
        var seg = result.Entities.ShouldHaveSingleItem().Segments.ShouldHaveSingleItem();
        seg.StartPoint.X.ShouldBe(100, Eps);
        seg.StartPoint.Y.ShouldBe(50, Eps);
        seg.EndPoint.X.ShouldBe(100, Eps);
        seg.EndPoint.Y.ShouldBe(60, Eps);
    }

    [Fact]
    public void Unsupported_SRazlogom_PorukaSRazlogom_BezRazloga_DoslovnoKaoPrije()
    {
        var result = Convert(
            new CadUnsupported("U1", "0", false, true, Up, "Ellipse", "test razlog"),
            new CadUnsupported("U2", "0", false, true, Up, "MText"));
        result.Warnings.Count.ShouldBe(2);
        result.Warnings[0].Code.ShouldBe(ImportWarningCodes.UnsupportedEntity);
        result.Warnings[0].Message.ShouldBe("Entitet tipa 'Ellipse' nije podržan (test razlog) i preskočen je.");
        result.Warnings[1].Code.ShouldBe(ImportWarningCodes.UnsupportedEntity);
        result.Warnings[1].Message.ShouldBe("Entitet tipa 'MText' nije podržan i preskočen je.");
    }

    [Fact]
    public void Unsupported_SRazlogom_NaSkrivenomSloju_PrvoSlojKaoPrije()
    {
        var result = Convert(new CadUnsupported("U1", "SKRIVEN", false, false, Up, "Ellipse", "test razlog"));
        result.Warnings.ShouldHaveSingleItem().Code.ShouldBe(ImportWarningCodes.HiddenLayerSkipped);
    }
}
