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
    IReadOnlyList<int> Remove, IReadOnlyList<CadEntity> Add, IReadOnlyList<CadEntity> Replace, string Description, bool ContinueGroup = false);

/// <summary>Ishod jednog koraka naredbe: izmjena koju treba primijeniti, poruka za naredbeni redak i je li naredba završila.</summary>
internal sealed record CadToolOutcome(CadToolEdit? Edit = null, string? Message = null, bool End = false, bool UndoLast = false)
{
    public static CadToolOutcome Nothing { get; } = new();

    public static CadToolOutcome Say(string message) => new(null, message);
}

/// <summary>Okolina naredbe: dokument, sloj za crtanje i (lijeno) trenutni odabir.</summary>
internal sealed class CadToolEnv(
    CadDocument document, string layer, Func<IReadOnlyList<CadEntity>> selected, Point2? lastPoint = null, CadDimStyle? dimStyle = null)
{
    /// <summary>Aktivni stil kotiranja: nove kote ga dobivaju (DIMSTYLE).</summary>
    public CadDimStyle DimStyle { get; } = dimStyle ?? document.FindDimStyle(CadDimStyle.DefaultName) ?? CadDimStyle.Default;

    /// <summary>Zadnja zadana točka (kao LASTPOINT): Enter na prvom upitu LINE-a nastavlja od nje.</summary>
    public Point2? LastPoint { get; } = lastPoint;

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

    /// <summary>Naredba sada očekuje slobodan tekst (npr. tekst kote); upisano se predaje <see cref="Text"/> neizmijenjeno.</summary>
    public virtual bool AcceptsFreeText => false;

    /// <summary>Prethodna točka: baza za PER/TAN/PAR snap i za relativni unos (@dX,dY).</summary>
    public virtual Point2? BasePoint => null;

    public virtual CadToolOutcome Point(CadToolEnv env, Point2 point) => CadToolOutcome.Nothing;

    /// <summary>Naredba prihvaća ODGOĐENU tangentu: TAN na prvoj točki nudi najbližu točku kružnice, a točka dodira se računa s drugom točkom (LINE).</summary>
    public virtual bool DefersTangent => false;

    /// <summary>TAN snap vrijedi na svakom objektu (dužina, kružnica, luk, segment polilinije), a točka dodira se računa tek iz rješenja (CIRCLE 3P).</summary>
    public virtual bool OffersTangentOnAnyObject => false;

    /// <summary>Kružnica/luk odabrani odgođenom tangentom na prvoj točki (za zajedničku tangentu na drugoj točki) ili <c>null</c>.</summary>
    public virtual CadEntity? DeferredTangent => null;

    /// <summary>Javlja vrstu snapa i entitet kojim je točka upravo odabrana (poziva se PRIJE <see cref="Point"/>).</summary>
    public virtual void NoteSnap(CadToolEnv env, CadSnapKinds kind, int entityId)
    {
    }

    public virtual CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click) => CadToolOutcome.Nothing;

    /// <summary>Naredba u fazi odabira (Wants = Selection) primjenjuje se ODMAH na svaki klik ili okvir (MATCHPROP), bez Entera.</summary>
    public virtual bool AppliesOnSelection => false;

    /// <summary>Odabir objekata podržava ključnu riječ P (Previous): ponovno odabire objekte zadnje naredbe izmjene.</summary>
    public virtual bool SupportsPreviousSelection => false;

    /// <summary>Okvir odabira upravo primijenjen u fazi odabira (npr. STRETCH pomiče samo točke unutar okvira). Zadano se ne koristi.</summary>
    public virtual void NoteSelectionWindow(CadBounds window, bool crossing)
    {
    }

    /// <summary>Objekti upravo odabrani klikom ili okvirom (samo kad je <see cref="AppliesOnSelection"/>); odabir se nakon toga briše.</summary>
    public virtual CadToolOutcome SelectionPicked(CadToolEnv env, IReadOnlyList<CadEntity> picked) => CadToolOutcome.Nothing;

    /// <summary>Esc usred naredbe briše odabir koji je naredba koristila (kao AutoCAD: odabrani objekti se ne zadržavaju nakon prekinute naredbe).</summary>
    public virtual bool ClearsSelectionOnAbort => false;

    /// <summary>Završetak naredbe briše odabir (npr. TRIM: odabrani rubovi ne ostaju označeni).</summary>
    public virtual bool ClearsSelectionOnEnd => false;

    /// <summary>Shift je bio pritisnut pri zadnjem kliku (npr. TRIM: Shift+klik produžuje umjesto da skraćuje).</summary>
    public bool ShiftDown { get; set; }

    /// <summary>Ctrl+Z usred naredbe: poništava samo zadnji korak naredbe (kao opcija U). <c>null</c> = naredba to ne podržava ili nema koraka.</summary>
    public virtual CadToolOutcome? UndoStep(CadToolEnv env) => null;

    /// <summary>Entiteti koje treba istaknuti u vlastitoj boji dok naredba traje (npr. rubovi rezanja kod TRIM-a).</summary>
    public virtual IReadOnlyList<CadEntity> Emphasized => [];

    /// <summary>Boja isticanja (<see cref="Emphasized"/>); <c>null</c> = boja sloja entiteta.</summary>
    public virtual uint? EmphasisRgb => null;

    /// <summary>Tip linije isticanja (npr. „Dashed”); <c>null</c> = vlastiti tip linije entiteta.</summary>
    public virtual string? EmphasisLinetype => null;

    /// <summary>Klik u prazno dok se traži objekt (npr. početak prozora kod TRIM-a). Zadano: poruka da ondje nema objekta.</summary>
    public virtual CadToolOutcome PickEmpty(CadToolEnv env, Point2 world) => CadToolOutcome.Say("Ondje nema objekta.");

    public virtual CadToolOutcome Number(CadToolEnv env, double value) => CadToolOutcome.Say("Ovdje se broj ne očekuje.");

    public virtual CadToolOutcome Text(CadToolEnv env, string keyword) => CadToolOutcome.Say("Nepoznata opcija: " + keyword + ".");

    /// <summary>Opis naredbe što se ispisuje na unos „?"; <c>null</c> = naredba nema opisa.</summary>
    public virtual string? HelpText => null;

    /// <summary>Enter (ili desni klik): potvrdi ili završi.</summary>
    public abstract CadToolOutcome Finish(CadToolEnv env);

    /// <summary>Esc ili druga naredba: što od već zadanog ostaje u crtežu (zadano ništa; LINE je već upisan, PLINE zadržava nacrtano).</summary>
    public virtual CadToolOutcome Cancel(CadToolEnv env) => CadToolOutcome.Nothing;

    /// <summary>Javlja alatu entitete koje je dokument upravo prihvatio (s Id-evima), npr. za kasniji U.</summary>
    public virtual void Committed(IReadOnlyList<CadEntity> added)
    {
    }

    /// <summary>Pregled rezultata za trenutni položaj pokazivača (entiteti s Id 0; prazno = bez pregleda).</summary>
    public virtual IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor) => [];

    /// <summary>Pregled ovisi o položaju pokazivača. False = pregled se crta i kad je pokazivač izvan platna (npr. nad panelom).</summary>
    public virtual bool PreviewNeedsCursor => true;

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
/// LINE: kao u AutoCAD-u svaki segment ulazi u crtež ČIM je zadana njegova krajnja točka (samo je zadnji segment „gumica”), svi
/// segmenti jedne naredbe su jedan korak Undo-a, Esc/Enter ih ne brišu, U poništava zadnji segment, C (nakon dva segmenta) zatvara
/// konturu, a Enter na prvom upitu nastavlja od zadnje zadane točke.
/// </summary>
internal sealed class CadLineTool : CadTool
{
    private readonly List<Point2> _points = [];
    private readonly List<int> _segmentIds = [];

    public override string Name => "LINE";

    public override CadToolWants Wants => CadToolWants.Point;

    public override Point2? BasePoint => _points.Count > 0 ? _points[^1] : null;

    public override string Prompt => _points.Count == 0
        ? "LINE Odredite prvu točku:"
        : _segmentIds.Count >= 2
            ? "LINE Odredite sljedeću točku ili [C/U]:"
            : "LINE Odredite sljedeću točku ili [U]:";

    // Odgođena tangenta: prva točka je na kružnici, a stvarna točka dodira se računa kad je poznata druga točka.
    private CadEntity? _tangentCircle;
    private CadEntity? _pendingTangent;

    public override bool DefersTangent => _points.Count == 0;

    public override CadEntity? DeferredTangent => _points.Count == 1 ? _tangentCircle : null;

    public override void NoteSnap(CadToolEnv env, CadSnapKinds kind, int entityId)
    {
        _pendingTangent = _points.Count == 0 && kind == CadSnapKinds.Tangent
            ? env.Document.Entities.FirstOrDefault(e => e.Id == entityId)
            : null;
    }

    /// <summary>Početak segmenta: ako je prva točka bila odgođena tangenta, dodirna točka za tekući kursor (zajednička tangenta ili tangenta iz točke).</summary>
    private Point2 StartFor(CadToolEnv env, Point2 cursor)
    {
        if (_points.Count != 1 || _tangentCircle is null)
        {
            return _points[^1];
        }

        var hint = Cp(_points[0]);
        var cur = Cp(cursor);
        var second = env.Document.Entities.FirstOrDefault(e =>
            e.Id != _tangentCircle.Id && e is CadCircle or CadArc && e.DistanceTo(cur) < 1e-6);
        if (second is not null
            && CadTangent.TryCircle(_tangentCircle, out var c1, out var r1)
            && CadTangent.TryCircle(second, out var c2, out var r2))
        {
            var best = CadTangent.CommonTangents(c1, r1, c2, r2)
                .Select(t => (t.T1, Gap: Math.Abs(t.T2.X - cur.X) + Math.Abs(t.T2.Y - cur.Y), Near: Math.Abs(t.T1.X - hint.X) + Math.Abs(t.T1.Y - hint.Y)))
                .Where(t => t.Gap < 1e-6)
                .OrderBy(t => t.Near)
                .FirstOrDefault();
            if (best.Gap < 1e-6)
            {
                return new Point2(best.T1.X, best.T1.Y);
            }
        }

        return CadTangent.TouchFrom(_tangentCircle, cur, hint) is { } touch ? new Point2(touch.X, touch.Y) : _points[0];
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (_points.Count == 0)
        {
            _points.Add(point);
            _tangentCircle = _pendingTangent;
            _pendingTangent = null;
            return CadToolOutcome.Nothing;
        }

        if (_points.Count == 1 && _tangentCircle is not null)
        {
            _points[0] = StartFor(env, point);
            _tangentCircle = null;
        }

        if (Distance(_points[^1], point) < 1e-9)
        {
            return CadToolOutcome.Say("Točka se poklapa s prethodnom.");
        }

        var line = new CadLine(0, env.Layer, Cp(_points[^1]), Cp(point));
        _points.Add(point);
        return new CadToolOutcome(new CadToolEdit([], [line], [], "Crtanje: LINE", ContinueGroup: _segmentIds.Count > 0));
    }

    public override void Committed(IReadOnlyList<CadEntity> added)
    {
        if (added.Count == 1)
        {
            _segmentIds.Add(added[0].Id);
        }
    }

    public override CadToolOutcome? UndoStep(CadToolEnv env) => _segmentIds.Count == 0 ? null : Text(env, "U");

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        switch (keyword)
        {
            case "U":
                if (_segmentIds.Count == 0)
                {
                    return CadToolOutcome.Say("Nema segmenta za poništavanje.");
                }

                var id = _segmentIds[^1];
                _segmentIds.RemoveAt(_segmentIds.Count - 1);
                _points.RemoveAt(_points.Count - 1);
                return new CadToolOutcome(new CadToolEdit([id], [], [], "Crtanje: LINE", ContinueGroup: true), "  Zadnji segment poništen.");
            case "C":
                if (_segmentIds.Count < 2)
                {
                    return CadToolOutcome.Say("Za zatvaranje trebaju barem dva segmenta.");
                }

                var closing = new CadLine(0, env.Layer, Cp(_points[^1]), Cp(_points[0]));
                return new CadToolOutcome(new CadToolEdit([], [closing], [], "Crtanje: LINE", ContinueGroup: true), "  Zatvoreno.", End: true);
            default:
                return base.Text(env, keyword);
        }
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        if (_points.Count == 0 && env.LastPoint is { } last)
        {
            _points.Add(last); // Enter na prvom upitu: nastavak od zadnje točke
            return CadToolOutcome.Say(Inv($"  Od zadnje točke ({last.X:0.###}, {last.Y:0.###})"));
        }

        return new CadToolOutcome(null, null, End: true);
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        if (_points.Count == 0)
        {
            return [];
        }

        var start = StartFor(env, cursor);
        return Distance(start, cursor) > 1e-9 ? [new CadLine(0, env.Layer, Cp(start), Cp(cursor))] : [];
    }
}

/// <summary>
/// PLINE: niz točaka koji postaje JEDNA polilinija. Enter, C i Esc je zadržavaju (Esc/druga naredba ostavljaju što je nacrtano, kao
/// u AutoCAD-u); C zatvara (najmanje 3 točke), U poništava zadnju točku, Enter na prvom upitu nastavlja od zadnje točke.
/// </summary>
internal sealed class CadPolylineTool : CadTool
{
    private readonly List<Point2> _points = [];
    private readonly List<double> _bulges = [];
    private readonly List<double> _tangents = [];
    private readonly List<double> _segStartWidths = [];
    private readonly List<double> _segEndWidths = [];
    private bool _arcMode;
    private bool _askLength;
    private int? _id;

    // Širina (W) / polovica širine (H) vrijedi za sve sljedeće segmente dok se ne promijeni, kao u AutoCAD-u.
    private enum WidthStage
    {
        None,
        Start,
        End,
    }

    private WidthStage _widthStage;
    private bool _halfMode;
    private double _startWidth;
    private double _endWidth;
    private double _pendingStart;

    public override string Name => "PLINE";

    public override CadToolWants Wants => CadToolWants.Point;

    public override Point2? BasePoint => _points.Count > 0 ? _points[^1] : null;

    private double Tangent => _tangents.Count > 0 ? _tangents[^1] : 0;

    public override bool AcceptsNumber => _askLength || _widthStage != WidthStage.None;

    public override string Prompt => _widthStage switch
    {
        WidthStage.Start => Inv($"PLINE Odredite početnu {(_halfMode ? "polovicu širine" : "širinu")} <{ShownWidth(_startWidth):0.####}>:"),
        WidthStage.End => Inv($"PLINE Odredite završnu {(_halfMode ? "polovicu širine" : "širinu")} <{ShownWidth(_pendingStart):0.####}>:"),
        _ => _askLength
            ? "PLINE Odredite duljinu segmenta (u smjeru prethodnog):"
            : _points.Count == 0
            ? "PLINE Odredite početnu točku:"
            : _arcMode
                ? "PLINE Odredite krajnju točku luka ili [L/W/H/U] (L = ravni segment):"
                : _points.Count >= 3
                    ? "PLINE Odredite sljedeću točku ili [A/C/H/L/U/W] (A = luk, L = duljina, W = širina, H = pola širine):"
                    : "PLINE Odredite sljedeću točku ili [A/H/L/U/W] (A = luk, L = duljina, W = širina, H = pola širine):",
    };

    // Prikaz zadane vrijednosti u istim jedinicama koje se upisuju (H = polovica).
    private double ShownWidth(double fullWidth) => _halfMode ? fullWidth / 2 : fullWidth;

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        if (_widthStage != WidthStage.None)
        {
            if (!double.IsFinite(value) || value < 0)
            {
                return CadToolOutcome.Say("Širina ne smije biti negativna.");
            }

            var full = _halfMode ? value * 2 : value;
            if (_widthStage == WidthStage.Start)
            {
                _pendingStart = full;
                _widthStage = WidthStage.End;
                return CadToolOutcome.Nothing;
            }

            _startWidth = _pendingStart;
            _endWidth = full;
            _widthStage = WidthStage.None;
            return CadToolOutcome.Nothing;
        }

        if (!_askLength)
        {
            return base.Number(env, value);
        }

        if (!double.IsFinite(value) || !(value > 1e-9))
        {
            return CadToolOutcome.Say("Duljina mora biti veća od nule.");
        }

        _askLength = false;
        var last = _points[^1];
        return Point(env, new Point2(last.X + (value * Math.Cos(Tangent)), last.Y + (value * Math.Sin(Tangent))));
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (_widthStage != WidthStage.None)
        {
            return CadToolOutcome.Say("Upišite širinu brojem (Enter prihvaća zadanu vrijednost).");
        }

        if (_points.Count > 0 && Distance(_points[^1], point) < 1e-9)
        {
            return CadToolOutcome.Say("Točka se poklapa s prethodnom.");
        }

        if (_points.Count == 0)
        {
            _points.Add(point);
            return CadToolOutcome.Nothing;
        }

        var last = _points[^1];
        var chord = Math.Atan2(point.Y - last.Y, point.X - last.X);
        if (_arcMode)
        {
            var delta = chord - Tangent;
            while (delta > Math.PI)
            {
                delta -= 2 * Math.PI;
            }

            while (delta <= -Math.PI)
            {
                delta += 2 * Math.PI;
            }

            if (Math.Abs(delta) > Math.PI - 1e-6)
            {
                return CadToolOutcome.Say("Luk tangentan na prethodni segment ne može ići u tom smjeru; odaberite drugu točku.");
            }

            _bulges.Add(Math.Tan(delta / 2));
            _tangents.Add(Tangent + (2 * delta));
        }
        else
        {
            _bulges.Add(0);
            _tangents.Add(chord);
        }

        _segStartWidths.Add(_startWidth);
        _segEndWidths.Add(_endWidth);
        _points.Add(point);

        // Svaki segment je odmah stvaran dio crteža (jedna polilinija koja raste); cijela naredba je JEDAN korak Undo.
        return Sync(env.Layer, closed: false, end: false);
    }

    public override void Committed(IReadOnlyList<CadEntity> added)
    {
        if (_id is null && added.Count == 1)
        {
            _id = added[0].Id;
        }
    }

    public override CadToolOutcome? UndoStep(CadToolEnv env) => _points.Count == 0 ? null : Text(env, "U");

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        if (_widthStage != WidthStage.None)
        {
            return CadToolOutcome.Say("Upišite širinu brojem (Enter prihvaća zadanu vrijednost).");
        }

        switch (keyword)
        {
            case "W" or "H":
                if (_points.Count == 0)
                {
                    return CadToolOutcome.Say("Najprije zadajte početnu točku.");
                }

                _askLength = false;
                _halfMode = keyword == "H";
                _widthStage = WidthStage.Start;
                return CadToolOutcome.Nothing;
            case "A":
                if (_points.Count == 0)
                {
                    return CadToolOutcome.Say("Najprije zadajte početnu točku.");
                }

                _arcMode = true;
                return CadToolOutcome.Nothing;
            case "L":
                if (!_arcMode)
                {
                    if (_points.Count < 2)
                    {
                        return CadToolOutcome.Say("Najprije nacrtajte barem jedan segment; duljina ide u njegovu smjeru.");
                    }

                    _askLength = true;
                    return CadToolOutcome.Nothing;
                }

                _arcMode = false;
                return CadToolOutcome.Nothing;
            case "U":
                _askLength = false;
                if (_points.Count == 0)
                {
                    return CadToolOutcome.Say("Nema točke za poništavanje.");
                }

                _points.RemoveAt(_points.Count - 1);
                if (_bulges.Count > 0)
                {
                    _bulges.RemoveAt(_bulges.Count - 1);
                    _tangents.RemoveAt(_tangents.Count - 1);
                    _segStartWidths.RemoveAt(_segStartWidths.Count - 1);
                    _segEndWidths.RemoveAt(_segEndWidths.Count - 1);
                }

                if (_points.Count == 1 && _id is { } only)
                {
                    _id = null;
                    return new CadToolOutcome(new CadToolEdit([only], [], [], "Crtanje: PLINE", ContinueGroup: true), "  Zadnja točka poništena.");
                }

                return _points.Count >= 2
                    ? WithMessage(Sync(env.Layer, closed: false, end: false), "  Zadnja točka poništena.")
                    : CadToolOutcome.Say("  Zadnja točka poništena.");
            case "C":
                return _points.Count < 3
                    ? CadToolOutcome.Say("Za zatvaranje trebaju barem tri točke.")
                    : WithMessage(Sync(env.Layer, closed: true, end: true), "  Zatvoreno.");
            default:
                return base.Text(env, keyword);
        }
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        if (_widthStage == WidthStage.Start)
        {
            // Enter prihvaća zadanu početnu širinu i prelazi na završnu.
            _pendingStart = _startWidth;
            _widthStage = WidthStage.End;
            return CadToolOutcome.Nothing;
        }

        if (_widthStage == WidthStage.End)
        {
            // Enter prihvaća zadanu završnu širinu = početnu.
            _startWidth = _pendingStart;
            _endWidth = _pendingStart;
            _widthStage = WidthStage.None;
            return CadToolOutcome.Nothing;
        }

        if (_askLength)
        {
            _askLength = false;
            return CadToolOutcome.Nothing;
        }

        if (_points.Count == 0 && env.LastPoint is { } last)
        {
            _points.Add(last);
            return CadToolOutcome.Say(Inv($"  Od zadnje točke ({last.X:0.###}, {last.Y:0.###})"));
        }

        return new CadToolOutcome(null, null, End: true);
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        if (_points.Count == 0 || Distance(_points[^1], cursor) < 1e-9)
        {
            return [];
        }

        var last = _points[^1];
        var bulge = 0.0;
        if (_arcMode)
        {
            var delta = Math.Atan2(cursor.Y - last.Y, cursor.X - last.X) - Tangent;
            while (delta > Math.PI)
            {
                delta -= 2 * Math.PI;
            }

            while (delta <= -Math.PI)
            {
                delta += 2 * Math.PI;
            }

            if (Math.Abs(delta) > Math.PI - 1e-6)
            {
                return [];
            }

            bulge = Math.Tan(delta / 2);
        }

        return [new CadPolyline(0, env.Layer, [new CadVertex(last.X, last.Y, bulge), new CadVertex(cursor.X, cursor.Y, 0)], false)];
    }

    private static CadToolOutcome WithMessage(CadToolOutcome outcome, string message) => outcome with { Message = message };

    private CadToolOutcome Sync(string layer, bool closed, bool end)
    {
        var vertices = new CadVertex[_points.Count];
        for (var i = 0; i < _points.Count; i++)
        {
            var hasSegment = i < _bulges.Count;
            var widthA = hasSegment ? _segStartWidths[i] : closed ? _startWidth : 0;
            var widthB = hasSegment ? _segEndWidths[i] : closed ? _endWidth : 0;
            vertices[i] = new CadVertex(_points[i].X, _points[i].Y, hasSegment ? _bulges[i] : 0, widthA, widthB);
        }

        var polyline = new CadPolyline(_id ?? 0, layer, vertices, closed);
        var edit = _id is null
            ? new CadToolEdit([], [polyline], [], "Crtanje: PLINE")
            : new CadToolEdit([], [], [polyline], "Crtanje: PLINE", ContinueGroup: true);
        return new CadToolOutcome(edit, null, End: end);
    }
}

/// <summary>
/// CIRCLE (kao u AutoCAD-u): središte pa polumjer ili [D]iametar; opcije 3P (tri točke), 2P (krajevi promjera) i Ttr (dvije tangente i
/// polumjer). Polumjer se zadaje točkom (udaljenost od središta) ili brojem.
/// </summary>
internal sealed class CadCircleTool(CadCirclePlusSettings? plus = null) : CadTool
{
    private enum Mode
    {
        Center,
        Radius,
        Diameter,
        ThreePoints,
        TwoPoints,
        TanTanPick1,
        TanTanPick2,
        TanTanRadius,
    }

    private readonly List<Point2> _points = [];

    // 3P: uz svaku točku čuva se i objekt ako je točka zadana TAN snapom (kružnica tada mora biti tangentna na taj objekt).
    private readonly List<CadEntity?> _tangentOf = [];
    private CadEntity? _pendingTangentObject;
    private Mode _mode = plus?.Definition switch
    {
        CadCircleDefinition.TwoPoint => Mode.TwoPoints,
        CadCircleDefinition.ThreePoint => Mode.ThreePoints,
        CadCircleDefinition.TangentTangentRadius => Mode.TanTanPick1,
        _ => Mode.Center,
    };

    private Point2? _center;
    private CadEntity? _tangent1;
    private Point2 _pick1;
    private CadEntity? _tangent2;
    private Point2 _pick2;

    public override string Name => plus is null ? "CIRCLE" : "CIRCLEP";

    public override CadToolWants Wants => _mode is Mode.TanTanPick1 or Mode.TanTanPick2 ? CadToolWants.Entity : CadToolWants.Point;

    /// <summary>3P: bilo koja točka može biti bilo koji osnap; TAN vrijedi na svakom objektu (dužina, kružnica, luk, segment polilinije).</summary>
    public override bool OffersTangentOnAnyObject => _mode == Mode.ThreePoints;

    public override void NoteSnap(CadToolEnv env, CadSnapKinds kind, int entityId)
    {
        _pendingTangentObject = _mode == Mode.ThreePoints && kind == CadSnapKinds.Tangent
            ? env.Document.Entities.FirstOrDefault(e => e.Id == entityId)
            : null;
    }

    public override bool AcceptsNumber => _mode is Mode.Radius or Mode.Diameter or Mode.TanTanRadius;

    public override Point2? BasePoint => _mode switch
    {
        Mode.Radius or Mode.Diameter => _center,
        Mode.ThreePoints or Mode.TwoPoints => _points.Count > 0 ? _points[^1] : null,
        _ => null,
    };

    public override string Prompt => _mode switch
    {
        Mode.Center => "CIRCLE Odredite središte kružnice ili [3P/2P/Ttr (tan tan polumjer)]:",
        Mode.Radius => "CIRCLE Odredite polumjer kružnice ili [D (promjer)]:",
        Mode.Diameter => "CIRCLE Odredite promjer kružnice:",
        Mode.ThreePoints => _points.Count switch
        {
            0 => "CIRCLE Odredite prvu točku na kružnici:",
            1 => "CIRCLE Odredite drugu točku na kružnici:",
            _ => "CIRCLE Odredite treću točku na kružnici:",
        },
        Mode.TwoPoints => _points.Count == 0
            ? "CIRCLE Odredite prvu krajnju točku promjera kružnice:"
            : "CIRCLE Odredite drugu krajnju točku promjera kružnice:",
        Mode.TanTanPick1 => "CIRCLE Odredite točku na objektu za prvu tangentu kružnice:",
        Mode.TanTanPick2 => "CIRCLE Odredite točku na objektu za drugu tangentu kružnice:",
        _ => "CIRCLE Odredite polumjer kružnice (upišite broj):",
    };

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        switch (keyword)
        {
            case "3P" when _mode == Mode.Center:
                _mode = Mode.ThreePoints;
                return CadToolOutcome.Nothing;
            case "2P" when _mode == Mode.Center:
                _mode = Mode.TwoPoints;
                return CadToolOutcome.Nothing;
            case "TTR" or "T" when _mode == Mode.Center:
                _mode = Mode.TanTanPick1;
                return CadToolOutcome.Nothing;
            case "D" when _mode == Mode.Radius:
                _mode = Mode.Diameter;
                return CadToolOutcome.Nothing;
            default:
                return base.Text(env, keyword);
        }
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        switch (_mode)
        {
            case Mode.Center:
                _center = point;
                _mode = Mode.Radius;
                return CadToolOutcome.Nothing;
            case Mode.Radius:
                return Build(env, _center!.Value, Distance(_center!.Value, point));
            case Mode.Diameter:
                return Build(env, _center!.Value, Distance(_center!.Value, point) / 2);
            case Mode.ThreePoints:
                if (_points.Count > 0 && Distance(_points[^1], point) < 1e-9)
                {
                    return CadToolOutcome.Say("Točka se poklapa s prethodnom.");
                }

                _points.Add(point);
                _tangentOf.Add(_pendingTangentObject);
                _pendingTangentObject = null;
                if (_points.Count < 3)
                {
                    return CadToolOutcome.Nothing;
                }

                var through = ThreePointCircle(env.Layer, Cp(_points[2]));
                if (through is not null)
                {
                    return Done(through);
                }

                _points.Clear();
                _tangentOf.Clear();
                return Fail("Kružnica kroz zadane točke i tangente ne postoji (točke u pravcu, paralelni objekti ili objekti koji se obuhvaćaju). Zadajte ponovno.");
            case Mode.TwoPoints:
                if (_points.Count == 0)
                {
                    _points.Add(point);
                    return CadToolOutcome.Nothing;
                }

                var middle = new Point2((_points[0].X + point.X) / 2, (_points[0].Y + point.Y) / 2);
                return Build(env, middle, Distance(_points[0], point) / 2);
            case Mode.TanTanRadius:
                return CadToolOutcome.Say("Polumjer upišite brojem.");
            default:
                return base.Point(env, point);
        }
    }

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        // Polilinija (npr. pravokutnik): tangenta ide na stranicu najbližu kliku (dužinu ili luk).
        if (entity is CadPolyline polyline && (_mode is Mode.TanTanPick1 or Mode.TanTanPick2))
        {
            entity = CadTangent.PolylineSegmentAt(polyline, Cp(click)) ?? entity;
        }

        if (entity is not (CadLine or CadCircle or CadArc))
        {
            return CadToolOutcome.Say("Tangenta: podržani su dužina, kružnica, luk i segment polilinije.");
        }


        if (_mode == Mode.TanTanPick1)
        {
            _tangent1 = entity;
            _pick1 = click;
            _mode = Mode.TanTanPick2;
            return CadToolOutcome.Nothing;
        }

        if (_mode == Mode.TanTanPick2)
        {
            _tangent2 = entity;
            _pick2 = click;
            _mode = Mode.TanTanRadius;
            return CadToolOutcome.Nothing;
        }

        return base.Pick(env, entity, click);
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        switch (_mode)
        {
            case Mode.Radius:
                return Build(env, _center!.Value, value);
            case Mode.Diameter:
                return Build(env, _center!.Value, value / 2);
            case Mode.TanTanRadius:
                var center = CadTangent.CircleCenter(_tangent1!, Cp(_pick1), _tangent2!, Cp(_pick2), value);
                return center is { } c
                    ? Build(env, new Point2(c.X, c.Y), value)
                    : Fail("Kružnica s tim polumjerom tangentna na oba objekta ne postoji.");
            default:
                return base.Number(env, value);
        }
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    /// <summary>Ttr: već odabrani objekti tangente ostaju istaknuti (žuto) dok se ne zada polumjer.</summary>
    public override IReadOnlyList<CadEntity> Emphasized
        => _mode switch
        {
            Mode.TanTanPick2 when _tangent1 is { } a => [a],
            Mode.TanTanRadius when _tangent1 is { } a && _tangent2 is { } b => [a, b],
            Mode.ThreePoints => [.. _tangentOf.OfType<CadEntity>()],
            _ => [],
        };

    public override uint? EmphasisRgb => 0xFFFFD400u;

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        switch (_mode)
        {
            case Mode.Radius when _center is { } c:
                return CadShapes.Circle(env.Layer, Cp(c), Distance(c, cursor)) is { } r ? WithAxes(r) : [];
            case Mode.Diameter when _center is { } c:
                return CadShapes.Circle(env.Layer, Cp(c), Distance(c, cursor) / 2) is { } d ? WithAxes(d) : [];
            case Mode.TwoPoints when _points.Count == 1:
                var mid = new CadPoint((_points[0].X + cursor.X) / 2, (_points[0].Y + cursor.Y) / 2);
                return CadShapes.Circle(env.Layer, mid, Distance(_points[0], cursor) / 2) is { } two ? WithAxes(two) : [];
            case Mode.ThreePoints when _points.Count == 1:
                return [new CadLine(0, env.Layer, Cp(_points[0]), Cp(cursor))];
            case Mode.ThreePoints when _points.Count == 2:
                return ThreePointCircle(env.Layer, Cp(cursor)) is { } three ? WithAxes(three) : [];
            default:
                return [];
        }
    }

    /// <summary>
    /// 3P kružnica: dvije već zadane točke plus <paramref name="third"/> (točka ili kursor). Bez TAN uvjeta je to kružnica kroz tri točke;
    /// ako je neka točka zadana TAN snapom, kružnica je tangentna na taj objekt (rješava se zajedno s ostalim točkama).
    /// </summary>
    private CadCircle? ThreePointCircle(string layer, CadPoint third)
    {
        CadPoint[] points = [Cp(_points[0]), Cp(_points[1]), third];
        var tangents = new CadEntity?[3];
        for (var i = 0; i < 3; i++)
        {
            tangents[i] = i < _tangentOf.Count ? TangentObject(_tangentOf[i], points[i]) : null;
        }

        if (tangents.All(t => t is null))
        {
            return CadShapes.CircleThroughPoints(layer, points[0], points[1], points[2]);
        }

        var objects = new CadEntity[3];
        for (var i = 0; i < 3; i++)
        {
            objects[i] = tangents[i] ?? new CadCircle(0, layer, points[i], 0); // točka = kružnica polumjera 0
        }

        return CadTangent.CircleTangentToThree(objects[0], points[0], objects[1], points[1], objects[2], points[2]) is { } found
            ? CadShapes.Circle(layer, found.Center, found.Radius)
            : null;
    }

    /// <summary>Objekt tangente: dužina, kružnica ili luk; kod polilinije segment najbliži točki; ostalo (elipsa, spline) se tretira kao obična točka.</summary>
    private static CadEntity? TangentObject(CadEntity? entity, CadPoint hint) => entity switch
    {
        CadLine or CadCircle or CadArc => entity,
        CadPolyline polyline => CadTangent.PolylineSegmentAt(polyline, hint),
        _ => null,
    };

    private static CadToolOutcome Fail(string message) => CadToolOutcome.Say(message);

    /// <summary>CIRCLE+: četiri kraka osi na sloju AXIS (prazno kad je običan CIRCLE ili osi nisu moguće).</summary>
    private IReadOnlyList<CadLine> AxesOf(CadCircle circle)
        => plus is null ? [] : CadCirclePlus.Axes(CadDimension.AxisLayerName, circle.Center, circle.Radius, CadCirclePlus.OvershootFor(plus, circle.Radius), plus.CenterGap) ?? [];

    private CadToolOutcome Done(CadCircle circle)
    {
        var description = Inv($"Crtanje: {Name} (R {circle.Radius:0.###})");
        var added = new List<CadEntity> { circle };
        added.AddRange(AxesOf(circle));
        return new CadToolOutcome(new CadToolEdit([], added, [], description), "  " + description, End: true);
    }

    private IReadOnlyList<CadEntity> WithAxes(CadCircle circle) => [circle, .. AxesOf(circle)];

    private CadToolOutcome Build(CadToolEnv env, Point2 center, double radius)
        => CadShapes.Circle(env.Layer, Cp(center), radius) is { } circle ? Done(circle) : CadToolOutcome.Say("Polumjer mora biti veći od nule.");
}

/// <summary>RECT: dva nasuprotna kuta → zatvorena polilinija.</summary>
internal sealed class CadRectTool : CadTool
{
    private enum Stage
    {
        Corner,
        ChamferFirst,
        ChamferSecond,
        FilletRadius,
        DimLength,
        DimWidth,
        Area,
        AreaBasis,
        AreaValue,
        Rotation,
    }

    private Point2? _first;
    private Stage _stage = Stage.Corner;
    private double _chamfer1;
    private double _chamfer2;
    private double _fillet;
    private double _pendingChamfer1;
    private double _angleRadians;
    private double _pendingLength;
    private double _area;
    private bool _baseIsLength;
    private double? _fixedLength;
    private double? _fixedWidth;

    public override string Name => "RECT";

    public override CadToolWants Wants => CadToolWants.Point;

    public override bool AcceptsNumber => _stage != Stage.Corner && _stage != Stage.AreaBasis;

    public override Point2? BasePoint => _stage == Stage.Corner ? _first : null;

    public override string Prompt => _stage switch
    {
        Stage.ChamferFirst => Inv($"RECT Prva udaljenost ukošenja <{_chamfer1:0.###}>:"),
        Stage.ChamferSecond => Inv($"RECT Druga udaljenost ukošenja <{_chamfer2:0.###}>:"),
        Stage.FilletRadius => Inv($"RECT Polumjer zaobljenja <{_fillet:0.###}>:"),
        Stage.DimLength => "RECT Odredite duljinu pravokutnika (uz X):",
        Stage.DimWidth => "RECT Odredite širinu pravokutnika (uz Y):",
        Stage.Area => "RECT Unesite površinu pravokutnika:",
        Stage.AreaBasis => "RECT Izračunaj ostale dimenzije na temelju [L/W] (L = duljina, W = širina):",
        Stage.AreaValue => _baseIsLength ? "RECT Unesite duljinu pravokutnika:" : "RECT Unesite širinu pravokutnika:",
        Stage.Rotation => Inv($"RECT Odredite kut rotacije u stupnjevima <{_angleRadians * 180.0 / Math.PI:0.###}>:"),
        _ => _first is null
            ? "RECT Odredite prvi kut ili [C/F/D/A/R] (C = ukošenje, F = zaobljenje, D = dimenzije, A = površina, R = rotacija):"
            : _fixedLength is not null
                ? "RECT Odredite smjer drugog kuta (dimenzije su zadane):"
                : "RECT Odredite suprotni kut (ili @širina,visina):",
    };

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        if (_stage == Stage.AreaBasis && keyword is "L" or "W")
        {
            _baseIsLength = keyword == "L";
            _stage = Stage.AreaValue;
            return CadToolOutcome.Nothing;
        }

        if (_stage != Stage.Corner || _first is not null)
        {
            return base.Text(env, keyword);
        }

        switch (keyword)
        {
            case "C":
                _stage = Stage.ChamferFirst;
                return CadToolOutcome.Nothing;
            case "F":
                _stage = Stage.FilletRadius;
                return CadToolOutcome.Nothing;
            case "D":
                _stage = Stage.DimLength;
                return CadToolOutcome.Nothing;
            case "A":
                _stage = Stage.Area;
                return CadToolOutcome.Nothing;
            case "R":
                _stage = Stage.Rotation;
                return CadToolOutcome.Nothing;
            default:
                return base.Text(env, keyword);
        }
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        if (_stage == Stage.Rotation)
        {
            if (!double.IsFinite(value))
            {
                return CadToolOutcome.Say("Kut mora biti broj.");
            }

            _angleRadians = value * Math.PI / 180.0;
            _stage = Stage.Corner;
            return CadToolOutcome.Say(Inv($"  Rotacija: {value:0.###}°"));
        }

        if (_stage is Stage.DimLength or Stage.DimWidth or Stage.Area or Stage.AreaValue)
        {
            if (!double.IsFinite(value) || !(value > 1e-9))
            {
                return CadToolOutcome.Say("Vrijednost mora biti veća od nule.");
            }

            switch (_stage)
            {
                case Stage.DimLength:
                    _pendingLength = value;
                    _stage = Stage.DimWidth;
                    return CadToolOutcome.Nothing;
                case Stage.DimWidth:
                    _fixedLength = _pendingLength;
                    _fixedWidth = value;
                    _stage = Stage.Corner;
                    return CadToolOutcome.Say(Inv($"  Dimenzije: {_pendingLength:0.###} × {value:0.###}"));
                case Stage.Area:
                    _area = value;
                    _stage = Stage.AreaBasis;
                    return CadToolOutcome.Nothing;
                default:
                    _fixedLength = _baseIsLength ? value : _area / value;
                    _fixedWidth = _baseIsLength ? _area / value : value;
                    _stage = Stage.Corner;
                    return CadToolOutcome.Say(Inv($"  Dimenzije: {_fixedLength:0.###} × {_fixedWidth:0.###}"));
            }
        }

        if (!double.IsFinite(value) || value < 0)
        {
            return CadToolOutcome.Say("Udaljenost ne smije biti negativna.");
        }

        switch (_stage)
        {
            case Stage.ChamferFirst:
                _pendingChamfer1 = value;
                _stage = Stage.ChamferSecond;
                return CadToolOutcome.Nothing;
            case Stage.ChamferSecond:
                _chamfer1 = _pendingChamfer1;
                _chamfer2 = value;
                _fillet = 0;
                _stage = Stage.Corner;
                return CadToolOutcome.Say(Inv($"  Ukošenje: {_chamfer1:0.###} × {_chamfer2:0.###}"));
            case Stage.FilletRadius:
                _fillet = value;
                _chamfer1 = 0;
                _chamfer2 = 0;
                _stage = Stage.Corner;
                return CadToolOutcome.Say(Inv($"  Zaobljenje: {_fillet:0.###}"));
            default:
                return base.Number(env, value);
        }
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (_stage != Stage.Corner)
        {
            return CadToolOutcome.Say("Zadajte broj (ili Enter za zadano).");
        }

        if (_first is not { } first)
        {
            _first = point;
            return CadToolOutcome.Nothing;
        }

        var rect = BuildRect(env.Layer, first, point);
        if (rect is null)
        {
            return CadToolOutcome.Say("Pravokutnik nulte veličine ili su ukošenja/zaobljenja prevelika; zadajte drugi kut.");
        }

        var description = Inv($"Crtanje: RECT ({Math.Abs(point.X - first.X):0.###} × {Math.Abs(point.Y - first.Y):0.###})");
        return new CadToolOutcome(new CadToolEdit([], [rect], [], description), "  " + description, End: true);
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        switch (_stage)
        {
            case Stage.ChamferFirst:
                _pendingChamfer1 = _chamfer1;
                _stage = Stage.ChamferSecond;
                return CadToolOutcome.Nothing;
            case Stage.ChamferSecond:
                _chamfer1 = _pendingChamfer1;
                _fillet = 0;
                _stage = Stage.Corner;
                return CadToolOutcome.Nothing;
            case Stage.FilletRadius:
                _chamfer1 = 0;
                _chamfer2 = 0;
                _stage = Stage.Corner;
                return CadToolOutcome.Nothing;
            case Stage.DimLength:
            case Stage.DimWidth:
            case Stage.Area:
            case Stage.AreaBasis:
            case Stage.AreaValue:
            case Stage.Rotation:
                _stage = Stage.Corner;
                return CadToolOutcome.Nothing;
            default:
                return new CadToolOutcome(null, null, End: true);
        }
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => _stage == Stage.Corner && _first is { } f && BuildRect(env.Layer, f, cursor) is { } rect
            ? [rect]
            : [];

    /// <summary>Pravokutnik u okviru zakrenutom za zadani kut oko prvog kuta; uz zadane dimenzije kursor samo bira kvadrant.</summary>
    private CadPolyline? BuildRect(string layer, Point2 first, Point2 cursor)
    {
        var dx = cursor.X - first.X;
        var dy = cursor.Y - first.Y;
        var cos = Math.Cos(_angleRadians);
        var sin = Math.Sin(_angleRadians);
        var lx = (dx * cos) + (dy * sin);
        var ly = (-dx * sin) + (dy * cos);
        if (_fixedLength is { } length && _fixedWidth is { } width)
        {
            lx = (lx < 0 ? -1 : 1) * length;
            ly = (ly < 0 ? -1 : 1) * width;
        }

        var local = CadShapes.RectangleCorners(layer, new CadPoint(0, 0), new CadPoint(lx, ly), _chamfer1, _chamfer2, _fillet);
        if (local is null)
        {
            return null;
        }

        var vertices = new CadVertex[local.Vertices.Count];
        for (var i = 0; i < vertices.Length; i++)
        {
            var v = local.Vertices[i];
            vertices[i] = new CadVertex(first.X + (v.X * cos) - (v.Y * sin), first.Y + (v.X * sin) + (v.Y * cos), v.Bulge);
        }

        return new CadPolyline(local.Id, local.Layer, vertices, local.Closed);
    }
}

/// <summary>
/// ARC kao u AutoCAD-u: zadano tri točke (početak, druga točka, kraj). Opcije: C (središte) — početak/središte/kraj, uz završetak
/// točkom ili [A]ngle (obuhvaćeni kut) i [L] (duljina tetive); E (kraj) — početak/kraj uz središte ili [R]adius. Luk je uvijek
/// suprotno od kazaljke od početne do završne točke.
/// </summary>
internal sealed class CadArcTool : CadTool
{
    private enum Stage
    {
        Start,
        Second,
        End3P,
        CenterAfterStart,
        CenterFirst,
        StartAfterCenter,
        EndFromCenter,
        Angle,
        Chord,
        EndAfterStart,
        CenterOrRadius,
        Radius,
    }

    private Stage _stage = Stage.Start;
    private Point2 _start;
    private Point2 _second;
    private Point2 _center;
    private Point2 _end;

    public override string Name => "ARC";

    public override CadToolWants Wants => CadToolWants.Point;

    public override bool AcceptsNumber => _stage is Stage.Angle or Stage.Chord or Stage.Radius;

    public override Point2? BasePoint => _stage switch
    {
        Stage.Second or Stage.End3P or Stage.CenterAfterStart or Stage.EndAfterStart => _stage == Stage.End3P ? _second : _start,
        Stage.StartAfterCenter or Stage.EndFromCenter or Stage.Angle or Stage.Chord => _center,
        Stage.CenterOrRadius or Stage.Radius => _end,
        _ => null,
    };

    public override string Prompt => _stage switch
    {
        Stage.Start => "ARC Odredite početnu točku luka ili [C]:",
        Stage.Second => "ARC Odredite drugu točku luka ili [C/E]:",
        Stage.End3P => "ARC Odredite završnu točku luka:",
        Stage.CenterAfterStart or Stage.CenterFirst => "ARC Odredite središte luka:",
        Stage.StartAfterCenter => "ARC Odredite početnu točku luka:",
        Stage.EndFromCenter => "ARC Odredite završnu točku luka ili [A/L]:",
        Stage.Angle => "ARC Odredite obuhvaćeni kut (stupnjevi):",
        Stage.Chord => "ARC Odredite duljinu tetive:",
        Stage.EndAfterStart => "ARC Odredite završnu točku luka:",
        Stage.CenterOrRadius => "ARC Odredite središte luka ili [R]:",
        _ => "ARC Odredite polumjer luka (negativan = veći luk):",
    };

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        switch (_stage, keyword)
        {
            case (Stage.Start, "C"):
                _stage = Stage.CenterFirst;
                return CadToolOutcome.Nothing;
            case (Stage.Second, "C"):
                _stage = Stage.CenterAfterStart;
                return CadToolOutcome.Nothing;
            case (Stage.Second, "E"):
                _stage = Stage.EndAfterStart;
                return CadToolOutcome.Nothing;
            case (Stage.EndFromCenter, "A"):
                _stage = Stage.Angle;
                return CadToolOutcome.Nothing;
            case (Stage.EndFromCenter, "L"):
                _stage = Stage.Chord;
                return CadToolOutcome.Nothing;
            case (Stage.CenterOrRadius, "R"):
                _stage = Stage.Radius;
                return CadToolOutcome.Nothing;
            default:
                return base.Text(env, keyword);
        }
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        switch (_stage)
        {
            case Stage.Start:
                _start = point;
                _stage = Stage.Second;
                return CadToolOutcome.Nothing;
            case Stage.Second:
                if (Distance(_start, point) < 1e-9)
                {
                    return CadToolOutcome.Say("Točka se poklapa s prethodnom.");
                }

                _second = point;
                _stage = Stage.End3P;
                return CadToolOutcome.Nothing;
            case Stage.End3P:
                return Done(env, CadShapes.ArcThroughPoints(env.Layer, Cp(_start), Cp(_second), Cp(point)), "Točke su u pravcu; luk nije moguć.");
            case Stage.CenterAfterStart:
                _center = point;
                _stage = Stage.EndFromCenter;
                return CadToolOutcome.Nothing;
            case Stage.CenterFirst:
                _center = point;
                _stage = Stage.StartAfterCenter;
                return CadToolOutcome.Nothing;
            case Stage.StartAfterCenter:
                if (Distance(_center, point) < 1e-9)
                {
                    return CadToolOutcome.Say("Početna točka ne smije biti u središtu.");
                }

                _start = point;
                _stage = Stage.EndFromCenter;
                return CadToolOutcome.Nothing;
            case Stage.EndFromCenter:
                return Done(env, CadShapes.ArcCenterStartEnd(env.Layer, Cp(_center), Cp(_start), Cp(point)), "Završna točka daje luk nulte duljine.");
            case Stage.EndAfterStart:
                if (Distance(_start, point) < 1e-9)
                {
                    return CadToolOutcome.Say("Točka se poklapa s početnom.");
                }

                _end = point;
                _stage = Stage.CenterOrRadius;
                return CadToolOutcome.Nothing;
            case Stage.CenterOrRadius:
                return Done(env, CadShapes.ArcStartEndCenter(env.Layer, Cp(_start), Cp(_end), Cp(point)), "Središte ne daje ispravan luk.");
            default:
                return base.Point(env, point);
        }
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        switch (_stage)
        {
            case Stage.Angle:
                return Done(env, CadShapes.ArcCenterStartAngle(env.Layer, Cp(_center), Cp(_start), value), "Kut mora biti između -360° i 360°, različit od 0.");
            case Stage.Chord:
                return Done(env, CadShapes.ArcCenterStartChord(env.Layer, Cp(_center), Cp(_start), value), "Tetiva mora biti veća od 0 i najviše jednaka promjeru.");
            case Stage.Radius:
                return Done(env, CadShapes.ArcStartEndRadius(env.Layer, Cp(_start), Cp(_end), value), "Polumjer mora biti barem pola tetive.");
            default:
                return base.Number(env, value);
        }
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        switch (_stage)
        {
            case Stage.Second or Stage.CenterAfterStart or Stage.EndAfterStart:
                return Distance(_start, cursor) > 1e-9 ? [new CadLine(0, env.Layer, Cp(_start), Cp(cursor))] : [];
            case Stage.End3P:
                return CadShapes.ArcThroughPoints(env.Layer, Cp(_start), Cp(_second), Cp(cursor)) is { } arc
                    ? [arc]
                    : [new CadLine(0, env.Layer, Cp(_start), Cp(_second)), new CadLine(0, env.Layer, Cp(_second), Cp(cursor))];
            case Stage.StartAfterCenter:
                return Distance(_center, cursor) > 1e-9 ? [new CadLine(0, env.Layer, Cp(_center), Cp(cursor))] : [];
            case Stage.EndFromCenter:
                return CadShapes.ArcCenterStartEnd(env.Layer, Cp(_center), Cp(_start), Cp(cursor)) is { } fromCenter ? [fromCenter] : [];
            case Stage.CenterOrRadius:
                return CadShapes.ArcStartEndCenter(env.Layer, Cp(_start), Cp(_end), Cp(cursor)) is { } withCenter ? [withCenter] : [];
            default:
                return [];
        }
    }

    private static CadToolOutcome Done(CadToolEnv env, CadArc? arc, string failure)
    {
        _ = env;
        if (arc is null)
        {
            return CadToolOutcome.Say(failure);
        }

        var description = Inv($"Crtanje: ARC (R {arc.Radius:0.###})");
        return new CadToolOutcome(new CadToolEdit([], [arc], [], description), "  " + description, End: true);
    }
}

/// <summary>
/// ELLIPSE kao u AutoCAD-u: zadano krajevi jedne osi pa udaljenost do druge osi ili [R]otation; opcija C (središte): središte, kraj osi,
/// druga os; opcija A (luk): nakon elipse početni i završni kut (stupnjevi ili točka) mjereni od velike osi.
/// </summary>
internal sealed class CadEllipseTool : CadTool
{
    private enum Stage
    {
        First,
        CenterPoint,
        AxisEnd,
        Other,
        Rotation,
        StartAngle,
        EndAngle,
    }

    private Stage _stage = Stage.First;
    private bool _arc;
    private bool _centerMode;
    private Point2 _p1;
    private Point2 _p2;
    private CadEllipse? _full;
    private double _startParameter;

    public override string Name => "ELLIPSE";

    public override CadToolWants Wants => CadToolWants.Point;

    public override bool AcceptsNumber => _stage is Stage.Other or Stage.Rotation or Stage.StartAngle or Stage.EndAngle;

    public override Point2? BasePoint => _stage switch
    {
        Stage.AxisEnd => _p1,
        Stage.Other or Stage.Rotation => AxisCenter(),
        Stage.StartAngle or Stage.EndAngle => _full is { } e ? new Point2(e.Center.X, e.Center.Y) : null,
        _ => null,
    };

    public override string Prompt => _stage switch
    {
        Stage.First => "ELLIPSE Odredite krajnju točku osi elipse ili [A/C]:",
        Stage.CenterPoint => "ELLIPSE Odredite središte elipse:",
        Stage.AxisEnd => _centerMode ? "ELLIPSE Odredite krajnju točku osi:" : "ELLIPSE Odredite drugu krajnju točku osi:",
        Stage.Other => "ELLIPSE Odredite udaljenost do druge osi ili [R]:",
        Stage.Rotation => "ELLIPSE Odredite rotaciju oko velike osi (stupnjevi, 0–89.4):",
        Stage.StartAngle => "ELLIPSE Odredite početni kut:",
        _ => "ELLIPSE Odredite završni kut:",
    };

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        switch (_stage, keyword)
        {
            case (Stage.First, "A"):
                _arc = true;
                return CadToolOutcome.Say("  Eliptični luk: najprije zadajte cijelu elipsu.");
            case (Stage.First, "C"):
                _centerMode = true;
                _stage = Stage.CenterPoint;
                return CadToolOutcome.Nothing;
            case (Stage.Other, "R"):
                _stage = Stage.Rotation;
                return CadToolOutcome.Nothing;
            default:
                return base.Text(env, keyword);
        }
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        switch (_stage)
        {
            case Stage.First:
                _p1 = point;
                _stage = Stage.AxisEnd;
                return CadToolOutcome.Nothing;
            case Stage.CenterPoint:
                _p1 = point;
                _stage = Stage.AxisEnd;
                return CadToolOutcome.Nothing;
            case Stage.AxisEnd:
                if (Distance(_p1, point) < 1e-9)
                {
                    return CadToolOutcome.Say("Točka se poklapa s prethodnom.");
                }

                _p2 = point;
                _stage = Stage.Other;
                return CadToolOutcome.Nothing;
            case Stage.Other:
                return DefineFull(env, FromOther(env, point));
            case Stage.StartAngle:
                _startParameter = ParameterOfPoint(point);
                _stage = Stage.EndAngle;
                return CadToolOutcome.Nothing;
            case Stage.EndAngle:
                return Finish(ParameterOfPoint(point));
            default:
                return base.Point(env, point);
        }
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        switch (_stage)
        {
            case Stage.Other:
            {
                // Upisani broj: polovica druge osi, okomito na zadanu os.
                var center = AxisCenter()!.Value;
                var major = MajorVector();
                var len = Math.Sqrt((major.X * major.X) + (major.Y * major.Y));
                return DefineFull(env, CadShapes.Ellipse(env.Layer, Cp(Mirror(center, major, -1)), Cp(Mirror(center, major, 1)),
                    new CadPoint(center.X - (major.Y / len * value), center.Y + (major.X / len * value))));
            }

            case Stage.Rotation:
            {
                if (!(value > 0) || value >= 89.4)
                {
                    return CadToolOutcome.Say("Rotacija mora biti između 0 i 89.4 stupnja.");
                }

                var center = AxisCenter()!.Value;
                var major = MajorVector();
                var ratio = Math.Cos(value * Math.PI / 180.0);
                return DefineFull(env, new CadEllipse(0, env.Layer, Cp(center), new CadPoint(major.X, major.Y), ratio, 0, 2 * Math.PI));
            }

            case Stage.StartAngle:
                _startParameter = ParameterOfAngle(value * Math.PI / 180.0);
                _stage = Stage.EndAngle;
                return CadToolOutcome.Nothing;
            case Stage.EndAngle:
                return Finish(ParameterOfAngle(value * Math.PI / 180.0));
            default:
                return base.Number(env, value);
        }
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        switch (_stage)
        {
            case Stage.AxisEnd:
                return Distance(_p1, cursor) > 1e-9 ? [new CadLine(0, env.Layer, Cp(_p1), Cp(cursor))] : [];
            case Stage.Other:
                return FromOther(env, cursor) is { } e ? [e] : [];
            case Stage.EndAngle when _full is { } full:
                return [full with { StartParameter = _startParameter, EndParameter = _startParameter + 0.01 }];
            default:
                return [];
        }
    }

    private Point2? AxisCenter() => _stage switch
    {
        Stage.Other or Stage.Rotation => _centerMode ? _p1 : new Point2((_p1.X + _p2.X) / 2, (_p1.Y + _p2.Y) / 2),
        _ => null,
    };

    /// <summary>Vektor velike osi (od središta do kraja) prije nego što je poznata druga os.</summary>
    private Point2 MajorVector()
        => _centerMode ? new Point2(_p2.X - _p1.X, _p2.Y - _p1.Y) : new Point2((_p2.X - _p1.X) / 2, (_p2.Y - _p1.Y) / 2);

    private static Point2 Mirror(Point2 center, Point2 major, int sign) => new(center.X + (sign * major.X), center.Y + (sign * major.Y));

    private CadEllipse? FromOther(CadToolEnv env, Point2 other)
    {
        var center = AxisCenter();
        if (center is null)
        {
            return null;
        }

        var major = MajorVector();
        return CadShapes.Ellipse(env.Layer, Cp(Mirror(center.Value, major, -1)), Cp(Mirror(center.Value, major, 1)), Cp(other));
    }

    private CadToolOutcome DefineFull(CadToolEnv env, CadEllipse? ellipse)
    {
        _ = env;
        if (ellipse is null)
        {
            return CadToolOutcome.Say("Druga os mora biti veća od nule.");
        }

        if (!_arc)
        {
            var description = Inv($"Crtanje: ELLIPSE ({ellipse.MajorRadius:0.###} × {ellipse.MinorRadius:0.###})");
            return new CadToolOutcome(new CadToolEdit([], [ellipse], [], description), "  " + description, End: true);
        }

        _full = ellipse;
        _stage = Stage.StartAngle;
        return CadToolOutcome.Nothing;
    }

    private CadToolOutcome Finish(double endParameter)
    {
        var ellipse = _full!;
        if (Math.Abs(Normalize(endParameter) - Normalize(_startParameter)) < 1e-9)
        {
            return CadToolOutcome.Say("Početni i završni kut se poklapaju.");
        }

        var start = Normalize(_startParameter);
        var sweep = Normalize(endParameter - _startParameter);
        var arc = ellipse with { StartParameter = start, EndParameter = start + sweep };
        var description = Inv($"Crtanje: ELLIPSE luk ({ellipse.MajorRadius:0.###} × {ellipse.MinorRadius:0.###})");
        return new CadToolOutcome(new CadToolEdit([], [arc], [], description), "  " + description, End: true);
    }

    /// <summary>Parametar elipse za polarni kut (od velike osi) točke u odnosu na središte.</summary>
    private double ParameterOfPoint(Point2 point)
    {
        var e = _full!;
        var angle = Math.Atan2(point.Y - e.Center.Y, point.X - e.Center.X) - Math.Atan2(e.MajorAxisEnd.Y, e.MajorAxisEnd.X);
        return ParameterOfAngle(angle);
    }

    /// <summary>Kut mjeren od velike osi → parametar t (tan t = (a/b)·tan kuta).</summary>
    private double ParameterOfAngle(double angle)
    {
        var e = _full!;
        return Math.Atan2(Math.Sin(angle) * e.MajorRadius, Math.Cos(angle) * e.MinorRadius);
    }

    private static double Normalize(double angle)
    {
        var a = angle % (2 * Math.PI);
        return a < 0 ? a + (2 * Math.PI) : a;
    }
}

// ======================================================================================== izmjena

/// <summary>
/// Zajednički dio naredbi koje rade nad odabranim objektima (MOVE, COPY, ROTATE, MIRROR): odabir (klik ili okvir, pa Enter; već
/// odabrani objekti se preuzimaju odmah), a zatim točke naredbe. Odabrani objekti se snimaju pri prijelazu iz odabira.
/// </summary>
internal abstract class CadSelectTool : CadTool
{
    public override bool ClearsSelectionOnAbort => true;

    // Kao u AutoCAD-u: nakon izvršene radnje objekti ostaju neodabrani, a naredbeni redak čeka novu naredbu (odabir se vraća s P).
    public override bool ClearsSelectionOnEnd => true;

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

    public override bool SupportsPreviousSelection => CurrentPhase == Phase.Select;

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

    protected string SelectPrompt => Name + " Odaberite objekte (klik ili okvir) ili [ALL/P], pa Enter:";
}

/// <summary>ERASE: odabir objekata (klik ili okvir), pa Enter briše; jedan korak Undo. Već odabrani objekti se brišu odmah (bez te naredbe).</summary>
internal sealed class CadEraseTool() : CadSelectTool([])
{
    public override string Name => "ERASE";

    public override string Prompt => SelectPrompt;

    public override bool ClearsSelectionOnEnd => true;

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        var chosen = env.Selected;
        if (chosen.Count == 0)
        {
            return CadToolOutcome.Say("ERASE: odaberite barem jedan objekt (klik ili okvir), pa Enter.");
        }

        var description = Inv($"ERASE ({chosen.Count})");
        return new CadToolOutcome(new CadToolEdit([.. chosen.Select(e => e.Id)], [], [], description), "  " + description, End: true);
    }
}

/// <summary>MOVE: bazna točka (ili pomak), pa druga točka; Enter na drugom upitu uzima prvu točku kao pomak (kao u AutoCAD-u).</summary>
internal sealed class CadMoveTool(IReadOnlyList<CadEntity> preselected) : CadSelectTool(preselected)
{
    public override string Name => "MOVE";

    public override Point2? BasePoint => CurrentPhase == Phase.Second ? First : null;

    public override string Prompt => CurrentPhase switch
    {
        Phase.Select => SelectPrompt,
        Phase.First => "MOVE Odredite baznu točku ili pomak:",
        _ => "MOVE Odredite drugu točku pomaka ili <koristi prvu točku kao pomak>:",
    };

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
        => CurrentPhase == Phase.Second ? PreviewOf(e => CadTransforms.Move(e, cursor.X - First.X, cursor.Y - First.Y)) : [];

    internal static string CombineNotes(string main, string? note) => note is null ? main : main + "\n" + note;

    private CadToolOutcome Apply(double dx, double dy)
    {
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
}

/// <summary>
/// COPY: bazna točka (ili pomak), pa druga točka; zadano je JEDNA kopija, a opcija M (Multiple) omogućuje više odredišta do Enter.
/// Enter na drugom upitu (bez M) uzima prvu točku kao pomak. Svaka kopija je zasebna radnja Undo.
/// </summary>
internal sealed class CadCopyTool(IReadOnlyList<CadEntity> preselected) : CadSelectTool(preselected)
{
    private bool _multiple;
    private int _made;
    private bool _askCount;
    private int _arrayCount;
    private bool _fit;

    public override string Name => "COPY";

    public override bool AcceptsNumber => _askCount;

    public override Point2? BasePoint => CurrentPhase == Phase.Second ? First : null;

    public override string Prompt => CurrentPhase switch
    {
        Phase.Select => SelectPrompt,
        Phase.First => _multiple ? "COPY Odredite baznu točku ili pomak:" : "COPY Odredite baznu točku ili pomak ili [M]:",
        _ => _askCount
            ? "COPY Unesite broj stavki u nizu (uključujući original):"
            : _arrayCount > 0
                ? (_fit
                    ? "COPY Odredite drugu točku (zadnja stavka niza) ili [S(pacing)]:"
                    : "COPY Odredite drugu točku (razmak među stavkama) ili [F(it)]:")
                : _multiple
                    ? "COPY Odredite drugu točku pomaka ili [A] <završi>:"
                    : "COPY Odredite drugu točku pomaka ili [A] <koristi prvu točku kao pomak>:",
    };

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        if (keyword == "M" && CurrentPhase == Phase.First && !_multiple)
        {
            _multiple = true;
            return CadToolOutcome.Nothing;
        }

        if (CurrentPhase == Phase.Second && _made == 0)
        {
            if (keyword == "A" && _arrayCount == 0 && !_askCount)
            {
                _askCount = true;
                return CadToolOutcome.Nothing;
            }

            if (keyword == "F" && _arrayCount > 0)
            {
                _fit = true;
                return CadToolOutcome.Nothing;
            }

            if (keyword == "S" && _arrayCount > 0)
            {
                _fit = false;
                return CadToolOutcome.Nothing;
            }
        }

        return base.Text(env, keyword);
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        if (!_askCount)
        {
            return base.Number(env, value);
        }

        if (!double.IsFinite(value) || value < 2 || value > 10000 || Math.Abs(value - Math.Round(value)) > 1e-9)
        {
            return CadToolOutcome.Say("Broj stavki mora biti cijeli broj od 2 do 10000.");
        }

        _arrayCount = (int)Math.Round(value);
        _askCount = false;
        return CadToolOutcome.Say(Inv($"  Niz: {_arrayCount} stavki"));
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (CurrentPhase == Phase.First)
        {
            First = point;
            CurrentPhase = Phase.Second;
            return CadToolOutcome.Nothing;
        }

        if (_askCount)
        {
            return CadToolOutcome.Say("Najprije unesite broj stavki niza.");
        }

        if (_arrayCount > 0)
        {
            var (sx, sy) = Step(point);
            return ApplyArray(sx, sy);
        }

        return Apply(point.X - First.X, point.Y - First.Y);
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        if (_askCount || _arrayCount > 0)
        {
            return CurrentPhase == Phase.Second && _arrayCount > 0 && !_askCount
                ? CadToolOutcome.Say("Zadajte drugu točku niza.")
                : new CadToolOutcome(null, null, End: true);
        }

        return CurrentPhase == Phase.Second && !_multiple && _made == 0 ? Apply(First.X, First.Y) : base.Finish(env);
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        if (CurrentPhase != Phase.Second || _askCount)
        {
            return [];
        }

        if (_arrayCount == 0)
        {
            return PreviewOf(e => CadTransforms.Move(e, cursor.X - First.X, cursor.Y - First.Y));
        }

        var (sx, sy) = Step(cursor);
        var shown = new List<CadEntity>();
        for (var k = 1; k < Math.Min(_arrayCount, 20); k++)
        {
            var dx = sx * k;
            var dy = sy * k;
            shown.AddRange(PreviewOf(e => CadTransforms.Move(e, dx, dy)));
        }

        return shown;
    }

    private (double X, double Y) Step(Point2 point)
    {
        var divisor = _fit ? _arrayCount - 1 : 1;
        return ((point.X - First.X) / divisor, (point.Y - First.Y) / divisor);
    }

    private CadToolOutcome ApplyArray(double stepX, double stepY)
    {
        if (Math.Abs(stepX) < 1e-12 && Math.Abs(stepY) < 1e-12)
        {
            return CadToolOutcome.Say("Razmak je nula; kopije bi pale na original.");
        }

        var all = new List<CadEntity>();
        string? note = null;
        for (var k = 1; k < _arrayCount; k++)
        {
            var dx = stepX * k;
            var dy = stepY * k;
            var (copies, skipped) = Transform(e => CadTransforms.Move(e, dx, dy));
            all.AddRange(copies);
            note ??= skipped;
        }

        if (all.Count == 0)
        {
            return new CadToolOutcome(null, "COPY: nijedan odabrani entitet nije podržan.", End: true);
        }

        var description = Inv($"COPY niz ({_arrayCount} stavki)");
        return new CadToolOutcome(new CadToolEdit([], all, [], description), CadMoveTool.CombineNotes("  " + description, note), End: true);
    }

    private CadToolOutcome Apply(double dx, double dy)
    {
        if (Math.Abs(dx) < 1e-12 && Math.Abs(dy) < 1e-12)
        {
            return CadToolOutcome.Say("Pomak je nula; kopija bi pala točno na original.");
        }

        var (copies, note) = Transform(e => CadTransforms.Move(e, dx, dy));
        if (copies.Count == 0)
        {
            return new CadToolOutcome(null, "COPY: nijedan odabrani entitet nije podržan.", End: true);
        }

        _made++;
        var description = Inv($"COPY ({copies.Count})");
        return new CadToolOutcome(new CadToolEdit([], copies, [], description), CadMoveTool.CombineNotes("  " + description, note), End: !_multiple);
    }
}

/// <summary>
/// ROTATE: bazna točka, pa kut rotacije (točka ili stupnjevi, suprotno od kazaljke) ili opcija R (Reference): referentni kut
/// <0>, pa novi kut; rotacija je razlika novog i referentnog kuta.
/// </summary>
internal sealed class CadRotateTool(IReadOnlyList<CadEntity> preselected) : CadSelectTool(preselected)
{
    private enum Ref
    {
        None,
        Reference,
        NewAngle,
    }

    private Ref _ref = Ref.None;
    private double _referenceRadians;
    private bool _copy;

    public override string Name => "ROTATE";

    public override bool AcceptsNumber => CurrentPhase == Phase.Second;

    public override Point2? BasePoint => CurrentPhase == Phase.Second ? First : null;

    public override string Prompt => CurrentPhase switch
    {
        Phase.Select => SelectPrompt,
        Phase.First => "ROTATE Odredite baznu točku:",
        _ => _ref switch
        {
            Ref.Reference => "ROTATE Odredite referentni kut <0>:",
            Ref.NewAngle => "ROTATE Odredite novi kut:",
            _ => "ROTATE Odredite kut rotacije ili [C/R]:",
        },
    };

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        if (keyword == "R" && CurrentPhase == Phase.Second && _ref == Ref.None)
        {
            _ref = Ref.Reference;
            return CadToolOutcome.Nothing;
        }

        if (keyword == "C" && CurrentPhase == Phase.Second && _ref == Ref.None && !_copy)
        {
            _copy = true;
            return CadToolOutcome.Say("  Rotacija kopije; izvornik ostaje.");
        }

        return base.Text(env, keyword);
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        if (CurrentPhase == Phase.Second && _ref == Ref.Reference)
        {
            _referenceRadians = 0;
            _ref = Ref.NewAngle;
            return CadToolOutcome.Nothing;
        }

        return base.Finish(env);
    }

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

        return Angle(Math.Atan2(point.Y - First.Y, point.X - First.X));
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
        => CurrentPhase == Phase.Second ? Angle(value * Math.PI / 180.0) : base.Number(env, value);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        if (CurrentPhase != Phase.Second || _ref == Ref.Reference || Distance(First, cursor) < 1e-9)
        {
            return [];
        }

        var angle = Math.Atan2(cursor.Y - First.Y, cursor.X - First.X) - (_ref == Ref.NewAngle ? _referenceRadians : 0);
        return PreviewOf(e => CadTransforms.Rotate(e, Cp(First), angle));
    }

    private CadToolOutcome Angle(double radians)
    {
        switch (_ref)
        {
            case Ref.Reference:
                _referenceRadians = radians;
                _ref = Ref.NewAngle;
                return CadToolOutcome.Nothing;
            case Ref.NewAngle:
                return Apply(radians - _referenceRadians);
            default:
                return Apply(radians);
        }
    }

    private CadToolOutcome Apply(double radians)
    {
        var (rotated, note) = Transform(e => CadTransforms.Rotate(e, Cp(First), radians));
        if (rotated.Count == 0)
        {
            return new CadToolOutcome(null, "ROTATE: nijedan odabrani entitet nije podržan.", End: true);
        }

        var description = Inv($"ROTATE ({rotated.Count}, {radians * 180.0 / Math.PI:0.###}°{(_copy ? ", kopija" : string.Empty)})");
        var edit = _copy ? new CadToolEdit([], rotated, [], description) : new CadToolEdit([], [], rotated, description);
        return new CadToolOutcome(edit, CadMoveTool.CombineNotes("  " + description, note), End: true);
    }
}

/// <summary>
/// SCALE: bazna točka, pa faktor (broj ili točka: faktor je udaljenost od bazne točke) ili opcija R (Reference): referentna duljina
/// <1>, pa nova duljina; faktor je nova / referentna. Faktor mora biti veći od nule.
/// </summary>
internal sealed class CadScaleTool(IReadOnlyList<CadEntity> preselected) : CadSelectTool(preselected)
{
    private enum Ref
    {
        None,
        Reference,
        NewLength,
    }

    private Ref _ref = Ref.None;
    private double _referenceLength = 1.0;
    private bool _copy;

    public override string Name => "SCALE";

    public override bool AcceptsNumber => CurrentPhase == Phase.Second;

    public override Point2? BasePoint => CurrentPhase == Phase.Second ? First : null;

    public override string Prompt => CurrentPhase switch
    {
        Phase.Select => SelectPrompt,
        Phase.First => "SCALE Odredite baznu točku:",
        _ => _ref switch
        {
            Ref.Reference => "SCALE Odredite referentnu duljinu <1>:",
            Ref.NewLength => "SCALE Odredite novu duljinu:",
            _ => "SCALE Odredite faktor mjerila ili [C/R]:",
        },
    };

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        if (keyword == "R" && CurrentPhase == Phase.Second && _ref == Ref.None)
        {
            _ref = Ref.Reference;
            return CadToolOutcome.Nothing;
        }

        if (keyword == "C" && CurrentPhase == Phase.Second && _ref == Ref.None && !_copy)
        {
            _copy = true;
            return CadToolOutcome.Say("  Mjerilo kopije; izvornik ostaje.");
        }

        return base.Text(env, keyword);
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        if (CurrentPhase == Phase.Second && _ref == Ref.Reference)
        {
            _referenceLength = 1.0;
            _ref = Ref.NewLength;
            return CadToolOutcome.Nothing;
        }

        return base.Finish(env);
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (CurrentPhase == Phase.First)
        {
            First = point;
            CurrentPhase = Phase.Second;
            return CadToolOutcome.Nothing;
        }

        var length = Distance(First, point);
        return length < 1e-9 ? CadToolOutcome.Say("Točka se poklapa s baznom; zadajte drugu točku ili faktor.") : Value(length);
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
        => CurrentPhase == Phase.Second ? Value(value) : base.Number(env, value);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        if (CurrentPhase != Phase.Second || _ref == Ref.Reference)
        {
            return [];
        }

        var length = Distance(First, cursor);
        if (length < 1e-9)
        {
            return [];
        }

        var factor = _ref == Ref.NewLength ? length / _referenceLength : length;
        return PreviewOf(e => CadTransforms.Scale(e, Cp(First), factor));
    }

    private CadToolOutcome Value(double value)
    {
        if (!(value > 0) || !double.IsFinite(value))
        {
            return CadToolOutcome.Say("Faktor / duljina mora biti veći od nule.");
        }

        switch (_ref)
        {
            case Ref.Reference:
                _referenceLength = value;
                _ref = Ref.NewLength;
                return CadToolOutcome.Nothing;
            case Ref.NewLength:
                return Apply(value / _referenceLength);
            default:
                return Apply(value);
        }
    }

    private CadToolOutcome Apply(double factor)
    {
        var (scaled, note) = Transform(e => CadTransforms.Scale(e, Cp(First), factor));
        if (scaled.Count == 0)
        {
            return new CadToolOutcome(null, "SCALE: nijedan odabrani entitet nije podržan.", End: true);
        }

        var description = Inv($"SCALE ({scaled.Count}, {factor:0.####}{(_copy ? ", kopija" : string.Empty)})");
        var edit = _copy ? new CadToolEdit([], scaled, [], description) : new CadToolEdit([], [], scaled, description);
        return new CadToolOutcome(edit, CadMoveTool.CombineNotes("  " + description, note), End: true);
    }
}

/// <summary>MIRROR: dvije točke osi zrcaljenja, pa „Obrisati izvorne objekte? [Y/N] <N>” (zadano su izvornici zadržani).</summary>
internal sealed class CadMirrorTool(IReadOnlyList<CadEntity> preselected) : CadSelectTool(preselected)
{
    private Point2? _axisEnd;

    public override string Name => "MIRROR";

    public override Point2? BasePoint => CurrentPhase == Phase.Second && _axisEnd is null ? First : null;

    public override string Prompt => CurrentPhase switch
    {
        Phase.Select => SelectPrompt,
        Phase.First => "MIRROR Odredite prvu točku osi zrcaljenja:",
        _ => _axisEnd is null
            ? "MIRROR Odredite drugu točku osi zrcaljenja:"
            : "MIRROR Obrisati izvorne objekte? [Y/N] <N>:",
    };

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (CurrentPhase == Phase.First)
        {
            First = point;
            CurrentPhase = Phase.Second;
            return CadToolOutcome.Nothing;
        }

        if (_axisEnd is not null)
        {
            return CadToolOutcome.Say("Odgovorite Y ili N (Enter = N).");
        }

        if (Distance(First, point) < 1e-9)
        {
            return CadToolOutcome.Say("Os zrcaljenja treba dvije različite točke.");
        }

        _axisEnd = point;
        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        if (_axisEnd is not null)
        {
            switch (keyword)
            {
                case "Y" or "D":
                    return Build(deleteSource: true);
                case "N":
                    return Build(deleteSource: false);
            }
        }

        return base.Text(env, keyword);
    }

    public override CadToolOutcome Finish(CadToolEnv env) => _axisEnd is not null ? Build(deleteSource: false) : base.Finish(env);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => CurrentPhase == Phase.Second && _axisEnd is null && Distance(First, cursor) > 1e-9
            ? PreviewOf(e => CadTransforms.Mirror(e, Cp(First), Cp(cursor)))
            : [];

    private CadToolOutcome Build(bool deleteSource)
    {
        var axisEnd = _axisEnd!.Value;
        var (mirrored, note) = Transform(e => CadTransforms.Mirror(e, Cp(First), Cp(axisEnd)));
        if (mirrored.Count == 0)
        {
            return new CadToolOutcome(null, "MIRROR: nijedan odabrani entitet nije podržan.", End: true);
        }

        var remove = deleteSource ? Items.Select(e => e.Id).ToArray() : [];
        var description = Inv($"MIRROR ({mirrored.Count}{(deleteSource ? ", izvornici obrisani" : string.Empty)})");
        return new CadToolOutcome(
            new CadToolEdit(remove, mirrored, [], description),
            CadMoveTool.CombineNotes("  " + description + (deleteSource ? string.Empty : " (izvornici zadržani)"), note),
            End: true);
    }
}

/// <summary>
/// OFFSET: odmak (broj ili dvije točke), pa klik na objekt, pa točka na strani odmaka. Ponavlja se za sljedeći objekt dok se
/// ne pritisne Enter/Esc. Nepodržani entiteti se odbijaju s razlogom.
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
    private bool _through;
    private double _distance;
    private Point2? _distanceBase;
    private CadEntity? _target;
    private bool _erase;
    private bool _currentLayer;
    private bool _multiple;
    private bool _askErase;
    private bool _askLayer;

    public override string Name => "OFFSET";

    public override CadToolWants Wants => _step == Step.Pick ? CadToolWants.Entity : CadToolWants.Point;

    public override bool AcceptsNumber => _step == Step.Distance && !_askErase && !_askLayer;

    public override Point2? BasePoint => _step == Step.Distance ? _distanceBase : null;

    public override string Prompt => _askErase
        ? Inv($"OFFSET Obrisati izvorni objekt nakon odmaka? [Y/N] <{(_erase ? 'Y' : 'N')}>:")
        : _askLayer
            ? Inv($"OFFSET Unesite sloj za nove objekte [C(urrent)/S(ource)] <{(_currentLayer ? 'C' : 'S')}>:")
            : _step switch
            {
                Step.Distance => _distanceBase is null
                    ? "OFFSET Odredite odmak ili [T/E/L] <T>:"
                    : "OFFSET Odredite drugu točku (udaljenost = odmak):",
                Step.Pick => "OFFSET Odaberite objekt za odmak ili <izlaz>:",
                _ => _through
                    ? "OFFSET Odredite točku kroz koju prolazi ili [M]:"
                    : "OFFSET Odredite točku na strani odmaka ili [M(ultiple)]:",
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
        var target = _target!;
        var distance = _through ? target.DistanceTo(Cp(point)) : _distance;
        var result = CadOffset.TryOffset(target, Cp(point), distance, out var reason);
        if (!_multiple || result is null)
        {
            _target = null;
            _step = Step.Pick;
        }

        if (result is null)
        {
            return CadToolOutcome.Say("OFFSET: " + reason);
        }

        if (_currentLayer)
        {
            result = result with { Layer = env.Layer };
        }

        // Uz Multiple izvor se briše (opcija E) tek s prvim odmakom; sljedeći odmaci idu od istog (već obrisanog) izvornika.
        var remove = _erase && !_erased ? new[] { target.Id } : [];
        _erased |= _erase;
        var description = Inv($"OFFSET: {target.TypeName} #{target.Id} ({distance:0.###})");
        return new CadToolOutcome(new CadToolEdit(remove, [result], [], description), "  " + description);
    }

    private bool _erased;

    public override CadToolOutcome Number(CadToolEnv env, double value)
        => AcceptsNumber ? SetDistance(value) : base.Number(env, value);

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        _target = entity;
        _erased = false;
        _step = Step.Side;
        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        if (_askErase && keyword is "Y" or "N")
        {
            _erase = keyword == "Y";
            _askErase = false;
            return CadToolOutcome.Say(Inv($"  Brisanje izvora: {(_erase ? "da" : "ne")}"));
        }

        if (_askLayer && keyword is "C" or "S")
        {
            _currentLayer = keyword == "C";
            _askLayer = false;
            return CadToolOutcome.Say("  Sloj novih objekata: " + (_currentLayer ? "trenutni" : "izvorni"));
        }

        if (_step == Step.Distance && !_askErase && !_askLayer && _distanceBase is null)
        {
            switch (keyword)
            {
                case "T":
                    return BeginThrough();
                case "E":
                    _askErase = true;
                    return CadToolOutcome.Nothing;
                case "L":
                    _askLayer = true;
                    return CadToolOutcome.Nothing;
            }
        }

        if (keyword == "M" && _step == Step.Side && !_multiple)
        {
            _multiple = true;
            return CadToolOutcome.Say("  Više odmaka: točke na strani, Enter za kraj.");
        }

        return base.Text(env, keyword);
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        if (_askErase || _askLayer)
        {
            _askErase = false;
            _askLayer = false;
            return CadToolOutcome.Nothing;
        }

        if (_step == Step.Side && _multiple)
        {
            _multiple = false;
            _target = null;
            _step = Step.Pick;
            return CadToolOutcome.Nothing;
        }

        return _step == Step.Distance && _distanceBase is null ? BeginThrough() : new CadToolOutcome(null, null, End: true);
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => _step == Step.Side && _target is { } target
            && CadOffset.TryOffset(target, Cp(cursor), _through ? target.DistanceTo(Cp(cursor)) : _distance, out _) is { } shown
            ? [shown]
            : [];

    private CadToolOutcome BeginThrough()
    {
        _through = true;
        _step = Step.Pick;
        return CadToolOutcome.Say("  Odmak: kroz točku");
    }

    private CadToolOutcome SetDistance(double value)
    {
        if (!(value > 1e-9) || !double.IsFinite(value))
        {
            return CadToolOutcome.Say("Odmak mora biti veći od nule.");
        }

        _distance = value;
        _through = false;
        _step = Step.Pick;
        return CadToolOutcome.Say(Inv($"  Odmak: {value:0.###}"));
    }
}

/// <summary>
/// TRIM kao u AutoCAD-u 2002: najprije se odaberu rubovi rezanja (Enter bez odabira = svi objekti), zatim se klikom odabire dio koji
/// se uklanja. Opcije: F (ograda — skraćuje sve što prelazi), C (prozor — skraćuje sve što dodiruje), P (projekcija: samo 2D, bez učinka),
/// E (rub: bez produživanja / produžen), U (poništi zadnje skraćivanje). Produživanje uz Shift nije podržano.
/// </summary>
internal sealed class CadTrimTool(bool extendMode = false) : CadTool
{
    private readonly bool _isExtend = extendMode;

    private enum Stage
    {
        Edges,
        Pick,
        Fence,
        CrossingFirst,
        CrossingSecond,
    }

    private Stage _stage = Stage.Edges;
    private HashSet<int>? _edgeIds;
    private IReadOnlyList<CadEntity> _edges = [];
    private bool _windowExtend;
    private bool _extend;
    private int _trims;
    private readonly List<Point2> _fence = [];
    private Point2 _corner;

    public override string Name => _isExtend ? "EXTEND" : "TRIM";

    public override bool ClearsSelectionOnAbort => true;

    public override bool ClearsSelectionOnEnd => true;

    /// <summary>Klik (ili prozor) u EXTEND-u produžuje, a Shift skraćuje; u TRIM-u obrnuto.</summary>
    private bool Extending(bool shift) => _isExtend ? !shift : shift;

    private string Label(bool extending)
        => _isExtend ? (extending ? "EXTEND: " : "EXTEND (skrati): ") : (extending ? "TRIM (produži): " : "TRIM: ");

    public override IReadOnlyList<CadEntity> Emphasized => _stage == Stage.Edges ? [] : _edges;

    public override CadToolWants Wants => _stage switch
    {
        Stage.Edges => CadToolWants.Selection,
        Stage.Pick => CadToolWants.Entity,
        _ => CadToolWants.Point,
    };

    public override Point2? BasePoint => _stage switch
    {
        Stage.Fence when _fence.Count > 0 => _fence[^1],
        Stage.CrossingSecond => _corner,
        _ => null,
    };

    public override string Prompt => _isExtend
        ? _stage switch
        {
            Stage.Edges => "EXTEND Odaberite granične rubove (klik ili okvir; Enter = svi objekti):",
            Stage.Pick => "EXTEND Kliknite objekt za produženje blizu kraja (Shift = skrati), klik u prazno = prozor, ili [F/C/P/E/U]:",
            Stage.Fence => _fence.Count == 0 ? "EXTEND Odredite prvu točku ograde:" : "EXTEND Odredite sljedeću točku ograde (Enter = primijeni):",
            Stage.CrossingFirst => "EXTEND Odredite prvi kut prozora:",
            _ => "EXTEND Odredite suprotni kut prozora:",
        }
        : _stage switch
        {
            Stage.Edges => "TRIM Odaberite rubove rezanja (klik ili okvir; Enter = svi objekti):",
            Stage.Pick => "TRIM Kliknite objekt za skraćivanje (Shift = produži), klik u prazno = prozor, ili [F/C/P/E/V/N/U] (V/N = skrati sve vanjsko/unutarnje od konture):",
            Stage.Fence => _fence.Count == 0 ? "TRIM Odredite prvu točku ograde:" : "TRIM Odredite sljedeću točku ograde (Enter = primijeni):",
            Stage.CrossingFirst => "TRIM Odredite prvi kut prozora:",
            _ => "TRIM Odredite suprotni kut prozora:",
        };

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        switch (_stage)
        {
            case Stage.Edges:
                var chosen = env.Selected;
                _edgeIds = chosen.Count == 0 ? null : [.. chosen.Select(e => e.Id)];
                _edges = [.. chosen];
                _stage = Stage.Pick;
                return CadToolOutcome.Say(chosen.Count == 0 ? "  Rubovi: svi objekti" : Inv($"  Rubovi: {chosen.Count}"));
            case Stage.Fence:
                return ApplyFence(env);
            case Stage.CrossingFirst or Stage.CrossingSecond:
                _stage = Stage.Pick;
                return CadToolOutcome.Say("  Prozor odbačen.");
            default:
                return new CadToolOutcome(null, null, End: true);
        }
    }

    public override CadToolOutcome? UndoStep(CadToolEnv env) => _trims == 0 ? null : Text(env, "U");

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        if (_stage != Stage.Pick)
        {
            return base.Text(env, keyword);
        }

        switch (keyword)
        {
            case "F":
                _fence.Clear();
                _stage = Stage.Fence;
                return CadToolOutcome.Nothing;
            case "C":
                _stage = Stage.CrossingFirst;
                return CadToolOutcome.Nothing;
            case "V" or "N" when !_isExtend:
                return ApplySide(env, outside: keyword == "V");
            case "P":
                return CadToolOutcome.Say("  Projekcija: crtež je 2D, opcija nema učinka.");
            case "E":
                _extend = !_extend;
                return CadToolOutcome.Say(_extend ? "  Rub: produžen (rubovi vrijede i izvan svojih krajeva)." : "  Rub: bez produživanja.");            case "U":
                if (_trims == 0)
                {
                    return CadToolOutcome.Say("Nema skraćivanja za poništavanje.");
                }

                _trims--;
                return new CadToolOutcome(null, "  Zadnje skraćivanje poništeno.", UndoLast: true);
            default:
                return base.Text(env, keyword);
        }
    }

    public override CadToolOutcome PickEmpty(CadToolEnv env, Point2 world)
    {
        if (_stage != Stage.Pick)
        {
            return base.PickEmpty(env, world);
        }

        // Kao noviji AutoCAD: klik u prazno započinje prozor (bilo s lijeva bilo s desna) - sve što dodiruje prozor se skraćuje.
        // Shift pri prvom ili drugom kliku: prozor PRODUŽUJE dužine i polilinije do rubova.
        _corner = world;
        _windowExtend = ShiftDown; // Shift pri prvom kliku (u EXTEND-u: prozor skraćuje umjesto da produžuje)
        _stage = Stage.CrossingSecond;
        return CadToolOutcome.Say("  Prozor: odredite suprotni kut.");
    }

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        if (_stage != Stage.Pick)
        {
            return base.Pick(env, entity, click);
        }

        var extending = Extending(ShiftDown);
        var result = extending
            ? CadTrim.Extend(env.Document, entity, Cp(click), _edgeIds, _extend).WithStyleFrom(entity)
            : CadTrim.Trim(env.Document, entity, Cp(click), _edgeIds, _extend).WithStyleFrom(entity);
        if (!result.Success)
        {
            var hint = _edgeIds is { Count: > 0 }
                ? Inv($" (rubovi su samo odabrani objekti: {_edgeIds.Count}; za sve objekte pokrenite {Name} i odmah pritisnite Enter)")
                : string.Empty;
            return CadToolOutcome.Say(Label(extending) + result.Failure + hint);
        }

        _trims++;
        var description = _isExtend
            ? Inv($"{(extending ? "EXTEND" : "EXTEND skrati")}: {entity.TypeName} #{entity.Id}")
            : Inv($"{(extending ? "TRIM produži" : "TRIM")}: {entity.TypeName} #{entity.Id}");
        MarkEdgesReplaced([entity.Id]);
        return new CadToolOutcome(new CadToolEdit([entity.Id], result.Pieces, [], description), "  " + description);
    }

    private List<int>? _pendingEdgeRemoved;

    /// <summary>Rub koji je upravo skraćen zamijenjen je novim komadima: oni nastavljaju biti rubovi (kao u AutoCAD-u).</summary>
    private void MarkEdgesReplaced(IEnumerable<int> removed)
    {
        _pendingEdgeRemoved = _edgeIds is null ? null : [.. removed.Where(_edgeIds.Contains)];
    }

    public override void Committed(IReadOnlyList<CadEntity> added)
    {
        var removed = _pendingEdgeRemoved;
        if (removed is { Count: > 0 } && _edgeIds is not null)
        {
            foreach (var id in removed)
            {
                _edgeIds.Remove(id);
            }

            foreach (var piece in added)
            {
                _edgeIds.Add(piece.Id);
            }

            _edges = [.. _edges.Where(e => !removed.Contains(e.Id)), .. added];
        }

        _pendingEdgeRemoved = null;
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        switch (_stage)
        {
            case Stage.Fence:
                if (_fence.Count > 0 && Distance(_fence[^1], point) < 1e-9)
                {
                    return CadToolOutcome.Say("Točka se poklapa s prethodnom.");
                }

                _fence.Add(point);
                return CadToolOutcome.Nothing;
            case Stage.CrossingFirst:
                _corner = point;
                _stage = Stage.CrossingSecond;
                return CadToolOutcome.Nothing;
            case Stage.CrossingSecond:
                return ApplyCrossing(env, point);
            default:
                return base.Point(env, point);
        }
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        switch (_stage)
        {
            case Stage.Fence:
                var shown = new List<CadEntity>();
                for (var i = 1; i < _fence.Count; i++)
                {
                    shown.Add(new CadLine(0, env.Layer, Cp(_fence[i - 1]), Cp(_fence[i])));
                }

                if (_fence.Count > 0 && Distance(_fence[^1], cursor) > 1e-9)
                {
                    shown.Add(new CadLine(0, env.Layer, Cp(_fence[^1]), Cp(cursor)));
                }

                return shown;
            case Stage.CrossingSecond:
                return CadShapes.Rectangle(env.Layer, Cp(_corner), Cp(cursor)) is { } rect ? [rect] : [];
            default:
                return [];
        }
    }

    private CadToolOutcome ApplyFence(CadToolEnv env)
    {
        var fence = _fence.ToArray();
        _fence.Clear();
        _stage = Stage.Pick;
        if (fence.Length < 2)
        {
            return CadToolOutcome.Say("Ograda treba barem dvije točke.");
        }

        var targets = CadTrim.FenceTargets(env.Document, [.. fence.Select(Cp)]).Select(t => (t.Entity, t.Click)).ToList();
        return _isExtend ? ExtendMany(env, targets, "ograda") : TrimMany(env, targets, "ograda");
    }

    private CadToolOutcome ApplyCrossing(CadToolEnv env, Point2 opposite)
    {
        _stage = Stage.Pick;
        var minX = Math.Min(_corner.X, opposite.X);
        var maxX = Math.Max(_corner.X, opposite.X);
        var minY = Math.Min(_corner.Y, opposite.Y);
        var maxY = Math.Max(_corner.Y, opposite.Y);
        var shifted = _windowExtend || ShiftDown;
        _windowExtend = false;
        if (Extending(shifted))
        {
            return ExtendInWindow(env, minX, minY, maxX, maxY);
        }

        var targets = new List<(CadEntity Entity, CadPoint Click)>();
        foreach (var entity in env.Document.Entities)
        {
            if (env.Document.FindLayer(entity.Layer) is not { IsSelectable: true })
            {
                continue;
            }

            var b = entity.Bounds;
            if (b.MinX <= maxX && b.MaxX >= minX && b.MinY <= maxY && b.MaxY >= minY)
            {
                var clicks = CadTrim.CrossingClicks(env.Document, entity, minX, minY, maxX, maxY, _edgeIds, _extend);
                if (clicks is null)
                {
                    targets.Add((entity, Cp(_corner)));
                }
                else
                {
                    targets.AddRange(clicks.Select(c => (entity, c)));
                }
            }
        }

        return TrimMany(env, targets, "prozor");
    }

    /// <summary>V/N: skrati sve što prelazi odabranu zatvorenu konturu, i to dijelove izvan (V) odnosno unutar (N) konture.</summary>
    private CadToolOutcome ApplySide(CadToolEnv env, bool outside)
    {
        if (_edgeIds is null)
        {
            return CadToolOutcome.Say("V/N traže odabranu zatvorenu konturu kao rub (ne 'svi objekti'). Prekinite naredbu i odaberite konturu.");
        }

        var targets = new List<(CadEntity Entity, CadPoint Click)>();
        foreach (var entity in env.Document.Entities)
        {
            if (_edgeIds.Contains(entity.Id) || env.Document.FindLayer(entity.Layer) is not { IsSelectable: true })
            {
                continue;
            }

            if (CadTrim.SideClicks(env.Document, entity, _edgeIds, outside) is { } clicks)
            {
                targets.AddRange(clicks.Select(c => (entity, c)));
            }
        }

        return TrimMany(env, targets, outside ? "vanjsko" : "unutarnje");
    }

    /// <summary>Shift+prozor (bilo kojeg smjera): sve što prozor dodiruje produžuje se do najbližeg ruba, s krajeva u prozoru (ili s kraja bližeg sredini prozora).</summary>
    private CadToolOutcome ExtendInWindow(CadToolEnv env, double minX, double minY, double maxX, double maxY)
    {
        var remove = new List<int>();
        var add = new List<CadEntity>();
        foreach (var entity in env.Document.Entities)
        {
            if (env.Document.FindLayer(entity.Layer) is not { IsSelectable: true })
            {
                continue;
            }

            CadPoint[] ends = entity switch
            {
                CadLine l => [l.Start, l.End],
                CadPolyline { Closed: false } p when p.Vertices.Count >= 2 =>
                    [new CadPoint(p.Vertices[0].X, p.Vertices[0].Y), new CadPoint(p.Vertices[^1].X, p.Vertices[^1].Y)],
                CadArc a => ArcEnds(a),
                _ => [],
            };
            if (ends.Length == 0)
            {
                continue;
            }

            var inside = ends.Where(e => e.X >= minX && e.X <= maxX && e.Y >= minY && e.Y <= maxY).ToArray();
            if (inside.Length == 0)
            {
                // Nijedan kraj nije u prozoru: ako prozor ipak dodiruje objekt, produžuje se kraj bliži sredini prozora.
                if (CadTrim.CrossingClicks(env.Document, entity, minX, minY, maxX, maxY, _edgeIds) is not { Count: > 0 })
                {
                    continue;
                }

                var cx = (minX + maxX) / 2;
                var cy = (minY + maxY) / 2;
                inside = [ends.OrderBy(e => ((e.X - cx) * (e.X - cx)) + ((e.Y - cy) * (e.Y - cy))).First()];
            }

            // Svaki kraj u prozoru se produžuje zasebno (obje strane iste dužine ako su oba kraja u prozoru).
            CadEntity current = entity;
            var changed = false;
            foreach (var end in inside)
            {
                var result = CadTrim.Extend(env.Document, current, end, _edgeIds, _extend).WithStyleFrom(current);
                if (result.Success && result.Pieces.Count == 1)
                {
                    current = result.Pieces[0] with { Id = entity.Id };
                    changed = true;
                }
            }

            if (!changed)
            {
                continue;
            }

            remove.Add(entity.Id);
            add.Add(current with { Id = 0 });
        }

        if (remove.Count == 0)
        {
            return CadToolOutcome.Say(_isExtend ? "EXTEND (prozor): ništa nije produženo." : "TRIM (produži, prozor): ništa nije produženo.");
        }

        _trims++;
        var description = Inv($"{(_isExtend ? "EXTEND" : "TRIM produži")} (prozor): {remove.Count} objekata");
        MarkEdgesReplaced(remove);
        return new CadToolOutcome(new CadToolEdit(remove, add, [], description), "  " + description);
    }

    private static CadPoint[] ArcEnds(CadArc arc)
    {
        var s = arc.StartAngle * Math.PI / 180.0;
        var e = arc.EndAngle * Math.PI / 180.0;
        return
        [
            new CadPoint(arc.Center.X + (arc.Radius * Math.Cos(s)), arc.Center.Y + (arc.Radius * Math.Sin(s))),
            new CadPoint(arc.Center.X + (arc.Radius * Math.Cos(e)), arc.Center.Y + (arc.Radius * Math.Sin(e))),
        ];
    }

    /// <summary>EXTEND → ograda: svaki objekt koji ograda siječe produžuje se s kraja bližeg sjecištu (jednom po objektu).</summary>
    private CadToolOutcome ExtendMany(CadToolEnv env, List<(CadEntity Entity, CadPoint Click)> targets, string how)
    {
        var remove = new List<int>();
        var add = new List<CadEntity>();
        foreach (var group in targets.GroupBy(t => t.Entity.Id))
        {
            var entity = group.First().Entity;
            var result = CadTrim.Extend(env.Document, entity, group.First().Click, _edgeIds, _extend).WithStyleFrom(entity);
            if (!result.Success)
            {
                continue;
            }

            remove.Add(entity.Id);
            add.AddRange(result.Pieces);
        }

        if (remove.Count == 0)
        {
            return CadToolOutcome.Say(Inv($"{Name} ({how}): ništa nije produženo."));
        }

        _trims++;
        var description = Inv($"{Name} ({how}): {remove.Count} objekata");
        MarkEdgesReplaced(remove);
        return new CadToolOutcome(new CadToolEdit(remove, add, [], description), "  " + description);
    }

    private CadToolOutcome TrimMany(CadToolEnv env, List<(CadEntity Entity, CadPoint Click)> targets, string how)
    {
        var remove = new List<int>();
        var add = new List<CadEntity>();
        foreach (var group in targets.GroupBy(t => t.Entity.Id))
        {
            var entity = group.First().Entity;
            var result = CadTrim.TrimMultiple(env.Document, entity, [.. group.Select(t => t.Click)], _edgeIds, _extend).WithStyleFrom(entity);
            if (!result.Success)
            {
                continue;
            }

            remove.Add(entity.Id);
            add.AddRange(result.Pieces);
        }

        if (remove.Count == 0)
        {
            return CadToolOutcome.Say(Inv($"TRIM ({how}): ništa nije skraćeno."));
        }

        _trims++;
        var description = Inv($"TRIM ({how}): {remove.Count} objekata");
        MarkEdgesReplaced(remove);
        return new CadToolOutcome(new CadToolEdit(remove, add, [], description), "  " + description);
    }
}

/// <summary>POINT: svaki klik stvara točku na sloju točaka; Enter/Esc završava. Sve točke jedne naredbe su jedan korak Undo-a.</summary>
internal sealed class CadPointTool : CadTool
{
    private int _count;

    public override string Name => "POINT";

    public override CadToolWants Wants => CadToolWants.Point;

    public override string Prompt => "POINT Odredite točku:";

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        var mark = new CadPointMark(0, env.Layer, Cp(point));
        var outcome = new CadToolOutcome(new CadToolEdit([], [mark], [], "Crtanje: POINT", ContinueGroup: _count > 0));
        _count++;
        return outcome;
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);
}
