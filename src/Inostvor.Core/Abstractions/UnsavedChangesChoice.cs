namespace Inostvor.Core.Abstractions;

/// <summary>
/// Nalaz 6.2: odgovor na pitanje „imate nespremljene promjene — što sada?".
///
/// NAMJERNO nije <c>bool</c> i ne provlači se kroz <see cref="IMessageService.ConfirmAsync"/>: dvije opcije nisu
/// dovoljne. Korisnik mora moći reći „ne želim ni spremiti ni izgubiti — ipak ostajem", a to je treći ishod,
/// ne odsutnost prva dva.
/// </summary>
public enum UnsavedChangesChoice
{
    /// <summary>Prekini radnju; dokument i sesija ostaju netaknuti (i „prljavi").</summary>
    Cancel = 0,

    /// <summary>Spremi pa nastavi s radnjom.</summary>
    Save = 1,

    /// <summary>Nastavi bez spremanja — promjene se svjesno odbacuju.</summary>
    Discard = 2,
}
