using System.Runtime.CompilerServices;
using Inostvor.Core.Model.Geometry;

namespace Inostvor.Rendering.Skia;

/// <summary>
/// Redni broj konture (rastući, po instanci) samo za stabilno grupiranje kontura ISTOG entiteta pri sortiranju vidljivih segmenata
/// (dijelovi jednog INSERT-a dijele Id). Ne sadrži geometriju; vezano uz instancu konture (weak), pa nema zastarjelih zapisa.
/// </summary>
internal sealed class ContourOrder
{
    private static readonly ConditionalWeakTable<Contour, ContourOrder> Cache = new();
    private static int _sequence;

    private ContourOrder()
    {
        Sequence = Interlocked.Increment(ref _sequence);
    }

    /// <summary>Redni broj nastanka.</summary>
    public int Sequence { get; }

    /// <summary>Redni broj konture (gradi se jednom).</summary>
    public static ContourOrder For(Contour contour) => Cache.GetValue(contour, static _ => new ContourOrder());
}
