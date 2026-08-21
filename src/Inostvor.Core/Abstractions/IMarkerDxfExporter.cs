using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Validation;

namespace Inostvor.Core.Abstractions;

/// <summary>
/// Izvoz DXF-a s VJERNOM geometrijom dijela + OZNAKAMA grešaka (ADR-029) za popravak u CAD-u.
/// Geometrija ide na editabilni layer; oznake i tekst na ZAKLJUČANE layere (referenca, ne dira se —
/// operater ih obriše kad sve popravi). Oblik/boja razlikuju TIP greške (samopresjek = kvadrat,
/// gap = kružić). Čist, UI-neovisan ugovor; implementacija (netDxf) je u modulu za uvoz/izvoz DXF-a.
/// </summary>
public interface IMarkerDxfExporter
{
    /// <summary>
    /// Zapiše DXF na <paramref name="path"/>: konture (linije/lukovi) + oznaku na svakoj
    /// <see cref="ValidationIssue"/> koja ima <see cref="ValidationIssue.Location"/> (ostale se preskaču).
    /// </summary>
    void Export(string path, IReadOnlyList<Contour> geometry, IReadOnlyList<ValidationIssue> issues);
}
