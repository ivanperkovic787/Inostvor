using Inostvor.Cam.Fitting;
using Inostvor.Cam.Generation;
using Inostvor.Cam.Leads;
using Inostvor.Cam.Offset;
using Inostvor.Cam.Rules;
using Inostvor.Cam.Simulation;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;
using static Inostvor.Cam.Tests.CamTestHelpers;

namespace Inostvor.Cam.Tests;

/// <summary>
/// T2: trajanje probijanja je IZVEDENI IZVRŠNI SNAPSHOT na sekvenci, ne globalno svojstvo programa.
///
/// ZAŠTO: lim nosi sekvence više dijelova koji smiju imati različite tehnologije, pa jedan
/// <c>ToolpathProgram.Technology</c> ne može opisati svaki pierce. Autoritet ostaje
/// <c>TechnologySettings</c> na dijelu; ovdje se provjerava da se vrijednost upiše i da preživi cijeli put.
/// </summary>
public sealed class SequencePierceTimeTests
{
    // CA1861: očekivane vrijednosti kao polje, ne literal u pozivu.
    private static readonly double[] PierceTimes15And25 = [1.5, 2.5];

    private static ToolpathGenerator Generator() => new(
        new KerfOffsetService(),
        new ArcFitter(),
        new OvercutService(),
        new CutOrderStrategyProvider([new DefaultCutOrderStrategy(), new NearestNeighborCutOrderStrategy()]));

    /// <summary>Zatvorena kontura — glavni put (lead-in → rez → lead-out).</summary>
    [Fact]
    public void Generator_ZatvorenaKontura_UpisujePierceTimeIzTehnologije()
    {
        var contours = Contours(("0", [FullCircle(50, 50, 10)]));
        var tech = TechnologySettings.Default with { KerfWidth = 2.0, PierceTime = 1.25 };

        var program = Generator().Generate(contours, tech);

        program.Sequences.ShouldHaveSingleItem().PierceTime.ShouldBe(1.25);
    }

    /// <summary>
    /// Otvorena kontura — drugi konstrukcijski put u generatoru (središnjica, bez leadova). Lako ga je
    /// previdjeti, a bez upisa bi ta sekvenca tiho nosila default zapisa umjesto stvarne tehnologije.
    /// </summary>
    [Fact]
    public void Generator_OtvorenaKontura_UpisujePierceTimeIzTehnologije()
    {
        var contours = Contours(("0", [L(0, 0, 100, 0), L(100, 0, 100, 50)]));
        contours.ShouldContain(c => c.Kind == ContourKind.Open);

        var tech = TechnologySettings.Default with { KerfWidth = 2.0, PierceTime = 2.5 };
        var program = Generator().Generate(contours, tech);

        program.Sequences.ShouldNotBeEmpty();
        program.Sequences.ShouldAllBe(s => s.PierceTime == 2.5);
    }

    /// <summary>
    /// N4c: generator zna samo za jedan dio, pa označava vodeći hod i prijelaze unutar dijela.
    /// <c>BetweenParts</c> ovdje ne smije postojati — granice komada zna tek <c>SheetToolpathBuilder</c>.
    /// </summary>
    [Fact]
    public void Generator_OznacavaVodeciHodIPrijelazeUnutarDijela()
    {
        var contours = Contours(("0", SquareLines(0, 0, 100)), ("0", [FullCircle(50, 50, 10)]));

        var program = Generator().Generate(contours, TechnologySettings.Default with { KerfWidth = 2.0 });

        program.Rapids.Count.ShouldBe(2);
        program.Rapids[0].Kind.ShouldBe(RapidKind.Leading);
        program.Rapids[1].Kind.ShouldBe(RapidKind.WithinPart);
        program.Rapids.ShouldNotContain(r => r.Kind == RapidKind.BetweenParts);
    }

    /// <summary>Statistika je ZBROJ po sekvenci; za jednu tehnologiju to je isti broj kao `N × PierceTime`.</summary>
    [Fact]
    public void Generator_Statistika_ZbrajaPoSekvenci()
    {
        var contours = Contours(("0", SquareLines(0, 0, 100)), ("0", [FullCircle(50, 50, 10)]));
        var tech = TechnologySettings.Default with { KerfWidth = 2.0, PierceTime = 0.8 };

        var program = Generator().Generate(contours, tech);

        program.Sequences.Count.ShouldBe(2);
        program.Statistics.PierceTimeSeconds.ShouldBe(1.6, 1e-9);   // 2 × 0.8 — nepromijenjeno u odnosu na prije T2
        program.Statistics.PierceTimeSeconds.ShouldBe(program.Sequences.Sum(s => s.PierceTime), 1e-9);
    }

    /// <summary>
    /// SIMULACIJA čita vrijeme iz sekvence. Dvije sekvence s različitim vremenom moraju dati ZBROJ, a ne
    /// `N ×` vrijednost programa — koja je ovdje namjerno postavljena na nešto treće.
    /// </summary>
    [Fact]
    public void Simulacija_RazlicitiPierceTime_DajeZbrojNeNPutaProgramski()
    {
        var program = TwoSequences(pierceA: 1.0, pierceB: 3.0, programPierce: 99.0);

        var engine = new SimulationEngine(program);

        engine.FinalBreakdown.Pierce.ShouldBe(4.0, 1e-9);   // 1.0 + 3.0, a NE 2 × 99.0
    }

    /// <summary>Single Part regresija: jedna tehnologija → simulacija daje isti rezultat kao prije T2.</summary>
    [Fact]
    public void Simulacija_JednaTehnologija_NepromijenjenoTrajanje()
    {
        var program = TwoSequences(pierceA: 0.6, pierceB: 0.6, programPierce: 0.6);

        new SimulationEngine(program).FinalBreakdown.Pierce.ShouldBe(1.2, 1e-9);   // 2 × 0.6, kao i dosad
    }

    /// <summary>`with` u <c>PathRuleProcessor</c> mora prenijeti sva init-svojstva, uključujući novo.</summary>
    [Fact]
    public void PathRuleProcessor_CuvaPierceTime()
    {
        var program = TwoSequences(pierceA: 1.5, pierceB: 2.5, programPierce: 0.6);

        // Prazan ruleset = no-op po sadržaju, ali sekvence ipak prolaze kroz `with` putanju.
        var result = PathRuleProcessor.Apply(program, []);

        result.Sequences[0].PierceTime.ShouldBe(1.5);
        result.Sequences[1].PierceTime.ShouldBe(2.5);
    }

    /// <summary>
    /// Strategije reda samo preslaguju instance — vrijednost putuje s njima. Strategija indeksira konture po
    /// <c>SourceContourId</c>, pa test mora predati STVARNE konture i sekvence koje na njih pokazuju.
    /// </summary>
    [Fact]
    public void CutOrderStrategija_CuvaPierceTime()
    {
        var contours = Contours(("0", SquareLines(0, 0, 100)), ("0", [FullCircle(50, 50, 10)]));

        CutSequence Seq(int contourId, double pierce)
            => new(contourId, new Point2(0, 0),
                [new CutMove(new LineSeg(new Point2(0, 0), new Point2(10, 0)), MoveKind.Cut, 3000.0)])
            {
                PierceTime = pierce,
            };

        var ordered = new DefaultCutOrderStrategy()
            .Order([Seq(contours[0].Id, 1.5), Seq(contours[1].Id, 2.5)], contours);

        ordered.Select(s => s.PierceTime).OrderBy(v => v).ShouldBe(PierceTimes15And25);
    }

    /// <summary>
    /// Dvije sekvence s eksplicitnim vremenima probijanja i NAMJERNO drukčijim vremenom na razini programa —
    /// tako svaki test odmah pokaže čita li se pogrešan izvor.
    /// </summary>
    private static ToolpathProgram TwoSequences(double pierceA, double pierceB, double programPierce)
    {
        const double feed = 3000.0;
        var tech = TechnologySettings.Default with
        {
            FeedRate = feed, RapidRate = 6000.0, PierceTime = programPierce,
        };

        CutSequence Seq(int id, double x, double pierce)
            => new(id, new Point2(x, 0),
                [new CutMove(new LineSeg(new Point2(x, 0), new Point2(x + 10, 0)), MoveKind.Cut, feed)])
            {
                PierceTime = pierce,
            };

        return new ToolpathProgram(
            [Seq(1, 0, pierceA), Seq(2, 100, pierceB)],
            [new RapidMove(new Point2(0, 0), new Point2(0, 0)), new RapidMove(new Point2(10, 0), new Point2(100, 0))],
            tech,
            new ToolpathStatistics(20.0, 90.0, 0.4, 0.9, pierceA + pierceB, 2));
    }
}
