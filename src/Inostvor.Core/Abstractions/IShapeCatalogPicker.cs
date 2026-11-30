namespace Inostvor.Core.Abstractions;

/// <summary>
/// UI seam (ADR-013 §11.5 / ADR-017 Faza B): prikazuje vizualni katalog oblika (piktogrami po
/// kategorijama) i vraća stabilni Id odabranog oblika, ili null ako korisnik odustane. Testabilno —
/// ViewModel/provider ovisi o sučelju, ne o WinUI dijalogu.
/// </summary>
public interface IShapeCatalogPicker
{
    Task<string?> PickShapeAsync();

    /// <summary>
    /// Novi katalog predložaka: odabir oblika PA unos mjera (shema s kotama, živi prikaz), ili odabir crteža iz „Mojih predložaka".
    /// <c>null</c> = odustajanje.
    /// </summary>
    Task<ShapePick?> PickAsync();
}
