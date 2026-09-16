using Inostvor.Core.Model.Project;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// ADR-032: tvornica LAYOUTA za Single Part — degenerirani nesting `{1 lim, 1 placement, 1 part}`. Ostatak
/// pipelinea (Compose → Post) ne zna je li layout nastao ovdje ili budućim NestingLayoutFactory-jem.
///
/// Odluka A: <see cref="SheetStock"/> nije obavezan. Bez njega se koristi VIRTUALNI radni okvir = rotirani
/// bbox + 2×margina (<see cref="NestedSheet.SheetStockId"/> = <see cref="Guid.Empty"/>) — to NIJE zaliha i ne
/// sprema se kao <see cref="SheetStock"/>.
///
/// <para>ADR-035 (2·C-3b1e): <paramref name="rotatedBounds"/> je TIJESNI AABB VEĆ rotirane geometrije (oko
/// ishodišta). Rotacija je odgovornost pozivatelja (transformira konture) — factory NE rotira AABB kutove
/// (to je pretjerano za kutove ≠ ±90 kod nepravokutnih dijelova). <paramref name="rotationDegrees"/> se samo
/// pamti u placementu (za PlacementTransform nizvodno).</para>
/// </summary>
public static class SinglePartLayoutFactory
{
    public static NestingLayout Create(
        Guid partId, Aabb rotatedBounds, double rotationDegrees, double marginMm, SheetStock? sheet)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(marginMm);

        var w = rotatedBounds.Width;
        var h = rotatedBounds.Height;

        Guid stockId;
        double sheetW, sheetH;
        Point2 position;
        Aabb placedBox;
        bool fits;

        if (sheet is not null)
        {
            // STVARNI LIM: pozicija je odluka SMJEŠTAJA (prethodnica nestinga) — dio ide u kut lima na
            // (margina, margina), a nula programa je kut lima. Nalaz 7.4 odluka (A) NAMJERNO ne dira ovaj put:
            // gdje je nula kad postoji više dijelova na limu je zasebna, buduća odluka nesting domene.
            stockId = sheet.Id;
            sheetW = sheet.Width;
            sheetH = sheet.Height;
            position = new Point2(marginMm - rotatedBounds.MinX, marginMm - rotatedBounds.MinY);
            placedBox = new Aabb(marginMm, marginMm, marginMm + w, marginMm + h);
            fits = placedBox.MaxX <= sheetW + Tolerance.Geometric && placedBox.MaxY <= sheetH + Tolerance.Geometric;
        }
        else
        {
            // VIRTUALNI RADNI OKVIR — nalaz 7.4, odluka (A): nula DIJELA je nula PROGRAMA.
            //
            // Prije je ovdje stajalo `position = margina − rotatedBounds.Min`, što je dio „normaliziralo" po
            // njegovom bounding boxu i time PONIŠTILO sve što je PartProcessor.TranslateToOrigin napravio s
            // nul-točkom. Posljedica (dokazana s tri izvoza istog dijela): koordinate G-koda bile su identične
            // bez obzira gdje je operater postavio nulu — mijenjao se samo redoslijed rezanja i mjesto proboda,
            // jer nula utječe na udaljenosti PRIJE nego je placement izbriše.
            //
            // Sada placement ne pomiče ništa: geometrija koja ulazi već je izražena u odnosu na odabranu nulu.
            // Rotacija se time vrti OKO NULE, što je i dokumentirana namjera (OriginAnchorService: „Nul-točka je
            // pivot rotacije"). Negativne koordinate su legitimne — nula u sredini dijela ih nužno proizvodi.
            stockId = Guid.Empty; // virtualni radni okvir (nije zaliha)
            sheetW = w + (2.0 * marginMm);
            sheetH = h + (2.0 * marginMm);
            position = Point2.Origin;
            placedBox = rotatedBounds;

            // Okvir je po konstrukciji dimenzioniran OKO dijela (bbox + 2×margina), pa G4 ovdje ne može pasti.
            // Bez ovoga bi dio s nulom daleko od geometrije lažno javio „ne stane" — a virtualni okvir nije
            // fizičko ograničenje nego prikaz.
            fits = true;
        }

        var sheetId = Guid.NewGuid();
        var placement = new Placement
        {
            PartId = partId,
            SheetId = sheetId,
            Position = position,
            RotationDegrees = rotationDegrees,
            BoundingBox = placedBox,
            Status = fits ? PlacementStatus.Placed : PlacementStatus.Unplaced,
        };

        var utilization = sheetW > 0.0 && sheetH > 0.0 ? Math.Min((w * h) / (sheetW * sheetH), 1.0) : 0.0;

        // N2c, odluka A1: dimenzije se NE kopiraju kad lim dolazi iz zalihe — jedini autoritet je
        // `SheetStock`, a kopija bi bila drugi izvor iste istine koji može zastarjeti. Virtualni radni
        // okvir NEMA zalihu, pa svoje dimenzije nosi sam; to su dva različita slučaja i ovdje su odvojena
        // eksplicitno, bez fallbacka (potrošači razrješavaju kroz `NestedSheetSize.Resolve`).
        var nested = new NestedSheet
        {
            Id = sheetId,
            SheetStockId = stockId,
            Width = sheet is null ? sheetW : 0.0,
            Height = sheet is null ? sheetH : 0.0,
            Placements = [placement],
            Utilization = utilization,
        };

        return new NestingLayout
        {
            Sheets = [nested],
            Unplaced = fits ? [] : [new UnplacedPart { PartId = partId, Quantity = 1 }],
        };
    }

    /// <summary>Je li Single Part stao na lim (G4): jedan placement statusa <see cref="PlacementStatus.Placed"/>.</summary>
    public static bool FitsOnSheet(NestingLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return layout.Sheets.Count == 1
            && layout.Sheets[0].Placements.Count == 1
            && layout.Sheets[0].Placements[0].Status == PlacementStatus.Placed;
    }
}
