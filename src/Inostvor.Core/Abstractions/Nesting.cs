using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Abstractions;

/// <summary>Dio kako ga vidi nesting STRATEGIJA — samo otisak (okvir) + količina (čista geometrija).</summary>
public sealed record NestingPart
{
    public required Guid PartId { get; init; }

    /// <summary>Okvir dijela u lokalnim koordinatama (širina/visina). Strategiji je dovoljno za rektangularni nesting.</summary>
    public required Aabb Footprint { get; init; }

    public int Quantity { get; init; } = 1;
}

/// <summary>
/// Ulaz nesting strategije (ADR-011): otisci dijelova, zaliha limova, profil (strategija +
/// pravila) i već ZAKLJUČANI placementi koje strategija ne smije pomicati.
/// </summary>
public sealed record NestingInput
{
    public IReadOnlyList<NestingPart> Parts { get; init; } = [];

    public IReadOnlyList<SheetStock> Sheets { get; init; } = [];

    public required NestingProfile Profile { get; init; }

    /// <summary>Ručno zaključani placementi (LockedByUser) — čuvaju se nepromijenjeni.</summary>
    public IReadOnlyList<Placement> LockedPlacements { get; init; } = [];
}

/// <summary>
/// Zamjenjiva strategija slaganja (ADR-011): ČISTA GEOMETRIJA — otisci ulaze, raspored izlazi.
/// Otvoren skup (Shelf → Guillotine → Skyline → Genetic → AI); registracija bez diranja jezgre.
/// </summary>
public interface INestingStrategy
{
    /// <summary>Stabilan id (npr. "inostvor.nesting.shelf") — profil ga referencira preko StrategyId.</summary>
    string Id { get; }

    NestingLayout Nest(NestingInput input);
}

/// <summary>Katalog nesting strategija — rezolucija po id-u (obrazac kao PostProcessorCatalog).</summary>
public interface INestingStrategyProvider
{
    IReadOnlyList<INestingStrategy> Strategies { get; }

    INestingStrategy? Find(string id);
}

/// <summary>
/// Orkestrira nesting posla (ADR-011): iz geometrije dijelova izvodi otiske (okvire), razriješi
/// strategiju iz profila projekta i pozove je. Radi nad Parts+Sheets projekta, NE nad JobResult;
/// UI-neovisan. Vraća <see cref="NestingLayout"/> koji se sprema u projekt (korisnička odluka).
/// </summary>
public interface INestingService
{
    NestingLayout Nest(ProjectDocument project);
}
