using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// Osnova naredbi kotiranja: stvaranje kote s aktivnim stilom i slojem, zajednički tekst kote (opcija T) i pomoćne funkcije.
/// Sve naredbe kotiranja koriste ISTI model (<see cref="CadDimension"/>) — razlikuju se samo u tome kako prikupljaju točke.
/// </summary>
internal abstract class CadDimTool : CadTool
{
    private bool _awaitText;

    /// <summary>Zamjenski tekst kote (opcija T); <c>null</c> = izmjerena vrijednost.</summary>
    protected string? TextOverride { get; private set; }

    public override bool AcceptsFreeText => _awaitText;

    protected static CadDimension Create(CadToolEnv env, CadDimKind kind, CadPoint p1, CadPoint p2, CadPoint p3, CadPoint p4)
        => new(0, env.Layer, kind, env.DimStyle, p1, p2, p3, p4);

    protected static CadToolOutcome Place(CadDimension dim, string name, bool end, bool continueGroup = false, string? message = null)
        => new(new CadToolEdit([], [dim], [], "Kota: " + name, continueGroup), message, end);

    protected static Point2 ToPoint(CadPoint p) => new(p.X, p.Y);

    /// <summary>Ključna riječ T: sljedeći unos je tekst kote. Vraća <c>true</c> kad je riječ obrađena.</summary>
    protected bool TryTextKeyword(string keyword, out CadToolOutcome outcome)
    {
        outcome = CadToolOutcome.Nothing;
        if (!string.Equals(keyword, "T", StringComparison.Ordinal))
        {
            return false;
        }

        _awaitText = true;
        outcome = CadToolOutcome.Say("  Unesite tekst kote (<> = izmjerena vrijednost, razmak = bez teksta):");
        return true;
    }

    /// <summary>Slobodan tekst nakon opcije T; <c>false</c> kad se tekst ne očekuje.</summary>
    protected bool TryAcceptText(string input)
    {
        if (!_awaitText)
        {
            return false;
        }

        _awaitText = false;
        TextOverride = input.Length == 0 ? null : input;
        return true;
    }

    protected string TextHint => TextOverride is null ? string.Empty : " (tekst: " + TextOverride + ")";

    /// <summary>Entitet je pogodan za mjerenje kružnice/luka (polumjer, promjer, oznaka središta).</summary>
    protected static bool TryRound(CadEntity entity, out CadPoint center, out double radius)
    {
        switch (entity)
        {
            case CadCircle c:
                center = c.Center;
                radius = c.Radius;
                return true;
            case CadArc a:
                center = a.Center;
                radius = a.Radius;
                return true;
            default:
                center = default;
                radius = 0;
                return false;
        }
    }
}

/// <summary>
/// DIMLINEAR / DIMALIGNED: dvije točke pomoćnih linija (ili Enter pa odabir dužine, luka ili ravnog segmenta polilinije), zatim
/// položaj kotne linije. Linearna kota sama bira vodoravnu/okomitu orijentaciju prema položaju pokazivača (opcije H, V, R ga
/// nadjačavaju). Točke zadane snapom na krajnju točku/sredinu/središte postaju ASOCIJATIVNE (kota prati izmjenu geometrije).
/// </summary>
internal sealed class CadDimLinearTool(bool aligned) : CadDimTool
{
    private enum Stage
    {
        First,
        Second,
        Location,
    }

    private Stage _stage = Stage.First;
    private bool _objectMode;
    private CadPoint _p1;
    private CadPoint _p2;
    private CadDimLink? _link1;
    private CadDimLink? _link2;
    private char _force;
    private double _rotation;
    private bool _awaitRotation;

    public override string Name => aligned ? "DIMALIGNED" : "DIMLINEAR";

    public override CadToolWants Wants => _objectMode && _stage == Stage.First ? CadToolWants.Entity : CadToolWants.Point;

    public override bool AcceptsNumber => _awaitRotation;

    public override Point2? BasePoint => _stage == Stage.Second ? ToPoint(_p1) : null;

    public override string Prompt => _stage switch
    {
        Stage.First => _objectMode
            ? Name + " Odaberite dužinu, luk ili ravni segment polilinije:"
            : Name + " Odredite početak prve pomoćne linije ili <odaberite objekt> (Enter):",
        Stage.Second => Name + " Odredite početak druge pomoćne linije:",
        _ => _awaitRotation
            ? Name + " Unesite kut kotne linije (stupnjevi):"
            : aligned
                ? Name + " Odredite položaj kotne linije ili [T]:"
                : Name + " Odredite položaj kotne linije ili [T/H/V/R]:",
    };

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        var p = Cp(point);
        switch (_stage)
        {
            case Stage.First:
                _p1 = p;
                _stage = Stage.Second;
                return CadToolOutcome.Nothing;
            case Stage.Second:
                if (Distance(ToPoint(_p1), point) < 1e-9)
                {
                    return CadToolOutcome.Say("Točka se poklapa s prvom.");
                }

                _p2 = p;
                _stage = Stage.Location;
                return CadToolOutcome.Nothing;
            default:
                return Place(AutoLinked(env, Build(env, p)), Name, end: true);
        }
    }

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        if (!_objectMode || _stage != Stage.First)
        {
            return CadToolOutcome.Nothing;
        }

        switch (entity)
        {
            case CadLine line:
                Take(line.Start, line.End, new CadDimLink(line.Id, 0), new CadDimLink(line.Id, 1));
                return CadToolOutcome.Nothing;
            case CadArc arc:
            {
                var keys = CadKeyPoints.Of(arc);
                Take(keys[1], keys[2], new CadDimLink(arc.Id, 1), new CadDimLink(arc.Id, 2));
                return CadToolOutcome.Nothing;
            }

            case CadPolyline poly when NearestStraightSegment(poly, Cp(click), out var i, out var j):
                Take(new CadPoint(poly.Vertices[i].X, poly.Vertices[i].Y), new CadPoint(poly.Vertices[j].X, poly.Vertices[j].Y),
                    new CadDimLink(poly.Id, i), new CadDimLink(poly.Id, j));
                return CadToolOutcome.Nothing;
            default:
                return CadToolOutcome.Say("Odaberite dužinu, luk ili ravni segment polilinije.");
        }
    }

    private void Take(CadPoint a, CadPoint b, CadDimLink la, CadDimLink lb)
    {
        _p1 = a;
        _p2 = b;
        _link1 = la;
        _link2 = lb;
        _objectMode = false;
        _stage = Stage.Location;
    }

    private static bool NearestStraightSegment(CadPolyline poly, CadPoint click, out int first, out int second)
    {
        first = -1;
        second = -1;
        var best = double.PositiveInfinity;
        var n = poly.Vertices.Count;
        var count = poly.Closed ? n : n - 1;
        for (var i = 0; i < count; i++)
        {
            var a = poly.Vertices[i];
            if (Math.Abs(a.Bulge) > 1e-12)
            {
                continue;
            }

            var j = (i + 1) % n;
            var b = poly.Vertices[j];
            var d = DistanceToSegment(a.X, a.Y, b.X, b.Y, click);
            if (d < best)
            {
                best = d;
                first = i;
                second = j;
            }
        }

        return first >= 0;
    }

    private static double DistanceToSegment(double ax, double ay, double bx, double by, CadPoint p)
    {
        var dx = bx - ax;
        var dy = by - ay;
        var len2 = (dx * dx) + (dy * dy);
        var t = len2 <= 0 ? 0 : Math.Clamp((((p.X - ax) * dx) + ((p.Y - ay) * dy)) / len2, 0, 1);
        var qx = ax + (t * dx) - p.X;
        var qy = ay + (t * dy) - p.Y;
        return Math.Sqrt((qx * qx) + (qy * qy));
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        if (!_awaitRotation)
        {
            return base.Number(env, value);
        }

        _awaitRotation = false;
        _rotation = value;
        _force = 'R';
        return CadToolOutcome.Say(Inv($"  Kut kotne linije: {value:0.###}°"));
    }

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        if (TryAcceptText(keyword))
        {
            return CadToolOutcome.Say("  Tekst kote: " + (TextOverride ?? "<>"));
        }

        if (_stage != Stage.Location)
        {
            return base.Text(env, keyword);
        }

        if (TryTextKeyword(keyword, out var outcome))
        {
            return outcome;
        }

        if (!aligned)
        {
            switch (keyword)
            {
                case "H":
                    _force = 'H';
                    return CadToolOutcome.Say("  Vodoravna kota.");
                case "V":
                    _force = 'V';
                    return CadToolOutcome.Say("  Okomita kota.");
                case "R":
                    _awaitRotation = true;
                    return CadToolOutcome.Say("  Unesite kut kotne linije (stupnjevi):");
                default:
                    break;
            }
        }

        return base.Text(env, keyword);
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        if (_stage == Stage.First && !_objectMode)
        {
            _objectMode = true; // Enter na prvom upitu: odabir objekta umjesto dviju točaka
            return CadToolOutcome.Nothing;
        }

        return new CadToolOutcome(null, null, End: true);
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        var c = Cp(cursor);
        return _stage switch
        {
            Stage.Second when Distance(ToPoint(_p1), cursor) > 1e-9 => [new CadLine(0, env.Layer, _p1, c)],
            Stage.Location => [Build(env, c)],
            _ => [],
        };
    }

    private static CadDimension AutoLinked(CadToolEnv env, CadDimension dim) => CadDimAssociation.AutoLink(dim, env.Document.Entities);

    private CadDimension Build(CadToolEnv env, CadPoint location)
    {
        var rotation = 0.0;
        if (!aligned)
        {
            rotation = _force switch
            {
                'H' => 0.0,
                'V' => 90.0,
                'R' => _rotation,
                _ => AutoRotation(_p1, _p2, location),
            };
        }

        return Create(env, aligned ? CadDimKind.Aligned : CadDimKind.Linear, _p1, _p2, location, default) with
        {
            Rotation = rotation,
            TextOverride = TextOverride,
            Link1 = _link1,
            Link2 = _link2,
        };
    }

    /// <summary>
    /// Vodoravna kota kad je pokazivač iznad/ispod pomoćnih točaka, okomita kad je lijevo/desno (kao u AutoCAD-u): odlučuje na kojoj
    /// je osi pokazivač dalje od okvira kojeg razapinju dvije točke.
    /// </summary>
    internal static double AutoRotation(CadPoint a, CadPoint b, CadPoint cursor)
    {
        var xMin = Math.Min(a.X, b.X);
        var xMax = Math.Max(a.X, b.X);
        var yMin = Math.Min(a.Y, b.Y);
        var yMax = Math.Max(a.Y, b.Y);
        var outX = Math.Max(Math.Max(xMin - cursor.X, cursor.X - xMax), 0.0);
        var outY = Math.Max(Math.Max(yMin - cursor.Y, cursor.Y - yMax), 0.0);
        return outY >= outX ? 0.0 : 90.0;
    }
}

/// <summary>
/// DIMCONTINUE / DIMBASELINE: nastavlja zadnju linearnu (ili kutnu) kotu. Nastavna kota počinje na drugoj pomoćnoj liniji prethodne
/// i leži na ISTOJ kotnoj liniji; bazna kota ima isto ishodište kao prethodna, a kotna linija je pomaknuta za razmak stila (DIMDLI).
/// Nova kota je vezana na prethodnu (dijeli točku i vezu). Nakon svake točke naredba ostaje aktivna; U poništava zadnju kotu,
/// S odabire drugu osnovnu kotu, Enter završava. Sve kote jedne naredbe su jedan korak Undo-a.
/// </summary>
internal sealed class CadDimChainTool(bool baseline, CadDocument document) : CadDimTool
{
    private readonly List<int> _created = [];
    private readonly List<CadDimension> _bases = [];
    private CadDimension? _base = LastChainable(document);
    private bool _selecting;

    public override string Name => baseline ? "DIMBASELINE" : "DIMCONTINUE";

    public override CadToolWants Wants => _base is null || _selecting ? CadToolWants.Entity : CadToolWants.Point;

    public override Point2? BasePoint => _base is null || _selecting ? null : ToPoint(_base.Kind == CadDimKind.Angular ? _base.P1 : (baseline ? _base.P1 : _base.P2));

    public override string Prompt => _base is null || _selecting
        ? Name + " Odaberite osnovnu kotu:"
        : _base.Kind == CadDimKind.Angular
            ? Name + " Odredite točku drugog kraka kuta ili [U/S]:"
            : Name + " Odredite početak druge pomoćne linije ili [U/S]:";

    private static CadDimension? LastChainable(CadDocument doc)
    {
        for (var i = doc.Entities.Count - 1; i >= 0; i--)
        {
            if (doc.Entities[i] is CadDimension { Kind: CadDimKind.Linear or CadDimKind.Aligned or CadDimKind.Angular } d)
            {
                return d;
            }
        }

        return null;
    }

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        if (!(_base is null || _selecting))
        {
            return CadToolOutcome.Nothing;
        }

        if (entity is not CadDimension { Kind: CadDimKind.Linear or CadDimKind.Aligned or CadDimKind.Angular } dim)
        {
            return CadToolOutcome.Say("Odaberite linearnu, poravnatu ili kutnu kotu.");
        }

        var chosen = dim;
        if (dim.Kind != CadDimKind.Angular)
        {
            // Klik bliže prvoj pomoćnoj liniji: kota se promatra obrnuto (nastavlja se s te strane).
            var c = Cp(click);
            if (Dist(c, dim.P1) < Dist(c, dim.P2))
            {
                chosen = dim with { P1 = dim.P2, P2 = dim.P1, Link1 = dim.Link2, Link2 = dim.Link1 };
            }
        }

        _base = chosen;
        _selecting = false;
        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        switch (keyword)
        {
            case "S":
                _selecting = true;
                return CadToolOutcome.Nothing;
            case "U":
                return Undo();
            default:
                return base.Text(env, keyword);
        }
    }

    public override CadToolOutcome? UndoStep(CadToolEnv env) => _created.Count == 0 ? null : Undo();

    private CadToolOutcome Undo()
    {
        if (_created.Count == 0)
        {
            return CadToolOutcome.Say("Nema kote za poništavanje.");
        }

        var id = _created[^1];
        _created.RemoveAt(_created.Count - 1);
        _base = _bases[^1];
        _bases.RemoveAt(_bases.Count - 1);
        return new CadToolOutcome(new CadToolEdit([id], [], [], "Kota: " + Name, ContinueGroup: true), "  Zadnja kota poništena.");
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (_base is null || _selecting)
        {
            return CadToolOutcome.Say("Najprije odaberite osnovnu kotu.");
        }

        var dim = Next(env, _base, Cp(point));
        if (dim is null)
        {
            return CadToolOutcome.Say("Točka se poklapa s prethodnom.");
        }

        return Place(CadDimAssociation.AutoLink(dim, env.Document.Entities), Name, end: false, continueGroup: _created.Count > 0);
    }

    public override void Committed(IReadOnlyList<CadEntity> added)
    {
        if (added.Count == 1 && added[0] is CadDimension created && _base is not null)
        {
            _bases.Add(_base);
            _created.Add(created.Id);
            _base = created;
        }
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => _base is not null && !_selecting && Next(env, _base, Cp(cursor)) is { } dim ? [dim] : [];

    private CadDimension? Next(CadToolEnv env, CadDimension b, CadPoint p)
    {
        var style = b.Style;
        var spacing = style.Scaled(style.BaselineSpacing);
        return b.Kind == CadDimKind.Angular ? NextAngular(env, b, p, spacing) : NextLinear(env, b, p, spacing);
    }

    private CadDimension? NextLinear(CadToolEnv env, CadDimension b, CadPoint p, double spacing)
    {
        var origin = baseline ? b.P1 : b.P2;
        var originLink = baseline ? b.Link1 : b.Link2;
        if (Dist(origin, p) < 1e-9)
        {
            return null;
        }

        // Normala kotne linije osnovne kote (u smjeru u kojem leži kotna linija) i potpisani razmak kotne linije od ishodišta.
        var baseNormal = LinearNormal(b);
        var offset = ((b.P3.X - origin.X) * baseNormal.X) + ((b.P3.Y - origin.Y) * baseNormal.Y);
        var normal = baseNormal;
        if (b.Kind == CadDimKind.Aligned)
        {
            var dx = p.X - origin.X;
            var dy = p.Y - origin.Y;
            var len = Math.Sqrt((dx * dx) + (dy * dy));
            normal = new CadPoint(-dy / len, dx / len);
            if ((normal.X * baseNormal.X) + (normal.Y * baseNormal.Y) < 0)
            {
                normal = new CadPoint(-normal.X, -normal.Y);
            }
        }

        var distance = baseline ? offset + (offset < 0 ? -spacing : spacing) : offset;
        var location = new CadPoint(origin.X + (normal.X * distance), origin.Y + (normal.Y * distance));
        return new CadDimension(0, env.Layer, b.Kind, b.Style, origin, p, location, default)
        {
            Rotation = b.Rotation,
            Link1 = originLink,
        };
    }

    private static CadPoint LinearNormal(CadDimension b)
    {
        double ux;
        double uy;
        if (b.Kind == CadDimKind.Linear)
        {
            var theta = b.Rotation * Math.PI / 180.0;
            ux = Math.Cos(theta);
            uy = Math.Sin(theta);
        }
        else
        {
            var dx = b.P2.X - b.P1.X;
            var dy = b.P2.Y - b.P1.Y;
            var len = Math.Sqrt((dx * dx) + (dy * dy));
            ux = len > 0 ? dx / len : 1.0;
            uy = len > 0 ? dy / len : 0.0;
        }

        return new CadPoint(-uy, ux);
    }

    private CadDimension? NextAngular(CadToolEnv env, CadDimension b, CadPoint p, double spacing)
    {
        if (!b.TryGetAngularArc(out var start, out var sweep))
        {
            return null;
        }

        var v = b.P1;
        var length = Math.Max(Dist(v, b.P2), Dist(v, b.P3));
        var radius = Dist(v, b.P4);
        if (radius < 1e-9)
        {
            radius = length;
        }

        var startIsP2 = AngleClose(start, Math.Atan2(b.P2.Y - v.Y, b.P2.X - v.X));
        var ray = baseline ? start : start + sweep;
        var first = new CadPoint(v.X + (length * Math.Cos(ray)), v.Y + (length * Math.Sin(ray)));
        var firstLink = baseline
            ? (startIsP2 ? b.Link2 : b.Link3)
            : (startIsP2 ? b.Link3 : b.Link2);
        var second = p;
        var a1 = Math.Atan2(first.Y - v.Y, first.X - v.X);
        var a2 = Math.Atan2(second.Y - v.Y, second.X - v.X);
        var span = (a2 - a1) % (2 * Math.PI);
        if (span < 0)
        {
            span += 2 * Math.PI;
        }

        if (span < 1e-9)
        {
            return null;
        }

        var arcRadius = baseline ? radius + spacing : radius;
        var mid = a1 + (span / 2);
        var through = new CadPoint(v.X + (arcRadius * Math.Cos(mid)), v.Y + (arcRadius * Math.Sin(mid)));
        return new CadDimension(0, env.Layer, CadDimKind.Angular, b.Style, v, first, second, through)
        {
            Link1 = b.Link1,
            Link2 = firstLink,
        };
    }

    private static bool AngleClose(double a, double b)
    {
        var d = (a - b) % (2 * Math.PI);
        if (d < 0)
        {
            d += 2 * Math.PI;
        }

        return d < 1e-6 || d > (2 * Math.PI) - 1e-6;
    }

    private static double Dist(CadPoint a, CadPoint b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }
}

/// <summary>DIMRADIUS / DIMDIAMETER: odabir kružnice ili luka, zatim položaj kotne linije (smjer od središta). Kota prati kružnicu/luk.</summary>
internal sealed class CadDimRadialTool(bool diameter) : CadDimTool
{
    private CadEntity? _target;
    private CadPoint _center;
    private double _radius;

    public override string Name => diameter ? "DIMDIAMETER" : "DIMRADIUS";

    public override CadToolWants Wants => _target is null ? CadToolWants.Entity : CadToolWants.Point;

    public override Point2? BasePoint => _target is null ? null : ToPoint(_center);

    public override string Prompt => _target is null
        ? Name + " Odaberite luk ili kružnicu:"
        : Name + " Odredite položaj kotne linije ili [T]:" + TextHint;

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        if (_target is not null)
        {
            return CadToolOutcome.Nothing;
        }

        if (!TryRound(entity, out var center, out var radius))
        {
            return CadToolOutcome.Say("Odaberite luk ili kružnicu.");
        }

        _target = entity;
        _center = center;
        _radius = radius;
        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
        => _target is null ? CadToolOutcome.Say("Najprije odaberite luk ili kružnicu.") : Place(Build(env, Cp(point)), Name, end: true);

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        if (TryAcceptText(keyword))
        {
            return CadToolOutcome.Say("  Tekst kote: " + (TextOverride ?? "<>"));
        }

        return _target is not null && TryTextKeyword(keyword, out var outcome) ? outcome : base.Text(env, keyword);
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => _target is null ? [] : [Build(env, Cp(cursor))];

    private CadDimension Build(CadToolEnv env, CadPoint location)
    {
        var dx = location.X - _center.X;
        var dy = location.Y - _center.Y;
        var len = Math.Sqrt((dx * dx) + (dy * dy));
        var ux = len > 1e-12 ? dx / len : 1.0;
        var uy = len > 1e-12 ? dy / len : 0.0;
        var onCircle = new CadPoint(_center.X + (ux * _radius), _center.Y + (uy * _radius));
        return Create(env, diameter ? CadDimKind.Diameter : CadDimKind.Radius, _center, onCircle, default, default) with
        {
            TextOverride = TextOverride,
            Link1 = new CadDimLink(_target!.Id, CadDimLink.WholeEntity),
        };
    }
}

/// <summary>DIMARC: duljina kružnog luka. Odabir luka, zatim položaj kotnog luka (polumjer). Kota prati luk (središte, početak, kraj).</summary>
internal sealed class CadDimArcTool : CadDimTool
{
    private CadArc? _arc;

    public override string Name => "DIMARC";

    public override CadToolWants Wants => _arc is null ? CadToolWants.Entity : CadToolWants.Point;

    public override Point2? BasePoint => _arc is null ? null : ToPoint(_arc.Center);

    public override string Prompt => _arc is null
        ? "DIMARC Odaberite kružni luk:"
        : "DIMARC Odredite položaj kotnog luka ili [T]:" + TextHint;

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        if (_arc is not null)
        {
            return CadToolOutcome.Nothing;
        }

        if (entity is not CadArc arc)
        {
            return CadToolOutcome.Say("Odaberite kružni luk.");
        }

        _arc = arc;
        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
        => _arc is null ? CadToolOutcome.Say("Najprije odaberite kružni luk.") : Place(Build(env, Cp(point)), Name, end: true);

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        if (TryAcceptText(keyword))
        {
            return CadToolOutcome.Say("  Tekst kote: " + (TextOverride ?? "<>"));
        }

        return _arc is not null && TryTextKeyword(keyword, out var outcome) ? outcome : base.Text(env, keyword);
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => _arc is null ? [] : [Build(env, Cp(cursor))];

    private CadDimension Build(CadToolEnv env, CadPoint location)
    {
        var arc = _arc!;
        var keys = CadKeyPoints.Of(arc); // središte, početak, kraj, sredina
        return Create(env, CadDimKind.Arc, keys[0], keys[1], keys[2], location) with
        {
            TextOverride = TextOverride,
            Link1 = new CadDimLink(arc.Id, 0),
            Link2 = new CadDimLink(arc.Id, 1),
            Link3 = new CadDimLink(arc.Id, 2),
        };
    }
}

/// <summary>DIMCENTER: oznaka središta kružnice ili luka (križić, ili središnje linije za negativni DIMCEN) kao obične dužine.</summary>
internal sealed class CadDimCenterTool : CadDimTool
{
    public override string Name => "DIMCENTER";

    public override CadToolWants Wants => CadToolWants.Entity;

    public override string Prompt => "DIMCENTER Odaberite luk ili kružnicu:";

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        if (!TryRound(entity, out var c, out var r))
        {
            return CadToolOutcome.Say("Odaberite luk ili kružnicu.");
        }

        var style = env.DimStyle;
        var size = style.Scaled(Math.Abs(style.CenterMarkSize));
        if (size < 1e-12)
        {
            return CadToolOutcome.Say("Veličina oznake središta u stilu je nula.");
        }

        // Osni križić: svjetla oznaka središta ide na sloj AXIS (crven, CENTER) — stvara ga StartTool pri prvom pokretanju.
        var arm = style.CenterMarkSize < 0 ? r + size : size;
        CadEntity[] lines =
        [
            new CadLine(0, env.Layer, new CadPoint(c.X - arm, c.Y), new CadPoint(c.X + arm, c.Y)),
            new CadLine(0, env.Layer, new CadPoint(c.X, c.Y - arm), new CadPoint(c.X, c.Y + arm)),
        ];
        return new CadToolOutcome(new CadToolEdit([], lines, [], "Kota: DIMCENTER"), null, End: true);
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);
}

/// <summary>
/// DIMANGULAR: kut između dviju dužina (odabir), kut luka (odabir) ili kut zadan trima točkama (Enter: vrh, dva kraka). Zatim položaj
/// kotnog luka; položaj određuje i kvadrant (kao u AutoCAD-u). Kut zadan dužinama prati njihovo sjecište.
/// </summary>
internal sealed class CadDimAngularTool : CadDimTool
{
    private enum Stage
    {
        First,
        Second,
        Vertex,
        RayA,
        RayB,
        Location,
    }

    private Stage _stage = Stage.First;
    private CadLine? _line1;
    private CadLine? _line2;
    private CadArc? _arc;
    private CadPoint _vertex;
    private CadPoint _a;
    private CadPoint _b;
    private CadPoint _lineVertex;

    // Ravni segment polilinije (npr. stranica pravokutnika) mjeri se kao dužina; Index >= 0 = segment polilinije (kota nije asocijativna).
    private (int Id, int Index) _key1;
    private (int Id, int Index) _key2;

    /// <summary>Odabrani objekti (prva i druga dužina ili luk) ističu se žuto dok traje naredba, da se vidi što se mjeri.</summary>
    public override IReadOnlyList<CadEntity> Emphasized
    {
        get
        {
            var list = new List<CadEntity>(2);
            if (_line1 is not null)
            {
                list.Add(_line1);
            }

            if (_line2 is not null)
            {
                list.Add(_line2);
            }

            if (_arc is not null)
            {
                list.Add(_arc);
            }

            return list;
        }
    }

    public override uint? EmphasisRgb => 0xFFFFD400u;

    public override string Name => "DIMANGULAR";

    public override CadToolWants Wants => _stage is Stage.First or Stage.Second ? CadToolWants.Entity : CadToolWants.Point;

    public override Point2? BasePoint => _stage switch
    {
        Stage.RayA or Stage.RayB => ToPoint(_vertex),
        _ => null,
    };

    public override string Prompt => _stage switch
    {
        Stage.First => "DIMANGULAR Odaberite luk ili prvu dužinu ili <vrh> (Enter):",
        Stage.Second => "DIMANGULAR Odaberite drugu dužinu:",
        Stage.Vertex => "DIMANGULAR Odredite vrh kuta:",
        Stage.RayA => "DIMANGULAR Odredite prvu krajnju točku kuta:",
        Stage.RayB => "DIMANGULAR Odredite drugu krajnju točku kuta:",
        _ => "DIMANGULAR Odredite položaj kotnog luka ili [T]:" + TextHint,
    };

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        switch (_stage)
        {
            case Stage.First:
                switch (entity)
                {
                    case CadLine l:
                        _line1 = l;
                        _key1 = (l.Id, -1);
                        _stage = Stage.Second;
                        return CadToolOutcome.Nothing;
                    case CadPolyline poly when SegmentAt(poly, click) is { } segment:
                        _line1 = segment.Line;
                        _key1 = (poly.Id, segment.Index);
                        _stage = Stage.Second;
                        return CadToolOutcome.Nothing;
                    case CadArc a:
                        _arc = a;
                        var keys = CadKeyPoints.Of(a);
                        _vertex = keys[0];
                        _a = keys[1];
                        _b = keys[2];
                        _stage = Stage.Location;
                        return CadToolOutcome.Nothing;
                    default:
                        return CadToolOutcome.Say("Odaberite luk ili dužinu.");
                }

            case Stage.Second:
                CadLine second;
                (int Id, int Index) key2;
                if (entity is CadLine pickedLine)
                {
                    second = pickedLine;
                    key2 = (pickedLine.Id, -1);
                }
                else if (entity is CadPolyline poly && SegmentAt(poly, click) is { } segment)
                {
                    second = segment.Line;
                    key2 = (poly.Id, segment.Index);
                }
                else
                {
                    return CadToolOutcome.Say("Odaberite drugu dužinu.");
                }

                if (key2 == _key1)
                {
                    return CadToolOutcome.Say("Odaberite drugu dužinu.");
                }

                if (!CadDimAssociation.TryIntersect(_line1!, second, out var vertex))
                {
                    return CadToolOutcome.Say("Dužine su usporedne: kut nije određen.");
                }

                _line2 = second;
                _key2 = key2;
                _lineVertex = vertex;
                _stage = Stage.Location;
                return CadToolOutcome.Nothing;
            default:
                return CadToolOutcome.Nothing;
        }
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        var p = Cp(point);
        switch (_stage)
        {
            case Stage.Vertex:
                _vertex = p;
                _stage = Stage.RayA;
                return CadToolOutcome.Nothing;
            case Stage.RayA:
                if (Distance(ToPoint(_vertex), point) < 1e-9)
                {
                    return CadToolOutcome.Say("Točka se poklapa s vrhom.");
                }

                _a = p;
                _stage = Stage.RayB;
                return CadToolOutcome.Nothing;
            case Stage.RayB:
                if (Distance(ToPoint(_vertex), point) < 1e-9)
                {
                    return CadToolOutcome.Say("Točka se poklapa s vrhom.");
                }

                _b = p;
                _stage = Stage.Location;
                return CadToolOutcome.Nothing;
            case Stage.Location:
            {
                var dim = Build(env, p);
                if (dim is null)
                {
                    return CadToolOutcome.Say("Kut nije određen (krakovi se poklapaju).");
                }

                return Place(_line1 is null && _arc is null ? CadDimAssociation.AutoLink(dim, env.Document.Entities) : dim, Name, end: true);
            }

            default:
                return CadToolOutcome.Nothing;
        }
    }

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        if (TryAcceptText(keyword))
        {
            return CadToolOutcome.Say("  Tekst kote: " + (TextOverride ?? "<>"));
        }

        return _stage == Stage.Location && TryTextKeyword(keyword, out var outcome) ? outcome : base.Text(env, keyword);
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        if (_stage == Stage.First)
        {
            _stage = Stage.Vertex; // Enter na prvom upitu: kut zadan trima točkama
            return CadToolOutcome.Nothing;
        }

        return new CadToolOutcome(null, null, End: true);
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        var c = Cp(cursor);
        switch (_stage)
        {
            case Stage.RayA when Distance(ToPoint(_vertex), cursor) > 1e-9:
                return [new CadLine(0, env.Layer, _vertex, c)];
            case Stage.RayB when Distance(ToPoint(_vertex), cursor) > 1e-9:
                return [new CadLine(0, env.Layer, _vertex, _a), new CadLine(0, env.Layer, _vertex, c)];
            case Stage.Location:
                return Build(env, c) is { } dim ? [dim] : [];
            default:
                return [];
        }
    }

    private CadDimension? Build(CadToolEnv env, CadPoint location)
    {
        if (_line1 is not null && _line2 is not null)
        {
            return BuildFromLines(env, location);
        }

        if (_arc is not null)
        {
            var keys = CadKeyPoints.Of(_arc);
            var mid = keys[3];
            var dx = mid.X - _vertex.X;
            var dy = mid.Y - _vertex.Y;
            var len = Math.Sqrt((dx * dx) + (dy * dy));
            var radius = Math.Sqrt(Math.Pow(location.X - _vertex.X, 2) + Math.Pow(location.Y - _vertex.Y, 2));
            if (len < 1e-12 || radius < 1e-12)
            {
                return null;
            }

            var through = new CadPoint(_vertex.X + (dx / len * radius), _vertex.Y + (dy / len * radius));
            return NoExtensions(Create(env, CadDimKind.Angular, _vertex, _a, _b, through) with
            {
                TextOverride = TextOverride,
                Link1 = new CadDimLink(_arc.Id, 0),
                Link2 = new CadDimLink(_arc.Id, 1),
                Link3 = new CadDimLink(_arc.Id, 2),
            });
        }

        return NoExtensions(Create(env, CadDimKind.Angular, _vertex, _a, _b, location) with { TextOverride = TextOverride });
    }

    // Kutne kote se prema zadanome crtaju bez pomoćnih kotnih linija (korisnik ih može uključiti u Svojstvima: DIMSE1/DIMSE2).
    private static CadDimension? NoExtensions(CadDimension? d) =>
        d is null ? null : d with { Style = d.Style with { SuppressExtension1 = true, SuppressExtension2 = true } };

    private CadDimension? BuildFromLines(CadToolEnv env, CadPoint location)
    {
        var l1 = _line1!;
        var l2 = _line2!;
        var v = _lineVertex;
        var ua = Unit(l1);
        var ub = Unit(l2);
        var det = (ua.X * ub.Y) - (ua.Y * ub.X);
        if (Math.Abs(det) < 1e-12)
        {
            return null;
        }

        // Kvadrant: položaj pokazivača rastavljen po smjerovima dužina određuje koje polupravce kut zatvara.
        var lx = location.X - v.X;
        var ly = location.Y - v.Y;
        var alpha = ((lx * ub.Y) - (ly * ub.X)) / det;
        var beta = ((ua.X * ly) - (ua.Y * lx)) / det;
        var sa = alpha >= 0 ? 1.0 : -1.0;
        var sb = beta >= 0 ? 1.0 : -1.0;
        var p2 = CadDimAssociation.RayPoint(l1, v, sa * ua.X, sa * ua.Y);
        var p3 = CadDimAssociation.RayPoint(l2, v, sb * ub.X, sb * ub.Y);
        return NoExtensions(Create(env, CadDimKind.Angular, v, p2, p3, location) with
        {
            TextOverride = TextOverride,
            Link2 = _key1.Index < 0 ? new CadDimLink(l1.Id, CadDimLink.WholeEntity) : null,
            Link3 = _key2.Index < 0 ? new CadDimLink(l2.Id, CadDimLink.WholeEntity) : null,
        });
    }

    /// <summary>Ravni segment polilinije najbliži točki klika (lukovi s bulge ≠ 0 se preskaču); <c>null</c> kad polilinija nema ravnih segmenata.</summary>
    private static (CadLine Line, int Index)? SegmentAt(CadPolyline poly, Point2 click)
    {
        var n = poly.Vertices.Count;
        var count = n < 2 ? 0 : (poly.Closed ? n : n - 1);
        var best = -1;
        var bestDistance = double.PositiveInfinity;
        for (var i = 0; i < count; i++)
        {
            var a = poly.Vertices[i];
            var b = poly.Vertices[(i + 1) % n];
            if (Math.Abs(a.Bulge) > 1e-12)
            {
                continue;
            }

            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            var length2 = (dx * dx) + (dy * dy);
            var t = length2 < 1e-24 ? 0.0 : Math.Clamp((((click.X - a.X) * dx) + ((click.Y - a.Y) * dy)) / length2, 0.0, 1.0);
            var px = a.X + (t * dx) - click.X;
            var py = a.Y + (t * dy) - click.Y;
            var distance = (px * px) + (py * py);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }

        if (best < 0)
        {
            return null;
        }

        var v1 = poly.Vertices[best];
        var v2 = poly.Vertices[(best + 1) % n];
        return (new CadLine(0, poly.Layer, new CadPoint(v1.X, v1.Y), new CadPoint(v2.X, v2.Y)), best);
    }

    private static CadPoint Unit(CadLine l)
    {
        var dx = l.End.X - l.Start.X;
        var dy = l.End.Y - l.Start.Y;
        var len = Math.Sqrt((dx * dx) + (dy * dy));
        return len < 1e-12 ? new CadPoint(1, 0) : new CadPoint(dx / len, dy / len);
    }
}

/// <summary>DIMORDINATE: točka značajke, zatim kraj vodilice. X/Y nadjačavaju automatski izbor (vodilica okomita = X koordinata).</summary>
internal sealed class CadDimOrdinateTool : CadDimTool
{
    private bool _haveFeature;
    private CadPoint _feature;
    private char _force;

    public override string Name => "DIMORDINATE";

    public override CadToolWants Wants => CadToolWants.Point;

    public override Point2? BasePoint => _haveFeature ? ToPoint(_feature) : null;

    public override string Prompt => _haveFeature
        ? "DIMORDINATE Odredite kraj vodilice ili [X/Y/T]:" + TextHint
        : "DIMORDINATE Odredite točku značajke:";

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        var p = Cp(point);
        if (!_haveFeature)
        {
            _feature = p;
            _haveFeature = true;
            return CadToolOutcome.Nothing;
        }

        var dim = Build(env, p);
        return Place(CadDimAssociation.AutoLink(dim, env.Document.Entities), Name, end: true);
    }

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        if (TryAcceptText(keyword))
        {
            return CadToolOutcome.Say("  Tekst kote: " + (TextOverride ?? "<>"));
        }

        if (!_haveFeature)
        {
            return base.Text(env, keyword);
        }

        if (TryTextKeyword(keyword, out var outcome))
        {
            return outcome;
        }

        switch (keyword)
        {
            case "X":
                _force = 'X';
                return CadToolOutcome.Say("  Ordinata X.");
            case "Y":
                _force = 'Y';
                return CadToolOutcome.Say("  Ordinata Y.");
            default:
                return base.Text(env, keyword);
        }
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => _haveFeature ? [Build(env, Cp(cursor))] : [];

    private CadDimension Build(CadToolEnv env, CadPoint end)
    {
        var x = _force switch
        {
            'X' => true,
            'Y' => false,
            _ => Math.Abs(end.Y - _feature.Y) >= Math.Abs(end.X - _feature.X),
        };
        return Create(env, CadDimKind.Ordinate, _feature, end, new CadPoint(0, 0), default) with
        {
            OrdinateX = x,
            TextOverride = TextOverride,
        };
    }
}

/// <summary>
/// DIMBREAK: odabir kote, zatim objekti kojima se njezine kotne i pomoćne linije prekidaju (klik na objekt; Enter potvrđuje).
/// A = automatski svi objekti koji sijeku kotu, R = ukloni sve prekide kote. Prekid prati geometriju (izvodi se pri crtanju).
/// </summary>
internal sealed class CadDimBreakTool : CadDimTool
{
    private CadDimension? _dim;
    private readonly List<int> _ids = [];

    public override string Name => "DIMBREAK";

    public override CadToolWants Wants => CadToolWants.Entity;

    public override string Prompt => _dim is null
        ? "DIMBREAK Odaberite kotu koju treba prekinuti:"
        : "DIMBREAK Odaberite objekt kojim se kota prekida ili [A/R] (A = automatski, R = ukloni prekide), Enter = gotovo:";

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        if (_dim is null)
        {
            if (entity is not CadDimension d)
            {
                return CadToolOutcome.Say("Odaberite kotu.");
            }

            _dim = d;
            _ids.AddRange(d.BreakIds);
            return CadToolOutcome.Nothing;
        }

        if (entity is CadDimension)
        {
            return CadToolOutcome.Say("Kota se ne prekida drugom kotom.");
        }

        if (!_ids.Contains(entity.Id))
        {
            _ids.Add(entity.Id);
        }

        return CadToolOutcome.Say(Inv($"  Objekata za prekid: {_ids.Count}"));
    }

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        if (_dim is null)
        {
            return base.Text(env, keyword);
        }

        switch (keyword)
        {
            case "A":
            {
                var ids = CadDimGeometry.CrossingIds(_dim, env.Document.Entities);
                if (ids.Count == 0)
                {
                    return CadToolOutcome.Say("Nijedan objekt ne siječe kotu.");
                }

                _ids.Clear();
                _ids.AddRange(ids);
                return Apply("  Automatski prekidi: " + ids.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            case "R":
                _ids.Clear();
                return Apply("  Prekidi uklonjeni.");
            default:
                return base.Text(env, keyword);
        }
    }

    public override CadToolOutcome Finish(CadToolEnv env) => _dim is null ? new(null, null, End: true) : Apply(null);

    private CadToolOutcome Apply(string? message)
    {
        var updated = _dim! with { BreakIds = [.. _ids] };
        return new CadToolOutcome(new CadToolEdit([], [], [updated], "Kota: DIMBREAK"), message, End: true);
    }
}
