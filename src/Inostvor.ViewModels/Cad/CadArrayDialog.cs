using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;

namespace Inostvor.ViewModels.Cad;

/// <summary>Vrsta niza u dijalogu ARRAY (kao ARRAYCLASSIC u AutoCAD-u).</summary>
public enum CadArrayDialogKind
{
    /// <summary>Pravokutni niz: reci i stupci.</summary>
    Rectangular,

    /// <summary>Polarni niz oko središnje točke.</summary>
    Polar,
}

/// <summary>Način zadavanja polarnog niza (kao u AutoCAD-u).</summary>
public enum CadArrayPolarMethod
{
    /// <summary>Ukupan broj stavki i kut popunjavanja.</summary>
    ItemsAndFill,

    /// <summary>Ukupan broj stavki i kut među stavkama.</summary>
    ItemsAndBetween,

    /// <summary>Kut popunjavanja i kut među stavkama.</summary>
    FillAndBetween,
}

/// <summary>Što se upravo bira na crtežu za polje dijaloga ARRAY.</summary>
public enum CadArrayPick
{
    /// <summary>Ništa.</summary>
    None,

    /// <summary>Oba razmaka: dva suprotna kuta jedinične ćelije.</summary>
    Cell,

    /// <summary>Razmak redaka (okomita udaljenost dviju točaka).</summary>
    Row,

    /// <summary>Razmak stupaca (vodoravna udaljenost dviju točaka).</summary>
    Column,

    /// <summary>Kut niza (smjer od prve do druge točke).</summary>
    Angle,

    /// <summary>Središte polarnog niza.</summary>
    Center,

    /// <summary>Bazna točka polarnog niza.</summary>
    Base,

    /// <summary>Kut popunjavanja (dvije točke gledane iz središta).</summary>
    FillAngle,

    /// <summary>Kut među stavkama (dvije točke gledane iz središta).</summary>
    BetweenAngle,
}

/// <summary>Stanje dijaloga ARRAY; čuva se među otvaranjima (odabir točke i objekata ide na crtežu).</summary>
public sealed class CadArrayDialogState
{
    /// <summary>Vrsta niza.</summary>
    public CadArrayDialogKind Kind { get; set; } = CadArrayDialogKind.Rectangular;

    /// <summary>Id-jevi objekata koji se množe.</summary>
    public IReadOnlyList<int> ObjectIds { get; set; } = [];

    /// <summary>Broj redaka (pravokutni).</summary>
    public int Rows { get; set; } = 3;

    /// <summary>Broj stupaca (pravokutni).</summary>
    public int Columns { get; set; } = 4;

    /// <summary>Razmak redaka; negativno = prema dolje (pravokutni).</summary>
    public double RowOffset { get; set; } = 1;

    /// <summary>Razmak stupaca; negativno = ulijevo (pravokutni).</summary>
    public double ColumnOffset { get; set; } = 1;

    /// <summary>Kut niza u stupnjevima (pravokutni).</summary>
    public double AngleDegrees { get; set; }

    /// <summary>Zakrenuti cijelo polje kruto, zajedno sa stavkama (pravokutni uz kut različit od nule).</summary>
    public bool RotateField { get; set; }

    /// <summary>X središta polarnog niza.</summary>
    public double CenterX { get; set; }

    /// <summary>Y središta polarnog niza.</summary>
    public double CenterY { get; set; }

    /// <summary>Ukupni broj stavki, uključujući izvornu (polarni).</summary>
    public int Items { get; set; } = 6;

    /// <summary>Kut popunjavanja u stupnjevima; 360 = puni krug (polarni).</summary>
    public double FillAngle { get; set; } = 360;

    /// <summary>Zakretati stavke tijekom niza (polarni).</summary>
    public bool RotateItems { get; set; } = true;

    /// <summary>Način zadavanja polarnog niza.</summary>
    public CadArrayPolarMethod Method { get; set; } = CadArrayPolarMethod.ItemsAndFill;

    /// <summary>Kut među stavkama u stupnjevima (polarni).</summary>
    public double AngleBetween { get; set; } = 60;

    /// <summary>Bazna točka je zadana (središte okvira objekata); inače vrijede <see cref="BaseX"/> i <see cref="BaseY"/>.</summary>
    public bool UseDefaultBase { get; set; } = true;

    /// <summary>X bazne točke polarnog niza.</summary>
    public double BaseX { get; set; }

    /// <summary>Y bazne točke polarnog niza.</summary>
    public double BaseY { get; set; }

    /// <summary>Što dijalog traži da se odabere na crtežu (postavlja dijalog prije zatvaranja).</summary>
    public CadArrayPick PendingPick { get; set; }

    /// <summary>Kut među stavkama za zadani broj stavki i kut popunjavanja (puni krug dijeli s brojem, inače s brojem−1).</summary>
    public static double BetweenOf(int items, double fill)
        => items <= 1 ? fill : Math.Abs(Math.Abs(fill) - 360) < 1e-9 ? fill / items : fill / (items - 1);

    /// <summary>Izvodi broj stavki i kut popunjavanja iz odabranog načina; <c>false</c> uz poruku ako vrijednosti ne daju niz.</summary>
    public bool ResolvePolar(out int items, out double fill, out string? error)
    {
        error = null;
        items = Items;
        fill = FillAngle;
        switch (Method)
        {
            case CadArrayPolarMethod.ItemsAndBetween:
                if (items < 1 || Math.Abs(AngleBetween) < 1e-12 || !double.IsFinite(AngleBetween))
                {
                    error = "Kut među stavkama mora biti različit od nule, a broj stavki barem 1.";
                    return false;
                }

                fill = items == 1
                    ? AngleBetween
                    : Math.Abs((AngleBetween * items) - (Math.Sign(AngleBetween) * 360)) < 1e-9 ? Math.Sign(AngleBetween) * 360 : AngleBetween * (items - 1);
                return true;
            case CadArrayPolarMethod.FillAndBetween:
                if (Math.Abs(AngleBetween) < 1e-12 || Math.Abs(FillAngle) < 1e-12 || !double.IsFinite(AngleBetween) || !double.IsFinite(FillAngle))
                {
                    error = "Kut popunjavanja i kut među stavkama moraju biti različiti od nule.";
                    return false;
                }

                var b = Math.Abs(AngleBetween);
                var f = Math.Abs(FillAngle);
                items = Math.Abs(f - 360) < 1e-9 ? (int)Math.Floor((360 / b) + 1e-9) : (int)Math.Floor((f / b) + 1e-9) + 1;
                if (items < 1)
                {
                    error = "Kut među stavkama je veći od kuta popunjavanja.";
                    return false;
                }

                return true;
            default:
                return true;
        }
    }

    /// <summary>Razmaci su namješteni iz odabira ili ih je korisnik promijenio; ne prepisuju se ponovno.</summary>
    public bool OffsetsSet { get; set; }
}

/// <summary>Pomoćni crtež tijekom odabira dviju točaka.</summary>
internal enum CadPickGuide
{
    Line,
    Rectangle,
    Vertical,
    Horizontal,
}

/// <summary>Odabir dviju točaka na crtežu za polje dijaloga (razmak, kut, jedinična ćelija).</summary>
internal sealed class CadPickTwoPointsTool(string first, string second, Action<Point2, Point2> picked, CadPickGuide guide = CadPickGuide.Line) : CadTool
{
    private Point2? _first;

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        if (_first is not { } a)
        {
            return [];
        }

        CadEntity Dash(double x1, double y1, double x2, double y2)
            => new CadLine(0, env.Layer, new CadPoint(x1, y1), new CadPoint(x2, y2)) { Linetype = "Dashed" };

        return guide switch
        {
            // Jedinična ćelija: crtkani pravokutnik između dva kuta.
            CadPickGuide.Rectangle =>
            [
                Dash(a.X, a.Y, cursor.X, a.Y),
                Dash(cursor.X, a.Y, cursor.X, cursor.Y),
                Dash(cursor.X, cursor.Y, a.X, cursor.Y),
                Dash(a.X, cursor.Y, a.X, a.Y),
            ],

            // Razmak redaka: okomita mjera (crtkana) s vodoravnim crtama na krajevima.
            CadPickGuide.Vertical =>
            [
                Dash(a.X, a.Y, a.X, cursor.Y),
                Dash(a.X - 10, a.Y, a.X + 10, a.Y),
                Dash(a.X - 10, cursor.Y, a.X + 10, cursor.Y),
            ],

            // Razmak stupaca: vodoravna mjera s okomitim crtama na krajevima.
            CadPickGuide.Horizontal =>
            [
                Dash(a.X, a.Y, cursor.X, a.Y),
                Dash(a.X, a.Y - 10, a.X, a.Y + 10),
                Dash(cursor.X, a.Y - 10, cursor.X, a.Y + 10),
            ],

            _ => [Dash(a.X, a.Y, cursor.X, cursor.Y)],
        };
    }

    public override string Name => "ARRAY";

    public override CadToolWants Wants => CadToolWants.Point;

    public override Point2? BasePoint => _first;

    public override string Prompt => _first is null ? first : second;

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (_first is not { } start)
        {
            _first = point;
            return CadToolOutcome.Nothing;
        }

        picked(start, point);
        return new CadToolOutcome(null, null, End: true);
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);
}

/// <summary>Pregled niza na crtežu: Enter ili klik prihvaća, Esc vraća u dijalog.</summary>
internal sealed class CadArrayPreviewTool(Func<CadArrayResult> compute, string description, Action back) : CadTool
{
    public override string Name => "ARRAY";

    public override CadToolWants Wants => CadToolWants.Point;

    public override string Prompt => "ARRAY Pregled niza: Enter ili klik prihvaća, Esc vraća u dijalog.";

    public override CadToolOutcome Point(CadToolEnv env, Point2 point) => Finish(env);

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        var result = compute();
        if (!result.Success)
        {
            return CadToolOutcome.Say("ARRAY: " + result.Failure);
        }

        return new CadToolOutcome(
            new CadToolEdit([], [.. result.Items.Where(e => e.Id == 0)], [.. result.Items.Where(e => e.Id != 0)], description),
            CadMoveTool.CombineNotes("  " + description, result.Note),
            End: true);
    }

    public override CadToolOutcome Cancel(CadToolEnv env)
    {
        back();
        return CadToolOutcome.Nothing;
    }

    // Stanje dijaloga se tijekom pregleda ne mijenja, pa se niz računa jednom (prije se računao pri SVAKOM pomaku miša).
    private IReadOnlyList<CadEntity>? _cached;

    /// <summary>Iznad ovog „opterećenja” (broj poteza svih kopija) pregled crta samo okvire kopija: inače pan/zoom zapinju.</summary>
    private const int PreviewWeightBudget = 20000;

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        if (_cached is not null)
        {
            return _cached;
        }

        return _cached = BuildPreview(compute(), env.Layer);
    }

    /// <summary>Entiteti za prikaz niza (stvarna geometrija; kod vrlo velikih nizova samo okviri kopija). Dijele ga pregled i živi pregled dijaloga.</summary>
    internal static IReadOnlyList<CadEntity> BuildPreview(CadArrayResult result, string layer)
    {
        if (!result.Success || result.Items.Count > MaxPreviewEntities * 10)
        {
            return [];
        }

        long weight = 0;
        foreach (var item in result.Items)
        {
            weight += Weight(item, 0);
            if (weight > PreviewWeightBudget)
            {
                break;
            }
        }

        if (weight <= PreviewWeightBudget)
        {
            return result.Items;
        }

        var boxes = new List<CadEntity>(result.Items.Count * 4);
        foreach (var item in result.Items)
        {
            var b = item.Bounds;
            boxes.Add(Edge(layer, b.MinX, b.MinY, b.MaxX, b.MinY));
            boxes.Add(Edge(layer, b.MaxX, b.MinY, b.MaxX, b.MaxY));
            boxes.Add(Edge(layer, b.MaxX, b.MaxY, b.MinX, b.MaxY));
            boxes.Add(Edge(layer, b.MinX, b.MaxY, b.MinX, b.MinY));
        }

        return boxes;
    }

    private static CadLine Edge(string layer, double x1, double y1, double x2, double y2)
        => new CadLine(0, layer, new CadPoint(x1, y1), new CadPoint(x2, y2)) { Linetype = "Dashed" };

    private static int Weight(CadEntity entity, int depth) => entity switch
    {
        CadInsert insert when depth < 4 => 1 + insert.Definition.Entities.Sum(e => Weight(e, depth + 1)),
        CadText text => 1 + text.Strokes.Count,
        CadBlock block => 1 + block.Strokes.Count,
        CadVectorTextObject vector => 1 + vector.Contours.Count,
        CadSpline spline => 1 + (spline.Approximation.Count / 8),
        _ => 1,
    };
}

public sealed partial class CadViewerViewModel
{
    /// <summary>Zatražen je ARRAY dijalog (naredba ARRAY/AR); sučelje ga otvara nad <see cref="ArrayDialog"/>.</summary>
    public event EventHandler? ArrayDialogRequested;

    /// <summary>Stanje ARRAY dijaloga.</summary>
    public CadArrayDialogState ArrayDialog { get; } = new();

    private bool RequestArrayDialog()
    {
        _lastToolName = "ARRAY";
        if (_document is null || ArrayDialogRequested is null)
        {
            Log("ARRAY: nema otvorenog crteža.");
            return false;
        }

        ResetInquiry();
        if (_selection.Count > 0)
        {
            ArrayDialog.ObjectIds = SelectedIdList();
        }

        SuggestArraySpacing(ArrayDialog);
        var center = ArrayDialog.ObjectIds.Count > 0 ? CadArrayOps.Centroid(EntitiesOf(ArrayDialog.ObjectIds)) : new CadPoint(0, 0);
        if (!ArrayDialog.OffsetsSet)
        {
            ArrayDialog.CenterX = center.X;
            ArrayDialog.CenterY = center.Y;
        }

        Log("ARRAY: dijalog");
        ArrayDialogRequested.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Odabir na crtežu za polje koje je dijalog označio u <see cref="CadArrayDialogState.PendingPick"/>; rezultat se upisuje u
    /// <paramref name="state"/>, a zatim se zove <paramref name="done"/> (ponovno otvaranje dijaloga).
    /// </summary>
    public bool StartArrayPick(CadArrayDialogState state, Action done)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(done);
        var pick = state.PendingPick;
        state.PendingPick = CadArrayPick.None;
        switch (pick)
        {
            case CadArrayPick.Center:
                return StartDialogPointPick("ARRAY", "ARRAY Odredite središte niza:", (x, y) =>
                {
                    state.CenterX = x;
                    state.CenterY = y;
                    done();
                });
            case CadArrayPick.Base:
                return StartDialogPointPick("ARRAY", "ARRAY Odredite baznu točku:", (x, y) =>
                {
                    state.BaseX = x;
                    state.BaseY = y;
                    state.UseDefaultBase = false;
                    done();
                });
            case CadArrayPick.None:
                return false;
            default:
                var (first, second) = pick switch
                {
                    CadArrayPick.Cell => ("ARRAY Odredite prvi kut jedinične ćelije:", "ARRAY Odredite suprotni kut jedinične ćelije:"),
                    CadArrayPick.Row => ("ARRAY Odredite prvu točku razmaka redaka:", "ARRAY Odredite drugu točku (okomita udaljenost):"),
                    CadArrayPick.Column => ("ARRAY Odredite prvu točku razmaka stupaca:", "ARRAY Odredite drugu točku (vodoravna udaljenost):"),
                    CadArrayPick.Angle => ("ARRAY Odredite prvu točku kuta niza:", "ARRAY Odredite drugu točku kuta niza:"),
                    _ => ("ARRAY Odredite prvu točku kuta (gleda se iz središta niza):", "ARRAY Odredite drugu točku kuta:"),
                };
                var guide = pick switch
                {
                    CadArrayPick.Cell => CadPickGuide.Rectangle,
                    CadArrayPick.Row => CadPickGuide.Vertical,
                    CadArrayPick.Column => CadPickGuide.Horizontal,
                    _ => CadPickGuide.Line,
                };
                return StartDialogTool("ARRAY", new CadPickTwoPointsTool(first, second, (a, b) =>
                {
                    ApplyTwoPointPick(state, pick, a, b);
                    done();
                }, guide));
        }
    }

    private static void ApplyTwoPointPick(CadArrayDialogState state, CadArrayPick pick, Point2 a, Point2 b)
    {
        switch (pick)
        {
            case CadArrayPick.Cell:
                state.ColumnOffset = Math.Round(b.X - a.X, 4);
                state.RowOffset = Math.Round(b.Y - a.Y, 4);
                state.OffsetsSet = true;
                break;
            case CadArrayPick.Row:
                state.RowOffset = Math.Round(b.Y - a.Y, 4);
                state.OffsetsSet = true;
                break;
            case CadArrayPick.Column:
                state.ColumnOffset = Math.Round(b.X - a.X, 4);
                state.OffsetsSet = true;
                break;
            case CadArrayPick.Angle:
                state.AngleDegrees = Math.Round(Math.Atan2(b.Y - a.Y, b.X - a.X) * 180.0 / Math.PI, 4);
                break;
            default:
                // Kut između smjerova središte→prva i središte→druga točka, u (−180, 180].
                var ax = a.X - state.CenterX;
                var ay = a.Y - state.CenterY;
                var bx = b.X - state.CenterX;
                var by = b.Y - state.CenterY;
                if (((ax * ax) + (ay * ay)) < 1e-18 || ((bx * bx) + (by * by)) < 1e-18)
                {
                    return;
                }

                var angle = Math.Round(Math.Atan2((ax * by) - (ay * bx), (ax * bx) + (ay * by)) * 180.0 / Math.PI, 4);
                if (pick == CadArrayPick.FillAngle)
                {
                    state.FillAngle = angle;
                }
                else
                {
                    state.AngleBetween = angle;
                }

                break;
        }
    }

    /// <summary>Zadani razmaci (1,5 puta širina i visina odabranih objekata) dok ih korisnik nije zadao.</summary>
    public void SuggestArraySpacing(CadArrayDialogState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.OffsetsSet)
        {
            return;
        }

        var items = EntitiesOf(state.ObjectIds);
        if (items.Count == 0)
        {
            return;
        }

        var box = items[0].Bounds;
        foreach (var e in items.Skip(1))
        {
            box = box.Union(e.Bounds);
        }

        var w = box.MaxX - box.MinX;
        var h = box.MaxY - box.MinY;
        state.ColumnOffset = w > 1e-9 ? Math.Round(w * 1.5, 4) : 1;
        state.RowOffset = h > 1e-9 ? Math.Round(h * 1.5, 4) : 1;
    }

    private CadArrayResult ComputeArray(CadArrayDialogState state)
    {
        var items = EntitiesOf(state.ObjectIds);
        if (items.Count == 0)
        {
            return CadArrayResult.Fail("Odaberite barem jedan objekt.");
        }

        if (state.Kind == CadArrayDialogKind.Rectangular)
        {
            if (!double.IsFinite(state.RowOffset) || !double.IsFinite(state.ColumnOffset) || !double.IsFinite(state.AngleDegrees))
            {
                return CadArrayResult.Fail("Razmaci i kut moraju biti brojevi.");
            }

            return CadArrayOps.Rectangular(items, state.Rows, state.Columns, state.RowOffset, state.ColumnOffset, state.AngleDegrees, state.RotateField);
        }

        if (!double.IsFinite(state.CenterX) || !double.IsFinite(state.CenterY) || !double.IsFinite(state.FillAngle))
        {
            return CadArrayResult.Fail("Središte i kut popunjavanja moraju biti brojevi.");
        }

        if (!state.ResolvePolar(out var polarItems, out var polarFill, out var polarError))
        {
            return CadArrayResult.Fail(polarError ?? "Neispravni parametri polarnog niza.");
        }

        var all = CadArrayOps.Centroid(items);
        var basePoint = state.UseDefaultBase ? all : new CadPoint(state.BaseX, state.BaseY);
        return CadArrayOps.Polar(items, new CadPoint(state.CenterX, state.CenterY), basePoint, polarItems, polarFill, state.RotateItems);
    }

    private static string ArrayDescription(CadArrayDialogState state)
    {
        var count = state.Kind == CadArrayDialogKind.Rectangular
            ? (long)state.Rows * state.Columns
            : state.ResolvePolar(out var n, out _, out _) ? n : state.Items;
        return FormattableString.Invariant($"ARRAY ({state.Kind}, {count} stavki)");
    }

    /// <summary>Broj stavki koje bi niz imao (uključujući izvornu) ili <c>null</c> ako parametri nisu ispravni.</summary>
    public int? ArrayItemCount(CadArrayDialogState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var result = ComputeArray(state);
        if (!result.Success)
        {
            return null;
        }

        return state.Kind == CadArrayDialogKind.Rectangular
            ? state.Rows * state.Columns
            : state.ResolvePolar(out var n, out _, out _) ? n : state.Items;
    }

    /// <summary>OK u ARRAY dijalogu → stvara niz (jedan korak povijesti). Vraća poruku greške ili <c>null</c>.</summary>
    public string? ApplyArray(CadArrayDialogState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (_document is null)
        {
            return "Nema otvorenog crteža.";
        }

        var result = ComputeArray(state);
        if (!result.Success)
        {
            return result.Failure;
        }

        var added = result.Items.Where(e => e.Id == 0).ToList();
        var replaced = result.Items.Where(e => e.Id != 0).ToList(); // zakrenuti izvornik (RotateField)
        var description = ArrayDescription(state);
        if (added.Count > 0 || replaced.Count > 0)
        {
            _ = CommitToolEdit(new CadToolEdit([], added, replaced, description), selectAdded: true);

            // Nakon niza odabran je cijeli niz (izvornik + kopije): BLOCK, MOVE i sl. odmah rade nad cijelim nizom, a ne samo nad izvornikom.
            var all = SelectedIdList().Concat(state.ObjectIds).Distinct().ToList();
            _selection.Set(all);
            OnSelectionChanged();
        }

        Log("  " + description + (result.Note is null ? string.Empty : " — " + result.Note));
        return null;
    }

    /// <summary>
    /// Živi pregled dok je dijalog otvoren: niz se crta na crtežu i preračunava pri svakoj promjeni vrijednosti. Neispravni parametri ili
    /// nema odabranih objekata = pregled se briše. Ne mijenja dokument.
    /// </summary>
    public void UpdateArrayLivePreview(CadArrayDialogState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (_document is null || _tool is not null)
        {
            return;
        }

        List<ScenePreviewPath> paths = [];
        var result = ComputeArray(state);
        if (result.Success)
        {
            foreach (var entity in BuildArrayPreview(result))
            {
                List<ScenePreviewPath> own = [];
                SamplePreview(entity, own);
                var rgb = _document.FindLayer(entity.Layer) is { } layer ? CadAci.ToRgb(layer.ColorIndex) : 0xFFFFFFu;
                var linetype = CadEntityStyle.CanonicalLinetype(entity.Linetype);
                paths.AddRange(own.Select(p => p with { Rgb = rgb, Linetype = linetype }));
            }
        }

        if (paths.Count == 0 && _previewPaths.Count == 0)
        {
            return;
        }

        _previewPaths = paths;
        PushScene(keepView: true);
    }

    private IReadOnlyList<CadEntity> BuildArrayPreview(CadArrayResult result)
        => CadArrayPreviewTool.BuildPreview(result, _activeLayerName ?? CadDocument.DefaultLayerName);

    /// <summary>Briše živi pregled niza (dijalog je zatvoren ili skriven radi odabira na crtežu).</summary>
    public void ClearArrayLivePreview()
    {
        if (_previewPaths.Count == 0)
        {
            return;
        }

        _previewPaths = [];
        PushScene(keepView: true);
    }

    /// <summary>Gumb Pregled: niz se prikazuje na crtežu; Enter ga stvara, Esc vraća u dijalog (<paramref name="back"/>).</summary>
    public string? StartArrayPreview(CadArrayDialogState state, Action back)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(back);
        var result = ComputeArray(state);
        if (!result.Success)
        {
            return result.Failure;
        }

        if (!StartDialogTool("ARRAY", new CadArrayPreviewTool(() => ComputeArray(state), ArrayDescription(state), back)))
        {
            return "Nema otvorenog crteža.";
        }

        // Pregled se crta odmah, bez čekanja da se miš pomakne (i kad miš još nije bio nad crtežom).
        if (_lastHover is null)
        {
            UpdateToolPreview(new Point2(0, 0));
        }
        else
        {
            RefreshHover();
        }

        return null;
    }
}
