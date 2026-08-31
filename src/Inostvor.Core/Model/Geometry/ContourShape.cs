namespace Inostvor.Core.Model.Geometry;

/// <summary>
/// ADR-040 A-7.2c / ADR-044: geometrijski OBLIK konture — dopuna <see cref="ContourKind"/> (Outer/Hole/Open).
/// Zajednički jezik CAM strategija (Path Rules, ADR-043 leadovi, cut-order): razlikuje okruglu rupu od
/// poligonalne bez nove klasifikacije po funkciji. Izvedeno iz postojeće geometrije, ne mijenja klasifikaciju.
/// </summary>
public enum ContourShape
{
    /// <summary>Nepoznat/nedostupan oblik (npr. kontura bez konteksta).</summary>
    Unknown = 0,

    /// <summary>Zatvorena kružnica — svi segmenti su lukovi istog centra i polumjera (DXF krug).</summary>
    Circular = 1,

    /// <summary>Zatvorena ne-kružna geometrija (kvadrat, rebro, zaobljeni pravokutnik, elipsa/splajn — zasad sve ovdje).</summary>
    Polygonal = 2,

    /// <summary>Otvorena putanja (nezatvorena kontura).</summary>
    Open = 3,
}
