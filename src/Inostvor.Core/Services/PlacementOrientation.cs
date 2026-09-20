using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// A2.1: ROTACIJA I ZRCALJENJE POSTAVLJENOG KOMADA — „na mjestu", kako operater očekuje.
///
/// <para><b>Model se NE mijenja.</b> Pivot je i dalje ishodište dijela (<c>Placement.Position</c> je mjesto
/// kamo to ishodište pada na lim), a <see cref="PlacementTransform"/> ostaje netaknut. Ovdje se mijenja samo
/// ono što NAREDBA radi oko tog pivota.</para>
///
/// <para><b>Zašto kompenzacija uopće treba.</b> DXF ne mora imati geometriju oko svog (0,0) — to je poznati
/// nalaz iz <c>PlaceOnOpenSheet</c> („geometrija dijela NE počinje nužno u (0,0)"). Komad čija geometrija leži
/// 300 mm od ishodišta pri golom <c>RotationDegrees += 90</c> opiše luk polumjera 300 mm i odleti s lima.
/// Operater bi vidio da mu komad nestaje, a ništa mu ne bi reklo zašto.</para>
///
/// <para><b>Postupak.</b> Izmjeri svježi gabarit → promijeni orijentaciju → izmjeri ponovno → pomakni
/// <c>Position</c> za razliku SREDIŠTA. Rezultat: geometrija je stvarno zakrenuta oko svog pivota, a na ekranu
/// stoji na istom mjestu.</para>
///
/// <para><b>Središte gabarita NIJE novi pivot.</b> Ono je referentna točka jedne UI naredbe i nigdje se ne
/// sprema. Da postane pivot, razišlo bi se s <see cref="PlacementTransform"/> i imali bismo dvije istine o
/// istoj rotaciji.</para>
/// </summary>
public static class PlacementOrientation
{
    /// <summary>
    /// Gabarit komada NA LIMU iz stvarne geometrije — ista transformacija kojom se i crta.
    ///
    /// <c>null</c> kad dio nema nijedan segment: tada se nema što izmjeriti ni kompenzirati.
    /// </summary>
    public static Aabb? Bounds(Placement placement, IReadOnlyList<Contour> contours)
    {
        ArgumentNullException.ThrowIfNull(placement);
        ArgumentNullException.ThrowIfNull(contours);

        var transform = new PlacementTransform(placement);
        Aabb? bounds = null;

        foreach (var contour in contours)
        {
            for (var i = 0; i < contour.Polyline.Count; i++)
            {
                var segment = transform.Apply(contour.Polyline[i]).Bounds;
                bounds = bounds is null ? segment : bounds.Value.Union(segment);
            }
        }

        return bounds;
    }

    /// <summary>
    /// Zakreni komad za <paramref name="deltaDegrees"/>, zadržavajući središte gabarita na mjestu.
    /// </summary>
    public static Placement Rotate(Placement placement, IReadOnlyList<Contour> contours, double deltaDegrees)
    {
        ArgumentNullException.ThrowIfNull(placement);

        return KeepingCenter(
            placement,
            contours,
            placement with { RotationDegrees = Normalize(placement.RotationDegrees + deltaDegrees) });
    }

    /// <summary>
    /// Uključi/isključi zrcaljenje oko zadane osi, zadržavajući središte gabarita na mjestu.
    ///
    /// <para>TOGGLE PREMA <c>None</c>: ista os drugi put vraća na nezrcaljeno, a druga os jednostavno preuzima.
    /// <see cref="MirrorMode"/> nema stanje „oboje" i ne treba ga — zrcaljenje po obje osi geometrijski je
    /// jednako rotaciji od 180°, koja je zasebna naredba.</para>
    /// </summary>
    /// <param name="axis">
    /// <see cref="MirrorMode.Horizontal"/> ili <see cref="MirrorMode.Vertical"/>. <see cref="MirrorMode.None"/>
    /// znači „ukloni zrcaljenje".
    /// </param>
    public static Placement ToggleMirror(Placement placement, IReadOnlyList<Contour> contours, MirrorMode axis)
    {
        ArgumentNullException.ThrowIfNull(placement);

        var next = placement.Mirror == axis ? MirrorMode.None : axis;
        return KeepingCenter(placement, contours, placement with { Mirror = next });
    }

    /// <summary>
    /// Pomakni <paramref name="changed"/> tako da mu središte gabarita padne ondje gdje je bilo prije promjene.
    ///
    /// Bez geometrije (jedna od dviju mjera je <c>null</c>) nema se što kompenzirati — promjena se vraća takva
    /// kakva jest, bez izmišljenog pomaka.
    /// </summary>
    private static Placement KeepingCenter(
        Placement original, IReadOnlyList<Contour> contours, Placement changed)
    {
        if (Bounds(original, contours) is not { } before || Bounds(changed, contours) is not { } after)
        {
            return changed;
        }

        var dx = before.Center.X - after.Center.X;
        var dy = before.Center.Y - after.Center.Y;

        return changed with
        {
            Position = new Point2(changed.Position.X + dx, changed.Position.Y + dy),

            // Gabarit se ionako preračunava pri obnovi rasporeda, ali zapis se ostavlja točnim — da nitko tko
            // ga usput pročita ne dobije stanje od prije promjene.
            BoundingBox = new Aabb(after.MinX + dx, after.MinY + dy, after.MaxX + dx, after.MaxY + dy),
        };
    }

    /// <summary>Kut u [0, 360) — isti obrazac koji Single Part već koristi za svoju rotaciju.</summary>
    private static double Normalize(double degrees) => ((degrees % 360.0) + 360.0) % 360.0;
}
