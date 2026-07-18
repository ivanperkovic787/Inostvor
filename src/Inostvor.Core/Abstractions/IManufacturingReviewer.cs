using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Core.Abstractions;

/// <summary>
/// Manufacturing Review (ADR-007): analiza izradivosti NAKON klasifikacije —
/// detektira mjesta gdje kerf mijenja topologiju geometrije (raspad na otoke,
/// nestajanje detalja). Za razliku od IValidationRule, zahtijeva tehnologiju.
/// RC1: dijagnostika i prijedlozi; V2: interaktivna primjena popravaka.
/// </summary>
public interface IManufacturingReviewer
{
    /// <summary>Deterministički nalazi za dane konture i tehnologiju (prazno = sve izradivo vjerno DXF-u).</summary>
    IReadOnlyList<ManufacturingFinding> Review(IReadOnlyList<Contour> contours, TechnologySettings technology);
}
