using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// BLOCK: naziv bloka, bazna točka, odabir objekata, Enter. Odabrani objekti postaju JEDNO umetanje bloka na istom mjestu
/// (kao „pretvori u blok" u AutoCAD-u); definicija ostaje u crtežu pa se blok može umetnuti ponovno (INSERT) i razbiti (EXPLODE).
/// Postojeći blok istog naziva se zamjenjuje (već umetnuta umetanja zadržavaju staru definiciju).
/// </summary>
internal sealed class CadBlockTool(IReadOnlyList<CadEntity> preselected) : CadTool
{
    private enum Stage
    {
        Name,
        Base,
        Select,
    }

    private Stage _stage = Stage.Name;
    private string _name = string.Empty;
    private Point2 _base;
    private List<CadEntity> _items = [.. preselected];

    public override string Name => "BLOCK";

    public override CadToolWants Wants => _stage == Stage.Select ? CadToolWants.Selection : CadToolWants.Point;

    public override bool AcceptsFreeText => _stage == Stage.Name;

    public override bool ClearsSelectionOnAbort => true;

    public override bool ClearsSelectionOnEnd => true;

    public override bool SupportsPreviousSelection => _stage == Stage.Select;

    public override string Prompt => _stage switch
    {
        Stage.Name => "BLOCK Unesite naziv bloka:",
        Stage.Base => "BLOCK Odredite baznu točku:",
        _ => "BLOCK Odaberite objekte (klik ili okvir) ili [ALL/P], pa Enter:",
    };

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        ArgumentNullException.ThrowIfNull(keyword);
        if (_stage != Stage.Name)
        {
            return base.Text(env, keyword);
        }

        var name = keyword.Trim();
        if (!CadBlockDefinition.IsValidName(name))
        {
            return CadToolOutcome.Say("  Neispravan naziv bloka (prazan ili sadrži < > / \\ \" : ; ? * | , = `).");
        }

        _name = name;
        _stage = Stage.Base;
        return env.Document.FindBlockDefinition(name) is null
            ? CadToolOutcome.Nothing
            : CadToolOutcome.Say("  Blok '" + name + "' već postoji i bit će zamijenjen.");
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (_stage != Stage.Base)
        {
            return CadToolOutcome.Nothing;
        }

        _base = point;
        if (_items.Count > 0)
        {
            return Create(env, _items);
        }

        _stage = Stage.Select;
        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        if (_stage != Stage.Select)
        {
            return new CadToolOutcome(null, null, End: true);
        }

        var chosen = env.Selected;
        if (chosen.Count == 0)
        {
            return CadToolOutcome.Say("BLOCK: odaberite barem jedan objekt (klik ili okvir), pa Enter.");
        }

        _items = [.. chosen];
        return Create(env, _items);
    }

    private CadToolOutcome Create(CadToolEnv env, List<CadEntity> chosen)
    {
        if (env.Document.FindBlockDefinition(_name) is not null)
        {
            return new CadToolOutcome(null, "BLOCK: blok naziva " + _name + " već postoji; odaberite drugi naziv.", End: true);
        }

        var basePoint = Cp(_base);
        var members = chosen.Select(e => e with { Id = 0 }).ToList();
        var definition = new CadBlockDefinition(_name, basePoint, members);
        env.Document.DefineBlock(definition);
        var insert = new CadInsert(0, env.Layer, definition, basePoint);
        var description = Inv($"BLOCK {_name} ({chosen.Count})");
        return new CadToolOutcome(new CadToolEdit([.. chosen.Select(e => e.Id)], [insert], [], description), "  " + description, End: true);
    }
}

/// <summary>
/// INSERT: naziv bloka (Enter ili ? ispisuje popis), točka umetanja, mjerilo i kut zakreta (Enter = 1 i 0). Negativno mjerilo umeće
/// zrcaljen blok. Umetanje je jedan objekt; razbija se naredbom EXPLODE, a u CAM stiže razbijeno u čiste konture.
/// </summary>
internal sealed class CadInsertTool : CadTool
{
    private enum Stage
    {
        Name,
        Point,
        Scale,
        Rotation,
    }

    private Stage _stage = Stage.Name;
    private CadBlockDefinition? _definition;
    private Point2 _at;
    private double _scale = 1.0;
    private bool _mirrored;

    public override string Name => "INSERT";

    public override CadToolWants Wants => CadToolWants.Point;

    public override bool AcceptsFreeText => _stage == Stage.Name;

    public override bool AcceptsNumber => _stage is Stage.Scale or Stage.Rotation;

    public override Point2? BasePoint => _stage is Stage.Scale or Stage.Rotation ? _at : null;

    public override string Prompt => _stage switch
    {
        Stage.Name => "INSERT Unesite naziv bloka ili [?]:",
        Stage.Point => "INSERT Odredite točku umetanja:",
        Stage.Scale => "INSERT Unesite mjerilo <1> (negativno = zrcaljeno):",
        _ => "INSERT Unesite kut zakreta <0>:",
    };

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        ArgumentNullException.ThrowIfNull(keyword);
        if (_stage != Stage.Name)
        {
            return base.Text(env, keyword);
        }

        var name = keyword.Trim();
        if (name.Length == 0 || name == "?")
        {
            return ListBlocks(env);
        }

        if (env.Document.FindBlockDefinition(name) is not { } found)
        {
            return CadToolOutcome.Say("  Blok '" + name + "' ne postoji. Enter ili ? ispisuje popis.");
        }

        _definition = found;
        _stage = Stage.Point;
        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (_stage != Stage.Point)
        {
            return CadToolOutcome.Nothing;
        }

        _at = point;
        _stage = Stage.Scale;
        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        switch (_stage)
        {
            case Stage.Scale:
                if (!double.IsFinite(value) || Math.Abs(value) < 1e-9)
                {
                    return CadToolOutcome.Say("  Mjerilo mora biti različito od nule.");
                }

                _scale = Math.Abs(value);
                _mirrored = value < 0;
                _stage = Stage.Rotation;
                return CadToolOutcome.Nothing;
            case Stage.Rotation:
                return Create(env, value);
            default:
                return base.Number(env, value);
        }
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        switch (_stage)
        {
            case Stage.Name:
                return env.Document.BlockDefinitions.Count == 0 && _definition is null
                    ? new CadToolOutcome(null, "INSERT: crtež nema definiranih blokova (BLOCK ih stvara).", End: true)
                    : ListBlocks(env);
            case Stage.Scale:
                _stage = Stage.Rotation; // Enter = mjerilo 1
                return CadToolOutcome.Nothing;
            case Stage.Rotation:
                return Create(env, 0.0); // Enter = kut 0
            default:
                return new CadToolOutcome(null, null, End: true);
        }
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => _definition is { } def && _stage == Stage.Point
            ? [new CadInsert(0, env.Layer, def, Cp(cursor))]
            : _definition is { } scaled && _stage is Stage.Scale or Stage.Rotation
                ? [new CadInsert(0, env.Layer, scaled, Cp(_at), _scale, _stage == Stage.Rotation ? AngleTo(cursor) : 0.0, _mirrored)]
                : [];

    private static CadToolOutcome ListBlocks(CadToolEnv env)
    {
        var names = env.Document.BlockDefinitions.Where(b => !b.IsAnonymous).Select(b => b.Name).ToList();
        return CadToolOutcome.Say(names.Count == 0 ? "  Crtež nema definiranih blokova." : "  Blokovi: " + string.Join(", ", names));
    }

    private double AngleTo(Point2 cursor)
        => Math.Atan2(cursor.Y - _at.Y, cursor.X - _at.X) * 180.0 / Math.PI;

    private CadToolOutcome Create(CadToolEnv env, double rotationDegrees)
    {
        if (_definition is not { } definition)
        {
            return new CadToolOutcome(null, null, End: true);
        }

        var rotation = ((rotationDegrees % 360.0) + 360.0) % 360.0;
        var insert = new CadInsert(0, env.Layer, definition, Cp(_at), _scale, rotation, _mirrored);
        var description = Inv($"INSERT {definition.Name}");
        return new CadToolOutcome(new CadToolEdit([], [insert], [], description), "  " + description, End: true);
    }
}

/// <summary>
/// WBLOCK: putanja datoteke (.dxf ili .dwg; bez nastavka .dxf), bazna točka, odabir objekata, Enter. Odabrani objekti se zapisuju
/// kao samostalan crtež s ishodištem u baznoj točki; crtež se ne mijenja. Zapis obavlja <paramref name="write"/> (vraća poruku
/// greške ili <c>null</c> kad je uspio).
/// </summary>
internal sealed class CadWblockTool(IReadOnlyList<CadEntity> preselected, Func<string, CadPoint, IReadOnlyList<CadEntity>, string?> write) : CadTool
{
    private enum Stage
    {
        File,
        Base,
        Select,
    }

    private Stage _stage = Stage.File;
    private string _path = string.Empty;
    private Point2 _base;
    private List<CadEntity> _items = [.. preselected];

    public override string Name => "WBLOCK";

    public override CadToolWants Wants => _stage == Stage.Select ? CadToolWants.Selection : CadToolWants.Point;

    public override bool AcceptsFreeText => _stage == Stage.File;

    public override bool ClearsSelectionOnAbort => true;

    public override bool ClearsSelectionOnEnd => true;

    public override bool SupportsPreviousSelection => _stage == Stage.Select;

    public override string Prompt => _stage switch
    {
        Stage.File => "WBLOCK Unesite putanju datoteke (.dwg ili .dxf):",
        Stage.Base => "WBLOCK Odredite baznu točku:",
        _ => "WBLOCK Odaberite objekte (klik ili okvir) ili [ALL/P], pa Enter:",
    };

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        ArgumentNullException.ThrowIfNull(keyword);
        if (_stage != Stage.File)
        {
            return base.Text(env, keyword);
        }

        var path = keyword.Trim().Trim('"');
        if (path.Length == 0 || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            return CadToolOutcome.Say("  Neispravna putanja datoteke.");
        }

        if (!path.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase))
        {
            path += ".dwg";
        }

        _path = path;
        _stage = Stage.Base;
        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (_stage != Stage.Base)
        {
            return CadToolOutcome.Nothing;
        }

        _base = point;
        if (_items.Count > 0)
        {
            return Write(_items);
        }

        _stage = Stage.Select;
        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        if (_stage != Stage.Select)
        {
            return new CadToolOutcome(null, null, End: true);
        }

        var chosen = env.Selected;
        if (chosen.Count == 0)
        {
            return CadToolOutcome.Say("WBLOCK: odaberite barem jedan objekt (klik ili okvir), pa Enter.");
        }

        _items = [.. chosen];
        return Write(_items);
    }

    private CadToolOutcome Write(List<CadEntity> chosen)
    {
        var error = write(_path, Cp(_base), chosen);
        return error is null
            ? new CadToolOutcome(null, Inv($"  WBLOCK: zapisano {chosen.Count} objekata u {_path}"), End: true)
            : new CadToolOutcome(null, "WBLOCK: " + error, End: true);
    }
}
