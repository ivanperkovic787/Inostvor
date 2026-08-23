using Inostvor.Cam.Fitting;
using Inostvor.Cam.Generation;
using Inostvor.Cam.Leads;
using Inostvor.Cam.Offset;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;
using static Inostvor.Cam.Tests.CamTestHelpers;

namespace Inostvor.Cam.Tests;

public sealed class ToolpathGeneratorTests
{
    private static ToolpathGenerator Generator() => new(
        new KerfOffsetService(),
        new ArcFitter(),
        new OvercutService(),
        new CutOrderStrategyProvider([new DefaultCutOrderStrategy(), new NearestNeighborCutOrderStrategy()]));

    [Fact]
    public void PlocaSRupom_DvijeSekvence_RupaPrva_TocneStrane()
    {
        var contours = Contours(("0", SquareLines(0, 0, 100)), ("0", [FullCircle(50, 50, 10)]));
        var tech = TechnologySettings.Default with { KerfWidth = 2.0, OvercutLength = 0.0 };

        var program = Generator().Generate(contours, tech);

        program.Sequences.Count.ShouldBe(2);
        program.Rapids.Count.ShouldBe(2);
        program.Rapids[0].From.ShouldBe(new Point2(0, 0)); // ishodište stroja

        var holeSeq = program.Sequences[0];
        var outerSeq = program.Sequences[1];
        holeSeq.SourceContourId.ShouldBe(contours[1].Id);  // rupa PRIJE vanjske

        // Rupa: rezni potezi na r ≈ 9 od centra; Outer: putanja izvan kvadrata.
        var center = new Point2(50, 50);
        foreach (var m in holeSeq.Moves.Where(m => m.Kind == MoveKind.Cut))
        {
            center.DistanceTo(m.Geometry.PointAt(0.5)).ShouldBe(9.0, 0.05);
        }

        outerSeq.Moves.Where(m => m.Kind == MoveKind.Cut)
            .SelectMany(m => new[] { m.Geometry.StartPoint, m.Geometry.EndPoint })
            .ShouldContain(p => p.X < -0.5 || p.X > 100.5 || p.Y < -0.5 || p.Y > 100.5);
    }

    [Fact]
    public void Sekvenca_SadrziLeadInCutLeadOut_PierceNaPocetkuLeada()
    {
        var contours = Contours(("0", [FullCircle(50, 50, 10)]));
        var program = Generator().Generate(contours, TechnologySettings.Default with { KerfWidth = 2.0 });

        var seq = program.Sequences.ShouldHaveSingleItem();
        seq.Moves[0].Kind.ShouldBe(MoveKind.LeadIn);
        seq.Moves[^1].Kind.ShouldBe(MoveKind.LeadOut);
        seq.Moves.ShouldContain(m => m.Kind == MoveKind.Cut);

        seq.PiercePoint.ShouldBe(seq.Moves[0].Geometry.StartPoint);
        // Lead-in završava točno na početku prvog reznog poteza (kontinuitet).
        var firstCut = seq.Moves.First(m => m.Kind == MoveKind.Cut);
        seq.Moves[0].Geometry.EndPoint.AlmostEquals(firstCut.Geometry.StartPoint, 1e-6).ShouldBeTrue();
    }

    [Fact]
    public void ArcFittingIskljucen_SviReznipoteziLinije()
    {
        var contours = Contours(("0", [FullCircle(50, 50, 10)]));
        var tech = TechnologySettings.Default with { EnableArcFitting = false, LeadInStyle = LeadStyle.None, LeadOutStyle = LeadStyle.None };

        var program = Generator().Generate(contours, tech);

        program.Sequences.Single().Moves
            .Where(m => m.Kind == MoveKind.Cut)
            .ShouldAllBe(m => m.Geometry is LineSeg);
    }

    [Fact]
    public void ArcFittingUkljucen_KrugPostajeLukovi()
    {
        var contours = Contours(("0", [FullCircle(50, 50, 10)]));
        var program = Generator().Generate(contours, TechnologySettings.Default with { KerfWidth = 2.0 });

        program.Sequences.Single().Moves
            .Where(m => m.Kind == MoveKind.Cut)
            .ShouldAllBe(m => m.Geometry is ArcSeg); // kompresija natrag u G2/G3 geometriju
    }

    [Fact] // DIJAGNOSTIKA (bug: simulacija reverse smjer): putanja mora biti KONTINUIRANA po poziciji I smjeru.
    public void Krug_Putanja_KontinuiranaPoPozicijiISmjeru()
    {
        var contours = Contours(("0", [FullCircle(50, 50, 10)]));
        var program = Generator().Generate(contours, TechnologySettings.Default with { KerfWidth = 2.0 });
        var moves = program.Sequences.Single().Moves;

        static Vector2 DirStart(ISegment g) => (g.PointAt(0.001) - g.PointAt(0.0)).Normalized();
        static Vector2 DirEnd(ISegment g) => (g.PointAt(1.0) - g.PointAt(0.999)).Normalized();

        var breaks = new List<string>();
        for (var i = 1; i < moves.Count; i++)
        {
            var prev = moves[i - 1].Geometry;
            var cur = moves[i].Geometry;

            var posGap = prev.EndPoint.DistanceTo(cur.StartPoint);
            if (posGap > 1e-4)
            {
                breaks.Add(FormattableString.Invariant(
                    $"POZICIJA {i - 1}:{moves[i - 1].Kind}(end={prev.EndPoint}) -> {i}:{moves[i].Kind}(start={cur.StartPoint}) gap={posGap:0.###}"));
            }

            var dot = (DirEnd(prev).X * DirStart(cur).X) + (DirEnd(prev).Y * DirStart(cur).Y);
            if (dot < -0.5) // smjer se preokrenuo na spoju
            {
                breaks.Add(FormattableString.Invariant(
                    $"SMJER {i - 1}:{moves[i - 1].Kind} -> {i}:{moves[i].Kind} dot={dot:0.###} (reversal)"));
            }
        }

        breaks.ShouldBeEmpty("Prekidi:\n" + string.Join("\n", breaks) + "\nPotezi: " + string.Join(", ", moves.Select((m, k) => $"{k}:{m.Kind}")));

        // Eksplicitno (fix G1 lead-in): LeadIn → prvi Cut mora biti pozicijski spojen I tangentno kontinuiran
        // (dot > 0) — baklja ulazi tangentno i NASTAVLJA rez u istom smjeru (bez 180° preokreta).
        var leadIn = moves.First(m => m.Kind == MoveKind.LeadIn);
        var firstCut = moves.First(m => m.Kind == MoveKind.Cut);
        leadIn.Geometry.EndPoint.AlmostEquals(firstCut.Geometry.StartPoint, 1e-6).ShouldBeTrue();
        DirEnd(leadIn.Geometry).Dot(DirStart(firstCut.Geometry)).ShouldBeGreaterThan(0.0);
    }

    [Fact]
    public void OtvorenaKontura_SredisnjicaBezLeadova()
    {
        var contours = Contours(("0", [L(0, 0, 100, 0)]));
        var program = Generator().Generate(contours, TechnologySettings.Default);

        var seq = program.Sequences.ShouldHaveSingleItem();
        seq.Moves.ShouldAllBe(m => m.Kind == MoveKind.Cut);
        seq.CutLength.ShouldBe(100.0, 1e-6);
        seq.PiercePoint.ShouldBe(new Point2(0, 0));
    }

    [Fact]
    public void Statistika_EgzaktnaMatematika()
    {
        var contours = Contours(("0", [L(0, 0, 100, 0)]));
        var tech = TechnologySettings.Default with { FeedRate = 6000, RapidRate = 6000, PierceTime = 0.5 };

        var stats = Generator().Generate(contours, tech).Statistics;

        stats.CutLength.ShouldBe(100.0, 1e-6);
        stats.CutTimeSeconds.ShouldBe(1.0, 1e-6);   // 100 mm @ 6000 mm/min = 1 s
        stats.RapidLength.ShouldBe(0.0, 1e-9);      // pierce je u ishodištu (0,0)
        stats.PierceCount.ShouldBe(1);
        stats.PierceTimeSeconds.ShouldBe(0.5, 1e-9);
        stats.TotalTimeSeconds.ShouldBe(1.5, 1e-6);
    }

    [Fact]
    public void Overcut_UkljucenUProgram()
    {
        var contours = Contours(("0", SquareLines(0, 0, 50)));
        var tech = TechnologySettings.Default with { OvercutLength = 3.0, LeadInStyle = LeadStyle.None, LeadOutStyle = LeadStyle.None };

        var program = Generator().Generate(contours, tech);

        program.Sequences.Single().Moves
            .Where(m => m.Kind == MoveKind.Overcut)
            .Sum(m => m.Length).ShouldBe(3.0, 1e-6);
    }

    [Fact]
    public void KerfPravokutnik_PutanjaNePresijecaKonturu()
    {
        // REGRESIJSKI TEST (bug otkriven u prvom pokretanju aplikacije):
        // Kerf-offsetirani pravokutnik izlazio je IZOBLIČEN — gornji i desni rub
        // izbočeni u luk, jer je ArcFitter gradio LINIJU preko skraćenog prozora
        // koji NIJE bio ponovno verificiran. Nastajala je linija koja spaja dvije
        // točke izvan tolerancije i PRESIJECA konturu (kut "odrezan" pravcem).
        //
        // Provjera: SVAKA točka generirane putanje mora biti na offsetiranoj
        // udaljenosti od izvornog pravokutnika — ni unutar, ni izvan.
        var contours = Contours(("0", SquareLines(0, 0, 100)));
        var tech = TechnologySettings.Default with
        {
            KerfWidth = 1.5,
            LeadInStyle = LeadStyle.None,
            LeadOutStyle = LeadStyle.None,
            OvercutLength = 0,
        };

        var program = Generator().Generate(contours, tech);

        var cuts = program.Sequences.Single().Moves.Where(m => m.Kind == MoveKind.Cut).ToList();
        cuts.ShouldNotBeEmpty();

        // Putanja mora obuhvatiti pravokutnik prošireno za kerf/2 = 0.75 mm:
        // granice ≈ (-0.75, -0.75) do (100.75, 100.75).
        var points = cuts
            .SelectMany(m => Enumerable.Range(0, 21).Select(k => m.Geometry.PointAt(k / 20.0)))
            .ToList();

        points.Min(p => p.X).ShouldBe(-0.75, 0.05);
        points.Max(p => p.X).ShouldBe(100.75, 0.05);
        points.Min(p => p.Y).ShouldBe(-0.75, 0.05);
        points.Max(p => p.Y).ShouldBe(100.75, 0.05);

        // KLJUČNO: nijedna točka putanje ne smije biti UNUTAR pravokutnika (presjek
        // konture) niti predaleko izvan (izbočenje). Udaljenost od ruba pravokutnika
        // mora biti ≈ 0.75 mm za svaku točku.
        foreach (var p in points)
        {
            var dx = Math.Max(Math.Max(0 - p.X, p.X - 100), 0);
            var dy = Math.Max(Math.Max(0 - p.Y, p.Y - 100), 0);
            var outside = Math.Sqrt((dx * dx) + (dy * dy));

            var insideX = Math.Min(p.X - 0, 100 - p.X);
            var insideY = Math.Min(p.Y - 0, 100 - p.Y);
            var inside = (dx == 0 && dy == 0) ? Math.Min(insideX, insideY) : 0;

            var distanceFromEdge = outside > 0 ? outside : -inside;

            distanceFromEdge.ShouldBeGreaterThan(-0.05); // NE presijeca konturu
            distanceFromEdge.ShouldBeLessThan(0.85);     // NE izboči se van
        }
    }

    [Fact]
    public void Determinizam_TriPokretanja_IdenticanProgram()
    {
        var contours = Contours(
            ("0", SquareLines(0, 0, 100)),
            ("0", [FullCircle(30, 30, 8)]),
            ("0", [FullCircle(70, 70, 8)]));
        var tech = TechnologySettings.Default with { KerfWidth = 1.6, OvercutLength = 2.0 };
        var generator = Generator();

        static List<string> Fingerprint(ToolpathProgram p) =>
            p.Sequences.SelectMany(s => s.Moves)
                .Select(m => FormattableString.Invariant(
                    $"{m.Kind}|{m.Geometry.GetType().Name}|{m.Geometry.StartPoint}|{m.Geometry.EndPoint}|{m.Length:0.#########}"))
                .ToList();

        var reference = Fingerprint(generator.Generate(contours, tech));
        reference.ShouldNotBeEmpty();

        for (var i = 0; i < 3; i++)
        {
            Fingerprint(generator.Generate(contours, tech)).ShouldBe(reference);
        }
    }

    [Fact]
    public void IR_NeSadrziNistaKontrolerSpecifino()
    {
        // Strukturna provjera neutralnosti: IR tipovi nemaju string reprezentacije G-koda.
        var contours = Contours(("0", [FullCircle(50, 50, 10)]));
        var program = Generator().Generate(contours, TechnologySettings.Default);

        foreach (var move in program.Sequences.SelectMany(s => s.Moves))
        {
            (move.Geometry is LineSeg || move.Geometry is ArcSeg).ShouldBeTrue();
            move.FeedRate.ShouldBeGreaterThan(0);
        }
    }
}
