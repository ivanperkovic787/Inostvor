using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Core.Abstractions;

/// <summary>
/// Dijagnostika leadova (ADR-007): izvodi nalaze iz GOTOVE putanje — koje su konture
/// ostale bez leada (otpad preuzak → pierce na rezu) ili sa skraćenim leadom.
/// Ne generira putanju; čita rezultat, pa je neovisna o generatoru.
/// </summary>
public interface ILeadDiagnostics
{
    /// <summary>Nalazi o izostavljenim/skraćenim leadovima za danu putanju i tehnologiju.</summary>
    IReadOnlyList<ManufacturingFinding> Analyze(
        ToolpathProgram program, TechnologySettings technology, IReadOnlyList<Contour> contours);
}
