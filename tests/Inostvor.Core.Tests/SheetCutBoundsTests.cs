using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// Korak B: gabarit STVARNOG REZA iz sheet-level putanje.
///
/// Mjeri se trag baklje s upaljenim lukom — probodi, leadovi, rezni potezi. Brzi hodovi NE, jer je ondje luk
/// ugašen i baklja samo prelijeće lim.
///
/// Ovo NIJE „minimalni potreban lim": nema kerfa, nema margine, ne zna za rub materijala ni nul-točku.
/// </summary>
public sealed class SheetCutBoundsTests
{
    private const double Feed = 3000.0;

    private static CutSequence Seq(Point2 pierce, params ISegment[] geometry)
        => new(1, pierce, [.. geometry.Select(g => new CutMove(g, MoveKind.Cut, Feed))]);

    // CA1859: konkretan tip u privatnom pomoćniku — pozivi su ionako collection expressioni.
    private static ToolpathProgram Program(CutSequence[] sequences, RapidMove[]? rapids = null)
        => new(
            sequences,
            rapids ?? [],
            TechnologySettings.Default,
            new ToolpathStatistics(0, 0, 0, 0, 0, sequences.Length));

    [Fact]
    public void BezPutanje_NemaGabarita()
        => SheetToolpathBuilder.CutBounds(null).ShouldBeNull();

    /// <summary>Prazan lim NE dobiva izmišljen gabarit — nema sekvenci, nema tvrdnje.</summary>
    [Fact]
    public void BezSekvenci_NemaGabarita()
        => SheetToolpathBuilder.CutBounds(Program([])).ShouldBeNull();

    [Fact]
    public void JedanRez_GabaritJeTajRez()
    {
        var program = Program([Seq(new Point2(10, 10), new LineSeg(new Point2(10, 10), new Point2(60, 40)))]);

        var bounds = SheetToolpathBuilder.CutBounds(program)!.Value;
        bounds.MinX.ShouldBe(10.0);
        bounds.MinY.ShouldBe(10.0);
        bounds.MaxX.ShouldBe(60.0);
        bounds.MaxY.ShouldBe(40.0);
        bounds.Width.ShouldBe(50.0);
        bounds.Height.ShouldBe(30.0);
    }

    [Fact]
    public void ViseSekvenci_GabaritIhSveObuhvaca()
    {
        var program = Program(
        [
            Seq(new Point2(10, 10), new LineSeg(new Point2(10, 10), new Point2(60, 40))),
            Seq(new Point2(200, 300), new LineSeg(new Point2(200, 300), new Point2(250, 350))),
        ]);

        var bounds = SheetToolpathBuilder.CutBounds(program)!.Value;
        bounds.MinX.ShouldBe(10.0);
        bounds.MinY.ShouldBe(10.0);
        bounds.MaxX.ShouldBe(250.0);
        bounds.MaxY.ShouldBe(350.0);
    }

    /// <summary>
    /// JEZGRA: lead-in i lead-out izlaze IZVAN obrisa dijela, i gabarit ih mora obuhvatiti. Da se računao iz
    /// kontura, ovdje bi ispalo 100×100 — a baklja stvarno gori od (−5,50) do (105,50).
    /// </summary>
    [Fact]
    public void Leadovi_UlazeUGabarit()
    {
        var pierce = new Point2(-5, 50);
        var program = Program(
        [
            new CutSequence(1, pierce,
            [
                new CutMove(new LineSeg(pierce, new Point2(0, 50)), MoveKind.LeadIn, Feed),
                new CutMove(new LineSeg(new Point2(0, 50), new Point2(100, 50)), MoveKind.Cut, Feed),
                new CutMove(new LineSeg(new Point2(100, 50), new Point2(105, 50)), MoveKind.LeadOut, Feed),
            ]),
        ]);

        var bounds = SheetToolpathBuilder.CutBounds(program)!.Value;
        bounds.MinX.ShouldBe(-5.0);      // lead-in
        bounds.MaxX.ShouldBe(105.0);     // lead-out
        bounds.Width.ShouldBe(110.0);    // NE 100 — obris bi dao 100
    }

    /// <summary>Overcut je isto rez — baklja gori i ondje.</summary>
    [Fact]
    public void Overcut_UlaziUGabarit()
    {
        var program = Program(
        [
            new CutSequence(1, new Point2(0, 0),
            [
                new CutMove(new LineSeg(new Point2(0, 0), new Point2(50, 0)), MoveKind.Cut, Feed),
                new CutMove(new LineSeg(new Point2(50, 0), new Point2(50, 12)), MoveKind.Overcut, Feed),
            ]),
        ]);

        SheetToolpathBuilder.CutBounds(program)!.Value.MaxY.ShouldBe(12.0);
    }

    /// <summary>
    /// Brzi hodovi se NE broje. Vodeći hod kreće iz nul-točke lima, pa bi njegovo uključivanje svaki gabarit
    /// razvuklo do (0,0) — i mjera bi prestala govoriti bilo što o trošenju materijala.
    /// </summary>
    [Fact]
    public void BrziHodovi_NeUlazeUGabarit()
    {
        var sequences = new[] { Seq(new Point2(500, 500), new LineSeg(new Point2(500, 500), new Point2(560, 540))) };
        var rapids = new[] { new RapidMove(new Point2(0, 0), new Point2(500, 500)) { Kind = RapidKind.Leading } };

        var bounds = SheetToolpathBuilder.CutBounds(Program(sequences, rapids))!.Value;
        bounds.MinX.ShouldBe(500.0);     // NE 0 — vodeći hod se ne broji
        bounds.MinY.ShouldBe(500.0);
    }

    /// <summary>Luk doprinosi svojim STVARNIM ekstremom, ne samo krajevima tetive.</summary>
    [Fact]
    public void Luk_DoprinosiSvojimEkstremom()
    {
        // Polukrug od (0,0) do (100,0) preko vrha (50,50): krajevi su na Y=0, ali luk seže do Y=50.
        var arc = ArcSeg.FromStartEndCenter(new Point2(0, 0), new Point2(100, 0), new Point2(50, 0), isCcw: false);
        var program = Program([Seq(new Point2(0, 0), arc)]);

        SheetToolpathBuilder.CutBounds(program)!.Value.MaxY.ShouldBe(50.0, 1e-9);
    }

    /// <summary>Negativne koordinate su legitimne (komad povučen izvan ruba) i ne smiju se odrezati na nulu.</summary>
    [Fact]
    public void NegativneKoordinate_OstajuUGabaritu()
    {
        var program = Program(
        [
            Seq(new Point2(-30, -20), new LineSeg(new Point2(-30, -20), new Point2(40, 25))),
        ]);

        var bounds = SheetToolpathBuilder.CutBounds(program)!.Value;
        bounds.MinX.ShouldBe(-30.0);
        bounds.MinY.ShouldBe(-20.0);
        bounds.Width.ShouldBe(70.0);
    }

    /// <summary>Sekvenca bez poteza svedena je na probod — determinističko, ne izmišljeno.</summary>
    [Fact]
    public void SekvencaBezPoteza_SvedenaNaProbod()
    {
        var program = Program([new CutSequence(1, new Point2(17, 23), [])]);

        var bounds = SheetToolpathBuilder.CutBounds(program)!.Value;
        bounds.MinX.ShouldBe(17.0);
        bounds.MaxX.ShouldBe(17.0);
        bounds.Width.ShouldBe(0.0);
    }

    /// <summary>
    /// Redoslijed sekvenci mijenja prazan hod, ali NE i gabarit — isti rezovi zauzimaju isti prostor bez
    /// obzira kojim se redom izvode.
    /// </summary>
    [Fact]
    public void Redoslijed_NeMijenjaGabarit()
    {
        var a = Seq(new Point2(10, 10), new LineSeg(new Point2(10, 10), new Point2(60, 40)));
        var b = Seq(new Point2(200, 300), new LineSeg(new Point2(200, 300), new Point2(250, 350)));

        SheetToolpathBuilder.CutBounds(Program([a, b]))
            .ShouldBe(SheetToolpathBuilder.CutBounds(Program([b, a])));
    }

    /// <summary>
    /// Rotacija POJEDINOG komada mijenja gdje rez leži, pa i gabarit. Mjeri se ondje gdje rotacija stvarno
    /// djeluje — nad transformacijom putanje na placement — jer nesting ViewModel rotaciju komada još ne nudi.
    /// </summary>
    [Fact]
    public void RotacijaPlacementa_ZakreceGabarit()
    {
        // Vodoravan rez duljine 80, na visini Y=10.
        var program = Program([Seq(new Point2(0, 10), new LineSeg(new Point2(0, 10), new Point2(80, 10)))]);
        var transform = new ToolpathTransformService();

        var ravno = SheetToolpathBuilder.CutBounds(
            transform.Transform(program, Placed(rotationDegrees: 0)))!.Value;

        var zakrenuto = SheetToolpathBuilder.CutBounds(
            transform.Transform(program, Placed(rotationDegrees: 90)))!.Value;

        ravno.Width.ShouldBe(80.0, 1e-9);
        ravno.Height.ShouldBe(0.0, 1e-9);

        // Isti rez, zakrenut za 90°: širina i visina zamijenile su uloge.
        zakrenuto.Width.ShouldBe(0.0, 1e-9);
        zakrenuto.Height.ShouldBe(80.0, 1e-9);
    }

    private static Placement Placed(double rotationDegrees) => new()
    {
        PartId = Guid.NewGuid(),
        SheetId = Guid.NewGuid(),
        Position = new Point2(0, 0),
        RotationDegrees = rotationDegrees,
    };
}
