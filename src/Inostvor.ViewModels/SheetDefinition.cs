namespace Inostvor.ViewModels;

/// <summary>
/// N2a: ono što operater upiše kad dodaje lim. Materijala i debljine NEMA — oni dolaze iz proizvodne grupe
/// u koju se lim dodaje, jer lim drukčijeg materijala ili debljine toj grupi ionako ne može poslužiti.
/// Manje polja za unos i jedna nemoguća greška manje.
/// </summary>
public sealed record SheetDefinition
{
    /// <summary>Širina lima. [mm]</summary>
    public double Width { get; init; }

    /// <summary>Visina lima. [mm]</summary>
    public double Height { get; init; }

    /// <summary>Koliko takvih limova ima. 0 = neograničeno (<see cref="Core.Model.Project.SheetStock"/>).</summary>
    public int Quantity { get; init; } = 1;
}

/// <summary>
/// N2c correction: ishod primjene svojstava lima.
///
/// Povratna VRIJEDNOST, a ne event: odluka je time testabilna bez ijednog mocka, a tekst poruke ostaje u App
/// sloju. ViewModel i dalje ne zna za prozore.
/// </summary>
public enum SheetPropertiesOutcome
{
    /// <summary>Ništa nije primijenjeno (nema otvorenog lima ili zaliha više ne postoji).</summary>
    NotApplied,

    /// <summary>Dimenzije i količina zapisane u zalihu, bez spajanja.</summary>
    Applied,

    /// <summary>Zaliha je spojena s postojećom istih dimenzija; limovi su prespojeni na preživjelu.</summary>
    Merged,

    /// <summary>
    /// Spajanje ODBIJENO: obje zalihe imaju lim ISTOG stroja s postavljenim komadima. Spojiti ih značilo bi
    /// ili spojiti dva rasporeda (nove kolizije), ili zadržati dva lima s istim <c>(SheetStockId, MachineId)</c>
    /// (razbijena invarijanta). Ni jedno ni drugo ne smije se dogoditi bez odluke operatera, pa se ne mijenja
    /// NIŠTA — stanje ostaje točno kakvo je bilo.
    /// </summary>
    RejectedSheetsInUse,
}

/// <summary>
/// Dijalog za dodavanje lima. App implementacija prikaže <c>ContentDialog</c> i vrati unos, ILI <c>null</c>
/// ako je operater odustao. Isti obrazac kao <see cref="IImportClassificationDialog"/> — ViewModel ne zna
/// ništa o prozorima.
/// </summary>
public interface ISheetDialog
{
    /// <param name="material">Materijal grupe — prikazuje se, ne uređuje.</param>
    /// <param name="thicknessMm">Debljina grupe. [mm] Prikazuje se, ne uređuje.</param>
    Task<SheetDefinition?> AskAsync(string material, double thicknessMm);

    /// <summary>
    /// N2c: uređivanje POSTOJEĆE zalihe (klik na rub lima). Isti dijalog i isti podaci kao kod dodavanja,
    /// samo s popunjenim vrijednostima — razlika je u naslovu i u tome što je ovo izmjena, ne novi unos.
    ///
    /// Materijal i debljina ostaju SAMO PRIKAZ: oni određuju kojoj grupi lim pripada, pa bi njihova izmjena
    /// bila premještanje lima u drugu grupu, a ne promjena dimenzije.
    /// </summary>
    Task<SheetDefinition?> EditAsync(Core.Model.Project.SheetStock current);
}
