using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// Zajednička pravila za sve sheet-level strategije: reprezentativna točka, grupiranje u redove i
/// deterministički tie-break. Izdvojeno da „red" znači isto u svakoj strategiji — inače bi Cik-cak i
/// Red-po-red mogli redove podijeliti različito i operater bi vidio dva različita odgovora na isto pitanje.
/// </summary>
internal static class SheetRows
{
    /// <summary>Središte SVJEŽEG gabarita. Komad bez gabarita dobiva (0,0) — vidi <see cref="Tail"/>.</summary>
    public static Point2 Center(SheetCutOrderInput input, Placement placement)
        => input.Bounds.TryGetValue(placement.Id, out var box)
            ? new Point2((box.MinX + box.MaxX) / 2.0, (box.MinY + box.MaxY) / 2.0)
            : new Point2(0, 0);

    /// <summary>Komad bez gabarita ne može se prostorno posložiti — ide na kraj, stabilno po Id-u.</summary>
    public static bool Tail(SheetCutOrderInput input, Placement placement)
        => !input.Bounds.ContainsKey(placement.Id);

    /// <summary>
    /// Tolerancija pripadnosti istom redu: POLOVICA MEDIJANA visina gabarita na limu.
    ///
    /// Zašto ne fiksnih N mm: lim s pločicama 20 mm i lim s komadima 500 mm traže različitu mjeru „istog
    /// reda". Medijan se prilagođava stvarnom sadržaju, a otporan je na jedan ekstreman komad (za razliku od
    /// prosjeka). Bez gabarita → 0, pa svaki komad čini vlastiti red; to je degradacija koja se VIDI.
    /// </summary>
    public static double RowTolerance(SheetCutOrderInput input)
    {
        var heights = input.Bounds.Values.Select(b => b.Height).OrderBy(h => h).ToList();
        if (heights.Count == 0)
        {
            return 0.0;
        }

        var mid = heights.Count / 2;
        var median = heights.Count % 2 == 1 ? heights[mid] : (heights[mid - 1] + heights[mid]) / 2.0;
        return median / 2.0;
    }

    /// <summary>
    /// Redovi odozdo prema gore. Postupak je deterministički: komadi se sortiraju po Y središta, prvi otvara
    /// red, a svaki sljedeći pripada tom redu dok mu je Y unutar tolerancije od Y-a KOJI JE RED OTVORIO.
    /// Referenca je početak reda (ne tekući element), inače bi se niz blago rastućih komada slijepio u jedan
    /// beskonačan red.
    /// </summary>
    public static List<List<Placement>> Group(SheetCutOrderInput input)
    {
        var tolerance = RowTolerance(input);

        var ordered = input.Placements
            .Where(p => !Tail(input, p))
            .OrderBy(p => Center(input, p).Y)
            .ThenBy(p => Center(input, p).X)
            .ThenBy(p => p.Id)
            .ToList();

        var rows = new List<List<Placement>>();
        foreach (var placement in ordered)
        {
            var y = Center(input, placement).Y;
            if (rows.Count == 0 || Math.Abs(y - Center(input, rows[^1][0]).Y) > tolerance)
            {
                rows.Add([placement]);
                continue;
            }

            rows[^1].Add(placement);
        }

        return rows;
    }

    /// <summary>Unutar reda: lijevo → desno, uz stabilan tie-break.</summary>
    public static List<Placement> LeftToRight(SheetCutOrderInput input, List<Placement> row)
        => [.. row.OrderBy(p => Center(input, p).X).ThenBy(p => Center(input, p).Y).ThenBy(p => p.Id)];

    /// <summary>Komadi bez gabarita, stabilno poredani — uvijek na kraj.</summary>
    public static IEnumerable<Placement> TailPlacements(SheetCutOrderInput input)
        => input.Placements.Where(p => Tail(input, p)).OrderBy(p => p.Id);
}

/// <summary>
/// Redoslijed kakav jest — identitet. Postoji kao IZBOR, ne kao izostanak izbora: operater se njome vraća na
/// vlastiti ručni raspored umjesto da mu ga bilo što prekroji.
/// </summary>
public sealed class ManualSheetCutOrderStrategy : ISheetCutOrderStrategy
{
    public const string StrategyId = "manual";

    public string Id => StrategyId;

    public string DisplayName => "Ručni redoslijed";

    public IReadOnlyList<Placement> Order(SheetCutOrderInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.Placements;
    }
}

/// <summary>Red po red, odozdo prema gore; unutar svakog reda lijevo → desno.</summary>
public sealed class RowByRowSheetCutOrderStrategy : ISheetCutOrderStrategy
{
    public const string StrategyId = "row-by-row";

    public string Id => StrategyId;

    public string DisplayName => "Red po red";

    public IReadOnlyList<Placement> Order(SheetCutOrderInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var result = new List<Placement>(input.Placements.Count);
        foreach (var row in SheetRows.Group(input))
        {
            result.AddRange(SheetRows.LeftToRight(input, row));
        }

        result.AddRange(SheetRows.TailPlacements(input));
        return result;
    }
}

/// <summary>
/// Serpentina: prvi red lijevo → desno, svaki sljedeći obrnuto.
///
/// Smjer prvog reda je FIKSAN, ne izveden iz rasporeda — inače bi isti lim davao različit rezultat ovisno o
/// tome gdje slučajno leži prvi komad, a operater bi izgubio jedino što cik-cak i nudi: predvidivost.
/// </summary>
public sealed class ZigZagSheetCutOrderStrategy : ISheetCutOrderStrategy
{
    public const string StrategyId = "zig-zag";

    public string Id => StrategyId;

    public string DisplayName => "Cik-cak";

    public IReadOnlyList<Placement> Order(SheetCutOrderInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var result = new List<Placement>(input.Placements.Count);
        var rows = SheetRows.Group(input);

        for (var i = 0; i < rows.Count; i++)
        {
            var row = SheetRows.LeftToRight(input, rows[i]);
            if (i % 2 == 1)
            {
                row.Reverse();
            }

            result.AddRange(row);
        }

        result.AddRange(SheetRows.TailPlacements(input));
        return result;
    }
}

/// <summary>
/// Najbliži sljedeći komad, od nul-točke lima.
///
/// MJERI STVARNE TOČKE: udaljenost se računa do TOČKE PROBODA komada, a nova pozicija baklje je KRAJ njegova
/// zadnjeg lead-outa — isto ono što će poslije stajati u G-kodu. Aproksimacija preko gabarita dala bi red koji
/// izgleda optimalno, a nije.
///
/// BEZ PUTANJE NEMA REDA: kad <see cref="SheetCutOrderInput.PathEnds"/> nije dostupan (lim nije spreman za
/// G-kod, pa <c>Compose</c> ne može dati transformirane sekvence), strategija vraća ulaz NEPROMIJENJEN.
/// Tiho preslagivanje po izmišljenim točkama bilo bi gore od nepromijenjenog reda.
/// </summary>
public sealed class NearestNeighborSheetCutOrderStrategy : ISheetCutOrderStrategy
{
    public const string StrategyId = "nearest-neighbor";

    public string Id => StrategyId;

    public string DisplayName => "Najbliža pozicija";

    public IReadOnlyList<Placement> Order(SheetCutOrderInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var usable = input.Placements.Where(p => input.PathEnds.ContainsKey(p.Id)).ToList();
        if (usable.Count != input.Placements.Count || usable.Count == 0)
        {
            return input.Placements;   // nepotpuni podaci → ne diramo red
        }

        var remaining = new List<Placement>(usable);
        var result = new List<Placement>(usable.Count);
        var position = new Point2(0, 0);   // nul-točka lima — stvarni početak SheetToolpath lanca

        while (remaining.Count > 0)
        {
            var bestIndex = 0;
            var bestDistance = double.PositiveInfinity;

            for (var i = 0; i < remaining.Count; i++)
            {
                var candidate = remaining[i];
                var distance = position.DistanceTo(input.PathEnds[candidate.Id].Entry);

                // Tie-break po Id-u: bez njega bi dva jednako udaljena komada mijenjala redoslijed ovisno o
                // tome kako su slučajno poredani u ulazu.
                if (distance < bestDistance
                    || (distance == bestDistance && candidate.Id.CompareTo(remaining[bestIndex].Id) < 0))
                {
                    bestDistance = distance;
                    bestIndex = i;
                }
            }

            var chosen = remaining[bestIndex];
            remaining.RemoveAt(bestIndex);
            result.Add(chosen);
            position = input.PathEnds[chosen.Id].Exit;   // baklja ostaje na kraju lead-outa
        }

        return result;
    }
}

/// <summary>
/// Rezolucija po Id-u. Nepoznat ili prazan Id → <see cref="ManualSheetCutOrderStrategy"/>: konzervativan
/// izbor, jer identitet ne može pokvariti ničiji raspored.
/// </summary>
public sealed class SheetCutOrderStrategyProvider : ISheetCutOrderStrategyProvider
{
    private readonly Dictionary<string, ISheetCutOrderStrategy> _byId;
    private readonly ISheetCutOrderStrategy _fallback;

    public SheetCutOrderStrategyProvider(IEnumerable<ISheetCutOrderStrategy> strategies)
    {
        ArgumentNullException.ThrowIfNull(strategies);

        Strategies = [.. strategies];
        _byId = Strategies.ToDictionary(s => s.Id, StringComparer.Ordinal);
        _fallback = _byId.TryGetValue(ManualSheetCutOrderStrategy.StrategyId, out var manual)
            ? manual
            : Strategies[0];
    }

    public IReadOnlyList<ISheetCutOrderStrategy> Strategies { get; }

    public ISheetCutOrderStrategy Resolve(string strategyId)
        => strategyId is not null && _byId.TryGetValue(strategyId, out var strategy) ? strategy : _fallback;
}
