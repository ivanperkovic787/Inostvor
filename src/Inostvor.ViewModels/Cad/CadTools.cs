using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>Što naredba trenutno traži: točku, klik na entitet ili odabir objekata (klik/okvir pa Enter).</summary>
internal enum CadToolWants
{
    Point,
    Entity,
    Selection,
}

/// <summary>
/// Jedna dovršena izmjena dokumenta: ukloni <see cref="Remove"/>, zamijeni <see cref="Replace"/> (isti Id i mjesto), dodaj
/// <see cref="Add"/>. Ulazi u dokument kao JEDAN korak Undo/Redo (<see cref="CadDocument.ApplyEdit"/>).
/// </summary>
internal sealed record CadToolEdit(
    IReadOnlyList<int> Remove, IReadOnlyList<CadEntity> Add, IReadOnlyList<CadEntity> Replace, string Description);

/// <summary>Ishod jednog koraka naredbe: izmjena koju treba primijeniti, poruka za naredbeni redak i je li naredba završila.</summary>
internal sealed record CadToolOutcome(CadToolEdit? Edit = null, string? Message = null, bool End = false)
{
    public static CadToolOutcome Nothing { get; } = new();

    public static CadToolOutcome Say(string message) => new(null, message);
}

/// <summary>Okolina naredbe: dokument, sloj za crtanje i (lijeno) trenutni odabir.</summary>
internal sealed class CadToolEnv(CadDocument document, string layer, Func<IReadOnlyList<CadEntity>> selected)
{
    public CadDocument Document { get; } = document;

    public string Layer { get; } = layer;

    public IReadOnlyList<CadEntity> Selected => selected();
}

/// <summary>
/// Naredba crtanja ili izmjene (stroj stanja). VM joj dostavlja točke, klikove na entitete, brojeve i ključne riječi, a ona vraća
/// <see cref="CadToolOutcome"/>. Naredba NIKAD ne mijenja dokument sama: izmjenu vraća VM-u, koji je primjenjuje atomarno.
/// Dok naredba nije potvrđena, u dokumentu nema ništa (Esc = bez ikakvih promjena).
/// </summary>
internal abstract class CadTool
{
    protected const int MaxPreviewEntities = 400;

    public abstract string Name { get; }

    public abstract string Prompt { get; }

    public abstract CadToolWants Wants { get; }

    /// <summary>Prima li naredba sada i običan broj (polumjer, kut, odmak).</summary>
    public virtual bool AcceptsNumber => false;

    /// <summary>Prethodna točka: baza za PER/TAN/PAR snap i za relativni unos (@dX,dY).</summary>
    public virtual Point2? BasePoint => null;

    public virtual CadToolOutcome Point(CadToolEnv env, Point2 point) => CadToolOutcome.Nothing;

    public virtual CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click) => CadToolOutcome.Nothing;

    public virtual CadToolOutcome Number(CadToolEnv env, double value) => CadToolOutcome.Say("Ovdje se broj ne očekuje.");

    public virtual CadToolOutcome Text(CadToolEnv env, string keyword) => CadToolOutcome.Say("Nepoznata opcija: " + keyword + ".");

    /// <summary>Enter (ili desni klik): potvrdi ili završi.</summary>
    public abstract CadToolOutcome Finish(CadToolEnv env);

    /// <summary>Pregled rezultata za trenutni položaj pokazivača (entiteti s Id 0; prazno = bez pregleda).</summary>
    public virtual IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor) => [];

    protected static CadPoint Cp(Point2 p) => new(p.X, p.Y);

    protected static double Distance(Point2 a, Point2 b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    protected static string Inv(FormattableString text) => FormattableString.Invariant(text);
}

// ======================================================================================== crtanje

/// <summary>
/// LINE i PLINE: niz točaka. Enter ili desni klik potvrđuju CIJELI niz kao jednu radnju (LINE: više dužina, PLINE: jedna polilinija);
/// C zatvara (najmanje 3 točke), U poništava zadnju točku, Esc odbacuje sve nepotvrđeno.
/// </summary>
internal sealed class CadLineTool(bool polyline) : CadTool
{
    private readonly List<Point2> _points = [];

    public override string Name => polyline ? "PLINE" : "LINE";

    public override CadToolWants Wants => CadToolWants.Point;

    public override Point2? BasePoint => _points.Count > 0 ? _points[^1] : null;

    public override string Prompt => _points.Count == 0
        ? Name + ": prva točka"
        : Name + ": sljedeća točka [C = zatvori, U = poništi točku, Enter = završi i spremi]";

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (_points.Count > 0 && Distance(_points[^1], point) < 1e-9)
        {
            return CadToolOutcome.Say("Točka se poklapa s prethodnom.");
        }

        _points.Add(point);
        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        switch (keyword)
        {
            case "U":
                if (_points.Count == 0)
                {
                    return CadToolOutcome.Say("Nema točke za poništavanje.");
                }

                _points.RemoveAt(_points.Count - 1);
                return CadToolOutcome.Say("Zadnja točka poništena.");
            case "C":
                return _points.Count < 3
                    ? CadToolOutcome.Say("Za zatvaranje trebaju barem tri točke.")
                    : Commit(env, closed: true);
            default:
                return base.Text(env, keyword);
        }
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        if (_points.Count >= 2)
        {
            return Commit(env, closed: false);
        }

        return new CadToolOutcome(null, _points.Count == 1 ? Name + ": premalo točaka, ništa nije nacrtano." : null, End: true);
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        var shown = new List<CadEntity>();
        for (var i = 1; i < _points.Count; i++)
        {
            shown.Add(new CadLine(0, env.Layer, Cp(_points[i - 1]), Cp(_points[i])));
        }

        if (_points.Count > 0 && Distance(_points[^1], cursor) > 1e-9)
        {
            shown.Add(new CadLine(0, env.Layer, Cp(_points[^1]), Cp(cursor)));
        }

        return shown;
    }

    private CadToolOutcome Commit(CadToolEnv env, bool closed)
    {
        var added = new List<CadEntity>();
        if (polyline)
        {
            added.Add(new CadPolyline(0, env.Layer, _points.Select(p => new CadVertex(p.X, p.Y, 0)).ToArray(), closed));
        }
        else
        {
            for (var i = 1; i < _points.Count; i++)
            {
                added.Add(new CadLine(0, env.Layer, Cp(_points[i - 1]), Cp(_points[i])));
            }

            if (closed)
            {
                added.Add(new CadLine(0, env.Layer, Cp(_points[^1]), Cp(_points[0])));
            }
        }

        var description = polyline
            ? Inv($"Crtanje: PLINE ({_points.Count} vrhova{(closed ? ", zatvorena" : string.Empty)})")
            : Inv($"Crtanje: LINE ({added.Count})");
        return new CadToolOutcome(new CadToolEdit([], added, [], description), "  " + description, End: true);
    }
}

/// <summary>CIRCLE: središte, pa polumjer (točka ili upisan broj).</summary>
internal sealed class CadCircleTool : CadTool
{
    private Point2? _center;

    public override string Name => "CIRCLE";

    public override CadToolWants Wants => CadToolWants.Point;

    public override bool AcceptsNumber => _center is not null;

    public override Point2? BasePoint => _center;

    public override string Prompt => _center is null ? "CIRCLE: središte" : "CIRCLE: polumjer (točka ili upišite broj)";

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (_center is not { } center)
        {
            _center = point;
            return CadToolOutcome.Nothing;
        }

        return Build(env, center, Distance(center, point));
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
        => _center is { } center ? Build(env, center, value) : base.Number(env, value);

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => _center is { } c && CadShapes.Circle(env.Layer, Cp(c), Distance(c, cursor)) is { } circle ? [circle] : [];

    private static CadToolOutcome Build(CadToolEnv env, Point2 center, double radius)
    {
        var circle = CadShapes.Circle(env.Layer, Cp(center), radius);
        if (circle is null)
        {
            return CadToolOutcome.Say("Polumjer mora biti veći od nule.");
        }

        var description = Inv($"Crtanje: CIRCLE (R {radius:0.###})");
        return new CadToolOutcome(new CadToolEdit([], [circle], [], description), "  " + description, End: true);
    }
}

/// <summary>RECT: dva nasuprotna kuta → zatvorena polilinija.</summary>
internal sealed class CadRectTool : CadTool
{
    private Point2? _first;

    public override string Name => "RECT";

    public override CadToolWants Wants => CadToolWants.Point;

    public override Point2? BasePoint => _first;

    public override string Prompt => _first is null ? "RECT: prvi kut" : "RECT: nasuprotni kut (ili @širina,visina)";

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (_first is not { } first)
        {
            _first = point;
            return CadToolOutcome.Nothing;
        }

        var rect = CadShapes.Rectangle(env.Layer, Cp(first), Cp(point));
        if (rect is null)
        {
            return CadToolOutcome.Say("Pravokutnik nulte širine ili visine; zadajte drugi kut.");
        }

        var description = Inv($"Crtanje: RECT ({Math.Abs(point.X - first.X):0.###} × {Math.Abs(point.Y - first.Y):0.###})");
        return new CadToolOutcome(new CadToolEdit([], [rect], [], description), "  " + description, End: true);
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => _first is { } f && CadShapes.Rectangle(env.Layer, Cp(f), Cp(cursor)) is { } rect ? [rect] : [];
}

/// <summary>ARC: tri točke — početak, točka na luku, kraj. Smjer luka određuje srednja točka.</summary>
internal sealed class CadArcTool : CadTool
{
    private readonly List<Point2> _points = [];

    public override string Name => "ARC";

    public override CadToolWants Wants => CadToolWants.Point;

    public override Point2? BasePoint => _points.Count > 0 ? _points[^1] : null;

    public override string Prompt => _points.Count switch
    {
        0 => "ARC: početna točka",
        1 => "ARC: druga točka na luku (smjer luka određuje ona)",
        _ => "ARC: završna točka",
    };

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (_points.Count > 0 && Distance(_points[^1], point) < 1e-9)
        {
            return CadToolOutcome.Say("Točka se poklapa s prethodnom.");
        }

        if (_points.Count < 2)
        {
            _points.Add(point);
            return CadToolOutcome.Nothing;
        }

        var arc = CadShapes.ArcThroughPoints(env.Layer, Cp(_points[0]), Cp(_points[1]), Cp(point));
        if (arc is null)
        {
            return CadToolOutcome.Say("Točke su u pravcu; luk nije moguć. Zadajte drugu završnu točku.");
        }

        var description = Inv($"Crtanje: ARC (R {arc.Radius:0.###})");
        return new CadToolOutcome(new CadToolEdit([], [arc], [], description), "  " + description, End: true);
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        if (_points.Count == 1)
        {
            return [new CadLine(0, env.Layer, Cp(_points[0]), Cp(cursor))];
        }

        if (_points.Count == 2)
        {
            return CadShapes.ArcThroughPoints(env.Layer, Cp(_points[0]), Cp(_points[1]), Cp(cursor)) is { } arc
                ? [arc]
                : [new CadLine(0, env.Layer, Cp(_points[0]), Cp(_points[1])), new CadLine(0, env.Layer, Cp(_points[1]), Cp(cursor))];
        }

        return [];
    }
}

/// <summary>ELLIPSE: krajevi jedne osi, pa udaljenost do druge osi (točka ili upisan broj = polovica druge osi).</summary>
internal sealed class CadEllipseTool : CadTool
{
    private readonly List<Point2> _points = [];

    public override string Name => "ELLIPSE";

    public override CadToolWants Wants => CadToolWants.Point;

    public override bool AcceptsNumber => _points.Count == 2;

    public override Point2? BasePoint => _points.Count switch
    {
        0 => null,
        1 => _points[0],
        _ => new Point2((_points[0].X + _points[1].X) / 2, (_points[0].Y + _points[1].Y) / 2),
    };

    public override string Prompt => _points.Count switch
    {
        0 => "ELLIPSE: prvi kraj osi",
        1 => "ELLIPSE: drugi kraj osi",
        _ => "ELLIPSE: polovica druge osi (točka ili upišite broj)",
    };

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (_points.Count == 1 && Distance(_points[0], point) < 1e-9)
        {
            return CadToolOutcome.Say("Točka se poklapa s prethodnom.");
        }

        if (_points.Count < 2)
        {
            _points.Add(point);
            return CadToolOutcome.Nothing;
        }

        return Build(env, point);
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        if (_points.Count != 2)
        {
            return base.Number(env, value);
        }

        // Upisani broj je polovica druge osi, okomito na zadanu os.
        var center = BasePoint!.Value;
        var vx = _points[1].X - center.X;
        var vy = _points[1].Y - center.Y;
        var len = Math.Sqrt((vx * vx) + (vy * vy));
        return Build(env, new Point2(center.X - (vy / len * value), center.Y + (vx / len * value)));
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        if (_points.Count == 1)
        {
            return [new CadLine(0, env.Layer, Cp(_points[0]), Cp(cursor))];
        }

        return _points.Count == 2 && CadShapes.Ellipse(env.Layer, Cp(_points[0]), Cp(_points[1]), Cp(cursor)) is { } e ? [e] : [];
    }

    private CadToolOutcome Build(CadToolEnv env, Point2 other)
    {
        var ellipse = CadShapes.Ellipse(env.Layer, Cp(_points[0]), Cp(_points[1]), Cp(other));
        if (ellipse is null)
        {
            return CadToolOutcome.Say("Druga os mora biti veća od nule.");
        }

        var description = Inv($"Crtanje: ELLIPSE ({ellipse.MajorRadius:0.###} × {ellipse.MinorRadius:0.###})");
        return new CadToolOutcome(new CadToolEdit([], [ellipse], [], description), "  " + description, End: true);
    }
}

// ======================================================================================== izmjena

/// <summary>
/// Zajednički dio naredbi koje rade nad odabranim objektima (MOVE, COPY, ROTATE, MIRROR): odabir (klik ili okvir, pa Enter; već
/// odabrani objekti se preuzimaju odmah), a zatim točke naredbe. Odabrani objekti se snimaju pri prijelazu iz odabira.
/// </summary>
internal abstract class CadSelectTool : CadTool
{
    protected enum Phase
    {
        Select,
        First,
        Second,
    }

    protected CadSelectTool(IReadOnlyList<CadEntity> preselected)
    {
        if (preselected.Count > 0)
        {
            Items = [.. preselected];
            CurrentPhase = Phase.First;
        }
    }

    protected Phase CurrentPhase { get; set; } = Phase.Select;

    protected List<CadEntity> Items { get; private set; } = [];

    protected Point2 First { get; set; }

    public override CadToolWants Wants => CurrentPhase == Phase.Select ? CadToolWants.Selection : CadToolWants.Point;

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        if (CurrentPhase != Phase.Select)
        {
            return new CadToolOutcome(null, null, End: true);
        }

        var chosen = env.Selected;
        if (chosen.Count == 0)
        {
            return CadToolOutcome.Say(Name + ": odaberite barem jedan objekt (klik ili okvir), pa Enter.");
        }

        Items = [.. chosen];
        CurrentPhase = Phase.First;
        return CadToolOutcome.Say(Inv($"  Odabrano: {Items.Count}"));
    }

    /// <summary>Transformira snimljene objekte; nepodržani tipovi (SPLINE) se preskaču i prijavljuju.</summary>
    protected (List<CadEntity> Result, string? SkippedNote) Transform(Func<CadEntity, CadEntity?> transform)
    {
        var result = new List<CadEntity>(Items.Count);
        var skipped = new List<string>();
        foreach (var item in Items)
        {
            if (transform(item) is { } changed)
            {
                result.Add(changed);
            }
            else
            {
                skipped.Add(item.TypeName);
            }
        }

        var note = skipped.Count == 0
            ? null
            : "  Preskočeno (nije podržano): " + string.Join(", ", skipped.GroupBy(x => x).Select(g => Inv($"{g.Key} ×{g.Count()}")));
        return (result, note);
    }

    protected IReadOnlyList<CadEntity> PreviewOf(Func<CadEntity, CadEntity?> transform)
    {
        if (Items.Count > MaxPreviewEntities)
        {
            return [];
        }

        var shown = new List<CadEntity>(Items.Count);
        foreach (var item in Items)
        {
            if (transform(item) is { } changed)
            {
                shown.Add(changed);
            }
        }

        return shown;
    }

    protected string SelectPrompt => Name + ": odaberite objekte (klik ili okvir), pa Enter";
}

/// <summary>MOVE: bazna točka, pa nova točka (ili @dX,dY). Odabrani entiteti zadržavaju Id i mjesto.</summary>
internal sealed class CadMoveTool(IReadOnlyList<CadEntity> preselected) : CadSelectTool(preselected)
{
    public override string Name => "MOVE";

    public override Point2? BasePoint => CurrentPhase == Phase.Second ? First : null;

    public override string Prompt => CurrentPhase switch
    {
        Phase.Select => SelectPrompt,
        Phase.First => "MOVE: bazna točka",
        _ => "MOVE: druga točka (ili @dX,dY)",
    };

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (CurrentPhase == Phase.First)
        {
            First = point;
            CurrentPhase = Phase.Second;
            return CadToolOutcome.Nothing;
        }

        var dx = point.X - First.X;
        var dy = point.Y - First.Y;
        if (Math.Abs(dx) < 1e-12 && Math.Abs(dy) < 1e-12)
        {
            return CadToolOutcome.Say("Pomak je nula; zadajte drugu točku.");
        }

        var (moved, note) = Transform(e => CadTransforms.Move(e, dx, dy));
        if (moved.Count == 0)
        {
            return new CadToolOutcome(null, "MOVE: nijedan odabrani entitet nije podržan.", End: true);
        }

        var description = Inv($"MOVE ({moved.Count})");
        return new CadToolOutcome(new CadToolEdit([], [], moved, description), CombineNotes("  " + description, note), End: true);
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => CurrentPhase == Phase.Second ? PreviewOf(e => CadTransforms.Move(e, cursor.X - First.X, cursor.Y - First.Y)) : [];

    internal static string CombineNotes(string main, string? note) => note is null ? main : main + "\n" + note;
}

/// <summary>COPY: bazna točka, pa jedno ili više odredišta (Enter završava). Svaka kopija je zasebna radnja Undo.</summary>
internal sealed class CadCopyTool(IReadOnlyList<CadEntity> preselected) : CadSelectTool(preselected)
{
    public override string Name => "COPY";

    public override Point2? BasePoint => CurrentPhase == Phase.Second ? First : null;

    public override string Prompt => CurrentPhase switch
    {
        Phase.Select => SelectPrompt,
        Phase.First => "COPY: bazna točka",
        _ => "COPY: druga točka (ili @dX,dY; Enter = završi)",
    };

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (CurrentPhase == Phase.First)
        {
            First = point;
            CurrentPhase = Phase.Second;
            return CadToolOutcome.Nothing;
        }

        var dx = point.X - First.X;
        var dy = point.Y - First.Y;
        if (Math.Abs(dx) < 1e-12 && Math.Abs(dy) < 1e-12)
        {
            return CadToolOutcome.Say("Pomak je nula; kopija bi pala točno na original.");
        }

        var (copies, note) = Transform(e => CadTransforms.Move(e, dx, dy));
        if (copies.Count == 0)
        {
            return new CadToolOutcome(null, "COPY: nijedan odabrani entitet nije podržan.", End: true);
        }

        var description = Inv($"COPY ({copies.Count})");
        return new CadToolOutcome(new CadToolEdit([], copies, [], description), CadMoveTool.CombineNotes("  " + description, note));
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => CurrentPhase == Phase.Second ? PreviewOf(e => CadTransforms.Move(e, cursor.X - First.X, cursor.Y - First.Y)) : [];
}

/// <summary>ROTATE: bazna točka, pa kut (klik određuje smjer od baze, ili upisani broj u stupnjevima, suprotno od kazaljke).</summary>
internal sealed class CadRotateTool(IReadOnlyList<CadEntity> preselected) : CadSelectTool(preselected)
{
    public override string Name => "ROTATE";

    public override bool AcceptsNumber => CurrentPhase == Phase.Second;

    public override Point2? BasePoint => CurrentPhase == Phase.Second ? First : null;

    public override string Prompt => CurrentPhase switch
    {
        Phase.Select => SelectPrompt,
        Phase.First => "ROTATE: bazna točka (središte rotacije)",
        _ => "ROTATE: kut — kliknite točku ili upišite stupnjeve (suprotno od kazaljke)",
    };

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (CurrentPhase == Phase.First)
        {
            First = point;
            CurrentPhase = Phase.Second;
            return CadToolOutcome.Nothing;
        }

        if (Distance(First, point) < 1e-9)
        {
            return CadToolOutcome.Say("Točka se poklapa s baznom; zadajte drugu točku ili kut.");
        }

        return Apply(Math.Atan2(point.Y - First.Y, point.X - First.X));
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
        => CurrentPhase == Phase.Second ? Apply(value * Math.PI / 180.0) : base.Number(env, value);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => CurrentPhase == Phase.Second && Distance(First, cursor) > 1e-9
            ? PreviewOf(e => CadTransforms.Rotate(e, Cp(First), Math.Atan2(cursor.Y - First.Y, cursor.X - First.X)))
            : [];

    private CadToolOutcome Apply(double radians)
    {
        var (rotated, note) = Transform(e => CadTransforms.Rotate(e, Cp(First), radians));
        if (rotated.Count == 0)
        {
            return new CadToolOutcome(null, "ROTATE: nijedan odabrani entitet nije podržan.", End: true);
        }

        var description = Inv($"ROTATE ({rotated.Count}, {radians * 180.0 / Math.PI:0.###}°)");
        return new CadToolOutcome(new CadToolEdit([], [], rotated, description), CadMoveTool.CombineNotes("  " + description, note), End: true);
    }
}

/// <summary>MIRROR: dvije točke osi zrcaljenja; stvaraju se zrcaljene KOPIJE, a izvornici ostaju (obrišite ih zasebno ako ne trebaju).</summary>
internal sealed class CadMirrorTool(IReadOnlyList<CadEntity> preselected) : CadSelectTool(preselected)
{
    public override string Name => "MIRROR";

    public override Point2? BasePoint => CurrentPhase == Phase.Second ? First : null;

    public override string Prompt => CurrentPhase switch
    {
        Phase.Select => SelectPrompt,
        Phase.First => "MIRROR: prva točka osi zrcaljenja",
        _ => "MIRROR: druga točka osi zrcaljenja",
    };

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (CurrentPhase == Phase.First)
        {
            First = point;
            CurrentPhase = Phase.Second;
            return CadToolOutcome.Nothing;
        }

        if (Distance(First, point) < 1e-9)
        {
            return CadToolOutcome.Say("Os zrcaljenja treba dvije različite točke.");
        }

        var (mirrored, note) = Transform(e => CadTransforms.Mirror(e, Cp(First), Cp(point)));
        if (mirrored.Count == 0)
        {
            return new CadToolOutcome(null, "MIRROR: nijedan odabrani entitet nije podržan.", End: true);
        }

        var description = Inv($"MIRROR ({mirrored.Count})");
        return new CadToolOutcome(
            new CadToolEdit([], mirrored, [], description),
            CadMoveTool.CombineNotes("  " + description + " (izvornici zadržani)", note),
            End: true);
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => CurrentPhase == Phase.Second && Distance(First, cursor) > 1e-9
            ? PreviewOf(e => CadTransforms.Mirror(e, Cp(First), Cp(cursor)))
            : [];
}

/// <summary>
/// OFFSET: odmak (broj ili dvije točke), pa klik na objekt, pa točka na strani odmaka. Ponavlja se za sljedeći objekt dok se
/// ne pritisne Enter/Esc. Nepodržani entiteti (elipsa, SPLINE, polilinija s lukovima) se odbijaju s razlogom.
/// </summary>
internal sealed class CadOffsetTool : CadTool
{
    private enum Step
    {
        Distance,
        Pick,
        Side,
    }

    private Step _step = Step.Distance;
    private double _distance;
    private Point2? _distanceBase;
    private CadEntity? _target;

    public override string Name => "OFFSET";

    public override CadToolWants Wants => _step == Step.Pick ? CadToolWants.Entity : CadToolWants.Point;

    public override bool AcceptsNumber => _step == Step.Distance;

    public override Point2? BasePoint => _step == Step.Distance ? _distanceBase : null;

    public override string Prompt => _step switch
    {
        Step.Distance => _distanceBase is null
            ? "OFFSET: odmak — upišite broj ili zadajte prvu točku"
            : "OFFSET: druga točka (udaljenost = odmak)",
        Step.Pick => Inv($"OFFSET {_distance:0.###}: kliknite objekt (Enter = završi)"),
        _ => "OFFSET: kliknite stranu na koju se pomiče",
    };

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (_step == Step.Distance)
        {
            if (_distanceBase is not { } first)
            {
                _distanceBase = point;
                return CadToolOutcome.Nothing;
            }

            _distanceBase = null;
            return SetDistance(Distance(first, point));
        }

        // Step.Side
        var result = CadOffset.TryOffset(_target!, Cp(point), _distance, out var reason);
        var target = _target!;
        _target = null;
        _step = Step.Pick;
        if (result is null)
        {
            return CadToolOutcome.Say("OFFSET: " + reason);
        }

        var description = Inv($"OFFSET: {target.TypeName} #{target.Id} ({_distance:0.###})");
        return new CadToolOutcome(new CadToolEdit([], [result], [], description), "  " + description);
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
        => _step == Step.Distance ? SetDistance(value) : base.Number(env, value);

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        var unsupported = Unsupported(entity);
        if (unsupported is not null)
        {
            return CadToolOutcome.Say("OFFSET: " + unsupported);
        }

        _target = entity;
        _step = Step.Side;
        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => _step == Step.Side && _target is { } target && CadOffset.TryOffset(target, Cp(cursor), _distance, out _) is { } shown
            ? [shown]
            : [];

    private CadToolOutcome SetDistance(double value)
    {
        if (!(value > 1e-9) || !double.IsFinite(value))
        {
            return CadToolOutcome.Say("Odmak mora biti veći od nule.");
        }

        _distance = value;
        _step = Step.Pick;
        return CadToolOutcome.Say(Inv($"  Odmak: {value:0.###}"));
    }

    private static string? Unsupported(CadEntity entity) => entity switch
    {
        CadEllipse => "elipsa nije podržana.",
        CadSpline => "SPLINE nije podržan.",
        CadPolyline p when p.Vertices.Any(v => Math.Abs(v.Bulge) > 1e-12) => "polilinije s lukovima (bulge) nisu podržane.",
        _ => null,
    };
}

/// <summary>TRIM (brzi način): rubovi su svi ostali entiteti; klik na dio mete uklanja dio između najbližih sjecišta. Ponavlja se do Enter/Esc.</summary>
internal sealed class CadTrimTool : CadTool
{
    public override string Name => "TRIM";

    public override CadToolWants Wants => CadToolWants.Entity;

    public override string Prompt => "TRIM: kliknite dio entiteta koji se uklanja (rubovi su svi ostali entiteti; Enter = završi)";

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        var result = CadTrim.Trim(env.Document, entity, Cp(click));
        if (!result.Success)
        {
            return CadToolOutcome.Say("TRIM: " + result.Failure);
        }

        var description = Inv($"TRIM: {entity.TypeName} #{entity.Id}");
        return new CadToolOutcome(new CadToolEdit([entity.Id], result.Pieces, [], description), "  " + description);
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);
}
