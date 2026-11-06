using System.Globalization;
using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// VTEXT (Vector Text, po uzoru na Vectric „Text to Vectors”; nije AutoCAD-ova naredba): upiše se tekst pa se on odmah stvara kao ZATVORENE KONTURE
/// (obične zatvorene polilinije bez ispune, spremne za rezanje). Rasporedi: ravna linija (točka, pa kut), Box (dva kuta okvira) i Curve (odabir krivulje).
/// Opcije: Height, Font, Align, Spacing, Text. Sve konture jedne naredbe su jedan korak Undo. Bold/Italic nisu podržani (izvor obrisa ih ne nudi).
/// </summary>
internal sealed class CadVectorTextTool(Func<ICadGlyphSource?> source) : CadTool
{
    private const int MaxPreview = MaxPreviewEntities;

    private enum Stage
    {
        Text,
        Main,
        Height,
        Font,
        Align,
        Spacing,
        Rotation,
        BoxCorner1,
        BoxCorner2,
        CurvePick,
        CurveOptions,
        CurveOffset,
    }

    private Stage _stage = Stage.Text;
    private string _text = string.Empty;
    private double _height = 10;
    private double _spacing = 1;
    private string? _family;
    private CadTextAlignment _alignment = CadTextAlignment.Left;
    private Point2 _anchor;
    private Point2 _corner;
    private bool _stretch;
    private CadCurvePath? _path;
    private CadTextPlacement _placement = CadTextPlacement.Above;
    private double _offset;
    private bool _otherSide;
    private bool _alignToCurve = true;

    public override string Name => "VTEXT";

    public override bool AcceptsNumber => _stage is Stage.Height or Stage.Spacing or Stage.Rotation or Stage.CurveOffset;

    public override bool AcceptsFreeText => _stage is Stage.Text or Stage.Font;

    public override CadToolWants Wants => _stage == Stage.CurvePick ? CadToolWants.Entity : CadToolWants.Point;

    public override Point2? BasePoint => _stage switch
    {
        Stage.Rotation => _anchor,
        Stage.BoxCorner2 => _corner,
        _ => null,
    };

    public override string Prompt => _stage switch
    {
        Stage.Text => "VTEXT Unesite tekst:",
        Stage.Main => Inv($"VTEXT Odredite početnu točku teksta ili [Height/Font/Align/Spacing/Text/Box/Curve] <visina {Fmt(_height)}>:"),
        Stage.Height => Inv($"VTEXT Odredite visinu velikih slova <{Fmt(_height)}>:"),
        Stage.Font => Inv($"VTEXT Unesite naziv fonta <{Family()}>:"),
        Stage.Align => Inv($"VTEXT Unesite poravnanje [Left/Middle/Right] <{_alignment}>:"),
        Stage.Spacing => Inv($"VTEXT Odredite razmak znakova (1 = prirodni, 0.5–4) <{Fmt(_spacing)}>:"),
        Stage.Rotation => "VTEXT Odredite kut rotacije ili drugu točku <0>:",
        Stage.BoxCorner1 => Inv($"VTEXT Odredite prvi kut okvira ili [Stretch/Fit] <{(_stretch ? "Stretch" : "Fit")}>:"),
        Stage.BoxCorner2 => "VTEXT Odredite suprotni kut okvira:",
        Stage.CurvePick => "VTEXT Odaberite krivulju:",
        Stage.CurveOptions => Inv($"VTEXT Opcije [ABove/ON/BElow/Other/Keep/ALign/Left/Middle/Right/Offset] <{_placement}, odmak {Fmt(_offset)}>, Enter za stvaranje:"),
        _ => Inv($"VTEXT Odredite odmak od krivulje <{Fmt(_offset)}>:"),
    };

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        ArgumentNullException.ThrowIfNull(keyword);
        var k = keyword.Trim();
        switch (_stage)
        {
            case Stage.Text:
                if (k.Length == 0)
                {
                    return new CadToolOutcome(null, null, End: true);
                }

                _text = keyword;
                _stage = Stage.Main;
                return CadToolOutcome.Nothing;
            case Stage.Font:
                var installed = source()?.Families.FirstOrDefault(f => f.Equals(k, StringComparison.OrdinalIgnoreCase));
                if (installed is null)
                {
                    return CadToolOutcome.Say("  VTEXT: font '" + k + "' nije instaliran.");
                }

                _family = installed;
                _stage = Stage.Main;
                return CadToolOutcome.Nothing;
            case Stage.Main:
                return MainKeyword(env, k);
            case Stage.Align:
                if (Is(k, "LEFT", 1))
                {
                    _alignment = CadTextAlignment.Left;
                }
                else if (Is(k, "MIDDLE", 1))
                {
                    _alignment = CadTextAlignment.Middle;
                }
                else if (Is(k, "RIGHT", 1))
                {
                    _alignment = CadTextAlignment.Right;
                }
                else
                {
                    return base.Text(env, keyword);
                }

                _stage = Stage.Main;
                return CadToolOutcome.Nothing;
            case Stage.BoxCorner1:
                if (Is(k, "STRETCH", 1))
                {
                    _stretch = true;
                    return CadToolOutcome.Nothing;
                }

                if (Is(k, "FIT", 1))
                {
                    _stretch = false;
                    return CadToolOutcome.Nothing;
                }

                return base.Text(env, keyword);
            case Stage.CurveOptions:
                return CurveKeyword(env, k, keyword);
            default:
                return base.Text(env, keyword);
        }
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        switch (_stage)
        {
            case Stage.Height:
                if (!(value > 0) || !double.IsFinite(value))
                {
                    return CadToolOutcome.Say("  VTEXT: visina mora biti veća od nule.");
                }

                _height = value;
                _stage = Stage.Main;
                return CadToolOutcome.Nothing;
            case Stage.Spacing:
                if (value is < 0.5 or > 4 || !double.IsFinite(value))
                {
                    return CadToolOutcome.Say("  VTEXT: razmak mora biti od 0.5 do 4.");
                }

                _spacing = value;
                _stage = Stage.Main;
                return CadToolOutcome.Nothing;
            case Stage.Rotation:
                return Commit(env, Straight(value));
            case Stage.CurveOffset:
                if (!(value >= 0) || !double.IsFinite(value))
                {
                    return CadToolOutcome.Say("  VTEXT: odmak ne smije biti negativan.");
                }

                _offset = value;
                _stage = Stage.CurveOptions;
                return CadToolOutcome.Nothing;
            default:
                return base.Number(env, value);
        }
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        switch (_stage)
        {
            case Stage.Main:
                _anchor = point;
                _stage = Stage.Rotation;
                return CadToolOutcome.Nothing;
            case Stage.Rotation:
                var angle = Math.Atan2(point.Y - _anchor.Y, point.X - _anchor.X) * 180.0 / Math.PI;
                return Commit(env, Straight(angle));
            case Stage.BoxCorner1:
                _corner = point;
                _stage = Stage.BoxCorner2;
                return CadToolOutcome.Nothing;
            case Stage.BoxCorner2:
                return Commit(env, Box(point));
            default:
                return CadToolOutcome.Say("  VTEXT: točka se ovdje ne očekuje.");
        }
    }

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        if (_stage != Stage.CurvePick)
        {
            return base.Pick(env, entity, click);
        }

        if (!CadCurvePath.TryCreate(entity, out var path) || path is null)
        {
            return CadToolOutcome.Say("  VTEXT: objekt nije krivulja (podržano: dužina, luk, kružnica, polilinija, elipsa, spline).");
        }

        _path = path;
        _stage = Stage.CurveOptions;
        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        switch (_stage)
        {
            case Stage.Height or Stage.Font or Stage.Align or Stage.Spacing:
                _stage = Stage.Main;
                return CadToolOutcome.Nothing;
            case Stage.Rotation:
                return Commit(env, Straight(0));
            case Stage.CurveOptions:
                return Commit(env, Curve());
            case Stage.CurveOffset:
                _stage = Stage.CurveOptions;
                return CadToolOutcome.Nothing;
            default:
                return new CadToolOutcome(null, null, End: true);
        }
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        CadVectorTextResult? result = _stage switch
        {
            Stage.Rotation when Glyphs() is not null => Straight(Math.Atan2(cursor.Y - _anchor.Y, cursor.X - _anchor.X) * 180.0 / Math.PI),
            Stage.BoxCorner2 when Glyphs() is not null => Box(cursor),
            Stage.CurveOptions when Glyphs() is not null => Curve(),
            _ => null,
        };
        return result is { Success: true } ? [.. ToEntities(env.Layer, result.Contours).Take(MaxPreview)] : [];
    }

    private CadToolOutcome MainKeyword(CadToolEnv env, string k)
    {
        if (Is(k, "HEIGHT", 1))
        {
            _stage = Stage.Height;
        }
        else if (Is(k, "FONT", 1))
        {
            _stage = Stage.Font;
        }
        else if (Is(k, "ALIGN", 1))
        {
            _stage = Stage.Align;
        }
        else if (Is(k, "SPACING", 1))
        {
            _stage = Stage.Spacing;
        }
        else if (Is(k, "TEXT", 1))
        {
            _stage = Stage.Text;
        }
        else if (Is(k, "BOX", 1))
        {
            _stage = Stage.BoxCorner1;
        }
        else if (Is(k, "CURVE", 1))
        {
            _stage = Stage.CurvePick;
        }
        else
        {
            return base.Text(env, k);
        }

        return CadToolOutcome.Nothing;
    }

    private CadToolOutcome CurveKeyword(CadToolEnv env, string k, string original)
    {
        if (Is(k, "ABOVE", 2))
        {
            _placement = CadTextPlacement.Above;
        }
        else if (Is(k, "ON", 2))
        {
            _placement = CadTextPlacement.On;
        }
        else if (Is(k, "BELOW", 2))
        {
            _placement = CadTextPlacement.Below;
        }
        else if (Is(k, "OTHER", 1))
        {
            _otherSide = !_otherSide;
        }
        else if (Is(k, "KEEP", 1))
        {
            _alignToCurve = false;
        }
        else if (Is(k, "ALIGN", 2))
        {
            _alignToCurve = true;
        }
        else if (Is(k, "LEFT", 1))
        {
            _alignment = CadTextAlignment.Left;
        }
        else if (Is(k, "MIDDLE", 1))
        {
            _alignment = CadTextAlignment.Middle;
        }
        else if (Is(k, "RIGHT", 1))
        {
            _alignment = CadTextAlignment.Right;
        }
        else if (Is(k, "OFFSET", 1))
        {
            _stage = Stage.CurveOffset;
        }
        else
        {
            return base.Text(env, original);
        }

        return CadToolOutcome.Nothing;
    }

    private CadVectorTextResult Straight(double angleDegrees)
        => Glyphs() is { } g
            ? CadVectorText.Straight(g, _text, Style(), Cp(_anchor), _alignment, angleDegrees)
            : CadVectorTextResult.Fail("Izvor fontova nije dostupan.");

    private CadVectorTextResult Box(Point2 opposite)
    {
        if (Glyphs() is not { } g)
        {
            return CadVectorTextResult.Fail("Izvor fontova nije dostupan.");
        }

        var corner = new CadPoint(Math.Min(_corner.X, opposite.X), Math.Min(_corner.Y, opposite.Y));
        return CadVectorText.InBox(g, _text, Style(), corner, Math.Abs(opposite.X - _corner.X), Math.Abs(opposite.Y - _corner.Y), _alignment, _stretch);
    }

    private CadVectorTextResult Curve()
        => Glyphs() is { } g && _path is not null
            ? CadVectorText.OnCurve(g, _text, Style(), _path, _placement, _alignment, _offset, _otherSide, _alignToCurve)
            : CadVectorTextResult.Fail("Izvor fontova nije dostupan.");

    private static CadToolOutcome Commit(CadToolEnv env, CadVectorTextResult result)
    {
        if (!result.Success)
        {
            return CadToolOutcome.Say("  VTEXT: " + result.Failure);
        }

        var entities = ToEntities(env.Layer, result.Contours);
        if (entities.Count == 0)
        {
            return CadToolOutcome.Say("  VTEXT: tekst nema vidljivih kontura.");
        }

        var description = Inv($"VTEXT ({entities.Count} kontura)");
        return new CadToolOutcome(new CadToolEdit([], [.. entities], [], "Crtanje: " + description), "  " + description, End: true);
    }

    private static List<CadEntity> ToEntities(string layer, IReadOnlyList<IReadOnlyList<CadPoint>> contours)
    {
        var list = new List<CadEntity>(contours.Count);
        foreach (var contour in contours)
        {
            var vertices = new List<CadVertex>(contour.Count);
            foreach (var p in contour)
            {
                if (vertices.Count > 0 && Math.Abs(vertices[^1].X - p.X) < 1e-9 && Math.Abs(vertices[^1].Y - p.Y) < 1e-9)
                {
                    continue;
                }

                vertices.Add(new CadVertex(p.X, p.Y, 0));
            }

            if (vertices.Count > 1 && Math.Abs(vertices[0].X - vertices[^1].X) < 1e-9 && Math.Abs(vertices[0].Y - vertices[^1].Y) < 1e-9)
            {
                vertices.RemoveAt(vertices.Count - 1);
            }

            if (vertices.Count >= 3)
            {
                list.Add(new CadPolyline(0, layer, vertices, true));
            }
        }

        return list;
    }

    private ICadGlyphSource? Glyphs() => source();

    private CadVectorTextStyle Style() => new(Family(), _height, _spacing);

    private string Family()
    {
        if (_family is not null)
        {
            return _family;
        }

        var families = source()?.Families;
        if (families is null || families.Count == 0)
        {
            return string.Empty;
        }

        return families.FirstOrDefault(f => f.Equals("Arial", StringComparison.OrdinalIgnoreCase)) ?? families[0];
    }

    private static bool Is(string typed, string full, int minLength)
        => typed.Length >= minLength && typed.Length <= full.Length && full.StartsWith(typed, StringComparison.OrdinalIgnoreCase);

    private static string Fmt(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);
}
