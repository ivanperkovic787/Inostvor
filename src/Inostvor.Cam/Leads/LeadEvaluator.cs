using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Leads;

/// <summary>
/// Evaluacija JEDNOG kandidata leada STVARNOM geometrijom (bez heuristike veličine):
/// presijecanje s konturom, izlazak iz otpada, minimalni razmak do zida, tangentnost.
/// Vraća razlog (Accepted ili zašto odbijen) i numerički score (viši = bolji).
///
/// Geometrijski upiti idu kroz <see cref="IRingGeometry"/> — semantika (tolerancije, redoslijed
/// provjera, scoring) je NEOVISNA o tome je li pretraga brute-force ili indeksirana.
/// </summary>
internal static class LeadEvaluator
{
    private const int SamplesPerMove = 16;

    /// <summary>Točka bliža granici od ovoga smatra se "na granici" (attach, dodir). [mm]</summary>
    private const double BoundaryEpsilon = RingGeometryMath.BoundaryEpsilon;

    public static LeadEvaluation Evaluate(
        LeadCandidate candidate,
        ContourKind kind,
        IRingGeometry geometry,
        double kerfWidth,
        double requestedLength)
    {
        if (candidate.Moves.Count == 0 || !geometry.HasGeometry)
        {
            return LeadEvaluation.Reject(LeadRejection.Degenerate);
        }

        var attach = candidate.Pose.Attach;
        var scrapInside = kind == ContourKind.Hole; // otpad rupe = slug UNUTAR prstenova
        var minClearanceRequired = kerfWidth / 2.0;  // krater probijanja ne smije zagristi rez

        var samples = SampleMoves(candidate.Moves);

        // 1) PRESIJECANJE: bilo koji segment leada koji PROPISNO križa segment prstena
        //    (interior × interior, ne dijeljeni attach) — to je uzrok kod ugla
        //    (luk izlazi kroz susjedni brid).
        if (geometry.CrossesAnyRing(samples, attach))
        {
            return LeadEvaluation.Reject(LeadRejection.SelfIntersection);
        }

        // 2) SADRŽANOST U OTPADU: SVAKI uzorak (osim samog tangentnog dodira u attachu)
        //    mora ležati u otpadu. KLJUČNO: prstenovi su KERF-OFFSET, pa "u otpadu"
        //    ujedno znači ≥ kerf/2 od STVARNOG ruba — margina je već ugrađena u
        //    geometriju prstena. Zato NEMA fiksnog distance-skipa (bivša heuristika
        //    koja je i lažno odbijala pune tangentne lukove i lažno primala kratke
        //    leadove u pretankom otpadu).
        foreach (var p in samples)
        {
            if (p.DistanceTo(attach) <= BoundaryEpsilon)
            {
                continue; // dodir na rezu — legitiman
            }

            if (geometry.DistanceToRings(p) > BoundaryEpsilon && geometry.EvenOddInside(p) != scrapInside)
            {
                return LeadEvaluation.Reject(LeadRejection.OutsideWaste);
            }
        }

        // 3) RAZMAK PIERCEA: slobodni kraj leada (probijanje kod lead-ina, izlaz kod
        //    lead-outa — NE tangentni dodir) mora biti ≥ kerf/2 od reza; inače krater
        //    probijanja/gašenja zagriza reznu liniju.
        var freeEnd = samples[0].DistanceTo(attach) >= samples[^1].DistanceTo(attach) ? samples[0] : samples[^1];
        var pierceClearance = geometry.DistanceToRings(freeEnd);
        if (pierceClearance < minClearanceRequired)
        {
            return LeadEvaluation.Reject(LeadRejection.Clearance);
        }

        // PRIHVAĆEN — score: puna duljina + razmak piercea + tangentnost (luk).
        var lengthRatio = requestedLength > 0 ? candidate.Length / requestedLength : 1.0;
        var clearanceMargin = kerfWidth > 0 ? Math.Min(pierceClearance / kerfWidth, 2.0) : 0.0;
        var tangentBonus = candidate.Style == LeadStyle.Arc ? 0.5 : 0.0;
        var score = (2.0 * lengthRatio) + clearanceMargin + tangentBonus;

        return new LeadEvaluation(LeadRejection.Accepted, score, pierceClearance);
    }

    private static List<Point2> SampleMoves(IReadOnlyList<CutMove> moves)
    {
        var points = new List<Point2>(moves.Count * (SamplesPerMove + 1));
        foreach (var move in moves)
        {
            for (var k = 0; k <= SamplesPerMove; k++)
            {
                points.Add(move.Geometry.PointAt((double)k / SamplesPerMove));
            }
        }

        return points;
    }
}
