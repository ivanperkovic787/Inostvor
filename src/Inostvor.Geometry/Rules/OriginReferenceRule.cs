using Inostvor.Core.Model.Validation;
using Inostvor.Kernel.Primitives;
using Inostvor.Sdk.Validation;

namespace Inostvor.Geometry.Rules;

/// <summary>
/// ADR-020: upozorava kad je geometrija dijela ODMAKNUTA od nul-točke (0,0) — tj. origin je izvan
/// gabarita dijela. Tada nul-točka nije ni vidljiva u „Extents" prikazu, a pozicija dijela na stroju
/// može iznenaditi. Warning (ne blokira) — operater provjeri poziciju prije rezanja.
/// </summary>
internal sealed class OriginReferenceRule : IValidationRule
{
    private const double OriginMargin = 0.5; // mm — dozvoli sitni float pomak oko nule

    public string Code => "PART_OFFSET_FROM_ORIGIN";

    public IEnumerable<ValidationIssue> Evaluate(ValidationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var minX = double.PositiveInfinity;
        var minY = double.PositiveInfinity;
        var maxX = double.NegativeInfinity;
        var maxY = double.NegativeInfinity;
        var any = false;

        foreach (var contour in context.Contours)
        {
            for (var i = 0; i < contour.Polyline.Count; i++)
            {
                var b = contour.Polyline[i].Bounds;
                minX = Math.Min(minX, b.MinX);
                minY = Math.Min(minY, b.MinY);
                maxX = Math.Max(maxX, b.MaxX);
                maxY = Math.Max(maxY, b.MaxY);
                any = true;
            }
        }

        if (!any)
        {
            yield break;
        }

        // Origin (0,0) je „unutar" gabarita ako ga X i Y raspon obuhvaćaju (uz mali margin).
        var originInside = minX <= OriginMargin && maxX >= -OriginMargin
            && minY <= OriginMargin && maxY >= -OriginMargin;
        if (originInside)
        {
            yield break;
        }

        var location = new Point2(Math.Clamp(0.0, minX, maxX), Math.Clamp(0.0, minY, maxY));
        yield return new ValidationIssue(
            ValidationSeverity.Warning,
            Code,
            FormattableString.Invariant(
                $"Geometrija je odmaknuta od nul-točke (0,0) — origin je izvan gabarita dijela (X {minX:0.#}..{maxX:0.#}, Y {minY:0.#}..{maxY:0.#} mm). Provjeri poziciju prije rezanja."),
            -1,
            location);
    }
}
