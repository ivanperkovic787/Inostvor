using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Model.Project;

/// <summary>Zrcaljenje dijela pri postavljanju na lim.</summary>
public enum MirrorMode
{
    None = 0,
    Horizontal = 1,
    Vertical = 2,
}

/// <summary>Stanje postavljanja dijela na lim.</summary>
public enum PlacementStatus
{
    Placed = 0,
    Unplaced = 1,
    Collision = 2,
}

/// <summary>
/// Postavljanje JEDNOG komada dijela na lim (ADR-011). Trajni domenski objekt — dio nesting
/// rasporeda koji se SPREMA u projekt (korisnička odluka, ne cache). Buduće značajke
/// (common-line, bridge, chain, remnant) referenciraju <see cref="Id"/> kao ZASEBNI objekti,
/// bez promjene ovog modela.
/// </summary>
public sealed record Placement
{
    /// <summary>Stabilan identitet postavljanja (ADR-006).</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    public required Guid PartId { get; init; }

    /// <summary>Id <see cref="NestedSheet"/> na kojem dio leži.</summary>
    public required Guid SheetId { get; init; }

    /// <summary>Translacija (ishodište dijela) u koordinatama lima. [mm]</summary>
    public Point2 Position { get; init; }

    /// <summary>Rotacija oko ishodišta dijela. [°] (V1 Shelf: 0 ili 90)</summary>
    public double RotationDegrees { get; init; }

    public MirrorMode Mirror { get; init; }

    /// <summary>Okvir dijela u koordinatama lima nakon transformacije (za koliziju/upite).</summary>
    public Aabb BoundingBox { get; init; }

    public PlacementStatus Status { get; init; } = PlacementStatus.Placed;

    /// <summary>Ručno zaključano: Auto Nest NE smije pomicati ovaj dio (ADR-011).</summary>
    public bool LockedByUser { get; init; }
}
