using Inostvor.Core.Model.Project;

namespace Inostvor.Core.Abstractions;

/// <summary>N6.1: preostala količina jednog dijela nakon <see cref="ISheetFillStrategy.Fill"/>.</summary>
public sealed record RemainingPart(Guid PartId, int Quantity);

/// <summary>N6.1: ishod popunjavanja JEDNOG lima.</summary>
public enum SheetFillOutcome
{
    /// <summary>Svi kandidati su smješteni.</summary>
    AllPlaced = 0,

    /// <summary>Barem jedan smješten, barem jedan preostao.</summary>
    Partial = 1,

    /// <summary>Nijedan kandidat nije smješten.</summary>
    NonePlaced = 2,
}

/// <summary>
/// N6.1 (<c>docs/design/N6-1-MINIPLAN-POPUNI.md</c> §2): rezultat popunjavanja jednog lima — DJELOMIČAN ugovor, za
/// razliku od sve-ili-ništa <see cref="SheetArrangeResult"/>. Čisti podatak; ništa se nigdje ne upisuje.
/// </summary>
public sealed record SheetFillResult
{
    private SheetFillResult(IReadOnlyList<Placement> placements, IReadOnlyList<RemainingPart> remaining)
    {
        Placements = placements;
        Remaining = remaining;
        Outcome = remaining.Count == 0
            ? SheetFillOutcome.AllPlaced
            : placements.Count == 0 ? SheetFillOutcome.NonePlaced : SheetFillOutcome.Partial;
    }

    /// <summary>Smješteni kandidati (novi položaj i kut), u ULAZNOM poretku.</summary>
    public IReadOnlyList<Placement> Placements { get; }

    /// <summary>Preostalo po dijelu (zbrojeno), poredak prve pojave u ulazu.</summary>
    public IReadOnlyList<RemainingPart> Remaining { get; }

    public SheetFillOutcome Outcome { get; }

    /// <summary>Ishod se izvodi iz sadržaja — nemoguća kombinacija ne postoji kao stanje.</summary>
    public static SheetFillResult Create(IReadOnlyList<Placement> placements, IReadOnlyList<RemainingPart> remaining)
    {
        ArgumentNullException.ThrowIfNull(placements);
        ArgumentNullException.ThrowIfNull(remaining);
        return new SheetFillResult(placements, remaining);
    }
}

/// <summary>
/// N6.1 (odluka D2, F1): POPUNI jedan lim — isti ulaz i ista FFD petlja kao <see cref="ISheetArrangeStrategy.Arrange"/>,
/// ali komad koji ne stane (ni sam, ni uz ostale) NE ruši raspored: ide u <see cref="SheetFillResult.Remaining"/>, a
/// petlja nastavlja sa sljedećim. Jedan prolaz, deterministički, bez traženja najvećeg podskupa.
///
/// <para><b>Zaseban ugovor, ne zastavica:</b> <c>Arrange</c> ostaje sve-ili-ništa (Presloži / Rasporedi sve, N5.11).
/// <b>Paritet:</b> kad svi kandidati stanu, <c>Fill</c> daje isti raspored kao <c>Arrange</c>.</para>
/// </summary>
public interface ISheetFillStrategy
{
    SheetFillResult Fill(SheetArrangeInput input);
}

/// <summary>
/// N6.1: NFP popunjavanje nad izvorom NFP-ova (isti put kao <see cref="INfpSheetArrangeStrategy"/>). Naslijeđeni
/// <see cref="ISheetFillStrategy.Fill(SheetArrangeInput)"/> je nedopušten poziv (S3).
/// </summary>
public interface INfpSheetFillStrategy : ISheetFillStrategy
{
    SheetFillResult Fill(
        SheetArrangeInput input,
        INfpProvider provider,
        IProgress<SheetArrangeProgress>? progress,
        CancellationToken cancellationToken);
}

/// <summary>N6.1 (§3.3): zašto komad nije raspoređen nakon <c>Popuni</c>.</summary>
public enum FillRemainderReason
{
    /// <summary>Komad ne stane SAM ni na jedan format grupe — ni dodatna količina postojećih formata ne bi pomogla.</summary>
    DoesNotFitAnyFormat = 1,

    /// <summary>Komad stane sam na barem jedan format, ali za njega više nema lima (konačna zaliha potrošena).</summary>
    StockExhausted = 2,
}

/// <summary>N6.1: preostala količina dijela nakon cijele operacije, sa strukturiranim razlogom.</summary>
public sealed record FillRemainder(Guid PartId, int Quantity, FillRemainderReason Reason);

/// <summary>N6.1: ishod cijele operacije <c>Popuni</c>.</summary>
public enum FillOperationOutcome
{
    /// <summary>Sve tražene količine su raspoređene (ili nije bilo ništa za raspoređivanje).</summary>
    AllPlaced = 0,

    /// <summary>Nešto je raspoređeno, nešto je ostalo.</summary>
    Partial = 1,

    /// <summary>Ništa nije raspoređeno, a preostalo postoji.</summary>
    NothingPlaced = 2,
}

/// <summary>N6.1: napredak planera — redni broj lima koji se upravo puni (1, 2, …) i je li nov.</summary>
public readonly record struct FillSheetProgress(int SheetNumber, bool IsNewSheet);

/// <summary>
/// N6.1 (§3.4): rezultat cijele operacije <c>Popuni</c> — ČISTI PODATAK, ništa nije upisano. Pozivatelj odlučuje o
/// commitu (jedan korak povijesti); <c>NestingLayout.Unplaced</c> se ne piše (D3).
/// </summary>
public sealed record FillOperationResult
{
    /// <summary>Postojeći PRAZNI limovi koji su dobili barem jedan komad (isti Id, nul-točka, margina, razmak).</summary>
    public required IReadOnlyList<NestedSheet> FilledSheets { get; init; }

    /// <summary>Novi limovi koji su zadržani (svaki s ≥ 1 komadom), redom stvaranja.</summary>
    public required IReadOnlyList<NestedSheet> NewSheets { get; init; }

    /// <summary>Preostalo po dijelu, s razlogom; poredak ulaza.</summary>
    public required IReadOnlyList<FillRemainder> Remaining { get; init; }

    /// <summary>Svi novi placementi: popunjeni postojeći pa novi limovi, redom obrade.</summary>
    public IReadOnlyList<Placement> Placements => [.. FilledSheets.Concat(NewSheets).SelectMany(s => s.Placements)];

    public FillOperationOutcome Outcome => Remaining.Count == 0
        ? FillOperationOutcome.AllPlaced
        : FilledSheets.Count + NewSheets.Count == 0 ? FillOperationOutcome.NothingPlaced : FillOperationOutcome.Partial;
}
