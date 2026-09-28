using Inostvor.Core.Abstractions;

namespace Inostvor.Core.Services;

/// <summary>
/// Rezolucija raspoređivača po Id-u. Nepoznat ili prazan Id → rezervni izbor, <b>nikad iznimka</b> —
/// isti obrazac kao <see cref="SheetCutOrderStrategyProvider"/>.
///
/// <para><b>Asimetrija koju treba znati.</b> Kod redoslijeda rezanja rezervni izbor je „ručni
/// redoslijed", dakle identitet — on ne može pokvariti ničiji raspored. Ovdje takvog bezopasnog
/// izbora NEMA: svaki raspoređivač stvarno premješta komade. Nepoznat Id zato znači pravo
/// preslagivanje, ne no-op.</para>
///
/// <para>Ne uvodi se umjetna „ne raspoređuj" strategija samo da bi rezervni izbor bio bezopasan: ona
/// bi se pojavila u ponudi kao besmislena opcija (operater koji ne želi raspoređivanje jednostavno ne
/// pokrene naredbu). Zaštita je drugdje i dovoljna je: Id dolazi iz našeg koda ili profila, a cijela
/// operacija je jedan poništiv korak povijesti.</para>
/// </summary>
public sealed class SheetArrangeStrategyProvider : ISheetArrangeStrategyProvider
{
    private readonly Dictionary<string, ISheetArrangeStrategy> _byId;
    private readonly ISheetArrangeStrategy _fallback;

    public SheetArrangeStrategyProvider(IEnumerable<ISheetArrangeStrategy> strategies)
    {
        ArgumentNullException.ThrowIfNull(strategies);

        Strategies = [.. strategies];

        // Prazna registracija je greška sastavljanja ovisnosti, ne korisničko stanje — pa eksplicitna
        // iznimka s porukom, a ne IndexOutOfRange iz sljedeće linije.
        if (Strategies.Count == 0)
        {
            throw new ArgumentException(
                "Nijedan ISheetArrangeStrategy nije registriran.", nameof(strategies));
        }

        _byId = Strategies.ToDictionary(s => s.Id, StringComparer.Ordinal);
        _fallback = _byId.TryGetValue(RowSheetArrangeStrategy.StrategyId, out var rows)
            ? rows
            : Strategies[0];
    }

    public IReadOnlyList<ISheetArrangeStrategy> Strategies { get; }

    public ISheetArrangeStrategy Resolve(string strategyId)
        => strategyId is not null && _byId.TryGetValue(strategyId, out var strategy) ? strategy : _fallback;
}
