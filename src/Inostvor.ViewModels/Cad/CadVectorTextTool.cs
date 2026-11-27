using System.Globalization;
using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// VTEXT (Vector Text, po uzoru na Vectric „Text to Vectors”; nije AutoCAD-ova naredba). Tekst i sve opcije unose se u kartici „Vector Text”
/// (<see cref="CadVectorTextSettings"/>), a ne u naredbenom retku: kad je tekst spreman, klik na „U redu” (<see cref="Confirm"/>) prelazi na odabir
/// položaja na crtežu. Rezultat je JEDAN objekt <see cref="CadVectorTextObject"/> sa zatvorenim konturama slova (bez ispune, spremne za rez) i
/// parametrima, pa tekst ostaje uređiv; EXPLODE ga razbija u zatvorene polilinije. Rasporedi: ravna linija (točka, pa kut), okvir (dva kuta) i
/// krivulja (odabir krivulje). Opcije (Height, Font, Align, Spacing, Box, Curve...) mogu se i dalje zadati u naredbenom retku. Jedan objekt = jedan korak Undo.
/// Bold/Italic nisu podržani (izvor obrisa ih ne nudi).
/// </summary>
internal sealed class CadVectorTextTool(Func<ICadGlyphSource?> source, CadVectorTextSettings settings) : CadTool
{
    private enum Stage
    {
        Compose,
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

    // Bez koraka „U redu”: tekst iz kartice vrijedi čim je upisan; naredba odmah traži položaj (SettingsChanged uskladi korak s modom).
    private Stage _stage = Stage.Main;
    private Point2 _anchor;
    private Point2 _corner;
    private CadEntity? _curve;

    public override string Name => "VTEXT";

    public override bool AcceptsNumber => _stage is Stage.Height or Stage.Spacing or Stage.Rotation or Stage.CurveOffset;

    public override bool AcceptsFreeText => _stage == Stage.Font;

    /// <summary>Odabrana krivulja je crtkana i istaknuta: vidi se da je klik nešto dohvatio.</summary>
    public override IReadOnlyList<CadEntity> Emphasized => _curve is { } c ? [c] : [];

    public override uint? EmphasisRgb => 0xFFFFD400u;

    public override string? EmphasisLinetype => "Dashed";

    public override CadToolWants Wants => _stage == Stage.CurvePick ? CadToolWants.Entity : CadToolWants.Point;

    public override Point2? BasePoint => _stage switch
    {
        Stage.Rotation => _anchor,
        Stage.BoxCorner2 => _corner,
        _ => null,
    };

    public override string Prompt => _stage switch
    {
        Stage.Compose => "VTEXT Upišite tekst u kartici Vector Text i kliknite „U redu”:",
        Stage.Main when string.IsNullOrWhiteSpace(settings.Text) => "VTEXT Upišite tekst u kartici Vector Text, zatim odredite položaj:",
        Stage.Main => Inv($"VTEXT Odredite početnu točku teksta ili [Height/Font/Align/Spacing/Text/Box/Curve] <visina {Fmt(settings.Height)}>:"),
        Stage.Height => Inv($"VTEXT Odredite visinu velikih slova <{Fmt(settings.Height)}>:"),
        Stage.Font => Inv($"VTEXT Unesite naziv fonta <{Family()}>:"),
        Stage.Align => Inv($"VTEXT Unesite poravnanje [Left/Middle/Right] <{settings.Alignment}>:"),
        Stage.Spacing => Inv($"VTEXT Odredite razmak znakova u postocima (50–400) <{Fmt(settings.SpacingPercent)}>:"),
        Stage.Rotation => "VTEXT Odredite kut rotacije ili drugu točku <0>:",
        Stage.BoxCorner1 => Inv($"VTEXT Odredite prvi kut okvira ili [Stretch/Fit/Straight/Curve] <{(settings.Stretch ? "Stretch" : "Fit")}>:"),
        Stage.BoxCorner2 => "VTEXT Odredite suprotni kut okvira:",
        Stage.CurvePick => "VTEXT Odaberite krivulju ili [Straight/Box]:",
        Stage.CurveOptions => Inv($"VTEXT Opcije [ABove/ON/BElow/Other/Keep/ALign/Left/Middle/Right/Offset] <{settings.Placement}, odmak {Fmt(settings.Offset)}>, Enter za stvaranje:"),
        _ => Inv($"VTEXT Odredite odmak od krivulje <{Fmt(settings.Offset)}>:"),
    };

    /// <summary>Klik na „U redu” u kartici: tekst je zadan pa se traži položaj na crtežu. <c>false</c> (uz razlog) ako je tekst prazan.</summary>
    public bool Confirm()
    {
        if (string.IsNullOrWhiteSpace(settings.Text))
        {
            return false;
        }

        ApplyMode();
        return true;
    }

    /// <summary>Kartica ili naredbeni redak promijenili su postavke: korak naredbe se uskladi s odabranim modom (osim dok se čeka „U redu”).</summary>
    public void SettingsChanged()
    {
        if (_stage is Stage.Main or Stage.Rotation or Stage.BoxCorner1 or Stage.BoxCorner2 or Stage.CurvePick or Stage.CurveOptions)
        {
            ApplyMode();
        }
    }

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        ArgumentNullException.ThrowIfNull(keyword);
        var k = keyword.Trim();
        switch (_stage)
        {
            case Stage.Compose:
                return CadToolOutcome.Say("  VTEXT: tekst se upisuje u kartici Vector Text; kliknite „U redu”.");
            case Stage.Font:
                var installed = source()?.Families.FirstOrDefault(f => f.Equals(k, StringComparison.OrdinalIgnoreCase));
                if (installed is null)
                {
                    return CadToolOutcome.Say("  VTEXT: font '" + k + "' nije instaliran.");
                }

                settings.Family = installed;
                ApplyMode();
                return CadToolOutcome.Nothing;
            case Stage.Main:
                return MainKeyword(env, k);
            case Stage.Align:
                if (Is(k, "LEFT", 1))
                {
                    settings.Alignment = CadTextAlignment.Left;
                }
                else if (Is(k, "MIDDLE", 1))
                {
                    settings.Alignment = CadTextAlignment.Middle;
                }
                else if (Is(k, "RIGHT", 1))
                {
                    settings.Alignment = CadTextAlignment.Right;
                }
                else
                {
                    return base.Text(env, keyword);
                }

                ApplyMode();
                return CadToolOutcome.Nothing;
            case Stage.BoxCorner1:
                if (Is(k, "STRETCH", 2))
                {
                    settings.Stretch = true;
                    return CadToolOutcome.Nothing;
                }

                if (Is(k, "FIT", 1))
                {
                    settings.Stretch = false;
                    return CadToolOutcome.Nothing;
                }

                return ModeKeyword(env, k, keyword);
            case Stage.CurveOptions:
                return CurveKeyword(env, k, keyword);
            case Stage.CurvePick:
                return ModeKeyword(env, k, keyword);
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

                settings.Height = value;
                ApplyMode();
                return CadToolOutcome.Nothing;
            case Stage.Spacing:
                if (value is < 50 or > 400 || !double.IsFinite(value))
                {
                    return CadToolOutcome.Say("  VTEXT: razmak mora biti od 50 do 400 posto.");
                }

                settings.SpacingPercent = value;
                ApplyMode();
                return CadToolOutcome.Nothing;
            case Stage.Rotation:
                return Commit(env, Straight(env.Layer, _anchor, value));
            case Stage.CurveOffset:
                if (!(value >= 0) || !double.IsFinite(value))
                {
                    return CadToolOutcome.Say("  VTEXT: odmak ne smije biti negativan.");
                }

                settings.Offset = value;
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
            case Stage.Compose:
                return CadToolOutcome.Say("  VTEXT: najprije upišite tekst u kartici Vector Text i kliknite „U redu”.");
            case Stage.Main:
                if (string.IsNullOrWhiteSpace(settings.Text))
                {
                    return CadToolOutcome.Say("  VTEXT: najprije upišite tekst u kartici Vector Text.");
                }

                _anchor = point;
                _stage = Stage.Rotation;
                return CadToolOutcome.Nothing;
            case Stage.Rotation:
                var angle = Math.Atan2(point.Y - _anchor.Y, point.X - _anchor.X) * 180.0 / Math.PI;
                return Commit(env, Straight(env.Layer, _anchor, angle));
            case Stage.BoxCorner1:
                if (string.IsNullOrWhiteSpace(settings.Text))
                {
                    return CadToolOutcome.Say("  VTEXT: najprije upišite tekst u kartici Vector Text.");
                }

                _corner = point;
                _stage = Stage.BoxCorner2;
                return CadToolOutcome.Nothing;
            case Stage.BoxCorner2:
                return Commit(env, Box(env.Layer, point), settings.KeepFrame ? FrameRectangle(env.Layer, _corner, point) : null);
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

        _curve = entity;
        settings.CurveSelected = true;
        _stage = Stage.CurveOptions;
        return CadToolOutcome.Nothing;
    }

    /// <summary>Gumb „Odaberi krivulju” u prozoru: zaboravlja dosadašnju krivulju i traži novi odabir na crtežu.</summary>
    public void RepickCurve()
    {
        _curve = null;
        settings.CurveSelected = false;
        if (settings.ModeIndex == 2 && _stage != Stage.Compose)
        {
            _stage = Stage.CurvePick;
        }
    }

    /// <summary>Gumb „Stvori” u prozoru (isto što i Enter u koraku opcija krivulje).</summary>
    public bool CanCreateOnCurve => _curve is not null && _stage is Stage.CurveOptions;

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        switch (_stage)
        {
            case Stage.Compose:
                // Enter kao „U redu”; bez teksta naredba završava.
                return Confirm() ? CadToolOutcome.Nothing : new CadToolOutcome(null, null, End: true);
            case Stage.Height or Stage.Font or Stage.Align or Stage.Spacing:
                ApplyMode();
                return CadToolOutcome.Nothing;
            case Stage.Rotation:
                return Commit(env, Straight(env.Layer, _anchor, 0));
            case Stage.CurveOptions:
                return Commit(env, Curve(env.Layer));
            case Stage.CurveOffset:
                _stage = Stage.CurveOptions;
                return CadToolOutcome.Nothing;
            default:
                return new CadToolOutcome(null, null, End: true);
        }
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        if (_stage == Stage.Compose || string.IsNullOrEmpty(settings.Text) || Glyphs() is null)
        {
            settings.Problem = string.Empty;
            return [];
        }

        var built = _stage switch
        {
            Stage.Main => Straight(env.Layer, cursor, 0),
            Stage.Rotation => Straight(env.Layer, _anchor, Math.Atan2(cursor.Y - _anchor.Y, cursor.X - _anchor.X) * 180.0 / Math.PI),
            Stage.BoxCorner2 => Box(env.Layer, cursor),
            Stage.CurveOptions => Curve(env.Layer),
            _ => new Built(null, null),
        };
        // Razlog zašto pregleda nema (npr. tekst dulji od krivulje) vidi se u kartici, ne samo u naredbenom retku.
        settings.Problem = built.Object is null && _stage is Stage.CurveOptions or Stage.Main or Stage.Rotation or Stage.BoxCorner2 ? built.Failure ?? string.Empty : string.Empty;
        if (_stage == Stage.BoxCorner2)
        {
            // Okvir se vidi dok se razvlači (crtkani pravokutnik od prvog kuta do pokazivača), s tekstom upisanim u njega.
            var frame = BoxFrame(env.Layer, _corner, cursor);
            return built.Object is { } boxed ? [.. frame, boxed] : frame;
        }

        return built.Object is { } obj ? [obj] : [];
    }

    private static List<CadEntity> BoxFrame(string layer, Point2 a, Point2 b)
    {
        CadEntity Edge(double x1, double y1, double x2, double y2)
            => new CadLine(0, layer, new CadPoint(x1, y1), new CadPoint(x2, y2)) { Linetype = "Dashed" };

        return
        [
            Edge(a.X, a.Y, b.X, a.Y),
            Edge(b.X, a.Y, b.X, b.Y),
            Edge(b.X, b.Y, a.X, b.Y),
            Edge(a.X, b.Y, a.X, a.Y),
        ];
    }

    private void ApplyMode()
    {
        _stage = settings.ModeIndex switch
        {
            1 => Stage.BoxCorner1,
            2 => _curve is null ? Stage.CurvePick : Stage.CurveOptions,
            _ => Stage.Main,
        };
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
            _stage = Stage.Compose; // natrag u karticu za izmjenu teksta
        }
        else
        {
            return ModeKeyword(env, k, k);
        }

        return CadToolOutcome.Nothing;
    }

    private CadToolOutcome ModeKeyword(CadToolEnv env, string k, string original)
    {
        if (Is(k, "STRAIGHT", 2))
        {
            settings.ModeIndex = 0;
        }
        else if (Is(k, "BOX", 1))
        {
            settings.ModeIndex = 1;
        }
        else if (Is(k, "CURVE", 1))
        {
            settings.ModeIndex = 2;
        }
        else
        {
            return base.Text(env, original);
        }

        ApplyMode();
        return CadToolOutcome.Nothing;
    }

    private CadToolOutcome CurveKeyword(CadToolEnv env, string k, string original)
    {
        if (Is(k, "ABOVE", 2))
        {
            settings.Placement = CadTextPlacement.Above;
        }
        else if (Is(k, "ON", 2))
        {
            settings.Placement = CadTextPlacement.On;
        }
        else if (Is(k, "BELOW", 2))
        {
            settings.Placement = CadTextPlacement.Below;
        }
        else if (Is(k, "OTHER", 1))
        {
            settings.OtherSide = !settings.OtherSide;
        }
        else if (Is(k, "KEEP", 1))
        {
            settings.AlignToCurve = false;
        }
        else if (Is(k, "ALIGN", 2))
        {
            settings.AlignToCurve = true;
        }
        else if (Is(k, "LEFT", 1))
        {
            settings.Alignment = CadTextAlignment.Left;
        }
        else if (Is(k, "MIDDLE", 1))
        {
            settings.Alignment = CadTextAlignment.Middle;
        }
        else if (Is(k, "RIGHT", 1))
        {
            settings.Alignment = CadTextAlignment.Right;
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

    /// <summary>Rezultat gradnje: objekt ili razlog neuspjeha.</summary>
    private readonly record struct Built(CadVectorTextObject? Object, string? Failure);

    private Built Create(string layer, CadVectorTextSpec spec, CadPoint origin, CadPoint axisX, CadPoint axisY)
    {
        if (Glyphs() is not { } g)
        {
            return new Built(null, "Izvor fontova nije dostupan.");
        }

        var created = CadVectorTextObject.Create(g, spec, layer, origin, axisX, axisY, out var failure);
        return new Built(created, failure);
    }

    private CadVectorTextSpec Spec(CadVectorTextMode mode, double boxWidth = 0, double boxHeight = 0, CadEntity? curve = null)
        => new(
            settings.Text,
            Family(),
            settings.Height,
            settings.Spacing,
            mode,
            settings.Alignment,
            boxWidth,
            boxHeight,
            settings.Stretch,
            curve,
            settings.Placement,
            settings.Offset,
            settings.OtherSide,
            settings.AlignToCurve,
            settings.Margin,
            settings.VerticalStretch,
            settings.HorizontalStretch);

    private Built Straight(string layer, Point2 anchor, double angleDegrees)
    {
        var a = angleDegrees * Math.PI / 180.0;
        var cos = Math.Cos(a);
        var sin = Math.Sin(a);
        return Create(layer, Spec(CadVectorTextMode.Straight), new CadPoint(anchor.X, anchor.Y), new CadPoint(cos, sin), new CadPoint(-sin, cos));
    }

    private Built Box(string layer, Point2 opposite)
    {
        var corner = new CadPoint(Math.Min(_corner.X, opposite.X), Math.Min(_corner.Y, opposite.Y));
        var spec = Spec(CadVectorTextMode.Box, Math.Abs(opposite.X - _corner.X), Math.Abs(opposite.Y - _corner.Y));
        return Create(layer, spec, corner, new CadPoint(1, 0), new CadPoint(0, 1));
    }

    private Built Curve(string layer)
        => _curve is null
            ? new Built(null, "Krivulja nije odabrana.")
            : Create(layer, Spec(CadVectorTextMode.Curve, curve: _curve), new CadPoint(0, 0), new CadPoint(1, 0), new CadPoint(0, 1));

    private static CadToolOutcome Commit(CadToolEnv env, Built built, CadEntity? frame = null)
    {
        ArgumentNullException.ThrowIfNull(env);
        if (built.Object is not { } obj)
        {
            return CadToolOutcome.Say("  VTEXT: " + built.Failure);
        }

        var description = Inv($"VTEXT „{obj.Spec.Text.ReplaceLineEndings(" / ")}” ({obj.Contours.Count} kontura)");
        if (frame is not null)
        {
            description += " + okvir";
        }

        IReadOnlyList<CadEntity> added = frame is null ? [obj] : [frame, obj];
        return new CadToolOutcome(new CadToolEdit([], added, [], "Crtanje: " + description), "  " + description, End: true);
    }

    /// <summary>Okvir teksta kao zatvorena polilinija (ostaje na crtežu; reže se kao obris pločice).</summary>
    private static CadPolyline FrameRectangle(string layer, Point2 a, Point2 b)
        => new(
            0,
            layer,
            [
                new CadVertex(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), 0),
                new CadVertex(Math.Max(a.X, b.X), Math.Min(a.Y, b.Y), 0),
                new CadVertex(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), 0),
                new CadVertex(Math.Min(a.X, b.X), Math.Max(a.Y, b.Y), 0),
            ],
            true);

    private ICadGlyphSource? Glyphs() => source();

    private string Family()
    {
        if (!string.IsNullOrEmpty(settings.Family))
        {
            return settings.Family;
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
