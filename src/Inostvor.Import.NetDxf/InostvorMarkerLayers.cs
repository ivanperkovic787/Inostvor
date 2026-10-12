using Inostvor.Import.Common;

namespace Inostvor.Import.NetDxf;

/// <summary>
/// Nazivi layera za ADR-029 gap-report DXF koje piše <see cref="NetDxfMarkerExporter"/>.
/// R1: izvor istine (i pravilo preskakanja pri uvozu) je <see cref="CadMarkerLayers"/> u zajedničkoj pretvorbi;
/// ovdje su samo isti nazivi za izvoznik i postojeće testove — nema vlastitog pravila.
/// </summary>
internal static class InostvorMarkerLayers
{
    /// <summary>Zajednički namespace SVIH naših layera u gap-report DXF-u.</summary>
    public const string Namespace = CadMarkerLayers.Namespace;

    public const string Geometry = CadMarkerLayers.Geometry;
    public const string MarkerPrefix = CadMarkerLayers.MarkerPrefix;

    public const string SelfIntersection = CadMarkerLayers.SelfIntersection;
    public const string Gap = CadMarkerLayers.Gap;
    public const string GapClosed = CadMarkerLayers.GapClosed;
    public const string Other = CadMarkerLayers.Other;

    /// <summary>Je li layer jedan od naših OZNAKA grešaka (pravilo: <see cref="CadMarkerLayers.IsMarkerLayer"/>).</summary>
    public static bool IsMarkerLayer(string layerName) => CadMarkerLayers.IsMarkerLayer(layerName);
}
