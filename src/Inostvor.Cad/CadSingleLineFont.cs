namespace Inostvor.Cad;

/// <summary>
/// Font „Single Line” za Vector Text: jedan potez po crti slova (otvorene polilinije), za graviranje i označavanje, ne za rez obrisa.
/// Ugrađen je (vlastiti potezni font): velika slova (mala se crtaju kao velika), znamenke i uobičajeni znakovi; dijakritici se odbacuju.
/// </summary>
public static class CadSingleLineFont
{
    /// <summary>Naziv obitelji u popisu fontova (po njemu se prepoznaje tekst s otvorenim konturama).</summary>
    public const string FamilyName = "Single Line";

    public static bool IsSingleLine(string? family) => string.Equals(family, FamilyName, StringComparison.Ordinal);
}

/// <summary>Izvor obrisa koji uz fontove <paramref name="inner"/> (može biti <c>null</c>) nudi i ugrađeni font „Single Line”.</summary>
public sealed class CadSingleLineGlyphSource(ICadGlyphSource? inner) : ICadGlyphSource
{
    public IReadOnlyList<string> Families { get; } = [.. inner?.Families ?? [], CadSingleLineFont.FamilyName];

    public CadGlyphOutline? GetOutline(string family, char ch)
        => CadSingleLineFont.IsSingleLine(family) ? CadStrokeFont.Outline(ch) : inner?.GetOutline(family, ch);
}
