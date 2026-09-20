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

    /// <summary>
    /// Stroj kojim se ovaj lim reže (N2b-1, varijanta A). Zaliha NEMA stroj — lim je sirovina — ali stvarni
    /// lim u rasporedu ga mora imati: na jednom limu smiju biti samo pozicije jednog stroja, a N4
    /// (<c>SheetProgram</c> → G-kod) po stroju bira postprocesor.
    ///
    /// Zajedno s materijalom i debljinom iz zalihe ovo rekonstruira <see cref="ManufacturingGroupKey"/> —
    /// NE uvodi se novi identitet grupe, jer taj već postoji i već je vrijednosno usporediv.
    ///
    /// <c>Guid.Empty</c> = lim nije vezan uz stroj: stari raspored ili <c>ShelfNestingStrategy</c> (N5), koji
    /// nema strojni kontekst. Takav lim po ključu ne odgovara nijednoj grupi — sigurno ponašanje, jer se
    /// pozicije na njega ne mogu zalutati.
    /// </summary>
    public Guid MachineId { get; init; }

    /// <summary>
    /// Dimenzije VIRTUALNOG RADNOG OKVIRA (Single Part, kad lim nije odabran). [mm]
    ///
    /// Za lim IZ ZALIHE ovo NIJE autoritet — dimenzije tada dolaze iz <see cref="SheetStock"/>. Uvijek koristi
    /// <see cref="NestedSheetSize.Resolve"/>; izravno čitanje ovih polja vraća kopiju koja može zastarjeti
    /// (N2c, odluka A1).
    /// </summary>
    public double Width { get; init; }

    /// <inheritdoc cref="Width"/>
    public double Height { get; init; }

    /// <summary>
    /// STVARNI REDOSLIJED REZANJA (N3) — jedini autoritet. Sprema se točno ovakav kakav jest i pri učitavanju
    /// se NE sortira ni po čemu.
    /// </summary>
    public IReadOnlyList<Placement> Placements { get; init; } = [];

    /// <summary>
    /// N4c: TRAG zadnje primijenjene strategije redoslijeda — čisti podatak za sučelje, NIKAD autoritet.
    ///
    /// Stvarni red je i ostaje <see cref="Placements"/>. Strategija se NE izvršava pri učitavanju projekta:
    /// da se izvršava, promjena algoritma ili geometrije tiho bi promijenila red koji je operater već vidio i
    /// odobrio. Zato se red materijalizira u trenutku primjene, a ovdje ostaje samo ime onoga što ga je
    /// proizvelo.
    ///
    /// Ručni pomak (N3 ↑/↓) vraća ovo na <c>manual</c>, jer oznaka mora opisivati STANJE liste, a ne povijest
    /// klikova — inače bi pisalo „Cik-cak" nad redom koji to više nije.
    ///
    /// Prazno = stariji zapis ili nikad primijenjena strategija; čita se kao <c>manual</c>.
    /// </summary>
    public string CutOrderStrategyId { get; init; } = "";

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
