namespace Inostvor.Sdk.Post;

/// <summary>Jedinice emitiranog G-koda; interno je sve u mm, pretvorba je u emitteru.</summary>
public enum UnitsMode
{
    /// <summary>G21.</summary>
    Millimeters = 0,

    /// <summary>G20 (koordinate se pretvaraju iz mm).</summary>
    Inches = 1,
}

/// <summary>Način pozicioniranja u emitiranom G-kodu.</summary>
public enum PositioningMode
{
    /// <summary>G90.</summary>
    Absolute = 0,

    /// <summary>G91 (rezervirano; emitter V1 podržava Absolute).</summary>
    Relative = 1,
}

/// <summary>
/// DEKLARATIVNI opis dijalekta G-koda — čisti podaci, bez koda. Sve što se
/// razlikuje među kontrolerima na razini formata živi ovdje; kontrolerske
/// SEKVENCE (pierce, probe) žive u kodu postprocesora. Record je namjerno
/// serializabilan bez ikakvog ponašanja: to je preduvjet budućeg grafičkog
/// editora postprocesora (uređivanje dijalekta = uređivanje podataka).
/// </summary>
public sealed record GCodeDialect
{
    public required string Name { get; init; }

    public string FileExtension { get; init; } = ".tap";

    /// <summary>Broj decimala koordinata i posmaka.</summary>
    public int Decimals { get; init; } = 3;

    public UnitsMode Units { get; init; } = UnitsMode.Millimeters;

    public PositioningMode Positioning { get; init; } = PositioningMode.Absolute;

    public bool EmitComments { get; init; } = true;

    /// <summary>Početak komentara; kraj prazan za ";" stil.</summary>
    public string CommentStart { get; init; } = "(";

    public string CommentEnd { get; init; } = ")";

    public bool UseLineNumbers { get; init; }

    public string LineNumberPrefix { get; init; } = "N";

    public int LineNumberStart { get; init; } = 10;

    public int LineNumberStep { get; init; } = 10;

    public string TorchOnCode { get; init; } = "M03";

    public string TorchOffCode { get; init; } = "M05";

    /// <summary>ADR-027: naredba operaterske pauze (program stop; nastavak Cycle Start). Default M0.</summary>
    public string PauseCode { get; init; } = "M0";

    public string RapidCode { get; init; } = "G00";

    public string LinearCode { get; init; } = "G01";

    public string ArcCwCode { get; init; } = "G02";

    public string ArcCcwCode { get; init; } = "G03";

    /// <summary>Modalni motion kodovi: G01 se ne ponavlja na uzastopnim linijama.</summary>
    public bool ModalMotionCodes { get; init; } = true;

    /// <summary>Posmak se emitira samo pri promjeni.</summary>
    public bool EmitFeedOnlyOnChange { get; init; } = true;

    /// <summary>Zaglavlje; placeholderi: {NAME}, {DATE}, {UNITS}, {SEQUENCES}, {CUTLENGTH}, {TOTALTIME}.</summary>
    public IReadOnlyList<string> HeaderLines { get; init; } = [];

    public IReadOnlyList<string> FooterLines { get; init; } = ["M30"];
}
