namespace Inostvor.Core.Model.Project;

/// <summary>Dio (i koliko komada) koji nije stao ni na jedan lim.</summary>
public sealed record UnplacedPart
{
    public required Guid PartId { get; init; }

    public int Quantity { get; init; }
}

/// <summary>
/// Jedan fizički lim u nesting rasporedu, iz zalihe <see cref="SheetStock"/>, s postavljenim
/// dijelovima. Trajni domenski objekt (ADR-011).
/// </summary>
public sealed record NestedSheet
{
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>Id <see cref="SheetStock"/> (zaliha) iz koje je lim uzet.</summary>
    public required Guid SheetStockId { get; init; }

    public double Width { get; init; }

    public double Height { get; init; }

    public IReadOnlyList<Placement> Placements { get; init; } = [];

    /// <summary>Iskorištenost lima [0..1] — udio površine pokriven dijelovima.</summary>
    public double Utilization { get; init; }
}

/// <summary>
/// Nesting raspored (ADR-011): KORISNIČKA ODLUKA, sprema se u projekt i reproducira identično
/// nakon reotvaranja. Auto Nest daje početnu vrijednost; ručno zaključani dijelovi ostaju.
/// </summary>
public sealed record NestingLayout
{
    public IReadOnlyList<NestedSheet> Sheets { get; init; } = [];

    public IReadOnlyList<UnplacedPart> Unplaced { get; init; } = [];

    /// <summary>Id profila (strategija + pravila) kojim je raspored napravljen.</summary>
    public Guid NestingProfileId { get; init; }
}
