using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// 9 standardnih pozicija nul-točke na OKVIRU dijela (ADR-021/035), kako se okvir vidi na zaslonu
/// (uključujući rotaciju). „Gore" = veći Y (Y+ prema gore, CAD konvencija).
/// </summary>
public enum OriginAnchor
{
    TopLeft = 0,
    TopCenter = 1,
    TopRight = 2,
    MiddleLeft = 3,
    Center = 4,
    MiddleRight = 5,
    BottomLeft = 6,
    BottomCenter = 7,
    BottomRight = 8,
}

/// <summary>
/// ADR-035 (2·C-3b1d): računa novi <c>OriginOffset</c> (u SOURCE frameu dijela) iz odabira nul-točke na
/// ROTIRANOM okviru (kako operater vidi dio na zaslonu). Nul-točka je pivot rotacije, a <c>OriginOffset</c>
/// se primjenjuje PRIJE rotacije, pa se odabrano sidro rotiranog okvira vraća u source frame množenjem s
/// R(−θ). Čista geometrija, bez stanja — jedan izvor istine za oba ulaza (9 sidara i ručne koordinate).
///
/// <para>Ključna jednadžba: <c>OriginOffset_new = OriginOffset_current + R(−θ) · A</c>, gdje je A točka u
/// rotiranom frameu (sidro okvira ili ručni pomak). Pri θ=0 to je klasični „kut = min, središte = centar".</para>
/// </summary>
public static class OriginAnchorService
{
    /// <summary>
    /// Novi <c>OriginOffset</c> tako da ODABRANO sidro rotiranog okvira postane nul-točka.
    /// </summary>
    /// <param name="currentOrigin">Trenutni <c>Part.OriginOffset</c> (source frame).</param>
    /// <param name="rotatedBounds">TIJESNI AABB VEĆ rotirane geometrije (isti okvir koji se crta na zaslonu). Pozivatelj
    /// ga računa iz stvarnih kontura — NE iz AABB-rotiranog-AABB-a (pretjerano za kutove ≠ ±90).</param>
    /// <param name="rotationDegrees">Rotacija prikaza (Part.RotationDegrees).</param>
    /// <param name="anchor">Odabrana od 9 pozicija.</param>
    public static Point2 FromAnchor(Point2 currentOrigin, Aabb rotatedBounds, double rotationDegrees, OriginAnchor anchor)
    {
        var a = AnchorPoint(rotatedBounds, anchor);              // sidro na TIJESNOM rotiranom okviru (kako se vidi)
        return Add(currentOrigin, Unrotate(a, rotationDegrees)); // vrati u source frame preko R(−θ)
    }

    /// <summary>
    /// Novi <c>OriginOffset</c> za ručni pomak (dx, dy) u PRIKAZANOM (rotiranom) frameu, u odnosu na
    /// TRENUTNU nul-točku (poseban slučaj: „Unesi koordinate").
    /// </summary>
    public static Point2 FromDelta(Point2 currentOrigin, double rotationDegrees, double dx, double dy)
        => Add(currentOrigin, Unrotate(new Point2(dx, dy), rotationDegrees));

    /// <summary>
    /// Sidro na okviru: kut, sredina brida ili središte. Čista funkcija nad <see cref="Aabb"/>, bez ikakve
    /// rotacije.
    ///
    /// C: koristi je i nul-točka LIMA — ondje je okvir sam lim, koji se ne rotira, pa je ovo jedino što joj
    /// od ovog servisa treba (<c>FromAnchor</c>/<c>FromDelta</c> nose <c>R(−θ)</c> za rotirani dio i limu ne
    /// trebaju).
    /// </summary>
    public static Point2 AnchorPoint(Aabb b, OriginAnchor anchor)
    {
        var x = anchor switch
        {
            OriginAnchor.TopLeft or OriginAnchor.MiddleLeft or OriginAnchor.BottomLeft => b.MinX,
            OriginAnchor.TopRight or OriginAnchor.MiddleRight or OriginAnchor.BottomRight => b.MaxX,
            _ => (b.MinX + b.MaxX) / 2.0,
        };
        var y = anchor switch
        {
            OriginAnchor.TopLeft or OriginAnchor.TopCenter or OriginAnchor.TopRight => b.MaxY, // „gore" = MaxY
            OriginAnchor.BottomLeft or OriginAnchor.BottomCenter or OriginAnchor.BottomRight => b.MinY,
            _ => (b.MinY + b.MaxY) / 2.0,
        };
        return new Point2(x, y);
    }

    // R(−θ)·p — vraća točku iz rotiranog frame-a u source frame. [cos, sin; −sin, cos]
    private static Point2 Unrotate(Point2 p, double degrees)
    {
        var t = degrees * Math.PI / 180.0;
        var cos = Math.Cos(t);
        var sin = Math.Sin(t);
        return new Point2((p.X * cos) + (p.Y * sin), (-p.X * sin) + (p.Y * cos));
    }

    private static Point2 Add(Point2 a, Point2 b) => new(a.X + b.X, a.Y + b.Y);
}
