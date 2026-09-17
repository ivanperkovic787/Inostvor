using Inostvor.Kernel.Primitives;

namespace Inostvor.Kernel;

/// <summary>
/// Leži li točka UNUTAR zatvorene putanje — even-odd (ray casting), nad STVARNOM geometrijom.
///
/// BUG KOJI JE OVO ZAMIJENILO: raniji hit-test u nestingu radio je ray casting nad KRAJNJIM TOČKAMA
/// segmenata. Za <see cref="LineSeg"/> je to točno, ali za <see cref="ArcSeg"/> znači da se luk svodi na
/// TETIVU, a puni krug (<c>StartPoint == EndPoint</c>) na TOČKU koju zraka nikad ne presijeca — takav krug za
/// hit-test jednostavno ne postoji.
///
/// Izmjereno na stvarnom dijelu (Xbox logo, ⌀64.8 mm, geometrija isključivo lukovi i krugovi): najveće
/// odstupanje tetive od luka bilo je <b>8.95 mm</b>, oko 14 % veličine dijela. Nije bila riječ o toleranciji
/// nego o krivom obliku — pogodak je izgledao nasumično jer se tetiva i luk ponegdje slučajno poklope.
///
/// Zato se lukovi ovdje TESSELIRAJU postojećom <see cref="Tessellation.TessellateArc"/>. Druga izvedba
/// tessellacije se NE piše — jedan algoritam, jedno mjesto.
/// </summary>
public static class PointInPolygon
{
    /// <summary>
    /// Najveće dopušteno odstupanje tetive od luka pri hit-testu. [mm]
    ///
    /// FIKSNA, ne izvedena iz mjerila kamere (odluka Ivana): pogađanje geometrije je geometrijsko pitanje, ne
    /// vizualno. Fiksna vrijednost je deterministička i testabilna — isti klik na istoj geometriji uvijek daje
    /// isti odgovor, bez obzira na to koliko je pogled zumiran.
    /// </summary>
    public const double HitTestChordTolerance = 0.05;

    /// <summary>
    /// Even-odd test nad zatvorenom putanjom. Putanja se tretira kao zatvorena i kad
    /// <see cref="Polyline2.IsClosed"/> nije postavljen — zadnja točka se spaja s prvom, jer ray casting nad
    /// otvorenim nizom nema smisla.
    /// </summary>
    public static bool Contains(Polyline2 polyline, Point2 point, double chordTolerance = HitTestChordTolerance)
    {
        ArgumentNullException.ThrowIfNull(polyline);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(chordTolerance, 0.0);

        var inside = false;
        var hasFirst = false;
        Point2 first = default;
        Point2 previous = default;

        for (var i = 0; i < polyline.Count; i++)
        {
            foreach (var current in Flatten(polyline[i], chordTolerance))
            {
                if (!hasFirst)
                {
                    first = current;
                    previous = current;
                    hasFirst = true;
                    continue;
                }

                if (Crosses(previous, current, point))
                {
                    inside = !inside;
                }

                previous = current;
            }
        }

        // Zatvaranje putanje. Kod već zatvorene polilinije je ovo segment nulte duljine i ne mijenja ništa.
        if (hasFirst && Crosses(previous, first, point))
        {
            inside = !inside;
        }

        return inside;
    }

    /// <summary>
    /// Točke segmenta. Luk se razbija na tetive unutar tolerancije; ravni segment daje svoja dva kraja.
    /// Nepoznata vrsta segmenta pada na krajeve — konzervativno, i bolje od izostavljanja.
    /// </summary>
    private static IReadOnlyList<Point2> Flatten(ISegment segment, double chordTolerance)
        => segment is ArcSeg arc
            ? Tessellation.TessellateArc(arc, chordTolerance)
            : [segment.StartPoint, segment.EndPoint];

    /// <summary>
    /// Presijeca li vodoravna zraka iz <paramref name="point"/> udesno dužinu <paramref name="a"/>–<paramref name="b"/>.
    ///
    /// Usporedba <c>(a.Y &gt; y) != (b.Y &gt; y)</c> je namjerno asimetrična: vrh koji točno leži na visini
    /// zrake broji se jednom, a ne dvaput, pa poligon ostaje konzistentan i kad zraka prolazi kroz vrh.
    /// </summary>
    private static bool Crosses(Point2 a, Point2 b, Point2 point)
    {
        if ((a.Y > point.Y) == (b.Y > point.Y))
        {
            return false;
        }

        var t = (point.Y - a.Y) / (b.Y - a.Y);
        return point.X < a.X + (t * (b.X - a.X));
    }
}
