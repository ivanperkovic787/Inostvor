using System.Globalization;
using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>Zajednički pomoćnici MECH naredbi (tekst i linije na tekućem sloju).</summary>
internal static class CadMechanic
{
    public static CadText Text(string layer, double x, double y, string content, double height)
        => new(0, layer, new CadPoint(x, y), content, height, 0.0, string.Empty);

    public static CadLine Line(string layer, double x1, double y1, double x2, double y2)
        => new(0, layer, new CadPoint(x1, y1), new CadPoint(x2, y2));

    public static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}

/// <summary>
/// MECH_DIM_FIT: tekst mjere s tolerancijskim poljem po ISO 286 (npr. 25 H7/g6 → „Ø25 H7/g6” i redak graničnih odstupanja u mm).
/// Odstupanja se čitaju iz standardnih tablica (rupe D E F G H JS, osovine d e f g h js k m n p, IT5–IT11, do 500 mm).
/// </summary>
internal sealed class CadDimFitTool : CadTool
{
    private const double TitleHeight = 5.0;
    private const double DeviationHeight = 3.5;

    private string _title = string.Empty;
    private string _deviations = string.Empty;
    private bool _specified;

    public override string Name => "MECH_DIM_FIT";

    public override CadToolWants Wants => CadToolWants.Point;

    public override bool AcceptsFreeText => !_specified;

    public override string Prompt => _specified
        ? "MECH_DIM_FIT Odredite točku teksta:"
        : "MECH_DIM_FIT Unesite mjeru i polje (npr. 25 H7/g6 ili 25 h6) ili [?]:";

    public override string? HelpText =>
        "MECH_DIM_FIT: unesite nazivnu mjeru i tolerancijsko polje, npr. 25 H7/g6 (dosjed) ili 25 h6. Rupe: D E F G H JS; osovine: d e f g h js k m n p; stupnjevi IT5–IT11; do 500 mm.";

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        ArgumentNullException.ThrowIfNull(keyword);
        if (_specified)
        {
            return base.Text(env, keyword);
        }

        var text = keyword.Trim();
        if (text.Length == 0 || text == "?")
        {
            return CadToolOutcome.Say("  " + HelpText);
        }

        if (!CadIso286.TryFormat(text, out var title, out var deviations, out var error))
        {
            return CadToolOutcome.Say("  MECH_DIM_FIT: " + error);
        }

        _title = title;
        _deviations = deviations;
        _specified = true;
        return CadToolOutcome.Say("  " + title + ": " + deviations);
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (!_specified)
        {
            return CadToolOutcome.Nothing;
        }

        return new CadToolOutcome(new CadToolEdit([], Build(env.Layer, point), [], "MECH_DIM_FIT " + _title), "  Tolerancija postavljena.", End: true);
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => _specified ? Build(env.Layer, cursor) : [];

    private List<CadEntity> Build(string layer, Point2 at) =>
    [
        CadMechanic.Text(layer, at.X, at.Y, _title, TitleHeight),
        CadMechanic.Text(layer, at.X, at.Y - (TitleHeight * 1.5), _deviations, DeviationHeight),
    ];
}

/// <summary>MECH_SURF_TEXT: oznaka hrapavosti površine (kvačica s vodoravnom crtom i vrijednošću, npr. „Ra 3.2”).</summary>
internal sealed class CadSurfaceTextTool : CadTool
{
    private const double Size = 5.0;

    private string _value = "Ra 3.2";
    private bool _specified;

    public override string Name => "MECH_SURF_TEXT";

    public override CadToolWants Wants => CadToolWants.Point;

    public override bool AcceptsFreeText => !_specified;

    public override string Prompt => _specified
        ? "MECH_SURF_TEXT Odredite točku oznake (vrh kvačice):"
        : "MECH_SURF_TEXT Unesite hrapavost (npr. Ra 1.6, Rz 25 ili samo 3.2) <Ra 3.2>:";

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        ArgumentNullException.ThrowIfNull(keyword);
        if (_specified)
        {
            return base.Text(env, keyword);
        }

        var text = keyword.Trim();
        if (text.Length > 0)
        {
            _value = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? "Ra " + text : text;
        }

        _specified = true;
        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (!_specified)
        {
            return CadToolOutcome.Nothing;
        }

        return new CadToolOutcome(new CadToolEdit([], Build(env.Layer, point), [], "MECH_SURF_TEXT " + _value), "  Oznaka hrapavosti postavljena.", End: true);
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => _specified ? Build(env.Layer, cursor) : [];

    private List<CadEntity> Build(string layer, Point2 at)
    {
        double x = at.X, y = at.Y, s = Size;
        return
        [
            CadMechanic.Line(layer, x - (0.6 * s), y + s, x, y),
            CadMechanic.Line(layer, x, y, x + (1.2 * s), y + (2.0 * s)),
            CadMechanic.Line(layer, x + (1.2 * s), y + (2.0 * s), x + (4.5 * s), y + (2.0 * s)),
            CadMechanic.Text(layer, x + (1.4 * s), y + (2.15 * s), _value, 0.8 * s),
        ];
    }
}

/// <summary>
/// MECH_BALLOON: balon s rednim brojem pozicije. Prva točka je na dijelu, druga je položaj balona; brojevi idu 1, 2, 3… (na upit se
/// može upisati drugi početni broj). Naredba se ponavlja do Entera.
/// </summary>
internal sealed class CadBalloonTool : CadTool
{
    private const double Radius = 5.0;

    private int _number = 1;
    private Point2? _anchor;

    public override string Name => "MECH_BALLOON";

    public override CadToolWants Wants => CadToolWants.Point;

    public override bool AcceptsNumber => _anchor is null;

    public override Point2? BasePoint => _anchor;

    public override string Prompt => _anchor is null
        ? "MECH_BALLOON Odredite točku na dijelu ili upišite broj <" + _number.ToString(CultureInfo.InvariantCulture) + ">:"
        : "MECH_BALLOON Odredite položaj balona:";

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        if (_anchor is not null || !double.IsFinite(value) || value < 1 || value > 9999)
        {
            return CadToolOutcome.Say("  MECH_BALLOON: broj mora biti između 1 i 9999.");
        }

        _number = (int)Math.Round(value);
        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (_anchor is null)
        {
            _anchor = point;
            return CadToolOutcome.Nothing;
        }

        var edit = new CadToolEdit([], Build(env.Layer, _anchor.Value, point), [], "MECH_BALLOON " + _number.ToString(CultureInfo.InvariantCulture));
        _anchor = null;
        _number++;
        return new CadToolOutcome(edit, "  Balon postavljen. Sljedeći broj: " + _number.ToString(CultureInfo.InvariantCulture) + ".");
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => _anchor is { } anchor ? Build(env.Layer, anchor, cursor) : [];

    private List<CadEntity> Build(string layer, Point2 anchor, Point2 center)
    {
        var label = _number.ToString(CultureInfo.InvariantCulture);
        var result = new List<CadEntity>
        {
            new CadCircle(0, layer, new CadPoint(center.X, center.Y), Radius),
            CadMechanic.Text(layer, center.X - (0.3 * Radius * label.Length), center.Y - (0.35 * Radius), label, Radius * 0.9),
        };

        var dx = anchor.X - center.X;
        var dy = anchor.Y - center.Y;
        var length = Math.Sqrt((dx * dx) + (dy * dy));
        if (length > Radius + 1e-6)
        {
            var k = Radius / length;
            result.Add(CadMechanic.Line(layer, center.X + (dx * k), center.Y + (dy * k), anchor.X, anchor.Y));
        }

        return result;
    }
}

/// <summary>
/// MECH_BOM: sastavnica (tablica Poz / Naziv / Kol) iz umetnutih blokova crteža: svaki različit blok je jedan redak, količina je broj umetanja.
/// Tablica se postavlja klikom (gornji lijevi kut).
/// </summary>
internal sealed class CadBomTool : CadTool
{
    private const double RowHeight = 8.0;
    private const double TextHeight = 4.0;
    private static readonly double[] Columns = [12.0, 64.0, 16.0];

    public override string Name => "MECH_BOM";

    public override CadToolWants Wants => CadToolWants.Point;

    public override string Prompt => "MECH_BOM Odredite gornji lijevi kut sastavnice:";

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        var rows = Rows(env.Document);
        if (rows.Count == 0)
        {
            return new CadToolOutcome(null, "  MECH_BOM: u crtežu nema umetnutih blokova (INSERT).", End: true);
        }

        return new CadToolOutcome(new CadToolEdit([], Build(env.Layer, point, rows), [], "MECH_BOM"), "  Sastavnica postavljena (" + rows.Count.ToString(CultureInfo.InvariantCulture) + " pozicija).", End: true);
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        var rows = Rows(env.Document);
        return rows.Count == 0 || rows.Count > 40 ? [] : Build(env.Layer, cursor, rows);
    }

    private static List<(string Name, int Count)> Rows(CadDocument document)
    {
        var counts = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var entity in document.Entities)
        {
            if (entity is CadInsert insert)
            {
                counts[insert.BlockName] = counts.TryGetValue(insert.BlockName, out var n) ? n + 1 : 1;
            }
        }

        return [.. counts.Select(kv => (kv.Key, kv.Value))];
    }

    private static List<CadEntity> Build(string layer, Point2 topLeft, List<(string Name, int Count)> rows)
    {
        var result = new List<CadEntity>();
        var width = Columns.Sum();
        var total = rows.Count + 1;
        for (var r = 0; r <= total; r++)
        {
            var y = topLeft.Y - (r * RowHeight);
            result.Add(CadMechanic.Line(layer, topLeft.X, y, topLeft.X + width, y));
        }

        var x = topLeft.X;
        for (var c = 0; c <= Columns.Length; c++)
        {
            result.Add(CadMechanic.Line(layer, x, topLeft.Y, x, topLeft.Y - (total * RowHeight)));
            if (c < Columns.Length)
            {
                x += Columns[c];
            }
        }

        string[] header = ["Poz", "Naziv", "Kol"];
        for (var r = 0; r < total; r++)
        {
            var baseline = topLeft.Y - ((r + 1) * RowHeight) + 2.0;
            string[] cells = r == 0
                ? header
                : [r.ToString(CultureInfo.InvariantCulture), rows[r - 1].Name, rows[r - 1].Count.ToString(CultureInfo.InvariantCulture)];
            var cx = topLeft.X + 1.5;
            for (var c = 0; c < Columns.Length; c++)
            {
                result.Add(CadMechanic.Text(layer, cx, baseline, cells[c], TextHeight));
                cx += Columns[c];
            }
        }

        return result;
    }
}
