namespace Inostvor.Core.Model.Project;

/// <summary>
/// Nesting profil (ADR-011): "kako se slaže" — analogno Technology i Machine profilu. Imenuje
/// STRATEGIJU (<see cref="StrategyId"/>) i nosi pravila (rub, razmak, dopuštene rotacije) te
/// settings-bag za parametre specifične strategiji. Shelf NIJE ugrađen nego jedna vrijednost
/// StrategyId. Kandidat za buduću "Nesting Library" (uz Technology/Machine).
/// </summary>
public sealed record NestingProfile
{
    /// <summary>Stabilan identitet (ADR-006).</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    public required string Name { get; init; }

    /// <summary>Id strategije slaganja (npr. "inostvor.nesting.shelf").</summary>
    public string StrategyId { get; init; } = "inostvor.nesting.shelf";

    /// <summary>Razmak od ruba lima. [mm]</summary>
    public double MarginFromEdge { get; init; } = 10.0;

    /// <summary>Razmak između dijelova. [mm]</summary>
    public double SpacingBetweenParts { get; init; } = 5.0;

    /// <summary>
    /// Dopuštene rotacije u stupnjevima, poredak = preferencija. Zadano 0, 90 i 180 (mjereno na stvarnim poslovima: 270° ne
    /// poboljšava iskoristivost, a usporava). Shelf koristi samo 90.
    /// </summary>
    public IReadOnlyList<int> AllowedRotations { get; init; } = [0, 90, 180];

    /// <summary>
    /// N5.4 4.4e: ključ u <see cref="Settings"/> kojim se bira raspoređivač otvorenog lima
    /// (<c>ISheetArrangeStrategy.Id</c>). Jedino mjesto ključa — čitaju ga ViewModel i orkestracija.
    /// Nema ključa ili nepoznat id → provider daje rezervni (gabaritni) raspoređivač.
    /// </summary>
    public const string ArrangeStrategySettingKey = "arrange.strategy";

    /// <summary>Parametri specifični strategiji (proširivo bez promjene modela).</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Ugrađeni default: Shelf s razumnim pravilima.</summary>
    public static NestingProfile Default { get; } = new() { Name = "Shelf" };
}
