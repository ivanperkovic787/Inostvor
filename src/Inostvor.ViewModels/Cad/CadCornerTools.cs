using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>Postavke koje vrijede za cijelu sesiju (kao sistemske varijable AutoCAD-a): FILLETRAD, CHAMFERA/B/C, CHAMMODE, TRIMMODE, broj stranica POLYGON-a.</summary>
internal sealed class CadCornerSettings
{
    /// <summary>FILLETRAD: polumjer zaobljenja (zadano 0.5 kao u AutoCAD-u).</summary>
    public double FilletRadius { get; set; } = 0.5;

    /// <summary>CHAMFERA: prva udaljenost ukošenja.</summary>
    public double ChamferDistance1 { get; set; } = 0.5;

    /// <summary>CHAMFERB: druga udaljenost ukošenja.</summary>
    public double ChamferDistance2 { get; set; } = 0.5;

    /// <summary>CHAMFERC: kut ukošenja (stupnjevi) kad je način Angle.</summary>
    public double ChamferAngle { get; set; } = 45;

    /// <summary>CHAMMODE: Distance (dvije udaljenosti) ili Angle (duljina i kut).</summary>
    public CadChamferMethod ChamferMethod { get; set; } = CadChamferMethod.Distance;

    /// <summary>TRIMMODE: dužine se skraćuju/produžuju do ukošenja i zaobljenja (zadano da).</summary>
    public bool Trim { get; set; } = true;

    /// <summary>Zadnji broj stranica POLYGON-a (zadano 4).</summary>
    public int PolygonSides { get; set; } = 4;

    /// <summary>Zadnji način POLYGON-a: opisan oko kružnice (inače upisan).</summary>
    public bool PolygonCircumscribed { get; set; }
}

/// <summary>
/// FILLET i CHAMFER kao u AutoCAD-u: odabir prve pa druge dužine; opcije U (poništi, uz M), P (cijela polilinija), R (polumjer) odnosno
/// D (udaljenosti) i A (duljina i kut), T (Trim / No trim) i M (Multiple). Shift pri odabiru druge dužine daje oštar kut (vrijednost 0).
/// </summary>
internal sealed class CadCornerTool(bool chamfer, CadCornerSettings settings) : CadTool
{
    private enum Stage
    {
        First,
        Second,
        Polyline,
        Radius,
        Distance1,
        Distance2,
        AngleLength,
        AngleValue,
    }

    private Stage _stage = Stage.First;
    private bool _multiple;
    private int _made;
    private CadEntity? _first;
    private Point2 _firstClick;
    private double _pending;

    public override string Name => chamfer ? "CHAMFER" : "FILLET";

    public override bool ClearsSelectionOnAbort => true;

    public override bool ClearsSelectionOnEnd => true;

    public override CadToolWants Wants => _stage is Stage.First or Stage.Second or Stage.Polyline ? CadToolWants.Entity : CadToolWants.Point;

    public override bool AcceptsNumber => _stage is Stage.Radius or Stage.Distance1 or Stage.Distance2 or Stage.AngleLength or Stage.AngleValue;

    public override IReadOnlyList<CadEntity> Emphasized => _stage == Stage.Second && _first is { } f ? [f] : [];

    public override uint? EmphasisRgb => 0xFFFFD400u;

    private string Mode => settings.Trim ? "TRIM" : "NO TRIM";

    public override string Prompt => _stage switch
    {
        Stage.First when chamfer && settings.ChamferMethod == CadChamferMethod.Angle
            => Inv($"CHAMFER (Mod = {Mode}, duljina = {settings.ChamferDistance1:0.###}, kut = {settings.ChamferAngle:0.###}) Odaberite prvu liniju ili [U/P/D/A/T/M]:"),
        Stage.First when chamfer
            => Inv($"CHAMFER (Mod = {Mode}, d1 = {settings.ChamferDistance1:0.###}, d2 = {settings.ChamferDistance2:0.###}) Odaberite prvu liniju ili [U/P/D/A/T/M]:"),
        Stage.First => Inv($"FILLET (Mod = {Mode}, polumjer = {settings.FilletRadius:0.###}) Odaberite prvi objekt ili [U/P/R/T/M]:"),
        Stage.Second => Name + " Odaberite drugu liniju (Shift = oštar kut):",
        Stage.Polyline => Name + " Odaberite 2D polilinije:",
        Stage.Radius => Inv($"FILLET Zadajte polumjer zaobljenja <{settings.FilletRadius:0.###}>:"),
        Stage.Distance1 => Inv($"CHAMFER Zadajte prvu udaljenost ukošenja <{settings.ChamferDistance1:0.###}>:"),
        Stage.Distance2 => Inv($"CHAMFER Zadajte drugu udaljenost ukošenja <{settings.ChamferDistance2:0.###}>:"),
        Stage.AngleLength => Inv($"CHAMFER Zadajte duljinu ukošenja na prvoj liniji <{settings.ChamferDistance1:0.###}>:"),
        _ => Inv($"CHAMFER Zadajte kut ukošenja od prve linije <{settings.ChamferAngle:0.###}>:"),
    };

    public override CadToolOutcome? UndoStep(CadToolEnv env) => _made == 0 ? null : Text(env, "U");

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        if (_stage != Stage.First)
        {
            return base.Text(env, keyword);
        }

        switch (keyword)
        {
            case "U":
                if (_made == 0)
                {
                    return CadToolOutcome.Say("Nema što poništiti.");
                }

                _made--;
                return new CadToolOutcome(null, "  Zadnja izmjena poništena.", UndoLast: true);
            case "P":
                _stage = Stage.Polyline;
                return CadToolOutcome.Nothing;
            case "R" when !chamfer:
                _stage = Stage.Radius;
                return CadToolOutcome.Nothing;
            case "D" when chamfer:
                _stage = Stage.Distance1;
                return CadToolOutcome.Nothing;
            case "A" when chamfer:
                _stage = Stage.AngleLength;
                return CadToolOutcome.Nothing;
            case "T":
                settings.Trim = !settings.Trim;
                return CadToolOutcome.Say(settings.Trim ? "  Mod: TRIM (dužine se skraćuju/produžuju)." : "  Mod: NO TRIM (dužine ostaju netaknute).");
            case "M":
                _multiple = true;
                return CadToolOutcome.Say("  Više izmjena: naredba traje do Entera.");
            default:
                return base.Text(env, keyword);
        }
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        if (!double.IsFinite(value) || value < 0)
        {
            return CadToolOutcome.Say("Vrijednost ne smije biti negativna.");
        }

        switch (_stage)
        {
            case Stage.Radius:
                settings.FilletRadius = value;
                _stage = Stage.First;
                return CadToolOutcome.Say(Inv($"  Polumjer zaobljenja: {value:0.###}"));
            case Stage.Distance1:
                _pending = value;
                _stage = Stage.Distance2;
                return CadToolOutcome.Nothing;
            case Stage.Distance2:
                settings.ChamferDistance1 = _pending;
                settings.ChamferDistance2 = value;
                settings.ChamferMethod = CadChamferMethod.Distance;
                _stage = Stage.First;
                return CadToolOutcome.Say(Inv($"  Ukošenje: {settings.ChamferDistance1:0.###} × {settings.ChamferDistance2:0.###}"));
            case Stage.AngleLength:
                _pending = value;
                _stage = Stage.AngleValue;
                return CadToolOutcome.Nothing;
            case Stage.AngleValue:
                if (value <= 0 || value >= 180)
                {
                    return CadToolOutcome.Say("Kut mora biti između 0° i 180°.");
                }

                settings.ChamferDistance1 = _pending;
                settings.ChamferAngle = value;
                settings.ChamferMethod = CadChamferMethod.Angle;
                _stage = Stage.First;
                return CadToolOutcome.Say(Inv($"  Ukošenje: duljina {settings.ChamferDistance1:0.###}, kut {settings.ChamferAngle:0.###}°"));
            default:
                return base.Number(env, value);
        }
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
        => CadToolOutcome.Say(AcceptsNumber ? "Upišite broj (ili Enter za zadano)." : "Kliknite objekt.");

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        switch (_stage)
        {
            case Stage.Distance1:
                _pending = settings.ChamferDistance1;
                _stage = Stage.Distance2;
                return CadToolOutcome.Nothing;
            case Stage.AngleLength:
                _pending = settings.ChamferDistance1;
                _stage = Stage.AngleValue;
                return CadToolOutcome.Nothing;
            case Stage.Radius or Stage.Distance2 or Stage.AngleValue or Stage.Polyline or Stage.Second:
                _first = null;
                _stage = Stage.First;
                return CadToolOutcome.Nothing;
            default:
                return new CadToolOutcome(null, null, End: true);
        }
    }

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        switch (_stage)
        {
            case Stage.First:
                if (!Supported(entity))
                {
                    return CadToolOutcome.Say(chamfer
                        ? Name + ": ukošenje je moguće samo za dužine i polilinije, kao u AutoCAD-u."
                        : Name + ": podržane su dužine, lukovi, kružnice, splineovi i polilinije.");
                }

                _first = entity;
                _firstClick = click;
                _stage = Stage.Second;
                return CadToolOutcome.Nothing;
            case Stage.Second:
                return PickSecond(env, entity, click);
            case Stage.Polyline:
                return PickPolyline(entity);
            default:
                return base.Pick(env, entity, click);
        }
    }

    // Polilinija: pojedini (krajnji) segment u paru s drugim objektom; cijela polilinija ide opcijom P (Polyline).
    private bool Supported(CadEntity entity) => entity is CadLine or CadPolyline || (!chamfer && entity is CadArc or CadCircle or CadSpline or CadEllipse);

    private CadToolOutcome PickSecond(CadToolEnv env, CadEntity entity, Point2 click)
    {
        var first = _first!;
        _first = null;
        _stage = Stage.First;
        if (!Supported(entity))
        {
            return CadToolOutcome.Say(chamfer ? Name + ": druga mora biti dužina ili polilinija." : Name + ": drugi objekt mora biti dužina, luk, kružnica ili polilinija.");
        }

        var sharp = ShiftDown;
        var chamferMethod = sharp ? CadChamferMethod.Distance : settings.ChamferMethod;
        var chamferFirst = sharp ? 0 : settings.ChamferDistance1;
        var chamferSecond = sharp ? 0 : (settings.ChamferMethod == CadChamferMethod.Angle ? settings.ChamferAngle : settings.ChamferDistance2);
        if (first is CadPolyline || entity is CadPolyline)
        {
            var segmentResult = chamfer
                ? CadCorners.ChamferPolylineSegment(first, Cp(_firstClick), entity, Cp(click), chamferMethod, chamferFirst, chamferSecond, settings.Trim)
                : CadCorners.FilletPolylineSegment(first, Cp(_firstClick), entity, Cp(click), sharp ? 0 : settings.FilletRadius, settings.Trim);
            return Apply(segmentResult, Inv($"{(chamfer ? "CHAMFER" : "FILLET")}: #{first.Id} i #{entity.Id}"));
        }

        var result = chamfer
            ? CadCorners.ChamferLines(
                first,
                Cp(_firstClick),
                entity,
                Cp(click),
                sharp ? CadChamferMethod.Distance : settings.ChamferMethod,
                sharp ? 0 : settings.ChamferDistance1,
                sharp ? 0 : (settings.ChamferMethod == CadChamferMethod.Angle ? settings.ChamferAngle : settings.ChamferDistance2),
                settings.Trim)
            : CadCorners.FilletLines(first, Cp(_firstClick), entity, Cp(click), sharp ? 0 : settings.FilletRadius, settings.Trim);
        var what = chamfer ? "CHAMFER" : "FILLET";
        if (!chamfer && result.Success && (sharp || settings.FilletRadius <= 1e-9) && first is CadLine la && entity is CadLine lb)
        {
            // R = 0 među dvije dužine koje spaja postojeće zaobljenje: luk se briše (dužine su već produžene do sjecišta).
            var arcs = env.Document.Entities.OfType<CadArc>()
                .Where(a => TouchesBoth(a, la, lb))
                .Select(a => a.Id)
                .ToList();
            if (arcs.Count > 0)
            {
                _made++;
                var description = Inv($"{what}: #{first.Id} i #{entity.Id} (zaobljenje uklonjeno)");
                return new CadToolOutcome(new CadToolEdit(arcs, result.Add, result.Replace, description), "  " + description, End: !_multiple);
            }
        }

        return Apply(result, Inv($"{what}: #{first.Id} i #{entity.Id}"));
    }

    private static bool TouchesBoth(CadArc arc, CadLine a, CadLine b)
    {
        static CadPoint At(CadArc c, double deg)
        {
            var r = deg * Math.PI / 180.0;
            return new CadPoint(c.Center.X + (c.Radius * Math.Cos(r)), c.Center.Y + (c.Radius * Math.Sin(r)));
        }

        static bool Near(CadPoint p, CadPoint q) => Math.Abs(p.X - q.X) < 1e-4 && Math.Abs(p.Y - q.Y) < 1e-4;

        var e0 = At(arc, arc.StartAngle);
        var e1 = At(arc, arc.EndAngle);
        bool On(CadPoint p, CadLine l) => Near(p, l.Start) || Near(p, l.End);
        return (On(e0, a) && On(e1, b)) || (On(e0, b) && On(e1, a));
    }

    private CadToolOutcome PickPolyline(CadEntity entity)
    {
        _stage = Stage.First;
        if (entity is not CadPolyline polyline)
        {
            return CadToolOutcome.Say(Name + ": odaberite poliliniju.");
        }

        CadCornerResult result;
        var count = 0;
        if (chamfer)
        {
            result = settings.ChamferMethod == CadChamferMethod.Angle
                ? CadCornerResult.Fail("Za polilinije koristite metodu udaljenosti (opcija D).")
                : CadCorners.ChamferPolyline(polyline, settings.ChamferDistance1, settings.ChamferDistance2, out count);
        }
        else
        {
            result = CadCorners.FilletPolyline(polyline, settings.FilletRadius, out count);
        }

        return Apply(result, Inv($"{(chamfer ? "CHAMFER" : "FILLET")} polilinija #{polyline.Id}: {count} vrhova"));
    }

    private CadToolOutcome Apply(CadCornerResult result, string description)
    {
        if (!result.Success)
        {
            return CadToolOutcome.Say(Name + ": " + result.Failure);
        }

        if (result.Replace.Count == 0 && result.Add.Count == 0)
        {
            return CadToolOutcome.Say(Name + ": nema promjene (NO TRIM i oštar kut).");
        }

        _made++;
        return new CadToolOutcome(new CadToolEdit([], result.Add, result.Replace, description), "  " + description, End: !_multiple);
    }
}

/// <summary>
/// POLYGON kao u AutoCAD-u: broj stranica (3 do 1024), pa središte (ili E = jedna stranica), pa [I]upisan / [C]opisan oko kružnice i polumjer.
/// Rezultat je zatvorena polilinija. Zadnje vrijednosti (stranice, način) pamte se u sesiji.
/// </summary>
internal sealed class CadPolygonTool(CadCornerSettings settings) : CadTool
{
    private enum Stage
    {
        Sides,
        CenterOrEdge,
        EdgeFirst,
        EdgeSecond,
        Mode,
        Radius,
    }

    private Stage _stage = Stage.Sides;
    private Point2 _center;
    private Point2 _edgeFirst;
    private Point2? _cursor;

    public override string Name => "POLYGON";

    public override CadToolWants Wants => CadToolWants.Point;

    public override bool AcceptsNumber => _stage is Stage.Sides or Stage.Radius;

    public override Point2? BasePoint => _stage switch
    {
        Stage.Radius => _center,
        Stage.EdgeSecond => _edgeFirst,
        _ => null,
    };

    public override string Prompt => _stage switch
    {
        Stage.Sides => Inv($"POLYGON Upišite broj stranica <{settings.PolygonSides}>:"),
        Stage.CenterOrEdge => "POLYGON Odredite središte mnogokuta ili [E (stranica)]:",
        Stage.EdgeFirst => "POLYGON Odredite prvu krajnju točku stranice:",
        Stage.EdgeSecond => "POLYGON Odredite drugu krajnju točku stranice:",
        Stage.Mode => Inv($"POLYGON Odaberite opciju [I (upisan u kružnicu) / C (opisan oko kružnice)] <{(settings.PolygonCircumscribed ? "C" : "I")}>:"),
        _ => settings.PolygonCircumscribed
            ? "POLYGON Odredite polumjer kružnice (do sredine stranice):"
            : "POLYGON Odredite polumjer kružnice (do vrha):",
    };

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        switch (keyword)
        {
            case "E" or "EDGE" when _stage == Stage.CenterOrEdge:
                _stage = Stage.EdgeFirst;
                return CadToolOutcome.Nothing;
            case "I" or "INSCRIBED" when _stage == Stage.Mode:
                settings.PolygonCircumscribed = false;
                _stage = Stage.Radius;
                return CadToolOutcome.Nothing;
            case "C" or "CIRCUMSCRIBED" when _stage == Stage.Mode:
                settings.PolygonCircumscribed = true;
                _stage = Stage.Radius;
                return CadToolOutcome.Nothing;
            default:
                return base.Text(env, keyword);
        }
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        switch (_stage)
        {
            case Stage.Sides:
                if (!double.IsFinite(value) || Math.Abs(value - Math.Round(value)) > 1e-9
                    || value < CadShapes.MinPolygonSides || value > CadShapes.MaxPolygonSides)
                {
                    return CadToolOutcome.Say(Inv($"Broj stranica mora biti cijeli broj od {CadShapes.MinPolygonSides} do {CadShapes.MaxPolygonSides}."));
                }

                settings.PolygonSides = (int)Math.Round(value);
                _stage = Stage.CenterOrEdge;
                return CadToolOutcome.Nothing;
            case Stage.Radius:
                var direction = _cursor is { } c && Distance(c, _center) > 1e-9 ? Math.Atan2(c.Y - _center.Y, c.X - _center.X) : 0.0;
                return Build(env, value, direction);
            default:
                return base.Number(env, value);
        }
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        switch (_stage)
        {
            case Stage.Sides:
                return CadToolOutcome.Say("Upišite broj stranica (ili Enter za zadano).");
            case Stage.CenterOrEdge:
                _center = point;
                _stage = Stage.Mode;
                return CadToolOutcome.Nothing;
            case Stage.EdgeFirst:
                _edgeFirst = point;
                _stage = Stage.EdgeSecond;
                return CadToolOutcome.Nothing;
            case Stage.EdgeSecond:
                return CadShapes.PolygonFromEdge(env.Layer, settings.PolygonSides, Cp(_edgeFirst), Cp(point)) is { } edgePolygon
                    ? Done(edgePolygon)
                    : CadToolOutcome.Say("Stranica mora imati duljinu veću od nule.");
            case Stage.Mode:
                _stage = Stage.Radius;
                return Point(env, point);
            case Stage.Radius:
                var radius = Distance(_center, point);
                var direction = Math.Atan2(point.Y - _center.Y, point.X - _center.X);
                return Build(env, radius, direction);
            default:
                return base.Point(env, point);
        }
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        switch (_stage)
        {
            case Stage.Sides:
                _stage = Stage.CenterOrEdge;
                return CadToolOutcome.Nothing;
            case Stage.Mode:
                _stage = Stage.Radius;
                return CadToolOutcome.Nothing;
            default:
                return new CadToolOutcome(null, null, End: true);
        }
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        _cursor = cursor;
        switch (_stage)
        {
            case Stage.Radius when Distance(_center, cursor) > 1e-9:
                var direction = Math.Atan2(cursor.Y - _center.Y, cursor.X - _center.X);
                return CadShapes.Polygon(env.Layer, settings.PolygonSides, Cp(_center), Distance(_center, cursor), direction, settings.PolygonCircumscribed) is { } p ? [p] : [];
            case Stage.EdgeSecond:
                return CadShapes.PolygonFromEdge(env.Layer, settings.PolygonSides, Cp(_edgeFirst), Cp(cursor)) is { } edge ? [edge] : [];
            default:
                return [];
        }
    }

    private CadToolOutcome Build(CadToolEnv env, double radius, double direction)
        => CadShapes.Polygon(env.Layer, settings.PolygonSides, Cp(_center), radius, direction, settings.PolygonCircumscribed) is { } polygon
            ? Done(polygon)
            : CadToolOutcome.Say("Polumjer mora biti veći od nule.");

    private CadToolOutcome Done(CadPolyline polygon)
    {
        var description = Inv($"Crtanje: POLYGON ({settings.PolygonSides} stranica)");
        return new CadToolOutcome(new CadToolEdit([], [polygon], [], description), "  " + description, End: true);
    }
}

/// <summary>
/// STRETCH kao u AutoCAD-u: odaberite objekte presječnim okvirom (povlačenjem ulijevo; može više okvira), Enter, pa bazna točka i druga
/// točka (ili Enter = pomak je prva točka). Pomiču se samo točke unutar okvira, ostale ostaju (vidi <see cref="CadStretch"/>).
/// </summary>
internal sealed class CadStretchTool() : CadSelectTool([])
{
    private readonly List<CadBounds> _windows = [];

    public override string Name => "STRETCH";

    public override Point2? BasePoint => CurrentPhase == Phase.Second ? First : null;

    public override string Prompt => CurrentPhase switch
    {
        Phase.Select => "STRETCH Odaberite objekte presječnim okvirom (povucite ulijevo; točke unutar okvira se pomiču), pa Enter:",
        Phase.First => "STRETCH Odredite baznu točku ili pomak:",
        _ => "STRETCH Odredite drugu točku pomaka ili <koristi prvu točku kao pomak>:",
    };

    public override void NoteSelectionWindow(CadBounds window, bool crossing)
    {
        if (CurrentPhase == Phase.Select)
        {
            _windows.Add(window);
        }
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (CurrentPhase == Phase.First)
        {
            First = point;
            CurrentPhase = Phase.Second;
            return CadToolOutcome.Nothing;
        }

        return Apply(point.X - First.X, point.Y - First.Y);
    }

    public override CadToolOutcome Finish(CadToolEnv env)
        => CurrentPhase == Phase.Second ? Apply(First.X, First.Y) : base.Finish(env);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        if (CurrentPhase != Phase.Second || Items.Count > MaxPreviewEntities)
        {
            return [];
        }

        var shown = new List<CadEntity>();
        foreach (var item in Items)
        {
            if (CadStretch.Stretch(item, _windows, cursor.X - First.X, cursor.Y - First.Y) is { } changed && !ReferenceEquals(changed, item))
            {
                shown.Add(changed);
            }
        }

        return shown;
    }

    private CadToolOutcome Apply(double dx, double dy)
    {
        if (Math.Abs(dx) < 1e-12 && Math.Abs(dy) < 1e-12)
        {
            return CadToolOutcome.Say("Pomak je nula; zadajte drugu točku.");
        }

        var replace = new List<CadEntity>();
        var skipped = new List<string>();
        foreach (var item in Items)
        {
            var changed = CadStretch.Stretch(item, _windows, dx, dy);
            if (changed is null)
            {
                skipped.Add(item.TypeName);
            }
            else if (!ReferenceEquals(changed, item))
            {
                replace.Add(changed);
            }
        }

        var note = skipped.Count == 0
            ? null
            : "  Preskočeno (nije podržano): " + string.Join(", ", skipped.GroupBy(x => x).Select(g => Inv($"{g.Key} ×{g.Count()}")));
        if (replace.Count == 0)
        {
            return new CadToolOutcome(null, CadMoveTool.CombineNotes("STRETCH: nijedna točka nije unutar okvira, ništa se ne pomiče.", note), End: true);
        }

        var description = Inv($"STRETCH ({replace.Count})");
        return new CadToolOutcome(new CadToolEdit([], [], replace, description), CadMoveTool.CombineNotes("  " + description, note), End: true);
    }
}
