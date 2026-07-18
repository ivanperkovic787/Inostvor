using Inostvor.Core.Model.Validation;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Model.Review;

/// <summary>
/// Jedan nalaz Manufacturing Reviewa (ADR-007): mjesto gdje kerf MIJENJA
/// TOPOLOGIJU geometrije — rezultat rezanja ne bi bio ekvivalentan DXF-u.
/// </summary>
/// <param name="Severity">Težina (RC1: Warning — operater odlučuje, putanja se ne blokira).</param>
/// <param name="Code">Stabilan kod nalaza (npr. "KERF_SPLITS_CONTOUR").</param>
/// <param name="Message">Objašnjenje operateru što se dogodilo, s konkretnim brojkama.</param>
/// <param name="ContourId">Pogođena kontura.</param>
/// <param name="Location">Reprezentativna točka problema (zoom-to meta).</param>
/// <param name="Suggestions">Mogući popravci — u RC1 samo prikaz, u V2 Apply.</param>
public sealed record ManufacturingFinding(
    ValidationSeverity Severity,
    string Code,
    string Message,
    int ContourId,
    Point2? Location,
    IReadOnlyList<GeometryRepairSuggestion> Suggestions)
{
    /// <summary>Projekcija u ValidationIssue — nalaz ulazi u postojeći VALIDACIJA panel i ZoomToIssue.</summary>
    public ValidationIssue ToValidationIssue() => new(Severity, Code, Message, ContourId, Location);
}
