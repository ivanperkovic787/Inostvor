using System;

namespace Inostvor.Import.Common;

/// <summary>
/// R1: pravilo ADR-029 premješteno u zajedničku pretvorbu (vrijedi za svaki CAD format).
/// Zajednički nazivi layera za ADR-029 gap-report DXF. Marker-layeri imaju zajednički PREFIKS
/// (<see cref="MarkerPrefix"/>) da ih uvoz (<see cref="CadConversion"/>) pouzdano preskoči kad se
/// popravljeni DXF vrati — korisnik NE mora ručno brisati oznake grešaka u CAD-u; uvozi se samo
/// geometrija. Geometrijski layer NEMA taj prefiks pa se normalno uvozi.
/// </summary>
internal static class CadMarkerLayers
{
    /// <summary>Zajednički namespace SVIH naših layera u gap-report DXF-u.</summary>
    public const string Namespace = "INOSTVOR_";

    public const string Geometry = "INOSTVOR_GEOMETRIJA";
    public const string MarkerPrefix = "INOSTVOR_GRESKE_";

    public const string SelfIntersection = MarkerPrefix + "SAMOPRESJEK";
    public const string Gap = MarkerPrefix + "GAP";
    public const string GapClosed = MarkerPrefix + "ZATVORENO";
    public const string Other = MarkerPrefix + "OSTALO";

    /// <summary>
    /// Je li layer jedan od naših OZNAKA grešaka — pri uvozu se preskače. Pravilo: SVE u
    /// <see cref="Namespace"/> OSIM geometrijskog layera. Time se hvataju i stariji nazivi
    /// (npr. `INOSTVOR_GAP` prije prefiksa) i budući, a geometrija se uvijek uvozi.
    /// </summary>
    public static bool IsMarkerLayer(string layerName)
        => layerName.StartsWith(Namespace, StringComparison.Ordinal)
        && !string.Equals(layerName, Geometry, StringComparison.Ordinal);
}
