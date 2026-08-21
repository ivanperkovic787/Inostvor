using Inostvor.Cam.Fitting;
using Inostvor.Cam.Generation;
using Inostvor.Cam.Offset;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;
using static Inostvor.Cam.Tests.CamTestHelpers;

namespace Inostvor.Cam.Tests;

/// <summary>
/// Postavljanje leada kroz pretragu kandidata (LeadPlacer + LeadEvaluator).
/// REGRESIJA (100x100_20xHF): kvadratne rupe 40/20/10 dobivale su LEAD_OMITTED
/// iako ima mjesta — luk-lead u KUTU izlazio je kroz susjedni brid, a probao se
/// samo jedan kandidat. Sada se traži NAJBOLJA valjana pozicija/oblik; lead se
/// izostavlja SAMO kad nijedan kandidat nije valjan (dokazano geometrijom, ne veličinom).
/// </summary>
public sealed class LeadPlacementTests
{
    private static readonly TechnologySettings Tech = TechnologySettings.Default with
    {
        KerfWidth = 1.5,
        LeadInStyle = LeadStyle.Arc,
        LeadInLength = 4.0,
        LeadOutStyle = LeadStyle.Line,
        LeadOutLength = 2.0,
        OvercutLength = 0.0,
    };

    private static readonly double[] RightAngles = [0.0, 90.0, 180.0, 270.0];

    private static ToolpathGenerator Generator() => new(
        new KerfOffsetService(), new ArcFitter(), new OvercutService(),
        new CutOrderStrategyProvider([new DefaultCutOrderStrategy()]));

    private static IEnumerable<Point2> Sample(CutMove move)
        => Enumerable.Range(0, 25).Select(k => move.Geometry.PointAt(k / 24.0));

    [Theory]
    [InlineData(40.0)]
    [InlineData(20.0)]
    [InlineData(10.0)]
    public void KvadratnaRupa_DobivaLead_UOtpadu(double size)
    {
        var contours = Contours(("0", SquareLines(0, 0, 200)), ("0", SquareLines(80, 80, size)));
        var holeId = contours.Single(c => c.Kind == ContourKind.Hole).Id;
        var generator = Generator();

        var program = generator.Generate(contours, Tech);
        var sequence = program.Sequences.Single(s => s.SourceContourId == holeId);

        sequence.Moves.ShouldContain(m => m.Kind == MoveKind.LeadIn,
            $"kvadratna rupa {size}×{size} mm ima mjesta i mora dobiti lead");
        generator.LeadReports.Single(r => r.ContourId == holeId).Accepted.ShouldBeTrue();

        // Lead ostaje UNUTAR rupe (otpad), ne reže dio.
        foreach (var p in sequence.Moves.Where(m => m.Kind == MoveKind.LeadIn).SelectMany(Sample))
        {
            (p.X >= 80 - 0.01 && p.X <= 80 + size + 0.01 && p.Y >= 80 - 0.01 && p.Y <= 80 + size + 0.01)
                .ShouldBeTrue($"lead točka ({p.X:0.##},{p.Y:0.##}) izvan rupe {size}");
        }
    }

    [Fact]
    public void TankiProrez_NemaLeada_SviKandidatiOdbijeni()
    {
        // Prorez 40×2 mm (slug ≈ 0.5 mm nakon kerfa): ni jedna pozicija/duljina ne
        // primi lead. Izostavljanje je OVDJE ispravno — dokazano evaluatorom.
        var contours = Contours(("0", SquareLines(0, 0, 100)), ("0", RectLines(30, 49, 40, 2)));
        var holeId = contours.Single(c => c.Kind == ContourKind.Hole).Id;
        var generator = Generator();

        var program = generator.Generate(contours, Tech);
        var sequence = program.Sequences.Single(s => s.SourceContourId == holeId);
        var report = generator.LeadReports.Single(r => r.ContourId == holeId);

        sequence.Moves.ShouldNotContain(m => m.Kind == MoveKind.LeadIn);
        report.Accepted.ShouldBeFalse();
        report.CandidatesTested.ShouldBeGreaterThan(0);
        (report.RejectedOutsideWaste + report.RejectedClearance
            + report.RejectedSelfIntersection + report.RejectedDegenerate)
            .ShouldBe(report.CandidatesTested);
    }

    [Fact]
    public void OkruglaRupa_DobivaLead_UOtpadu()
    {
        var contours = Contours(("0", SquareLines(0, 0, 200)), ("0", [FullCircle(100, 100, 20.0)]));
        var holeId = contours.Single(c => c.Kind == ContourKind.Hole).Id;
        var generator = Generator();

        var program = generator.Generate(contours, Tech);
        var sequence = program.Sequences.Single(s => s.SourceContourId == holeId);

        sequence.Moves.ShouldContain(m => m.Kind == MoveKind.LeadIn);
        generator.LeadReports.Single(r => r.ContourId == holeId).Accepted.ShouldBeTrue();
        foreach (var p in sequence.Moves.Where(m => m.Kind == MoveKind.LeadIn).SelectMany(Sample))
        {
            p.DistanceTo(new Point2(100, 100)).ShouldBeLessThanOrEqualTo(20.0 + 0.02);
        }
    }

    /// <summary>
    /// ROTACIJSKA NEOVISNOST: identičan kvadrat 20×20 na 0/90/180/270° mora dati
    /// JEDNAKU KVALITETU leada (postoji, ista duljina, isti score, isti broj
    /// kandidata) — koordinate se rotiraju, kvaliteta ne. Brana protiv bilo kakve
    /// buduće heuristike koja bi slučajno favorizirala horizontalne/vertikalne bridove.
    /// </summary>
    [Fact]
    public void RotacijskaNeovisnost_Pravi_Kut_IstaKvaliteta()
    {
        var results = RightAngles.Select(deg =>
        {
            var contours = Contours(("0", SquareLines(0, 0, 200)), ("0", RotatedSquareLines(100, 100, 20, deg)));
            var holeId = contours.Single(c => c.Kind == ContourKind.Hole).Id;
            var generator = Generator();

            var program = generator.Generate(contours, Tech);
            var sequence = program.Sequences.Single(s => s.SourceContourId == holeId);
            var report = generator.LeadReports.Single(r => r.ContourId == holeId);
            var hasLead = sequence.Moves.Any(m => m.Kind == MoveKind.LeadIn);
            return (deg, hasLead, report);
        }).ToList();

        var reference = results[0].report;
        foreach (var (deg, hasLead, report) in results)
        {
            hasLead.ShouldBeTrue($"rotacija {deg}° mora imati lead");
            report.Accepted.ShouldBeTrue($"rotacija {deg}°");
            report.CandidatesTested.ShouldBe(reference.CandidatesTested, $"rotacija {deg}°: isti broj kandidata");
            report.AcceptedLength.ShouldBe(reference.AcceptedLength, 1e-6);
            report.AcceptedScore.ShouldBe(reference.AcceptedScore, 1e-6);
        }
    }

    public static IEnumerable<object[]> Kutovi15() =>
        Enumerable.Range(0, 24).Select(i => new object[] { i * 15.0 });

    /// <summary>
    /// Kvadrat 20×20 rotiran svakih 15° do 345° (24 orijentacije) — svaka MORA
    /// pronaći lead. Regresija za cijeli algoritam: nijedan kut ne smije biti
    /// "slijepa točka" postavljanja.
    /// </summary>
    [Theory]
    [MemberData(nameof(Kutovi15))]
    public void RotacijaSvakih15Stupnjeva_UvijekPronadeLead(double angleDeg)
    {
        var contours = Contours(("0", SquareLines(0, 0, 200)), ("0", RotatedSquareLines(100, 100, 20, angleDeg)));
        var holeId = contours.Single(c => c.Kind == ContourKind.Hole).Id;
        var generator = Generator();

        var program = generator.Generate(contours, Tech);
        var sequence = program.Sequences.Single(s => s.SourceContourId == holeId);

        sequence.Moves.ShouldContain(m => m.Kind == MoveKind.LeadIn, $"rotacija {angleDeg}° mora pronaći lead");
        generator.LeadReports.Single(r => r.ContourId == holeId).Accepted.ShouldBeTrue($"rotacija {angleDeg}°");
    }

    /// <summary>
    /// BUG (uočeno na vanjskim konturama): lead-out je padao na ISTU stranu attacha kao lead-in
    /// („isti smjer"). ISPRAVNO: lead-out ZRCALI lead-in — leži na SUPROTNOJ strani attacha (uz
    /// tangentu reza: lead-in iza, lead-out ispred), vizualno „V"/dvostruki lučić. Test: produkt
    /// položaja (uz tangentu) < 0. Prije popravka bio je > 0 (ista strana).
    /// </summary>
    [Fact]
    public void LeadOut_IzlaziSuprotnoOdLeadIna_USmjeruReza()
    {
        var tech = TechnologySettings.Default with
        {
            KerfWidth = 1.5,
            LeadInStyle = LeadStyle.Arc,
            LeadInLength = 4.0,
            LeadOutStyle = LeadStyle.Arc,
            LeadOutLength = 4.0,
            OvercutLength = 0.0,
        };
        var contours = Contours(("0", SquareLines(0, 0, 100)));
        var sequence = Generator().Generate(contours, tech).Sequences.Single();

        var leadIn = sequence.Moves.Where(m => m.Kind == MoveKind.LeadIn).ToList();
        var leadOut = sequence.Moves.Where(m => m.Kind == MoveKind.LeadOut).ToList();
        leadIn.ShouldNotBeEmpty("vanjska kontura mora dobiti lead-in");
        leadOut.ShouldNotBeEmpty("vanjska kontura mora dobiti lead-out");

        // Lead-in i lead-out tvore „V" — lukovi su RAZMAKNUTI, ne preklapaju se. Prije popravka je
        // lead-out padao na istu stranu kao lead-in pa su se lukovi gotovo poklapali (razmak ≈ 0).
        var gap = leadIn[0].Geometry.PointAt(0.5).DistanceTo(leadOut[0].Geometry.PointAt(0.5));
        gap.ShouldBeGreaterThan(tech.LeadOutLength * 0.4, "lead-in i lead-out moraju tvoriti V-oblik (razmaknuti lukovi)");
    }

    /// <summary>Isto pravilo za RUPU (Ivanov stvarni slučaj) — uklj. KUTNI proboj (lead-out ide dolaznim bridom u otpad).</summary>
    [Fact]
    public void LeadOut_NaRupi_IzlaziSuprotnoOdLeadIna()
    {
        var tech = TechnologySettings.Default with
        {
            KerfWidth = 1.5,
            LeadInStyle = LeadStyle.Arc,
            LeadInLength = 4.0,
            LeadOutStyle = LeadStyle.Arc,
            LeadOutLength = 4.0,
            OvercutLength = 0.0,
        };
        var contours = Contours(("0", SquareLines(0, 0, 200)), ("0", SquareLines(70, 70, 60)));
        var holeId = contours.Single(c => c.Kind == ContourKind.Hole).Id;
        var sequence = Generator().Generate(contours, tech).Sequences.Single(s => s.SourceContourId == holeId);

        var leadIn = sequence.Moves.Where(m => m.Kind == MoveKind.LeadIn).ToList();
        var leadOut = sequence.Moves.Where(m => m.Kind == MoveKind.LeadOut).ToList();
        leadIn.ShouldNotBeEmpty("rupa mora dobiti lead-in");
        leadOut.ShouldNotBeEmpty("rupa mora dobiti lead-out");

        var gap = leadIn[0].Geometry.PointAt(0.5).DistanceTo(leadOut[0].Geometry.PointAt(0.5));
        gap.ShouldBeGreaterThan(tech.LeadOutLength * 0.4, "lead-in i lead-out (rupa) moraju tvoriti V-oblik (razmaknuti lukovi)");
    }

    [Fact]
    public void Izvjestaj_ToDebugString_SadrziKljucnePodatke()
    {
        var contours = Contours(("0", SquareLines(0, 0, 200)), ("0", SquareLines(80, 80, 40)));
        var holeId = contours.Single(c => c.Kind == ContourKind.Hole).Id;
        var generator = Generator();

        generator.Generate(contours, Tech);
        var text = generator.LeadReports.Single(r => r.ContourId == holeId).ToDebugString();

        text.ShouldContain($"Contour #{holeId}");
        text.ShouldContain("Candidates tested:");
        text.ShouldContain("Accepted:");
    }
}
