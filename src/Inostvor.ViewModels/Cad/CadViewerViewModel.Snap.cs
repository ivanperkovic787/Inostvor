using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// Object snap (OSNAP, F3) i praćenje osnapa (OTRACK, F11) CAD pregledača. SAMO stanje prikaza: ne ulazi u dokument, reviziju,
/// povijest ni spremanje. Snap vrijedi za točke koje alat traži (DIST) i za očitanje koordinata; odabir klikom ostaje na pokazivaču.
/// <para>
/// OTRACK: kad pokazivač stoji na snap točki (END/MID/CEN/QUA/INT) barem <see cref="DwellMilliseconds"/> pa ode, točka se
/// ZAHVAĆA (+); ponovno zadržavanje i odlazak je otpušta. Kroz zahvaćene točke vode vodoravni i okomiti tragovi; pokazivač
/// blizu traga (ili sjecišta dvaju tragova) skače na trag. Esc briše zahvaćene točke.
/// </para>
/// </summary>
public sealed partial class CadViewerViewModel
{
    internal const double SnapAperturePixels = 12;
    internal const double DwellMilliseconds = 250;
    internal const int MaxAcquiredPoints = 7;
    private const double TrackLengthPixels = 200_000;

    private bool _osnapOn = true;
    private bool _otrackOn = true;
    private CadSnapKinds _snapKinds = CadSnapKinds.Endpoint | CadSnapKinds.Midpoint | CadSnapKinds.Center | CadSnapKinds.Intersection;

    private readonly List<Point2> _acquired = [];
    private int _acquiredVersion;
    private Point2? _dwellPoint;
    private DateTimeOffset _dwellSince;
    private readonly List<CadPoint> _parallelDirs = [];
    private CadPoint? _parallelDwell;
    private DateTimeOffset _parallelSince;
    private SnapPick? _lastPick;
    private int _lastOverlayVersion = -1;
    private SceneSnapOverlay? _snapOverlay;

    /// <summary>Izvor vremena za zadržavanje pokazivača (testovi ga zamjenjuju).</summary>
    internal TimeProvider Clock { get; set; } = TimeProvider.System;

    /// <summary>Rezultat razrješavanja točke: efektivna točka, oznaka vrste i počeci tragova (ako je točka na tragu).</summary>
    private sealed record SnapPick(
        Point2 Point, string Kind, CadSnapKinds Geometric, Point2? HorizontalOrigin, Point2? VerticalOrigin, CadSnapGuide? Guide = null);

    /// <summary>OSNAP (F3): uključen = pokazivač se hvata na točke crteža.</summary>
    public bool IsOsnapOn
    {
        get => _osnapOn;
        set
        {
            if (Set(ref _osnapOn, value))
            {
                if (!value)
                {
                    ClearAcquired();
                    UpdateSnapOverlay(null);
                }

            }
        }
    }

    /// <summary>OTRACK (F11): praćenje osnapa — zahvaćene točke i tragovi. Radi samo kad je OSNAP uključen.</summary>
    public bool IsOtrackOn
    {
        get => _otrackOn;
        set
        {
            if (Set(ref _otrackOn, value))
            {
                if (!value)
                {
                    ClearAcquired();
                    UpdateSnapOverlay(null);
                }

            }
        }
    }

    public void ToggleOsnap()
    {
        IsOsnapOn = !_osnapOn;
        Log(_osnapOn ? "<Osnap uključen>" : "<Osnap isključen>");
    }

    public void ToggleOtrack()
    {
        IsOtrackOn = !_otrackOn;
        Log(_otrackOn ? "<Praćenje osnapa uključeno>" : "<Praćenje osnapa isključeno>");
    }

    public bool IsEndSnapOn => IsSnapKindOn(CadSnapKinds.Endpoint);

    public bool IsMidSnapOn => IsSnapKindOn(CadSnapKinds.Midpoint);

    public bool IsCenSnapOn => IsSnapKindOn(CadSnapKinds.Center);

    public bool IsQuaSnapOn => IsSnapKindOn(CadSnapKinds.Quadrant);

    public bool IsIntSnapOn => IsSnapKindOn(CadSnapKinds.Intersection);

    public bool IsPerSnapOn => IsSnapKindOn(CadSnapKinds.Perpendicular);

    public bool IsTanSnapOn => IsSnapKindOn(CadSnapKinds.Tangent);

    public bool IsNeaSnapOn => IsSnapKindOn(CadSnapKinds.Nearest);

    public bool IsExtSnapOn => IsSnapKindOn(CadSnapKinds.Extension);

    public bool IsParSnapOn => IsSnapKindOn(CadSnapKinds.Parallel);

    public bool IsAppSnapOn => IsSnapKindOn(CadSnapKinds.ApparentIntersection);

    /// <summary>Je li vrsta snapa uključena (rade samo uz uključen OSNAP).</summary>
    public bool IsSnapKindOn(CadSnapKinds kind) => (_snapKinds & kind) == kind && kind != CadSnapKinds.None;

    /// <summary>Uključuje/isključuje jednu vrstu snapa (gumbi alatne trake i izbornik Shift+desni klik).</summary>
    public void ToggleSnapKind(CadSnapKinds kind)
    {
        if (kind == CadSnapKinds.None)
        {
            return;
        }

        SetSnapKinds(IsSnapKindOn(kind) ? _snapKinds & ~kind : _snapKinds | kind);
    }

    /// <summary>Uključuje (true) ili isključuje (false) SVE vrste snapa odjednom.</summary>
    public void SetAllSnapKinds(bool on) => SetSnapKinds(on ? CadSnapKinds.All : CadSnapKinds.None);

    private void SetSnapKinds(CadSnapKinds kinds)
    {
        if (_snapKinds == kinds)
        {
            return;
        }

        _snapKinds = kinds;
        _lastPick = null; // marker se računa iznova pri sljedećem pomaku
        Raise(nameof(IsEndSnapOn));
        Raise(nameof(IsMidSnapOn));
        Raise(nameof(IsCenSnapOn));
        Raise(nameof(IsQuaSnapOn));
        Raise(nameof(IsIntSnapOn));
        Raise(nameof(IsPerSnapOn));
        Raise(nameof(IsTanSnapOn));
        Raise(nameof(IsNeaSnapOn));
        Raise(nameof(IsExtSnapOn));
        Raise(nameof(IsParSnapOn));
        Raise(nameof(IsAppSnapOn));
    }

    // ---------------------------------------------------------------- razrješavanje točke

    private double SnapTolerance()
    {
        var scale = Viewport.Camera.Scale;
        return SnapAperturePixels / (scale > 0 && double.IsFinite(scale) ? scale : 1.0);
    }

    /// <summary>Točka nakon snapa i tragova; <c>null</c> kad OSNAP nije uključen ili nema pogotka.</summary>
    private SnapPick? ResolveSnap(Point2 world)
    {
        // Snap vrijedi SAMO dok naredba traži točku (DIST); bez naredbe pokazivač se ne hvata i ništa se ne označava.
        if (!_osnapOn || !_distanceActive || _document is null || !double.IsFinite(world.X) || !double.IsFinite(world.Y))
        {
            return null;
        }

        var tol = SnapTolerance();
        CadPoint? basePoint = _distanceActive && _distanceFirst is { } first ? new CadPoint(first.X, first.Y) : null;
        if (CadSnap.Find(_document, new CadPoint(world.X, world.Y), tol, _snapKinds, basePoint, BuildGuides(basePoint)) is { } hit)
        {
            return new SnapPick(new Point2(hit.Point.X, hit.Point.Y), KindCode(hit.Kind), hit.Kind, null, null, hit.Guide);
        }

        return _otrackOn ? ResolveTrack(world, tol) : null;
    }

    /// <summary>Vodiči: produžeci iz zahvaćenih krajnjih točaka (EXT) i paralele kroz baznu točku (PAR).</summary>
    private List<CadSnapGuide>? BuildGuides(CadPoint? basePoint)
    {
        List<CadSnapGuide>? guides = null;
        if (IsSnapKindOn(CadSnapKinds.Extension) && _document is not null)
        {
            foreach (var a in _acquired)
            {
                (guides ??= []).AddRange(CadSnap.ExtensionGuides(_document, new CadPoint(a.X, a.Y)));
            }
        }

        if (IsSnapKindOn(CadSnapKinds.Parallel) && basePoint is { } bp)
        {
            foreach (var d in _parallelDirs)
            {
                (guides ??= []).Add(new CadSnapGuide(bp, d, false, CadSnapKinds.Parallel));
            }
        }

        return guides;
    }

    private SnapPick? ResolveTrack(Point2 world, double tol)
    {
        Point2? h = null;
        Point2? v = null;
        var bestH = double.PositiveInfinity;
        var bestV = double.PositiveInfinity;
        foreach (var a in _acquired)
        {
            var dy = Math.Abs(world.Y - a.Y);
            if (dy <= tol && dy < bestH)
            {
                bestH = dy;
                h = a;
            }

            var dx = Math.Abs(world.X - a.X);
            if (dx <= tol && dx < bestV)
            {
                bestV = dx;
                v = a;
            }
        }

        if (h is null && v is null)
        {
            return null;
        }

        var x = v?.X ?? world.X;
        var y = h?.Y ?? world.Y;
        return new SnapPick(new Point2(x, y), "TRK", CadSnapKinds.None, h, v);
    }

    private static string KindCode(CadSnapKinds kind) => kind switch
    {
        CadSnapKinds.Endpoint => "END",
        CadSnapKinds.Midpoint => "MID",
        CadSnapKinds.Center => "CEN",
        CadSnapKinds.Quadrant => "QUA",
        CadSnapKinds.Intersection => "INT",
        CadSnapKinds.Perpendicular => "PER",
        CadSnapKinds.Tangent => "TAN",
        CadSnapKinds.Nearest => "NEA",
        CadSnapKinds.Extension => "EXT",
        CadSnapKinds.Parallel => "PAR",
        CadSnapKinds.ApparentIntersection => "APP",
        _ => string.Empty,
    };

    // ---------------------------------------------------------------- zahvaćanje točaka (OTRACK)

    private static bool IsAcquirable(CadSnapKinds kind)
        => kind is CadSnapKinds.Endpoint or CadSnapKinds.Midpoint or CadSnapKinds.Center or CadSnapKinds.Quadrant or CadSnapKinds.Intersection;

    private void UpdateAcquisition(SnapPick? pick, Point2? world)
    {
        UpdateParallelAcquisition(world);
        Point2? current = _otrackOn && pick is { } p && IsAcquirable(p.Geometric) ? p.Point : null;

        if (_dwellPoint is { } previous && (current is null || !SamePoint(previous, current.Value)))
        {
            if ((Clock.GetUtcNow() - _dwellSince).TotalMilliseconds >= DwellMilliseconds)
            {
                ToggleAcquired(previous);
            }

            _dwellPoint = null;
        }

        if (current is { } c && _dwellPoint is null)
        {
            _dwellPoint = c;
            _dwellSince = Clock.GetUtcNow();
        }
    }

    /// <summary>PAR: zadržavanje na ravnoj dužini (uz baznu točku) zahvaća njezin smjer; ponovno zadržavanje ga otpušta.</summary>
    private void UpdateParallelAcquisition(Point2? world)
    {
        CadPoint? now = null;
        if (_osnapOn && IsSnapKindOn(CadSnapKinds.Parallel) && _distanceActive && _distanceFirst is not null
            && world is { } w && _document is not null && double.IsFinite(w.X) && double.IsFinite(w.Y))
        {
            now = CadSnap.LineDirectionAt(_document, new CadPoint(w.X, w.Y), SnapTolerance());
        }

        if (_parallelDwell is { } previous && (now is null || !SameDirection(previous, now.Value)))
        {
            if ((Clock.GetUtcNow() - _parallelSince).TotalMilliseconds >= DwellMilliseconds)
            {
                var index = _parallelDirs.FindIndex(d => SameDirection(d, previous));
                if (index >= 0)
                {
                    _parallelDirs.RemoveAt(index);
                }
                else
                {
                    if (_parallelDirs.Count >= 3)
                    {
                        _parallelDirs.RemoveAt(0);
                    }

                    _parallelDirs.Add(previous);
                }

                _acquiredVersion++;
            }

            _parallelDwell = null;
        }

        if (now is { } c && _parallelDwell is null)
        {
            _parallelDwell = c;
            _parallelSince = Clock.GetUtcNow();
        }
    }

    private static bool SameDirection(CadPoint a, CadPoint b) => Math.Abs((a.X * b.Y) - (a.Y * b.X)) <= 1e-9;

    private static bool SamePoint(Point2 a, Point2 b) => Math.Abs(a.X - b.X) <= 1e-9 && Math.Abs(a.Y - b.Y) <= 1e-9;

    private void ToggleAcquired(Point2 point)
    {
        var index = _acquired.FindIndex(a => SamePoint(a, point));
        if (index >= 0)
        {
            _acquired.RemoveAt(index);
        }
        else
        {
            if (_acquired.Count >= MaxAcquiredPoints)
            {
                _acquired.RemoveAt(0);
            }

            _acquired.Add(point);
        }

        _acquiredVersion++;
    }

    private void ClearAcquired()
    {
        if (_acquired.Count > 0 || _parallelDirs.Count > 0)
        {
            _acquired.Clear();
            _parallelDirs.Clear();
            _acquiredVersion++;
        }

        _dwellPoint = null;
        _parallelDwell = null;
        UpdateSnapOverlay(null);
    }

    /// <summary>Briše snap stanje BEZ ponovnog crtanja scene; vraća je li bio prikazan pokazivač (pozivatelj tada crta scenu).</summary>
    private bool ResetSnapState()
    {
        var had = _snapOverlay is not null;
        _acquired.Clear();
        _parallelDirs.Clear();
        _acquiredVersion++;
        _dwellPoint = null;
        _parallelDwell = null;
        _lastPick = null;
        _snapOverlay = null;
        return had;
    }

    // ---------------------------------------------------------------- prikaz (marker, tragovi, zahvaćene točke)

    private void UpdateSnapOverlay(SnapPick? pick)
    {
        if (pick == _lastPick && _acquiredVersion == _lastOverlayVersion)
        {
            return;
        }

        _lastPick = pick;
        _lastOverlayVersion = _acquiredVersion;

        SceneSnapOverlay? overlay = null;
        if (pick is not null || _acquired.Count > 0 || _parallelDirs.Count > 0)
        {
            var scale = Viewport.Camera.Scale;
            var length = TrackLengthPixels / (scale > 0 && double.IsFinite(scale) ? scale : 1.0);
            var tracks = new List<SceneTrackLine>(2);
            if (pick?.HorizontalOrigin is { } ho)
            {
                tracks.Add(new SceneTrackLine(new Point2(ho.X - length, ho.Y), new Point2(ho.X + length, ho.Y)));
            }

            if (pick?.VerticalOrigin is { } vo)
            {
                tracks.Add(new SceneTrackLine(new Point2(vo.X, vo.Y - length), new Point2(vo.X, vo.Y + length)));
            }

            if (pick?.Guide is { } g)
            {
                var tail = g.Ray ? 0 : -length;
                tracks.Add(new SceneTrackLine(
                    new Point2(g.Origin.X + (tail * g.Direction.X), g.Origin.Y + (tail * g.Direction.Y)),
                    new Point2(g.Origin.X + (length * g.Direction.X), g.Origin.Y + (length * g.Direction.Y))));
            }

            overlay = new SceneSnapOverlay(pick?.Point, pick?.Kind ?? string.Empty, [.. _acquired], tracks);
        }

        if (overlay is null && _snapOverlay is null)
        {
            return;
        }

        _snapOverlay = overlay;
        PushScene(keepView: true);
    }

    /// <summary>Jedna točka ulaska za pokazivač: snap + zahvaćanje + prikaz. Vraća efektivnu točku (snapana ili izvornu).</summary>
    private Point2? ApplySnapToHover(Point2? world)
    {
        var pick = world is { } w ? ResolveSnap(w) : null;
        UpdateAcquisition(pick, world);
        UpdateSnapOverlay(pick);
        return pick?.Point ?? world;
    }

    /// <summary>Točka za alat (DIST): snapana kad je OSNAP uključen i pogodak postoji, inače izvorna.</summary>
    private Point2 SnapForTool(Point2 world) => ResolveSnap(world)?.Point ?? world;
}
