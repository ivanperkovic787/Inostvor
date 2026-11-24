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
        Point2 Point, string Kind, CadSnapKinds Geometric, Point2? HorizontalOrigin, Point2? VerticalOrigin, CadSnapGuide? Guide = null, int EntityId = 0);

    /// <summary>OSNAP (F3): uključen = pokazivač se hvata na točke crteža.</summary>
    public bool IsOsnapOn
    {
        get => _osnapOn;
        set
        {
            var before = CurrentViewSettings;
            if (Set(ref _osnapOn, value))
            {
                if (!value)
                {
                    ClearAcquired();
                    UpdateSnapOverlay(null);
                }

                RefreshHover(); // F3 usred naredbe djeluje odmah: marker i pregled se računaju za zadnji položaj pokazivača
                RecordViewSettings(value ? "Osnap uključen" : "Osnap isključen", before);
            }
        }
    }

    private bool _propertiesVisible = true;

    /// <summary>Prozor Svojstva (Properties) je prikazan. Zatvara se X-om, naredbom ili izbornikom; vraća ikonom, naredbom PROPERTIES ili izbornikom Izmjena.</summary>
    public bool IsPropertiesVisible
    {
        get => _propertiesVisible;
        set => Set(ref _propertiesVisible, value);
    }

    /// <summary>PROPERTIES: prikazuje prozor Svojstva.</summary>
    public void ShowProperties()
    {
        IsPropertiesVisible = true;
        Log("Naredba: PROPERTIES");
    }

    /// <summary>Zatvara prozor Svojstva (X na rubu).</summary>
    public void HideProperties() => IsPropertiesVisible = false;

    // ---------------------------------------------------------------- postavke u povijesti (Undo/Redo)

    private int _settingsSuppress;

    private CadViewSettings CurrentViewSettings
        => new(_osnapOn, _otrackOn, _orthoOn, _gridOn, _lwtOn, _snapKinds, _snapGridOn, _polarOn, _snapX, _snapY, _snapAngle, _gridStep, _polarIncrement,
            _polarSnapType, _snapBasePoint.X, _snapBasePoint.Y, _polarAdditional.ToArray());

    /// <summary>
    /// Promjena postavke crtanja postaje korak Undo/Redo-a (ne mijenja „izmijenjeno“). Usred naredbe se ne bilježi da ne prekine
    /// grupiranje koraka naredbe; tada promjena vrijedi, ali je nema u povijesti.
    /// </summary>
    private void RecordViewSettings(string description, CadViewSettings before)
    {
        if (_settingsSuppress > 0 || _document is null || _tool is not null)
        {
            return;
        }

        _document.RecordViewSettings(before, CurrentViewSettings, description);
        Raise(nameof(CanUndo));
        Raise(nameof(CanRedo));
    }

    /// <summary>Postavlja vrste snapa pri otvaranju/prebacivanju kartice: bez koraka u povijesti.</summary>
    private void SetSnapKindsSilently(CadSnapKinds kinds)
    {
        _settingsSuppress++;
        try
        {
            SetSnapKinds(kinds);
        }
        finally
        {
            _settingsSuppress--;
        }
    }

    /// <summary>Vraća postavke iz poništenog/ponovljenog koraka (bez novog koraka u povijesti).</summary>
    private void ApplyViewSettings(CadViewSettings settings)
    {
        _settingsSuppress++;
        try
        {
            IsOsnapOn = settings.Osnap;
            IsOtrackOn = settings.Otrack;
            IsOrthoOn = settings.Ortho;
            IsGridOn = settings.Grid;
            IsLwtOn = settings.Lwt;
            SetSnapKinds(settings.SnapKinds);
            ApplyDrawingAids(settings);
        }
        finally
        {
            _settingsSuppress--;
        }
    }

    private bool _orthoOn;
    private bool _gridOn;
    private bool _lwtOn;

    /// <summary>Razmak točaka mreže u jedinicama crteža (kao zadano u AutoCAD-u: 10).</summary>
    public const double GridSpacing = 10;

    /// <summary>GRID (F7): prikaz mreže točaka. Samo prikaz; ne utječe na snap ni na dokument.</summary>
    public bool IsGridOn
    {
        get => _gridOn;
        set
        {
            var before = CurrentViewSettings;
            if (Set(ref _gridOn, value))
            {
                PushScene(keepView: true);
                RecordViewSettings(value ? "Mreža uključena" : "Mreža isključena", before);
            }
        }
    }

    /// <summary>LWT: prikaz debljina linija slojeva. Samo prikaz.</summary>
    public bool IsLwtOn
    {
        get => _lwtOn;
        set
        {
            var before = CurrentViewSettings;
            if (Set(ref _lwtOn, value))
            {
                PushScene(keepView: true);
                RecordViewSettings(value ? "Debljine linija uključene" : "Debljine linija isključene", before);
            }
        }
    }

    private bool _textFillOn;

    /// <summary>FILL: prikaz ispune slova TEXT/MTEXT. Samo prikaz (rezanje i izvoz ne ovise o njemu); vrijedi za sve crteže.</summary>
    public bool IsTextFillOn
    {
        get => _textFillOn;
        set
        {
            if (Set(ref _textFillOn, value))
            {
                CadSceneBuilder.TextFill = value;
                if (_document is not null)
                {
                    SynchronizeAfterModelChange(_document);
                }
            }
        }
    }

    public void ToggleTextFill()
    {
        IsTextFillOn = !_textFillOn;
        Log(_textFillOn ? "<Ispuna slova uključena>" : "<Ispuna slova isključena>");
    }

    public void ToggleGrid()
    {
        IsGridOn = !_gridOn;
        Log(_gridOn ? "<Mreža uključena>" : "<Mreža isključena>");
    }

    public void ToggleLwt()
    {
        IsLwtOn = !_lwtOn;
        Log(_lwtOn ? "<Debljine linija uključene>" : "<Debljine linija isključene>");
    }

    /// <summary>ORTHO (F8): točka naredbe se ograničava na vodoravni ili okomiti smjer od prethodne točke (osnap ima prednost).</summary>
    public bool IsOrthoOn
    {
        get => _orthoOn;
        set
        {
            var before = CurrentViewSettings;
            if (Set(ref _orthoOn, value))
            {
                if (value && _polarOn)
                {
                    _polarOn = false; // ORTHO i POLAR se međusobno isključuju; promjena ulazi u isti korak povijesti
                    Raise(nameof(IsPolarOn));
                }

                RefreshHover();
                RecordViewSettings(value ? "Ortho uključen" : "Ortho isključen", before);
            }
        }
    }

    public void ToggleOrtho()
    {
        IsOrthoOn = !_orthoOn;
        Log(_orthoOn ? "<Ortho uključen>" : "<Ortho isključen>");
    }

    /// <summary>OTRACK (F11): praćenje osnapa — zahvaćene točke i tragovi. Radi samo kad je OSNAP uključen.</summary>
    public bool IsOtrackOn
    {
        get => _otrackOn;
        set
        {
            var before = CurrentViewSettings;
            if (Set(ref _otrackOn, value))
            {
                if (!value)
                {
                    ClearAcquired();
                    UpdateSnapOverlay(null);
                }

                RefreshHover();
                RecordViewSettings(value ? "Praćenje osnapa uključeno" : "Praćenje osnapa isključeno", before);
            }
        }
    }

    private CadSnapKinds? _oneShotSnap;

    /// <summary>
    /// Jednokratno nadjačavanje snapa (Shift/Ctrl + desni klik, kao u AutoCAD-u): vrijedi samo za SLJEDEĆU točku naredbe, pa se
    /// trajne postavke vraćaju. <c>null</c> = nema nadjačavanja; <see cref="CadSnapKinds.None"/> = sljedeća točka bez snapa.
    /// Radi i kad je OSNAP isključen. Ne mijenja trajne vrste snapa.
    /// </summary>
    public CadSnapKinds? OneShotSnap => _oneShotSnap;

    /// <summary>Postavlja jednokratno nadjačavanje (ili ga briše s <c>null</c>). Bez aktivne naredbe nema učinka.</summary>
    public void SetOneShotSnap(CadSnapKinds? kind)
    {
        if (kind is not null && !PointPromptActive)
        {
            return;
        }

        if (_oneShotSnap == kind)
        {
            return;
        }

        _oneShotSnap = kind;
        _lastPick = null;
        ClearAcquired();
        if (kind is { } k)
        {
            Log(k == CadSnapKinds.None ? "<Sljedeća točka bez snapa>" : "<Jednokratni snap: " + KindCode(k) + ">");
        }

        Raise(nameof(OneShotSnap));
    }

    /// <summary>Nadjačavanje vrijedi za jednu točku: nakon što je točka uzeta, trajne postavke se vraćaju.</summary>
    private void ConsumeOneShotSnap()
    {
        if (_oneShotSnap is not null)
        {
            _oneShotSnap = null;
            _lastPick = null;
            Raise(nameof(OneShotSnap));
        }
    }

    /// <summary>Vrste koje trenutno vrijede: jednokratno nadjačavanje ako postoji, inače trajne (samo uz uključen OSNAP).</summary>
    private CadSnapKinds EffectiveKinds => _oneShotSnap ?? (_osnapOn ? _snapKinds : CadSnapKinds.None);

    private bool KindActive(CadSnapKinds kind) => (EffectiveKinds & kind) == kind;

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

    public bool IsNodSnapOn => IsSnapKindOn(CadSnapKinds.Node);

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

        var beforeSettings = CurrentViewSettings;
        _snapKinds = kinds;
        _lastPick = null; // marker se računa iznova pri sljedećem pomaku
        Raise(nameof(IsEndSnapOn));
        Raise(nameof(IsMidSnapOn));
        Raise(nameof(IsCenSnapOn));
        Raise(nameof(IsQuaSnapOn));
        Raise(nameof(IsNodSnapOn));
        Raise(nameof(IsIntSnapOn));
        Raise(nameof(IsPerSnapOn));
        Raise(nameof(IsTanSnapOn));
        Raise(nameof(IsNeaSnapOn));
        Raise(nameof(IsExtSnapOn));
        Raise(nameof(IsParSnapOn));
        Raise(nameof(IsAppSnapOn));
        Raise(nameof(IsGeoSnapOn));
        RefreshHover();
        RecordViewSettings("Vrste object snapa", beforeSettings);
    }

    public bool IsGeoSnapOn => IsSnapKindOn(CadSnapKinds.GeometricCenter);

    /// <summary>Trajno uključene vrste snapa (isti izvor istine kao gumbi alatne trake i izbornik).</summary>
    public CadSnapKinds SnapKinds => _snapKinds;

    private CadSnapKinds _defaultSnapKinds = CadUserOptions.FactorySnapKinds;

    /// <summary>Zadane vrste snapa (korisničke postavke): primjenjuju se pri otvaranju svakog crteža.</summary>
    public CadSnapKinds DefaultSnapKinds => _defaultSnapKinds;

    /// <summary>Postavlja zadane vrste snapa; vrijede od sljedećeg otvorenog crteža (tekuće trajne vrste se ne diraju). Nepodržani bitovi se odbacuju.</summary>
    public void UseDefaultSnapKinds(CadSnapKinds kinds) => _defaultSnapKinds = kinds & CadSnapKinds.All;

    /// <summary>Stil prikaza točaka (naredba POINT); korisnička postavka, vrijedi za sve crteže.</summary>
    public CadPointStyle PointStyle => _pointStyle;

    private CadPointStyle _pointStyle = CadSceneBuilder.PointStyle;

    /// <summary>Postavlja stil prikaza točaka; neispravan stil se ignorira. Otvoreni crtež se odmah ponovno iscrtava.</summary>
    public void UsePointStyle(CadPointStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        if (!style.IsValid || style == _pointStyle)
        {
            return;
        }

        _pointStyle = style;
        CadSceneBuilder.PointStyle = style;
        if (_document is not null)
        {
            SynchronizeAfterModelChange(_document);
        }
    }

    /// <summary>Dijalog postavki object snapa: OSNAP, OTRACK i vrste odjednom. Nepodržani bitovi se odbacuju.</summary>
    public void ApplySnapSettings(bool osnap, bool otrack, CadSnapKinds kinds)
    {
        var before = CurrentViewSettings;
        _settingsSuppress++;
        try
        {
            SetSnapKinds(kinds & CadSnapKinds.All);
            IsOsnapOn = osnap;
            IsOtrackOn = otrack;
        }
        finally
        {
            _settingsSuppress--;
        }

        RecordViewSettings("Postavke object snapa", before);
        Log("<Postavke object snapa primijenjene>");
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
        var kinds = EffectiveKinds;
        if (kinds == CadSnapKinds.None || !PointPromptActive || _document is null || !double.IsFinite(world.X) || !double.IsFinite(world.Y))
        {
            return null;
        }

        var tol = SnapTolerance();
        CadPoint? basePoint = SnapBase is { } first ? new CadPoint(first.X, first.Y) : null;
        if (CadSnap.Find(_document, new CadPoint(world.X, world.Y), tol, kinds, basePoint, BuildGuides(basePoint), includeDimensions: !(_tool is { } creating && IsDimCreationTool(creating.Name)),
            deferredTangent: _tool?.DeferredTangent, deferTangent: _tool?.DefersTangent == true,
            tangentAnyObject: _tool?.OffersTangentOnAnyObject == true) is { } hit)
        {
            return new SnapPick(new Point2(hit.Point.X, hit.Point.Y), KindCode(hit.Kind), hit.Kind, null, null, hit.Guide, hit.EntityId);
        }

        return _otrackOn && _oneShotSnap is null ? ResolveTrack(world, tol) : null;
    }

    /// <summary>Vodiči: produžeci iz zahvaćenih krajnjih točaka (EXT) i paralele kroz baznu točku (PAR).</summary>
    private List<CadSnapGuide>? BuildGuides(CadPoint? basePoint)
    {
        List<CadSnapGuide>? guides = null;
        if (KindActive(CadSnapKinds.Extension) && _document is not null)
        {
            foreach (var a in _acquired)
            {
                (guides ??= []).AddRange(CadSnap.ExtensionGuides(_document, new CadPoint(a.X, a.Y)));
            }
        }

        if (KindActive(CadSnapKinds.Parallel) && basePoint is { } bp)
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
        CadSnapKinds.GeometricCenter => "GEO",
        CadSnapKinds.Node => "NOD",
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
        if (KindActive(CadSnapKinds.Parallel) && PointPromptActive && SnapBase is not null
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
        _polarGuide = null;
        if (_snapOverlay is not null)
        {
            _acquiredVersion++; // prisili ponovno crtanje: oznaka ne smije ostati nakon kraja naredbe
        }

        UpdateSnapOverlay(null);
    }

    /// <summary>Briše snap stanje BEZ ponovnog crtanja scene; vraća je li bio prikazan pokazivač (pozivatelj tada crta scenu).</summary>
    private bool ResetSnapState()
    {
        var had = _snapOverlay is not null;
        _oneShotSnap = null;
        _acquired.Clear();
        _parallelDirs.Clear();
        _acquiredVersion++;
        _dwellPoint = null;
        _parallelDwell = null;
        _lastPick = null;
        _polarGuide = null;
        _lastPolarGuide = null;
        _snapOverlay = null;
        return had;
    }

    // ---------------------------------------------------------------- prikaz (marker, tragovi, zahvaćene točke)

    // Polarno praćenje: polupravac od bazne točke naredbe pod postignutim polarnim kutom (kao u AutoCAD-u). Ne ovisi o udaljenosti
    // pokazivača, pa se scena ne crta ponovno dok se kut ne promijeni.
    private SceneTrackLine? _polarGuide;
    private SceneTrackLine? _lastPolarGuide;

    private SceneTrackLine? ComputePolarGuide(SnapPick? pick, Point2? world)
    {
        if (pick is not null || !_polarOn || world is not { } w || !PointPromptActive || SnapBase is not { } o
            || _tool is CadZoomTool or CadPanTool || !double.IsFinite(w.X) || !double.IsFinite(w.Y))
        {
            return null;
        }

        var origin = new CadPoint(o.X, o.Y);
        if (CadDrawingAids.ConstrainPolar(origin, new CadPoint(w.X, w.Y), _polarIncrement, _polarAdditional, 0, out var angle) is null)
        {
            return null;
        }

        var scale = Viewport.Camera.Scale;
        var length = 6000.0 / (scale > 0 && double.IsFinite(scale) ? scale : 1.0);
        var rad = angle * Math.PI / 180.0;
        return new SceneTrackLine(new Point2(o.X, o.Y), new Point2(o.X + (length * Math.Cos(rad)), o.Y + (length * Math.Sin(rad))));
    }

    private void UpdateSnapOverlay(SnapPick? pick)
    {
        if (pick == _lastPick && _acquiredVersion == _lastOverlayVersion && _polarGuide == _lastPolarGuide)
        {
            return;
        }

        _lastPick = pick;
        _lastOverlayVersion = _acquiredVersion;
        _lastPolarGuide = _polarGuide;

        SceneSnapOverlay? overlay = null;
        if (pick is not null || _acquired.Count > 0 || _parallelDirs.Count > 0 || _polarGuide is not null)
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

            if (_polarGuide is { } polarGuide)
            {
                tracks.Add(polarGuide);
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

    // Dijagnostika hovera (samo uz INOSTVOR_TRACE): trajanje razrjesavanja snapa, zahvacanja i azuriranja overlaya (PushScene).
    private long _dxResolveTicks;
    private long _dxAcquireTicks;
    private long _dxOverlayTicks;

    /// <summary>Jedna točka ulaska za pokazivač: snap + zahvaćanje + prikaz. Vraća efektivnu točku (snapana ili izvornu).</summary>
    private Point2? ApplySnapToHover(Point2? world)
    {
        var trace = Diagnostics is not null;
        var s0 = trace ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        var pick = world is { } w ? ResolveSnap(w) : null;
        var s1 = trace ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        UpdateAcquisition(pick, world);
        _polarGuide = ComputePolarGuide(pick, world);
        var s2 = trace ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        UpdateSnapOverlay(pick);
        if (trace)
        {
            var s3 = System.Diagnostics.Stopwatch.GetTimestamp();
            _dxResolveTicks = s1 - s0;
            _dxAcquireTicks = s2 - s1;
            _dxOverlayTicks = s3 - s2;
        }

        return pick?.Point ?? (world is { } raw ? ConstrainPoint(raw) : world);
    }

    /// <summary>Točka za alat (DIST): snapana kad je OSNAP uključen i pogodak postoji, inače SNAP rešetka / ORTHO / POLAR, inače izvorna.</summary>
    private Point2 SnapForTool(Point2 world) => ResolveSnap(world)?.Point ?? ConstrainPoint(world);
}
