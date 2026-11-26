using Inostvor.Cam.Leads;
using Inostvor.Cam.Rules;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Generation;

/// <summary>
/// Orkestrator CAM cjevovoda po konturi: kerf offset → (opcionalni) arc fitting →
/// leadovi → overcut → sekvenca; zatim redoslijed rezanja i brzi pomaci.
///
/// Izlaz je isključivo neutralni IR (ToolpathProgram) — nijedan bajt G-koda,
/// nijedna pretpostavka o kontroleru ili procesu. Sve operacije su zamjenjivi
/// servisi kroz sučelja (IKerfOffsetService, IArcFitter, ILeadStrategy,
/// IOvercutService, ICutOrderStrategy).
/// </summary>
internal sealed class ToolpathGenerator : IToolpathGenerator
{
    private readonly IKerfOffsetService _kerf;
    private readonly IArcFitter _arcFitter;
    private readonly IOvercutService _overcut;
    private readonly ICutOrderStrategyProvider _cutOrderProvider;
    // ADR-043: lead-pravila su odvojena (ILeadPolicy). LeadPlacer je interna pretraga (ne DI servis),
    // pa policy živi kao field generatora — swappable i testabilan, bez uvođenja u DI graf.
    private readonly ILeadPolicy _leadPolicy = new DefaultLeadPolicy();
    private readonly List<LeadPlacementReport> _leadReports = [];

    public ToolpathGenerator(
        IKerfOffsetService kerf,
        IArcFitter arcFitter,
        IOvercutService overcut,
        ICutOrderStrategyProvider cutOrderProvider)
    {
        ArgumentNullException.ThrowIfNull(kerf);
        ArgumentNullException.ThrowIfNull(arcFitter);
        ArgumentNullException.ThrowIfNull(overcut);
        ArgumentNullException.ThrowIfNull(cutOrderProvider);
        _kerf = kerf;
        _arcFitter = arcFitter;
        _overcut = overcut;
        _cutOrderProvider = cutOrderProvider;
    }

    /// <summary>
    /// DEBUG izvještaji postavljanja leada za ZADNJI Generate — po konturi: koliko
    /// kandidata isprobano, razlozi odbijanja, je li lead prihvaćen (alat za razvoj
    /// i regresijske testove). Interno; ne ulazi u neutralni IR.
    /// </summary>
    internal IReadOnlyList<LeadPlacementReport> LeadReports => _leadReports;

    public ToolpathProgram Generate(IReadOnlyList<Contour> contours, TechnologySettings technology)
    {
        ArgumentNullException.ThrowIfNull(contours);
        ArgumentNullException.ThrowIfNull(technology);

        _leadReports.Clear();
        var sequences = new List<CutSequence>();
        foreach (var contour in contours)
        {
            if (contour.Kind == ContourKind.Unclassified)
            {
                continue; // pipeline uvijek klasificira; obrana u dubinu
            }

            // Svi prstenovi ODJEDNOM: kad se offset raspadne (KERF_SPLITS), lead
            // svakog prstena mora se validirati protiv SVIH prstenova konture, jer
            // "izvan jednog" može biti "u materijalu drugog".
            // „Rez po liniji": kerf 0 za OVU konturu — i kompenzacija i lead-evaluacija (LeadPlacer čita KerfWidth iz
            // tehnologije) vide nominalnu geometriju. Strana leada i smjer ostaju po klasifikaciji (vanjska: otpad vani).
            var contourTechnology = contour.CutOnLine ? technology with { KerfWidth = 0.0 } : technology;
            var rings = _kerf.Offset(contour, KerfFor(contour, contourTechnology), contourTechnology.OffsetTessellationTolerance);
            foreach (var ring in rings)
            {
                var sequence = BuildSequence(contour, ring, rings, contourTechnology);
                if (sequence is not null)
                {
                    sequences.Add(sequence);
                }
            }
        }

        var ordered = _cutOrderProvider.Resolve(technology.CutOrderStrategyId).Order(sequences, contours);

        // ADR-040 A-2/A-3: Path Rules (feed override) — TOČNO JEDNOM, ovdje (nakon cutOrder, PRIJE statistike).
        // Izvor ruleseta je TEHNOLOGIJA (snapshot), razriješen internim PathRuleFactory-jem — generator ne traži
        // po biblioteci/UI-ju. Prazan ruleset → no-op, identičan izlaz. Ne-prazan → feed override po Cut potezu;
        // geometrija/leadovi netaknuti (A-1). Statistika se potom računa iz POST-rules sekvenci.
        IReadOnlyList<CutSequence> ruled;
        if (technology.PathRules.Rules.Count == 0)
        {
            ruled = ordered;
        }
        else
        {
            // A-7.2: konturni kontekst iz POSTOJEĆE klasifikacije (Contour.Kind/Bounds/Length) — adapter, ne novi izračun.
            var contourClasses = new Dictionary<int, ContourClass>(contours.Count);
            foreach (var contour in contours)
            {
                contourClasses[contour.Id] = ContourClass.From(contour);
            }

            // ADR-045 A-8.2b.3: PathRules su SADA već ConditionRuleDef (storage swap) — generator ih razrješava
            // DIREKTNO, bez FromLegacy (koji ostaje isključivo za v1→v2 migraciju). Jedan model kroz cijeli pipeline.
            ruled = PathRuleProcessor.Apply(
                new ToolpathProgram(ordered, [], technology, new ToolpathStatistics(0, 0, 0, 0, 0, 0)),
                PathRuleFactory.ResolveConditions(technology.PathRules.Rules, technology.PathRules.Name),
                contourClasses).Sequences;
        }

        // Brzi pomaci: ishodište stroja → pierce 1 → … (geometrija nepromijenjena pravilima).
        //
        // N4c: generator zna samo za JEDAN dio, pa je prvi hod vodeći, a svi ostali su prijelazi unutar dijela.
        // `BetweenParts` ovdje ne postoji — granice komada zna tek `SheetToolpathBuilder` na razini lima.
        var rapids = new List<RapidMove>(ruled.Count);
        var position = new Point2(0, 0);
        foreach (var sequence in ruled)
        {
            rapids.Add(new RapidMove(position, sequence.PiercePoint)
            {
                Kind = rapids.Count == 0 ? RapidKind.Leading : RapidKind.WithinPart,
            });
            position = sequence.EndPoint;
        }

        return new ToolpathProgram(ruled, rapids, technology, ComputeStatistics(ruled, rapids, technology));
    }

    private CutSequence? BuildSequence(
        Contour contour,
        IReadOnlyList<Point2> ring,
        IReadOnlyList<IReadOnlyList<Point2>> allRings,
        TechnologySettings technology)
    {
        var isClosed = contour.Kind != ContourKind.Open;

        // Otvorena kontura: središnjica, bez leadova (V1). Nema pretrage.
        if (!isClosed)
        {
            var openPath = technology.EnableArcFitting
                ? _arcFitter.Fit(ring, false, technology.ArcFittingTolerance)
                : ToLines(ring, false);
            if (openPath.Count == 0)
            {
                return null;
            }

            var openMoves = openPath.Select(s => new CutMove(s, MoveKind.Cut, technology.FeedRate)).ToList();

            // T2: pierce vrijeme se EKSPLICITNO upisuje iz tehnologije, nikad ne ostaje na defaultu zapisa.
            return new CutSequence(contour.Id, openPath[0].StartPoint, openMoves)
            {
                PierceTime = technology.PierceTime,
            };
        }

        // Zatvorena: LeadPlacer traži NAJBOLJU valjanu poziciju/oblik leada (pretraga
        // kandidata + geometrijska evaluacija). Vraća re-usidreni prsten reza tako da
        // pierce/lead sjedne na nađenu poziciju; lead se izostavlja SAMO ako nijedan
        // kandidat nije valjan.
        var placement = LeadPlacer.Place(contour, ring, allRings, technology, _leadPolicy);
        _leadReports.Add(placement.Report);

        IReadOnlyList<ISegment> path = technology.EnableArcFitting
            ? _arcFitter.Fit(placement.AnchoredRing, true, technology.ArcFittingTolerance)
            : ToLines(placement.AnchoredRing, true);
        if (path.Count == 0)
        {
            return null;
        }

        var moves = new List<CutMove>(placement.LeadIn);
        moves.AddRange(path.Select(s => new CutMove(s, MoveKind.Cut, technology.FeedRate)));
        moves = _overcut.Apply(moves, technology.OvercutLength, technology.FeedRate).ToList();
        moves.AddRange(placement.LeadOut);

        var piercePoint = placement.LeadIn.Count > 0 ? placement.LeadIn[0].Geometry.StartPoint : path[0].StartPoint;

        // T2: kao i kod otvorene konture — eksplicitan upis, bez oslanjanja na default zapisa.
        return new CutSequence(contour.Id, piercePoint, moves) { PierceTime = technology.PierceTime };
    }

    private static double KerfFor(Contour contour, TechnologySettings technology)
        => contour.Kind == ContourKind.Open ? 0.0 : technology.KerfWidth;

    private static List<ISegment> ToLines(IReadOnlyList<Point2> ring, bool closed)
    {
        var segments = new List<ISegment>(ring.Count);
        var count = closed ? ring.Count : ring.Count - 1;
        for (var i = 0; i < count; i++)
        {
            var a = ring[i];
            var b = ring[(i + 1) % ring.Count];
            if (a.DistanceTo(b) > Tolerance.Geometric)
            {
                segments.Add(new LineSeg(a, b));
            }
        }

        return segments;
    }

    private static ToolpathStatistics ComputeStatistics(
        IReadOnlyList<CutSequence> sequences, IReadOnlyList<RapidMove> rapids, TechnologySettings technology)
    {
        var cutLength = sequences.Sum(s => s.CutLength);
        var rapidLength = rapids.Sum(r => r.Length);
        var cutTime = sequences.SelectMany(s => s.Moves).Sum(m => m.Duration);
        var rapidTime = technology.RapidRate > 0 ? rapidLength / technology.RapidRate * 60.0 : 0.0;
        // T2: zbroj PO SEKVENCI, ne `broj × globalna tehnologija`. Za jednu tehnologiju je to isti broj
        // (algebarski identitet), ali izraz sada preživi program čije sekvence nose različita vremena.
        var pierceTime = sequences.Sum(s => s.PierceTime);

        return new ToolpathStatistics(cutLength, rapidLength, cutTime, rapidTime, pierceTime, sequences.Count);
    }
}
