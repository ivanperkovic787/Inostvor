using netDxf.Entities;
using netDxf.Tables;

namespace Inostvor.Cad.Dxf;

/// <summary>Preslikavanje poravnanja i fontova između CAD modela (<see cref="CadText"/>) i netDxf entiteta TEXT/MTEXT.</summary>
internal static class CadDxfText
{
    /// <summary>Poravnanje TEXT-a: vodoravno + okomito (Baseline, Bottom, Middle, Top).</summary>
    public static TextAlignment ToAlignment(CadTextHorizontal h, CadTextVertical v) => (v, h) switch
    {
        (CadTextVertical.Bottom, CadTextHorizontal.Left) => TextAlignment.BottomLeft,
        (CadTextVertical.Bottom, CadTextHorizontal.Center) => TextAlignment.BottomCenter,
        (CadTextVertical.Bottom, CadTextHorizontal.Right) => TextAlignment.BottomRight,
        (CadTextVertical.Middle, CadTextHorizontal.Left) => TextAlignment.MiddleLeft,
        (CadTextVertical.Middle, CadTextHorizontal.Center) => TextAlignment.MiddleCenter,
        (CadTextVertical.Middle, CadTextHorizontal.Right) => TextAlignment.MiddleRight,
        (CadTextVertical.Top, CadTextHorizontal.Left) => TextAlignment.TopLeft,
        (CadTextVertical.Top, CadTextHorizontal.Center) => TextAlignment.TopCenter,
        (CadTextVertical.Top, CadTextHorizontal.Right) => TextAlignment.TopRight,
        (_, CadTextHorizontal.Center) => TextAlignment.BaselineCenter,
        (_, CadTextHorizontal.Right) => TextAlignment.BaselineRight,
        _ => TextAlignment.BaselineLeft,
    };

    public static (CadTextHorizontal H, CadTextVertical V) FromAlignment(TextAlignment a) => a switch
    {
        TextAlignment.BottomLeft => (CadTextHorizontal.Left, CadTextVertical.Bottom),
        TextAlignment.BottomCenter => (CadTextHorizontal.Center, CadTextVertical.Bottom),
        TextAlignment.BottomRight => (CadTextHorizontal.Right, CadTextVertical.Bottom),
        TextAlignment.MiddleLeft => (CadTextHorizontal.Left, CadTextVertical.Middle),
        TextAlignment.MiddleCenter => (CadTextHorizontal.Center, CadTextVertical.Middle),
        TextAlignment.MiddleRight => (CadTextHorizontal.Right, CadTextVertical.Middle),
        TextAlignment.TopLeft => (CadTextHorizontal.Left, CadTextVertical.Top),
        TextAlignment.TopCenter => (CadTextHorizontal.Center, CadTextVertical.Top),
        TextAlignment.TopRight => (CadTextHorizontal.Right, CadTextVertical.Top),
        TextAlignment.BaselineCenter => (CadTextHorizontal.Center, CadTextVertical.Baseline),
        TextAlignment.BaselineRight => (CadTextHorizontal.Right, CadTextVertical.Baseline),
        _ => (CadTextHorizontal.Left, CadTextVertical.Baseline),
    };

    /// <summary>Točka prihvata MTEXT-a (Top, Middle ili Bottom × Left, Center, Right); Baseline se tretira kao Bottom.</summary>
    public static MTextAttachmentPoint ToAttachment(CadTextHorizontal h, CadTextVertical v) => (v, h) switch
    {
        (CadTextVertical.Middle, CadTextHorizontal.Left) => MTextAttachmentPoint.MiddleLeft,
        (CadTextVertical.Middle, CadTextHorizontal.Center) => MTextAttachmentPoint.MiddleCenter,
        (CadTextVertical.Middle, CadTextHorizontal.Right) => MTextAttachmentPoint.MiddleRight,
        (CadTextVertical.Baseline or CadTextVertical.Bottom, CadTextHorizontal.Left) => MTextAttachmentPoint.BottomLeft,
        (CadTextVertical.Baseline or CadTextVertical.Bottom, CadTextHorizontal.Center) => MTextAttachmentPoint.BottomCenter,
        (CadTextVertical.Baseline or CadTextVertical.Bottom, CadTextHorizontal.Right) => MTextAttachmentPoint.BottomRight,
        (_, CadTextHorizontal.Center) => MTextAttachmentPoint.TopCenter,
        (_, CadTextHorizontal.Right) => MTextAttachmentPoint.TopRight,
        _ => MTextAttachmentPoint.TopLeft,
    };

    public static (CadTextHorizontal H, CadTextVertical V) FromAttachment(MTextAttachmentPoint a) => a switch
    {
        MTextAttachmentPoint.TopCenter => (CadTextHorizontal.Center, CadTextVertical.Top),
        MTextAttachmentPoint.TopRight => (CadTextHorizontal.Right, CadTextVertical.Top),
        MTextAttachmentPoint.MiddleLeft => (CadTextHorizontal.Left, CadTextVertical.Middle),
        MTextAttachmentPoint.MiddleCenter => (CadTextHorizontal.Center, CadTextVertical.Middle),
        MTextAttachmentPoint.MiddleRight => (CadTextHorizontal.Right, CadTextVertical.Middle),
        MTextAttachmentPoint.BottomLeft => (CadTextHorizontal.Left, CadTextVertical.Bottom),
        MTextAttachmentPoint.BottomCenter => (CadTextHorizontal.Center, CadTextVertical.Bottom),
        MTextAttachmentPoint.BottomRight => (CadTextHorizontal.Right, CadTextVertical.Bottom),
        _ => (CadTextHorizontal.Left, CadTextVertical.Top),
    };

    /// <summary>Obitelj fonta stila: TrueType obitelj, inače naziv TTF datoteke bez nastavka; SHX (i prazno) = ugrađeni font (prazan niz).</summary>
    public static string FamilyOf(TextStyle style)
    {
        if (!string.IsNullOrEmpty(style.FontFamilyName))
        {
            return style.FontFamilyName;
        }

        var file = style.FontFile ?? string.Empty;
        return file.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(file) : string.Empty;
    }

    /// <summary>Stil teksta crteža kao zapis tablice STYLE (font, zadana visina, širina, nagib).</summary>
    public static TextStyle TableStyle(CadTextStyle s)
    {
        var style = new TextStyle(CadTextStyle.TableName, string.IsNullOrEmpty(s.Family) ? "txt.shx" : "arial.ttf")
        {
            Height = s.Height,
            WidthFactor = s.WidthFactor,
            ObliqueAngle = s.ObliqueDegrees,
        };
        if (!string.IsNullOrEmpty(s.Family))
        {
            style.FontFamilyName = s.Family;
        }

        return style;
    }

    /// <summary>Stil teksta crteža iz tablice STYLE; neispravne vrijednosti daju <c>null</c>.</summary>
    public static CadTextStyle? FromTable(TextStyle t)
    {
        var style = new CadTextStyle(FamilyOf(t), t.Height > 0 ? t.Height : CadTextStyle.Default.Height, t.WidthFactor, t.ObliqueAngle);
        return style.IsValid ? style : null;
    }

    /// <summary>Stil teksta za obitelj (jedan stil po obitelji); prazna obitelj daje zadani stil dokumenta.</summary>
    public static TextStyle StyleFor(string family, Dictionary<string, TextStyle> cache)
    {
        if (string.IsNullOrWhiteSpace(family))
        {
            return TextStyle.Default;
        }

        if (!cache.TryGetValue(family, out var style))
        {
            var name = "INOSTVOR_" + new string([.. family.Select(c => char.IsLetterOrDigit(c) ? c : '_')]);
            // Bez nabrajanja FontStyle: izvedba datoteke pa obitelj (postavljanje obitelji briše naziv datoteke).
            style = new TextStyle(name, "arial.ttf") { FontFamilyName = family };
            cache[family] = style;
        }

        return style;
    }
}
