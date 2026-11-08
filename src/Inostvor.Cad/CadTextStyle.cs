namespace Inostvor.Cad;

/// <summary>
/// Stil teksta crteža (TEXT i MTEXT): font, zadana visina, faktor širine i nagib. Sprema se s crtežom (DXF tablica STYLE);
/// novi crtež dobiva korisnikov zadani stil iz <see cref="CadUserOptions"/>.
/// </summary>
/// <param name="Family">Obitelj fonta; prazno = ugrađeni jednolinijski font.</param>
/// <param name="Height">Zadana visina slova (jedinice crteža).</param>
/// <param name="WidthFactor">Faktor širine (1 = normalno).</param>
/// <param name="ObliqueDegrees">Nagib u stupnjevima (0 = uspravno).</param>
public sealed record CadTextStyle(string Family, double Height, double WidthFactor, double ObliqueDegrees)
{
    /// <summary>Naziv stila u tablici STYLE datoteke.</summary>
    public const string TableName = "INOSTVOR_STYLE";

    /// <summary>Tvornički stil: ugrađeni jednolinijski font, visina 10.</summary>
    public static CadTextStyle Default { get; } = new(string.Empty, 10.0, 1.0, 0.0);

    /// <summary>Vrijednosti su upotrebljive (konačne, visina i širina veće od nule, nagib manji od 85°).</summary>
    public bool IsValid =>
        Family is not null
        && double.IsFinite(Height) && Height > 0
        && double.IsFinite(WidthFactor) && WidthFactor > 0 && WidthFactor <= 100
        && double.IsFinite(ObliqueDegrees) && Math.Abs(ObliqueDegrees) < 85;
}
