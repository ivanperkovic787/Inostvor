using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-027: planer periodičnih pauza. Broji UKUPNO VRIJEME RADA (rapid + pierce + cut); pauza samo
/// na granici sekvenci (nikad usred), nikad nakon zadnje; sekvenca dulja od intervala se ne prekida.
/// </summary>
public sealed class PausePlannerTests
{
    // Rate 60 mm/min → 1 mm = 1 s (i za cut feed i za rapid rate), pa trajanja zadajemo u sekundama.
    private const double UnitRate = 60.0;

    private static CutSequence Seq(int id, double cutSeconds)
    {
        var move = new CutMove(new LineSeg(new Point2(0, 0), new Point2(cutSeconds, 0)), MoveKind.Cut, UnitRate);
        return new CutSequence(id, new Point2(0, 0), [move]);
    }

    /// <summary>
    /// Program s jednakim rapidom (u sekundama) prije svake sekvence i zadanim pierce vremenom.
    ///
    /// T2: pierce vrijeme se upisuje U SEKVENCE, jer je ondje sada autoritet za trajanje probijanja —
    /// <c>ToolpathProgram.Technology.PierceTime</c> planer više ne čita. Postavlja se i na tehnologiju, da
    /// program ostane konzistentan sam sa sobom.
    ///
    /// Bez ovog upisa fixture bi tvrdio jedno, a mjerio drugo: sekvence građene pozicijskim konstruktorom
    /// dobivaju DEFAULT zapisa (0.6 s), pa bi `Program(0.0, …)` — koji u ovim testovima znači „bez proboda" —
    /// zapravo nosio 0.6 s po sekvenci.
    /// </summary>
    private static ToolpathProgram Program(double pierceSeconds, double rapidSecondsEach, params CutSequence[] sequences)
    {
        var timed = sequences.Select(s => s with { PierceTime = pierceSeconds }).ToList();
        var rapids = timed.Select(_ => new RapidMove(new Point2(0, 0), new Point2(rapidSecondsEach, 0))).ToList();
        var technology = TechnologySettings.Default with { PierceTime = pierceSeconds, RapidRate = UnitRate };
        return new ToolpathProgram(timed, rapids, technology,
            new ToolpathStatistics(0, 0, 0, 0, 0, timed.Count));
    }

    private static PausePolicy Every(double minutes) => new() { Enabled = true, IntervalMinutes = minutes };

    [Fact]
    public void Iskljucena_NemaPauze()
    {
        var program = Program(0.0, 0.0, Seq(0, 600), Seq(1, 600), Seq(2, 600));

        PausePlanner.PlanPauses(program, PausePolicy.Disabled).ShouldBeEmpty();
        PausePlanner.PlanPauses(program, new PausePolicy { Enabled = false, IntervalMinutes = 1 }).ShouldBeEmpty();
    }

    [Fact]
    public void KracaOdIntervala_NemaPauze()
    {
        // Ukupno rada 4 min (2×120 s cut, bez rapida/pierca) < interval 5 min → bez pauze.
        var program = Program(0.0, 0.0, Seq(0, 120), Seq(1, 120));

        PausePlanner.PlanPauses(program, Every(5)).ShouldBeEmpty();
    }

    [Fact]
    public void PragPredjen_PauzaNakonTeSekvence_AkumulatorReset()
    {
        // 3 × 3 min cut, bez rapida, interval 5 min: seq0=3<5; seq1=6≥5 → pauza NAKON #1 (reset);
        // seq2=3<5 (zadnja) → ništa.
        var program = Program(0.0, 0.0, Seq(0, 180), Seq(1, 180), Seq(2, 180));

        PausePlanner.PlanPauses(program, Every(5)).ShouldBe([1]);
    }

    [Fact]
    public void PauzeSamoNaGranicama_ViseIntervala()
    {
        // 5 × 3 min = 15 min, interval 5 min: pauza nakon #1 (6′) i nakon #3 (6′); ostatak 3′ < 5′.
        var program = Program(0.0, 0.0, Seq(0, 180), Seq(1, 180), Seq(2, 180), Seq(3, 180), Seq(4, 180));

        var pauses = PausePlanner.PlanPauses(program, Every(5));

        pauses.ShouldBe([1, 3]);
        pauses.ShouldAllBe(i => i >= 0 && i < program.Sequences.Count - 1); // nikad nakon zadnje / izvan granica
    }

    [Fact]
    public void RapidUlaziUInterval()
    {
        // Cut 60 s + rapid 120 s = 180 s po jedinici, interval 5 min (300 s):
        // #0=180<300; #1=360≥300 → pauza nakon #1; #2=180<300 (zadnja) → ništa. Plan [1].
        // Da se rapid NE broji (samo 60 s cut), prag bi pao tek na zadnjoj → plan bi bio prazan.
        var program = Program(0.0, rapidSecondsEach: 120.0, Seq(0, 60), Seq(1, 60), Seq(2, 60));

        PausePlanner.PlanPauses(program, Every(5)).ShouldBe([1]);
    }

    [Fact]
    public void PierceVrijemeUlaziUInterval()
    {
        // Cut 140 s + pierce 30 s = 170 s po jedinici (bez rapida), interval 5 min (300 s):
        // #0=170<300; #1=340≥300 → pauza nakon #1; #2=170<300 (zadnja) → ništa.
        var program = Program(pierceSeconds: 30.0, 0.0, Seq(0, 140), Seq(1, 140), Seq(2, 140));

        PausePlanner.PlanPauses(program, Every(5)).ShouldBe([1]);
    }

    [Fact]
    public void SekvencaDuljaOdIntervala_NePrekidaSe_PauzaNakonNje()
    {
        // Interval 5 min (300 s); sekvenca #0 = 6 min 40 s (400 s) cut — NE prekida se usred; pauza
        // tek NA GRANICI nakon nje (indeks 0). Zatim kratka #1 (zadnja) → ništa.
        var program = Program(0.0, 0.0, Seq(0, 400), Seq(1, 60));

        PausePlanner.PlanPauses(program, Every(5)).ShouldBe([0]);
    }

    [Fact]
    public void PrekoracenjeNaZadnjojSekvenci_BezPauze()
    {
        // Prag se prijeđe tek na ZADNJOJ sekvenci → nema pauze (program ionako završava).
        var program = Program(0.0, 0.0, Seq(0, 120), Seq(1, 240)); // 2′ pa 4′ = 6′ > 5′, ali na zadnjoj

        PausePlanner.PlanPauses(program, Every(5)).ShouldBeEmpty();
    }
}
