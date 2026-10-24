using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel;
using Inostvor.Kernel.Intersections;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels;

/// <summary>
/// Grafički odabir KONTURA jednog dijela (Single Part; arhitektonski spremno i za Job/Nesting). Čisto stanje bez
/// WinUI-ja: skup odabranih Id-ova + prolazni okvir (Window/Crossing). Radi nad konturama u ISTIM svjetskim
/// koordinatama u kojima se crtaju (host ih predaje već postavljene kroz <c>PlacementTransform</c>), pa nema
/// inverzne transformacije ni ovisnosti o pikselima — mjerilo ulazi samo za pretvorbu tolerancija iz piksela u mm.
///
/// <para><b>Odabir NE mijenja dokument</b>: nema Edit-a, reobrade ni Undo koraka. Izostavljanje radi pozivatelj
/// (panel) preko postojećeg <c>PartItemViewModel.ExcludeContours/IncludeContours</c>.</para>
///
/// <para>Odabrati se mogu samo RUPE i OTVORENE konture. Vanjski obris (i otok unutar rupe, koji je također Outer)
/// nikad — izostaviti obris znači ne izrezati dio.</para>
/// </summary>
public sealed class ContourSelection
{
    /// <summary>Tolerancija pogađanja linije konture [px] — preračunava se u mm po trenutnom mjerilu.</summary>
    public const double PickTolerancePixels = 6.0;

    /// <summary>Pomak ispod ovog praga [px] je još uvijek KLIK, ne okvir (isto pravilo kao Nesting).</summary>
    public const double BandThresholdPixels = 4.0;

    /// <summary>„Ista veličina" kružnih rupa: razlika polumjera ≤ ovoj vrijednosti [mm].</summary>
    public const double SameRadiusToleranceMm = 0.01;

    private readonly HashSet<int> _selected = [];
    private IReadOnlyList<Contour> _contours = [];

    private Point2 _pressWorld;
    private double _pressScale = 1.0;
    private bool _pressCtrl;
    private bool _pressed;
    private SelectionBandState? _band;

    /// <summary>Promjena odabira ili okvira — prikaz se osvježava (bez reobrade).</summary>
    public event EventHandler? Changed;

    /// <summary>Odabrani Id-ovi kontura.</summary>
    public IReadOnlyCollection<int> SelectedIds => _selected;

    public int Count => _selected.Count;

    /// <summary>Okvir dok se razvlači; <c>null</c> izvan geste.</summary>
    public SelectionBandState? Band => _band;

    public bool IsSelected(int contourId) => _selected.Contains(contourId);

    /// <summary>Smije li se kontura uopće odabrati (rupa ili otvorena; nikad vanjski obris).</summary>
    public static bool IsSelectable(Contour contour)
    {
        ArgumentNullException.ThrowIfNull(contour);
        return contour.Kind is ContourKind.Hole or ContourKind.Open;
    }

    /// <summary>
    /// Nove konture prikaza (nakon reobrade, Undo/Redo). Odabir zadržava SAMO Id-ove koji i dalje postoje i
    /// smiju se odabrati.
    /// </summary>
    public void SetContours(IReadOnlyList<Contour> contours)
    {
        ArgumentNullException.ThrowIfNull(contours);
        _contours = contours;

        var valid = contours.Where(IsSelectable).Select(c => c.Id).ToHashSet();
        if (_selected.RemoveWhere(id => !valid.Contains(id)) > 0)
        {
            Raise();
        }
    }

    /// <summary>Poništi odabir (i prekini okvir).</summary>
    public void Clear()
    {
        _pressed = false;
        var changed = _selected.Count > 0 || _band is not null;
        _selected.Clear();
        _band = null;
        if (changed)
        {
            Raise();
        }
    }

    // ---- Pogađanje ---------------------------------------------------------------------------------------

    /// <summary>
    /// Kontura pod točkom: najprije ona čija je LINIJA unutar tolerancije (najbliža), inače NAJMANJA zatvorena rupa
    /// koja sadrži točku (ugniježđene se ne biraju skupno). <c>null</c> = ništa odabirljivo.
    /// </summary>
    public int? HitTest(Point2 world, double toleranceMm)
    {
        Contour? nearest = null;
        var best = double.MaxValue;
        foreach (var contour in _contours)
        {
            if (!IsSelectable(contour) || !contour.Bounds.Contains(world, toleranceMm))
            {
                continue;
            }

            var d = DistanceTo(contour, world);
            if (d <= toleranceMm && d < best)
            {
                best = d;
                nearest = contour;
            }
        }

        if (nearest is not null)
        {
            return nearest.Id;
        }

        Contour? smallest = null;
        var smallestArea = double.MaxValue;
        foreach (var contour in _contours)
        {
            if (contour.Kind != ContourKind.Hole || !contour.Bounds.Contains(world))
            {
                continue;
            }

            var area = contour.Bounds.Width * contour.Bounds.Height;
            if (area < smallestArea && PointInPolygon.Contains(contour.Polyline, world))
            {
                smallestArea = area;
                smallest = contour;
            }
        }

        return smallest?.Id;
    }

    /// <summary>
    /// CAD pravilo okvira nad STVARNOM geometrijom. Window: kontura je cijela unutra (za osni okvir to je točno
    /// „gabarit unutra"). Crossing: Window ILI neki segment okvir presijeca/dodiruje.
    /// </summary>
    public IReadOnlyList<int> FindInBand(Aabb band, bool crossing)
    {
        var hits = new List<int>();
        foreach (var contour in _contours)
        {
            if (!IsSelectable(contour))
            {
                continue;
            }

            if (band.Contains(contour.Bounds) || (crossing && Touches(contour, band)))
            {
                hits.Add(contour.Id);
            }
        }

        return hits;
    }

    // ---- Geste -------------------------------------------------------------------------------------------

    /// <summary>Pritisak lijeve tipke. <paramref name="scale"/> = piksela po mm (kamera).</summary>
    public void Press(Point2 world, bool ctrl, double scale)
    {
        _pressWorld = world;
        _pressScale = scale > 0.0 && double.IsFinite(scale) ? scale : 1.0;
        _pressCtrl = ctrl;
        _pressed = true;
        _band = null;
    }

    /// <summary>Pomak: iznad praga razvlači okvir; smjer po UKUPNOM pomaku (ulijevo = Crossing).</summary>
    public void Move(Point2 world)
    {
        if (!_pressed)
        {
            return;
        }

        var dx = world.X - _pressWorld.X;
        var dy = world.Y - _pressWorld.Y;
        var threshold = BandThresholdPixels / _pressScale;
        if (_band is null && (dx * dx) + (dy * dy) < threshold * threshold)
        {
            return; // još uvijek klik
        }

        _band = new SelectionBandState(Aabb.FromCorners(_pressWorld, world), IsCrossing: dx < 0.0);
        Raise();
    }

    /// <summary>Otpuštanje: okvir ili klik. Obično zamjenjuje odabir, Ctrl prebacuje (dodaje / uklanja).</summary>
    public void Release(Point2 world)
    {
        if (!_pressed)
        {
            return;
        }

        Move(world);
        _pressed = false;

        if (_band is { } band)
        {
            _band = null;
            Apply(FindInBand(band.Bounds, band.IsCrossing), _pressCtrl);
            Raise();
            return;
        }

        var hit = HitTest(_pressWorld, PickTolerancePixels / _pressScale);
        if (hit is { } id)
        {
            Apply([id], _pressCtrl);
        }
        else if (!_pressCtrl)
        {
            _selected.Clear(); // klik u prazno poništava; Ctrl+klik u prazno ne dira odabir
        }

        Raise();
    }

    /// <summary>
    /// Desni klik: neodabrana kontura → postaje JEDINI odabir; odabrana → odabir ostaje; prazno → odabir ostaje.
    /// Vraća otvara li se izbornik (ima li nakon toga ičega odabranog).
    /// </summary>
    public bool PrepareContextMenu(Point2 world, double scale)
    {
        var s = scale > 0.0 && double.IsFinite(scale) ? scale : 1.0;
        if (HitTest(world, PickTolerancePixels / s) is { } id && !_selected.Contains(id))
        {
            _selected.Clear();
            _selected.Add(id);
            Raise();
        }

        return _selected.Count > 0;
    }

    // ---- Iste kružne rupe ----------------------------------------------------------------------------------

    /// <summary>Ima li u odabiru barem jedna KRUŽNA rupa (preduvjet za „iste veličine").</summary>
    public bool HasSelectedCircularHole
        => _contours.Any(c => _selected.Contains(c.Id) && CircleRadius(c) is not null);

    /// <summary>
    /// Zamijeni odabir svim kružnim rupama čiji je polumjer unutar ±<see cref="SameRadiusToleranceMm"/> od
    /// polumjera neke odabrane kružne rupe. Nekružne konture se ne grupiraju.
    /// </summary>
    public void SelectSameSizeCircularHoles()
    {
        var radii = _contours
            .Where(c => _selected.Contains(c.Id))
            .Select(CircleRadius)
            .OfType<double>()
            .ToList();
        if (radii.Count == 0)
        {
            return;
        }

        _selected.Clear();
        foreach (var contour in _contours)
        {
            if (CircleRadius(contour) is { } r && radii.Exists(x => Math.Abs(x - r) <= SameRadiusToleranceMm))
            {
                _selected.Add(contour.Id);
            }
        }

        Raise();
    }

    /// <summary>
    /// Polumjer ako je kontura KRUŽNA RUPA (isto pravilo kao <c>Cam.Rules.ContourClass</c>: svi segmenti lukovi
    /// istog središta i polumjera), inače <c>null</c>.
    /// </summary>
    public static double? CircleRadius(Contour contour)
    {
        ArgumentNullException.ThrowIfNull(contour);
        if (contour.Kind != ContourKind.Hole || contour.Polyline.Count == 0 || contour.Polyline[0] is not ArcSeg first)
        {
            return null;
        }

        foreach (var segment in contour.Polyline)
        {
            if (segment is not ArcSeg arc
                || !arc.Center.AlmostEquals(first.Center, Tolerance.Geometric)
                || Math.Abs(arc.Radius - first.Radius) > Tolerance.Geometric)
            {
                return null;
            }
        }

        return first.Radius;
    }

    // ---- Pomoćno ---------------------------------------------------------------------------------------

    private void Apply(IReadOnlyList<int> ids, bool toggle)
    {
        if (!toggle)
        {
            _selected.Clear();
            foreach (var id in ids)
            {
                _selected.Add(id);
            }

            return;
        }

        foreach (var id in ids)
        {
            if (!_selected.Remove(id))
            {
                _selected.Add(id);
            }
        }
    }

    private static double DistanceTo(Contour contour, Point2 point)
    {
        var best = double.MaxValue;
        foreach (var segment in contour.Polyline)
        {
            best = Math.Min(best, point.DistanceTo(segment.ClosestPoint(point)));
        }

        return best;
    }

    internal static bool Touches(Contour contour, Aabb band)
    {
        if (!contour.Bounds.Intersects(band))
        {
            return false;
        }

        Span<Point2> buffer = stackalloc Point2[2];
        var a = new Point2(band.MinX, band.MinY);
        var b = new Point2(band.MaxX, band.MinY);
        var c = new Point2(band.MaxX, band.MaxY);
        var d = new Point2(band.MinX, band.MaxY);
        // Okvir može biti „plosnat" (povučen samo vodoravno) — degenerirani brid se preskače (LineSeg ga ne prima).
        var edges = new List<LineSeg>(4);
        foreach (var (p, q) in new[] { (a, b), (b, c), (c, d), (d, a) })
        {
            if (p.DistanceTo(q) >= Tolerance.Geometric)
            {
                edges.Add(new LineSeg(p, q));
            }
        }

        foreach (var segment in contour.Polyline)
        {
            if (!segment.Bounds.Intersects(band))
            {
                continue;
            }

            if (band.Contains(segment.StartPoint) || band.Contains(segment.EndPoint))
            {
                return true;
            }

            foreach (var edge in edges)
            {
                if (SegmentIntersection.Intersect(segment, edge, buffer) > 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private void Raise() => Changed?.Invoke(this, EventArgs.Empty);
}
