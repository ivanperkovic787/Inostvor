namespace Inostvor.Core.Services;

/// <summary>
/// Rezultat validacije: VALJANO ako nema poruka. Poruke su ljudske (hrvatski), redom otkrivanja. Neutralno —
/// namijenjeno da ga UI (VM) prikaže, a domena proizvede (validacijska pravila žive u Core-u, ne u XAML-u).
/// </summary>
public sealed record ValidationResult
{
    /// <summary>Poruke o greškama; prazno = valjano.</summary>
    public IReadOnlyList<string> Errors { get; init; } = [];

    public bool IsValid => Errors.Count == 0;

    /// <summary>Prva poruka (za sažeti UI prikaz) ili prazan string ako je valjano.</summary>
    public string FirstMessage => Errors.Count > 0 ? Errors[0] : string.Empty;

    /// <summary>Zajednička valjana instanca (bez poruka).</summary>
    public static ValidationResult Valid { get; } = new();
}
