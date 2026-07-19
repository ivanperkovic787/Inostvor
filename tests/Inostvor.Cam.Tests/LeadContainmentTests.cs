using Inostvor.Cam.Fitting;
using Inostvor.Cam.Generation;
using Inostvor.Cam.Leads;
using Inostvor.Cam.Offset;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;
using static Inostvor.Cam.Tests.CamTestHelpers;

namespace Inostvor.Cam.Tests;

/// <summary>
/// REGRESIJA (bug otkriven na stvarnom DXF-u, test1.dxf): lead luk polumjera 4 mm
/// na rupi ⌀6 mm izlazio je IZVAN rupe i rezao materijal dijela — nije postojala
/// nikakva provjera stane li lead u raspoloživi otpad. GARANCIJA: lead smije
/// rezati ISKLJUČIVO otpad (rupa → unutrašnjost rupe; vanjska → izvan dijela).
/// Ako ne stane, duljina se prepolavlja; ispod minimuma lead se izostavlja.
/// </summary>
public sealed class LeadContainmentTests
{
    private static ToolpathGenerator Generator() => new(
        new KerfOffsetService(),
        new ArcFitter(),
        new LeadGeneratorService([new LineLeadStrategy(), new ArcLeadStrategy()]),
        new OvercutService(),
        new CutOrderStrategyProvider([new DefaultCutOrderStrategy()]));

    private static readonly TechnologySettings Tech = TechnologySettings.Default with
    {
        KerfWidth = 1.5,
        LeadInStyle = LeadStyle.Arc,
        LeadOutStyle = LeadStyle.Line,
        LeadInLength = 4.0,
        LeadOutLength = 2.0,
        OvercutLength = 0,
    };

    private static IEnumerable<Point2> LeadPoints(ToolpathProgram program, int contourId)
        => program.Sequences
            .Where(s => s.SourceContourId == contourId)
            .SelectMany(s => s.Moves)
            .Where(m => m.Kind is MoveKind.LeadIn or MoveKind.LeadOut)
            .SelectMany(m => Enumerable.Range(0, 17).Select(k => m.Geometry.PointAt(k / 16.0)));

    [Fact]
    public void MalaRupa_LeadNikadIzvanRupe()
    {
        // Rupa ⌀6 na (30,30): default lead 4 mm NE STANE — mora se smanjiti ili
        // izostaviti, ali NIKAD rezati izvan rupe (u materijal dijela).
        var contours = Contours(("0", SquareLines(0, 0, 60)), ("0", [FullCircle(30, 30, 3.0)]));
        var holeId = contours.Single(c => c.Kind == ContourKind.Hole).Id;

        var program = Generator().Generate(contours, Tech);

        // KERF-SVJESNA granica: centerline leada mora ostati unutar OFFSET prstena
        // (r = 3.0 − kerf/2 = 2.25), inače kerf leada grize zdravi zid rupe.
        foreach (var p in LeadPoints(program, holeId))
        {
            p.DistanceTo(new Point2(30, 30)).ShouldBeLessThanOrEqualTo(2.25 + 0.03,
                $"lead točka ({p.X:0.###},{p.Y:0.###}) preblizu zidu rupe ⌀6 — kerf leada rezao bi dio");
        }
    }

    [Fact]
    public void VelikaRupa_LeadStaje_IPostoji()
    {
        // Rupa ⌀40: lead 4 mm komotno stane — mora postojati (ne smije nestati)
        // i mora u cijelosti ležati u rupi.
        var contours = Contours(("0", SquareLines(0, 0, 100)), ("0", [FullCircle(50, 50, 20.0)]));
        var holeId = contours.Single(c => c.Kind == ContourKind.Hole).Id;

        var program = Generator().Generate(contours, Tech);

        var points = LeadPoints(program, holeId).ToList();
        points.ShouldNotBeEmpty("lead koji stane ne smije biti izostavljen");
        foreach (var p in points)
        {
            // Unutar offset prstena (r = 20 − 0.75), s tolerancijom granice.
            p.DistanceTo(new Point2(50, 50)).ShouldBeLessThanOrEqualTo(19.25 + 0.03);
        }
    }

    [Fact]
    public void VanjskaKontura_LeadNikadUnutarDijela()
    {
        // Vanjska kontura 60×60: lead smije rezati samo IZVAN dijela.
        var contours = Contours(("0", SquareLines(0, 0, 60)));
        var outerId = contours.Single(c => c.Kind == ContourKind.Outer).Id;

        var program = Generator().Generate(contours, Tech);

        var points = LeadPoints(program, outerId).ToList();
        points.ShouldNotBeEmpty();
        foreach (var p in points)
        {
            // KERF-SVJESNO: centerline leada mora biti ≥ kerf/2 od ruba dijela
            // (izvan offset prstena), inače kerf leada zareže dio.
            var dx = Math.Max(Math.Max(0.0 - p.X, p.X - 60.0), 0.0);
            var dy = Math.Max(Math.Max(0.0 - p.Y, p.Y - 60.0), 0.0);
            Math.Sqrt((dx * dx) + (dy * dy)).ShouldBeGreaterThanOrEqualTo(0.75 - 0.03,
                $"lead točka ({p.X:0.###},{p.Y:0.###}) preblizu dijelu — kerf leada zarezao bi komad");
        }
    }

    [Fact]
    public void SitnaRupa_LeadIzostavljen_PierceNaKonturi()
    {
        // Rupa ⌀2.4 (ring ⌀0.9): ni minimalni lead ne stane → bez leada,
        // pierce direktno na putanji. Sekvenca i dalje postoji i reže.
        var contours = Contours(("0", SquareLines(0, 0, 60)), ("0", [FullCircle(30, 30, 1.2)]));
        var holeId = contours.Single(c => c.Kind == ContourKind.Hole).Id;

        var program = Generator().Generate(contours, Tech);

        var sequence = program.Sequences.Single(s => s.SourceContourId == holeId);
        sequence.Moves.ShouldNotBeEmpty();
        foreach (var p in LeadPoints(program, holeId))
        {
            // Ring r = 1.2 − 0.75 = 0.45: lead ili stane u to ili ga nema.
            p.DistanceTo(new Point2(30, 30)).ShouldBeLessThanOrEqualTo(0.45 + 0.03);
        }
    }

    [Fact]
    public void RaspadnutaKontura_LeadNijedneOtokaNijeUMostuMaterijala()
    {
        // REGRESIJA (LUBANJA kontura #9): kad se offset RASPADNE na 2 prstena, lead
        // svakog otoka mora se validirati protiv SVIH prstenova. Bučica-rupa (dva
        // 10×10 lobusa spojena vratom 1.0 mm < kerf 1.5) → slug se raspada na 2;
        // vrat postaje MOST MATERIJALA. Nijedan lead ne smije zaći u taj most.
        var kerf = new KerfOffsetService();
        ISegment[] dumbbell =
        [
            L(10, 25, 20, 25), L(20, 25, 20, 29.5), L(20, 29.5, 40, 29.5), L(40, 29.5, 40, 25),
            L(40, 25, 50, 25), L(50, 25, 50, 35), L(50, 35, 40, 35), L(40, 35, 40, 30.5),
            L(40, 30.5, 20, 30.5), L(20, 30.5, 20, 35), L(20, 35, 10, 35), L(10, 35, 10, 25),
        ];
        var contours = Contours(("0", SquareLines(0, 0, 60)), ("0", dumbbell));
        var hole = contours.Single(c => c.Kind == ContourKind.Hole);

        var program = Generator().Generate(contours, Tech);

        // Prstenovi slug-a (isti servis kao generator) — even-odd definira otpad rupe.
        var rings = kerf.Offset(hole, Tech.KerfWidth, Tech.OffsetTessellationTolerance);
        rings.Count.ShouldBeGreaterThanOrEqualTo(2, "bučica se mora raspasti na ≥2 prstena");

        foreach (var p in LeadPoints(program, hole.Id))
        {
            EvenOddInside(rings, p).ShouldBeTrue(
                $"lead točka ({p.X:0.###},{p.Y:0.###}) izvan slug-a — u mostu materijala vrata");
        }
    }

    private static bool EvenOddInside(IReadOnlyList<IReadOnlyList<Point2>> rings, Point2 point)
    {
        var inside = false;
        foreach (var ring in rings)
        {
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            {
                var a = ring[i];
                var b = ring[j];
                if (a.Y > point.Y != b.Y > point.Y
                    && point.X < ((b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y)) + a.X)
                {
                    inside = !inside;
                }
            }
        }

        return inside;
    }

    [Fact]
    public void Determinizam_LeadFit_DvaPokretanja()
    {
        var contours = Contours(("0", SquareLines(0, 0, 60)), ("0", [FullCircle(30, 30, 3.0)]));

        var a = Generator().Generate(contours, Tech);
        var b = Generator().Generate(contours, Tech);

        b.Statistics.CutLength.ShouldBe(a.Statistics.CutLength);
        b.Sequences.Count.ShouldBe(a.Sequences.Count);
    }
}
