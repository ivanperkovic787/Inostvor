using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// N5.3: smještaj JEDNOG ručno dodanog komada na lim — pomoćnik, NE nester (`N5-DEFINICIJE.md` §0.1).
///
/// <para><b>Politika je gabaritna (AABB)</b>, namjerno različita od <c>HasCollision</c> (stvarni metal, H3):
/// smještaj traži konzervativan prazan pravokutnik. Komad je uvijek pod 0°; rupe i udubine se ne koriste;
/// praznine ispod se ne popunjavaju.</para>
///
/// <para><b>Algoritam</b> (N5.3b):</para>
/// <list type="number">
///   <item>prazan lim → kut korisne plohe;</item>
///   <item><b>geometrijsko sidro reda</b>: prepreka s najvećim <c>MinY</c>, kod izjednačenja s najvećim
///     <c>MaxX</c> — NE ovisi o redoslijedu liste (koja nosi redoslijed rezanja). Kandidat: desno od sidra,
///     u njegovom redu;</item>
///   <item>dok kandidat nije valjan, a stane u širinu: pomak udesno preko svih prepreka s kojima je u sukobu
///     (x strogo raste, pa petlja završava);</item>
///   <item>red je pun → <b>novi red iznad svega postavljenog</b>, na lijevom rubu korisne plohe;</item>
///   <item>ni novi red ne stane → vraća se ipak taj kandidat: komad se postavlja i označava (dogovor
///     „označiti, ne braniti").</item>
/// </list>
///
/// <para><b>Prelijevanje</b> (N5.3e): kad sidro već viri iznad gornjeg ruba korisne plohe, red sidra je zona
/// prelijevanja — kandidat se provjerava samo po širini i donjem rubu, ne po gornjem. Komadi koji ne stanu na lim
/// tada se slažu u redove širine lima (iznad lima), a ne u jedan stupac. To nikad ne žrtvuje mjesto na limu:
/// novi red bi ionako bio iznad sidra, dakle i on izvan plohe.</para>
///
/// <para><b>Valjan kandidat</b>: okvir leži u korisnoj plohi, a sa svakom preprekom je razmaknut barem
/// <c>spacing</c> na BAREM JEDNOJ osi (razmak točno <c>spacing</c> je dopušten). Tolerancija
/// <see cref="Tolerance.Geometric"/>.</para>
/// </summary>
public static class ManualPlacement
{
    private const double Eps = Tolerance.Geometric;

    /// <summary>
    /// Donji lijevi kut okvira novog komada (širine <paramref name="width"/>, visine <paramref name="height"/>).
    /// </summary>
    /// <param name="usable">Korisna ploha: lim umanjen za marginu od ruba.</param>
    /// <param name="obstacles">Okviri postojećih komada na limu (stvarni, iz geometrije).</param>
    /// <param name="spacing">Najmanji razmak među komadima. [mm] Negativan se tretira kao 0.</param>
    public static Point2 NextFreeCorner(Aabb usable, IReadOnlyList<Aabb> obstacles, double width, double height, double spacing)
    {
        ArgumentNullException.ThrowIfNull(obstacles);
        var s = Math.Max(0.0, spacing);

        // 1. Prazan lim.
        if (obstacles.Count == 0)
        {
            return new Point2(usable.MinX, usable.MinY);
        }

        // 2. Geometrijsko sidro reda: najviši red, u njemu najdesniji.
        var anchor = obstacles[0];
        foreach (var o in obstacles)
        {
            if (o.MinY > anchor.MinY + Eps
                || (Math.Abs(o.MinY - anchor.MinY) <= Eps && o.MaxX > anchor.MaxX))
            {
                anchor = o;
            }
        }

        // 3. Desno od sidra, uz pomak preko zauzetog.
        var y = anchor.MinY;
        var x = anchor.MaxX + s;
        var overflow = anchor.MaxY > usable.MaxY + Eps;
        while (x + width <= usable.MaxX + Eps)
        {
            var conflict = false;
            var next = x;
            foreach (var o in obstacles)
            {
                if (Conflicts(x, y, width, height, o, s))
                {
                    conflict = true;
                    next = Math.Max(next, o.MaxX + s);
                }
            }

            if (!conflict)
            {
                if (overflow ? InsideWidth(usable, x, y, width) : Inside(usable, x, y, width, height))
                {
                    return new Point2(x, y);
                }

                break;   // red sidra (unutar lima) ne stane po visini ili je izvan plohe — ide novi red
            }

            x = next;    // sukob znači o.MaxX + s > x + Eps, pa x strogo raste
        }

        // 4. + 5. Novi red iznad svega postavljenog; kad ni on ne stane, vraća se svejedno (komad se označava).
        var top = obstacles.Max(o => o.MaxY) + s;
        return new Point2(usable.MinX, Math.Max(usable.MinY, top));
    }

    /// <summary>Okvir [x, x+w] × [y, y+h] i prepreka NISU razmaknuti barem <paramref name="s"/> ni na jednoj osi.</summary>
    private static bool Conflicts(double x, double y, double w, double h, Aabb o, double s)
    {
        var separated =
            x >= o.MaxX + s - Eps
            || x + w + s <= o.MinX + Eps
            || y >= o.MaxY + s - Eps
            || y + h + s <= o.MinY + Eps;
        return !separated;
    }

    private static bool Inside(Aabb usable, double x, double y, double w, double h)
        => x >= usable.MinX - Eps && y >= usable.MinY - Eps
        && x + w <= usable.MaxX + Eps && y + h <= usable.MaxY + Eps;

    /// <summary>Zona prelijevanja: unutar širine plohe i iznad njezina donjeg ruba; gornji rub se ne provjerava.</summary>
    private static bool InsideWidth(Aabb usable, double x, double y, double w)
        => x >= usable.MinX - Eps && y >= usable.MinY - Eps && x + w <= usable.MaxX + Eps;
}
