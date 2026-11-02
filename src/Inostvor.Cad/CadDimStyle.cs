namespace Inostvor.Cad;

/// <summary>Oblik strelice na krajevima kotne linije (DIMBLK).</summary>
public enum CadDimArrow
{
    /// <summary>Zatvorena, ispunjena strelica (zadano).</summary>
    ClosedFilled,

    /// <summary>Zatvorena, prazna strelica (samo obris).</summary>
    ClosedBlank,

    /// <summary>Otvorena strelica (dvije crte).</summary>
    Open,

    /// <summary>Kosa crtica (arhitektonska).</summary>
    Oblique,

    /// <summary>Bez strelice.</summary>
    None,

    /// <summary>Ispunjena točka (krug) na vrhu kote.</summary>
    Dot,

    /// <summary>Prazna točka (samo obris kruga).</summary>
    DotBlank,

    /// <summary>Prazan kvadrat.</summary>
    Box,

    /// <summary>Ispunjen kvadrat.</summary>
    BoxFilled,
}

/// <summary>
/// Izvedba ugrađenog vektorskog fonta teksta kote. Font je jednolinijski (potezi), pa se izvedbe razlikuju nagibom i širinom slova;
/// prave (TrueType) fontove renderer za sada ne podržava.
/// </summary>
public enum CadDimFont
{
    /// <summary>Uspravna slova normalne širine (zadano).</summary>
    Standard,

    /// <summary>Nagnuta slova (kurziv, 15°).</summary>
    Italic,

    /// <summary>Široka slova (130 %).</summary>
    Wide,

    /// <summary>Uska slova (75 %).</summary>
    Narrow,
}

/// <summary>
/// Stil kotiranja (DIMSTYLE). Nepromjenjiv zapis; sve duljine su u jedinicama crteža i množe se s <see cref="OverallScale"/> (DIMSCALE).
/// Zadane vrijednosti odgovaraju metričkom stilu ISO-25 iz AutoCAD-a.
/// </summary>
public sealed record CadDimStyle(string Name)
{
    /// <summary>Naziv zadanog stila u svakom novom crtežu.</summary>
    public const string DefaultName = "ISO-25";

    /// <summary>Zadani stil (ISO-25).</summary>
    public static CadDimStyle Default { get; } = new(DefaultName);

    /// <summary>Visina teksta (DIMTXT).</summary>
    public double TextHeight { get; init; } = 2.5;

    /// <summary>Veličina strelice (DIMASZ).</summary>
    public double ArrowSize { get; init; } = 2.5;

    /// <summary>Oblik strelice (DIMBLK).</summary>
    public CadDimArrow Arrow { get; init; } = CadDimArrow.ClosedFilled;

    /// <summary>Razmak pomoćne linije od ishodišta kote (DIMEXO).</summary>
    public double ExtensionOffset { get; init; } = 0.625;

    /// <summary>Produžetak pomoćne linije iza kotne linije (DIMEXE).</summary>
    public double ExtensionExtend { get; init; } = 1.25;

    /// <summary>Produžetak kotne linije iza pomoćnih linija kad nema strelica (DIMDLE).</summary>
    public double DimLineExtend { get; init; }

    /// <summary>Razmak između baznih kota (DIMDLI).</summary>
    public double BaselineSpacing { get; init; } = 3.75;

    /// <summary>Razmak teksta od kotne linije (DIMGAP).</summary>
    public double TextGap { get; init; } = 0.625;

    /// <summary>Veličina oznake središta; negativno = središnje linije (DIMCEN).</summary>
    public double CenterMarkSize { get; init; } = 2.5;

    /// <summary>Broj decimala linearnih mjera (DIMDEC).</summary>
    public int Decimals { get; init; } = 2;

    /// <summary>Broj decimala kutnih mjera (DIMADEC).</summary>
    public int AngularDecimals { get; init; }

    /// <summary>Faktor mjerila linearnih mjera (DIMLFAC).</summary>
    public double LinearScale { get; init; } = 1.0;

    /// <summary>Opće mjerilo veličina stila (DIMSCALE).</summary>
    public double OverallScale { get; init; } = 1.0;

    /// <summary>Tekst ispred mjere (dio DIMPOST).</summary>
    public string Prefix { get; init; } = string.Empty;

    /// <summary>Tekst iza mjere (dio DIMPOST).</summary>
    public string Suffix { get; init; } = string.Empty;

    /// <summary>Tekst iznad kotne linije (DIMTAD = 1); inače je tekst u liniji, a linija je ispod njega prekinuta.</summary>
    public bool TextAbove { get; init; } = true;

    /// <summary>Tekst je poravnat s kotnom linijom (ISO); inače je uvijek vodoravan (DIMTIH/DIMTOH).</summary>
    public bool TextAligned { get; init; } = true;

    /// <summary>Izostavlja završne nule (DIMZIN).</summary>
    public bool SuppressTrailingZeros { get; init; }

    /// <summary>Decimalni znak (DIMDSEP).</summary>
    public char DecimalSeparator { get; init; } = '.';

    /// <summary>Prva pomoćna linija isključena (DIMSE1).</summary>
    public bool SuppressExtension1 { get; init; }

    /// <summary>Druga pomoćna linija isključena (DIMSE2).</summary>
    public bool SuppressExtension2 { get; init; }

    /// <summary>Prvi dio kotne linije isključen (DIMSD1).</summary>
    public bool SuppressDimLine1 { get; init; }

    /// <summary>Drugi dio kotne linije isključen (DIMSD2).</summary>
    public bool SuppressDimLine2 { get; init; }

    /// <summary>Izvedba fonta teksta kote.</summary>
    public CadDimFont Font { get; init; } = CadDimFont.Standard;

    /// <summary>Sistemski font teksta (npr. "Arial"); prazno = ugrađeni jednolinijski font.</summary>
    public string FontFamily { get; init; } = string.Empty;

    /// <summary>Širina prekida kote (DIMBREAK) na mjestu presjecanja s drugim objektom (DIMBRKGAP).</summary>
    public double BreakSize { get; init; } = 3.75;

    /// <summary>Veličina u crtežu: vrijednost stila pomnožena općim mjerilom.</summary>
    public double Scaled(double value) => value * OverallScale;

    /// <summary>Provjera ispravnosti stila; <c>null</c> kad je ispravan, inače razlog.</summary>
    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            return "Naziv stila ne smije biti prazan.";
        }

        if (!(TextHeight > 0) || !double.IsFinite(TextHeight))
        {
            return "Visina teksta mora biti veća od nule.";
        }

        if (!(ArrowSize >= 0) || !double.IsFinite(ArrowSize))
        {
            return "Veličina strelice ne smije biti negativna.";
        }

        if (!(OverallScale > 0) || !double.IsFinite(OverallScale))
        {
            return "Opće mjerilo mora biti veće od nule.";
        }

        if (!double.IsFinite(LinearScale) || LinearScale == 0)
        {
            return "Faktor mjerila ne smije biti nula.";
        }

        if (!Enum.IsDefined(Font))
        {
            return "Nepoznata izvedba fonta.";
        }

        if (Decimals is < 0 or > 8 || AngularDecimals is < 0 or > 8)
        {
            return "Broj decimala mora biti od 0 do 8.";
        }

        if (!double.IsFinite(ExtensionOffset) || !double.IsFinite(ExtensionExtend) || !double.IsFinite(BaselineSpacing)
            || !double.IsFinite(TextGap) || !double.IsFinite(CenterMarkSize) || !double.IsFinite(DimLineExtend)
            || !double.IsFinite(BreakSize) || BreakSize < 0)
        {
            return "Razmaci i pomaci moraju biti konačni brojevi.";
        }

        return null;
    }
}
