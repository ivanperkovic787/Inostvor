using System.Globalization;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Review;

/// <summary>
/// Dijagnostika leadova (ADR-007): izvodi nalaze iz GOTOVE putanje. Kad je otpad
/// preuzak, LeadGeneratorService tiho izostavi lead (pierce na rezu) ili ga skrati
/// — operater to inače ne vidi. Ovdje se to čini vidljivim: usporedbom očekivanog
/// (TechnologySettings) i stvarnog (ToolpathProgram) stanja leadova po konturi.
/// Ne generira putanju; čita rezultat, pa je neovisna o generatoru.
/// </summary>
internal sealed class LeadDiagnostics : ILeadDiagnostics
{
    /// <summary>Skraćenje leada zamjetno tek iznad ovoga (ispod je numerička sitnica). [mm]</summary>
    private const double ShorteningTolerance = 0.05;

    public IReadOnlyList<ManufacturingFinding> Analyze(
        ToolpathProgram program, TechnologySettings technology, IReadOnlyList<Contour> contours)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(technology);
        ArgumentNullException.ThrowIfNull(contours);

        var leadInExpected = technology.LeadInStyle != LeadStyle.None;
        if (!leadInExpected)
        {
            return []; // korisnik nije tražio lead-in — nema što izostaviti
        }

        var byId = new Dictionary<int, Contour>();
        foreach (var contour in contours)
        {
            byId[contour.Id] = contour;
        }

        var findings = new List<ManufacturingFinding>();
        foreach (var group in program.Sequences.GroupBy(s => s.SourceContourId).OrderBy(g => g.Key))
        {
            // Otvorene konture se u V1 režu po središnjici bez leada — nije izostanak.
            if (byId.TryGetValue(group.Key, out var contour) && contour.Kind == ContourKind.Open)
            {
                continue;
            }

            var omitted = 0;
            var shortened = 0;
            Point2? location = null;

            foreach (var sequence in group)
            {
                var leadInLength = sequence.Moves
                    .Where(m => m.Kind == MoveKind.LeadIn)
                    .Sum(m => m.Length);

                if (leadInLength <= 0.0)
                {
                    omitted++;
                    location ??= sequence.PiercePoint;
                }
                else if (leadInLength < technology.LeadInLength - ShorteningTolerance)
                {
                    shortened++;
                    location ??= sequence.PiercePoint;
                }
            }

            if (omitted > 0)
            {
                findings.Add(OmittedFinding(group.Key, omitted, location, contour));
            }
            else if (shortened > 0)
            {
                findings.Add(ShortenedFinding(group.Key, shortened, technology.LeadInLength, location, contour));
            }
        }

        return findings;
    }

    private static ManufacturingFinding OmittedFinding(int contourId, int count, Point2? location, Contour? contour)
    {
        var where = count > 1 ? FormattableString.Invariant($" ({count} pierca)") : string.Empty;
        var forced = contour is { LeadSide: not Core.Model.Project.LeadSide.Auto }
            ? " Odabrana strana lead-in/out nema dovoljno prostora (lead se NE prebacuje na suprotnu stranu) — promijeni „Stranu lead-in/out“ ili skrati lead."
            : string.Empty;
        return new ManufacturingFinding(
            ValidationSeverity.Warning,
            "LEAD_OMITTED",
            FormattableString.Invariant(
                $"Lead izostavljen na konturi #{contourId}{Frame(contour)}{where}: otpad preuzak za lead — plamen probija NA REZU, moguća oštećenja ruba.{forced}"),
            contourId,
            location,
            []);
    }

    private static ManufacturingFinding ShortenedFinding(
        int contourId, int count, double requested, Point2? location, Contour? contour)
    {
        var where = count > 1 ? FormattableString.Invariant($" ({count} pierca)") : string.Empty;
        return new ManufacturingFinding(
            ValidationSeverity.Info,
            "LEAD_SHORTENED",
            FormattableString.Invariant(
                $"Lead skraćen na konturi #{contourId}{Frame(contour)}{where}: otpad uži od tražene duljine leada ({requested:0.#} mm)."),
            contourId,
            location,
            []);
    }

    private static string Frame(Contour? contour)
        => contour is null
            ? string.Empty
            : FormattableString.Invariant($" (okvir {Mm(contour.Bounds.Width)}×{Mm(contour.Bounds.Height)} mm)");

    private static string Mm(double value) => value.ToString("0.0#", CultureInfo.InvariantCulture);
}
