using System.Globalization;
using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// SNAP (F9: točke rešetke), POLAR (F10: polarno praćenje) i razmak mreže (GRID). Stanje prikaza kao OSNAP/ORTHO: ne ulazi u dokument,
/// ali je korak Undo/Redo-a (CadViewSettings). Vrijedi samo dok naredba traži točku; object snap ima prednost (ResolveSnap).
/// ORTHO i POLAR se međusobno isključuju kao u AutoCAD-u.
/// </summary>
public sealed partial class CadViewerViewModel
{
    private bool _snapGridOn;
    private bool _polarOn;
    private double _snapX = GridSpacing;
    private double _snapY = GridSpacing;
    private double _snapAngle;
    private CadPoint _snapBasePoint = new(0, 0);
    private bool _polarSnapType;
    private double _gridStep = GridSpacing;
    private double _polarIncrement = 90;
    private readonly List<double> _polarAdditional = [];

    /// <summary>SNAP (F9): pokazivač se hvata na točke rešetke snapa.</summary>
    public bool IsSnapOn
    {
        get => _snapGridOn;
        set
        {
            var before = CurrentViewSettings;
            if (Set(ref _snapGridOn, value))
            {
                RefreshHover();
                RecordViewSettings(value ? "Snap uključen" : "Snap isključen", before);
            }
        }
    }

    /// <summary>POLAR (F10): polarno praćenje uključeno (isključuje ORTHO).</summary>
    public bool IsPolarOn
    {
        get => _polarOn;
        set
        {
            var before = CurrentViewSettings;
            if (Set(ref _polarOn, value))
            {
                if (value && _orthoOn)
                {
                    _settingsSuppress++;
                    try
                    {
                        IsOrthoOn = false;
                    }
                    finally
                    {
                        _settingsSuppress--;
                    }
                }

                RefreshHover();
                RecordViewSettings(value ? "Polar uključen" : "Polar isključen", before);
            }
        }
    }

    public void ToggleSnap()
    {
        IsSnapOn = !_snapGridOn;
        Log(_snapGridOn ? "<Snap uključen>" : "<Snap isključen>");
    }

    public void TogglePolar()
    {
        IsPolarOn = !_polarOn;
        Log(_polarOn ? "<Polar uključen>" : "<Polar isključen>");
    }

    /// <summary>Razmak snapa po X (SNAPUNIT).</summary>
    internal double SnapSpacingX => _snapX;

    /// <summary>Razmak snapa po Y (SNAPUNIT).</summary>
    internal double SnapSpacingY => _snapY;

    /// <summary>Kut rotacije rešetke snapa u stupnjevima (SNAPANG).</summary>
    internal double SnapAngleDegrees => _snapAngle;

    /// <summary>Bazna točka rešetke snapa (SNAPBASE).</summary>
    internal CadPoint SnapBasePoint => _snapBasePoint;

    /// <summary>Razmak točaka mreže koja se prikazuje (GRIDUNIT).</summary>
    internal double GridStep => _gridStep;

    /// <summary>Polarni prirast u stupnjevima (POLARANG).</summary>
    internal double PolarIncrementDegrees => _polarIncrement;

    /// <summary>Dodatni polarni kutovi (POLARADDANG), najviše <see cref="CadDrawingAids.MaxAdditionalAngles"/>.</summary>
    internal IReadOnlyList<double> PolarAdditionalAngles => _polarAdditional;

    /// <summary>Vrsta snapa: <c>true</c> = polarni snap (PolarSnap: razmak po polarnom kutu), <c>false</c> = rešetka (Grid snap).</summary>
    internal bool IsPolarSnapType => _polarSnapType;

    /// <summary>
    /// Jedna promjena postavki pomagala kao jedan korak Undo/Redo-a, i usred naredbe (naredbe SNAP/GRID/POLAR rade dok je njihov alat aktivan).
    /// <c>false</c> = vrijednosti nisu valjane i ništa nije promijenjeno (razlog je u naredbenom retku).
    /// </summary>
    internal bool ChangeDrawingAids(string description, Func<bool> apply)
    {
        var before = CurrentViewSettings;
        if (!apply())
        {
            return false;
        }

        var after = CurrentViewSettings;
        PushScene(keepView: true);
        RefreshHover();
        Raise(nameof(IsSnapOn));
        Raise(nameof(IsPolarOn));
        Raise(nameof(IsOrthoOn));
        Raise(nameof(SnapSpacingX));
        Raise(nameof(SnapSpacingY));
        Raise(nameof(SnapAngleDegrees));
        Raise(nameof(GridStep));
        Raise(nameof(PolarIncrementDegrees));
        Raise(nameof(IsPolarSnapType));
        if (_document is not null && before != after)
        {
            _document.RecordViewSettings(before, after, description);
            Raise(nameof(CanUndo));
            Raise(nameof(CanRedo));
        }

        return true;
    }

    internal bool SetSnapSpacing(double x, double y)
    {
        if (!(x > 0) || !(y > 0) || !double.IsFinite(x) || !double.IsFinite(y))
        {
            Log("SNAP: razmak mora biti veći od nule.");
            return false;
        }

        return ChangeDrawingAids("Razmak snapa", () =>
        {
            _snapX = x;
            _snapY = y;
            return true;
        });
    }

    internal bool SetSnapRotation(CadPoint basePoint, double angleDegrees)
    {
        if (!double.IsFinite(angleDegrees) || !double.IsFinite(basePoint.X) || !double.IsFinite(basePoint.Y))
        {
            Log("SNAP: neispravan kut ili bazna točka.");
            return false;
        }

        return ChangeDrawingAids("Rotacija snapa", () =>
        {
            _snapBasePoint = basePoint;
            _snapAngle = CadDrawingAids.Normalize(angleDegrees);
            return true;
        });
    }

    internal bool SetSnapType(bool polarSnap)
        => ChangeDrawingAids("Vrsta snapa", () =>
        {
            _polarSnapType = polarSnap;
            return true;
        });

    internal bool SetSnapEnabled(bool on)
        => ChangeDrawingAids(on ? "Snap uključen" : "Snap isključen", () =>
        {
            _snapGridOn = on;
            return true;
        });

    internal bool SetPolarEnabled(bool on)
        => ChangeDrawingAids(on ? "Polar uključen" : "Polar isključen", () =>
        {
            _polarOn = on;
            if (on)
            {
                _orthoOn = false;
            }

            return true;
        });

    internal bool SetOrthoEnabled(bool on)
        => ChangeDrawingAids(on ? "Ortho uključen" : "Ortho isključen", () =>
        {
            _orthoOn = on;
            if (on)
            {
                _polarOn = false;
            }

            return true;
        });

    internal bool SetGridEnabled(bool on)
        => ChangeDrawingAids(on ? "Mreža uključena" : "Mreža isključena", () =>
        {
            _gridOn = on;
            return true;
        });

    internal bool SetGridStep(double step)
    {
        if (!(step > 0) || !double.IsFinite(step))
        {
            Log("GRID: razmak mora biti veći od nule.");
            return false;
        }

        return ChangeDrawingAids("Razmak mreže", () =>
        {
            _gridStep = step;
            return true;
        });
    }

    internal bool SetPolarIncrement(double degrees)
    {
        if (!CadDrawingAids.IsValidPolarIncrement(degrees))
        {
            Log("POLAR: prirast mora biti od 0.01 do 180 stupnjeva.");
            return false;
        }

        return ChangeDrawingAids("Polarni prirast", () =>
        {
            _polarIncrement = degrees;
            return true;
        });
    }

    internal bool SetPolarAdditionalAngles(IReadOnlyList<double> angles)
    {
        if (angles.Count > CadDrawingAids.MaxAdditionalAngles || angles.Any(a => !double.IsFinite(a)))
        {
            Log(string.Create(CultureInfo.InvariantCulture, $"POLAR: najviše {CadDrawingAids.MaxAdditionalAngles} dodatnih kutova."));
            return false;
        }

        return ChangeDrawingAids("Dodatni polarni kutovi", () =>
        {
            _polarAdditional.Clear();
            _polarAdditional.AddRange(angles.Select(CadDrawingAids.Normalize).Distinct());
            return true;
        });
    }

    /// <summary>Trenutne postavke pomagala za dijalog „Drafting Settings".</summary>
    public CadDraftingSettings DraftingSettings => new()
    {
        SnapOn = _snapGridOn,
        SnapX = _snapX,
        SnapY = _snapY,
        SnapAngleDegrees = _snapAngle,
        SnapBaseX = _snapBasePoint.X,
        SnapBaseY = _snapBasePoint.Y,
        PolarSnapType = _polarSnapType,
        GridOn = _gridOn,
        GridStep = _gridStep,
        PolarOn = _polarOn,
        PolarIncrementDegrees = _polarIncrement,
        PolarAdditionalAngles = [.. _polarAdditional],
        OrthoOn = _orthoOn,
    };

    /// <summary>
    /// Primjenjuje sve postavke pomagala odjednom (jedan korak Undo/Redo-a). <c>false</c> = neka vrijednost nije valjana,
    /// ništa nije promijenjeno (razlog je u naredbenom retku). POLAR i ORTHO se međusobno isključuju: POLAR ima prednost.
    /// </summary>
    public bool ApplyDraftingSettings(CadDraftingSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (!(s.SnapX > 0) || !(s.SnapY > 0) || !double.IsFinite(s.SnapX) || !double.IsFinite(s.SnapY))
        {
            Log("SNAP: razmak mora biti veći od nule.");
            return false;
        }

        if (!(s.GridStep > 0) || !double.IsFinite(s.GridStep))
        {
            Log("GRID: razmak mora biti veći od nule.");
            return false;
        }

        if (!CadDrawingAids.IsValidPolarIncrement(s.PolarIncrementDegrees))
        {
            Log("POLAR: prirast mora biti od 0.01 do 180 stupnjeva.");
            return false;
        }

        if (s.PolarAdditionalAngles.Count > CadDrawingAids.MaxAdditionalAngles || s.PolarAdditionalAngles.Any(a => !double.IsFinite(a)))
        {
            Log(string.Create(CultureInfo.InvariantCulture, $"POLAR: najviše {CadDrawingAids.MaxAdditionalAngles} dodatnih kutova."));
            return false;
        }

        if (!double.IsFinite(s.SnapAngleDegrees) || !double.IsFinite(s.SnapBaseX) || !double.IsFinite(s.SnapBaseY))
        {
            Log("SNAP: neispravan kut ili bazna točka.");
            return false;
        }

        return ChangeDrawingAids("Postavke pomagala crtanja", () =>
        {
            _snapGridOn = s.SnapOn;
            _snapX = s.SnapX;
            _snapY = s.SnapY;
            _snapAngle = CadDrawingAids.Normalize(s.SnapAngleDegrees);
            _snapBasePoint = new CadPoint(s.SnapBaseX, s.SnapBaseY);
            _polarSnapType = s.PolarSnapType;
            _gridOn = s.GridOn;
            _gridStep = s.GridStep;
            _polarIncrement = s.PolarIncrementDegrees;
            _polarAdditional.Clear();
            _polarAdditional.AddRange(s.PolarAdditionalAngles.Select(CadDrawingAids.Normalize).Distinct());
            _polarOn = s.PolarOn;
            _orthoOn = s.OrthoOn && !s.PolarOn;
            return true;
        });
    }

    /// <summary>Vraća snap/polar/mrežu iz poništenog ili ponovljenog koraka.</summary>
    private void ApplyDrawingAids(CadViewSettings s)
    {
        _snapGridOn = s.Snap;
        _polarOn = s.Polar;
        _snapX = s.SnapX;
        _snapY = s.SnapY;
        _snapAngle = s.SnapAngle;
        _snapBasePoint = new CadPoint(s.SnapBaseX, s.SnapBaseY);
        _gridStep = s.GridStep;
        _polarIncrement = s.PolarIncrement;
        _polarSnapType = s.PolarSnap;
        _polarAdditional.Clear();
        _polarAdditional.AddRange(s.PolarAdditional);
        Raise(nameof(IsSnapOn));
        Raise(nameof(IsPolarOn));
        Raise(nameof(SnapSpacingX));
        Raise(nameof(SnapSpacingY));
        Raise(nameof(SnapAngleDegrees));
        Raise(nameof(GridStep));
        Raise(nameof(PolarIncrementDegrees));
        Raise(nameof(IsPolarSnapType));
        PushScene(keepView: true);
    }

    /// <summary>Privremeni ORTHO dok se drži Ctrl (kao u AutoCAD-u): isključeni ORTHO se ne mijenja; postavlja ga pregled pri pomaku i kliku miša.</summary>
    public bool TemporaryOrtho { get; set; }

    /// <summary>Jedina točka ograničenja pokazivača nakon object snapa: SNAP rešetka, pa ORTHO ili POLAR od bazne točke naredbe.</summary>
    private Point2 ConstrainPoint(Point2 world)
    {
        if (!PointPromptActive || _tool is CadZoomTool or CadPanTool || !double.IsFinite(world.X) || !double.IsFinite(world.Y))
        {
            return world;
        }

        var p = new CadPoint(world.X, world.Y);
        var origin = SnapBase is { } o ? new CadPoint(o.X, o.Y) : (CadPoint?)null;

        // RECT: druga točka je dijagonalni kut; ORTHO bi je sveo na liniju (nulta visina/širina) pa pregled nestaje (kao u AutoCAD-u).
        if ((_orthoOn || TemporaryOrtho) && origin is { } oo && _tool is not (CadRectTool or CadPolygonTool or CadEllipseTool))
        {
            if (_snapGridOn && !_polarSnapType)
            {
                p = CadDrawingAids.SnapToGrid(p, _snapBasePoint.X, _snapBasePoint.Y, _snapX, _snapY, _snapAngle);
            }

            return Math.Abs(p.X - oo.X) >= Math.Abs(p.Y - oo.Y) ? new Point2(p.X, oo.Y) : new Point2(oo.X, p.Y);
        }

        if (_polarOn && origin is { } po)
        {
            var distance = _snapGridOn && _polarSnapType ? _snapX : 0;
            if (CadDrawingAids.ConstrainPolar(po, p, _polarIncrement, _polarAdditional, distance, out _) is { } polar)
            {
                return new Point2(polar.X, polar.Y);
            }
        }

        if (_snapGridOn && !_polarSnapType)
        {
            p = CadDrawingAids.SnapToGrid(p, _snapBasePoint.X, _snapBasePoint.Y, _snapX, _snapY, _snapAngle);
        }

        return new Point2(p.X, p.Y);
    }
}
