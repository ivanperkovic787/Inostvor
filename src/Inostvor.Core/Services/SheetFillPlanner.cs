using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;

namespace Inostvor.Core.Services;

/// <summary>
/// N6.1 korak 2 (<c>docs/design/N6-1-MINIPLAN-POPUNI.md</c> §3): plan operacije <c>Popuni</c> za JEDNU grupu
/// (stroj · materijal · debljina) — čista funkcija nad snimkom. Odlučuje KOJI lim se puni, kojim redom i kad se
/// staje; ŠTO na lim stane odlučuje isporučeni <c>fill</c> (Row / NFP <c>Fill</c>), a „stane li dio sam" isporučeni
/// <c>fitsAlone</c>. Planer nema geometrije, ne mijenja zalihu ni raspored i ne piše <c>Unplaced</c>.
///
/// <para><b>Pravila</b> (§8 (2a)–(5), §3.3):</para>
/// <list type="number">
///   <item>formati = <see cref="SheetStock"/> istog materijala i debljine, REDOM DOKUMENTA (O1), bez povratka;</item>
///   <item>unutar formata: postojeći PRAZNI limovi grupe (redom rasporeda) — popunjavaju se i kad je zaliha potrošena,
///     i ostaju kakvi jesu ako ništa ne prime; zatim NOVI limovi dok zaliha dopušta;</item>
///   <item>zaliha se broji na razini <see cref="SheetStock"/> preko <see cref="StockConsumption"/> (svi strojevi):
///     novih = <c>Available − Materialized</c> (≥ 0; prekoračena = 0); <c>Available ≤ 0</c> = neograničeno;</item>
///   <item>novi lim na koji ne stane ništa se ODBACUJE i prelazi se na sljedeći format;</item>
///   <item>limovi s komadima se ne diraju;</item>
///   <item>razlog preostalog: stane sam na barem jedan format grupe (plohom novog lima ili postojećeg praznog,
///     uključujući formate s potrošenom zalihom) → <see cref="FillRemainderReason.StockExhausted"/>, inače
///     <see cref="FillRemainderReason.DoesNotFitAnyFormat"/>.</item>
/// </list>
/// </summary>
public static class SheetFillPlanner
{
    /// <param name="group">Grupa koja se popunjava.</param>
    /// <param name="layout">Snimka rasporeda (može biti <c>null</c> — nema limova).</param>
    /// <param name="stock">Sva zaliha projekta (redoslijed dokumenta).</param>
    /// <param name="remaining">Preostalo po dijelu (Required − Placed), samo pozitivno, u poretku grupe.</param>
    /// <param name="sheetTemplate">Predložak NOVOG lima za zalihu (margina / razmak / nul-točka — N6.0 default). Planer mu
    /// postavlja <c>Id</c>, <c>SheetStockId</c>, <c>MachineId</c> i prazne placemente.</param>
    /// <param name="fill">Popunjavanje jednog lima: lim + preostalo → <see cref="SheetFillResult"/> (placementi s
    /// <c>SheetId</c> tog lima).</param>
    /// <param name="fitsAlone">Stane li dio SAM na prazan lim (njegova ploha, margina, rotacije).</param>
    /// <param name="newSheetId">Id novog lima (zadano <see cref="Guid.NewGuid"/>; testovi daju deterministički niz).</param>
    /// <param name="progress">Napredak po limu.</param>
    /// <param name="cancellationToken">Provjerava se prije svakog lima i prosljeđuje u <paramref name="fill"/>.</param>
    public static FillOperationResult Plan(
        ManufacturingGroupKey group,
        NestingLayout? layout,
        IReadOnlyList<SheetStock> stock,
        IReadOnlyList<RemainingPart> remaining,
        Func<SheetStock, NestedSheet> sheetTemplate,
        Func<NestedSheet, IReadOnlyList<RemainingPart>, CancellationToken, SheetFillResult> fill,
        Func<NestedSheet, Guid, bool> fitsAlone,
        Func<Guid>? newSheetId = null,
        IProgress<FillSheetProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(stock);
        ArgumentNullException.ThrowIfNull(remaining);
        ArgumentNullException.ThrowIfNull(sheetTemplate);
        ArgumentNullException.ThrowIfNull(fill);
        ArgumentNullException.ThrowIfNull(fitsAlone);
        newSheetId ??= Guid.NewGuid;

        var preostalo = new Preostalo(remaining);
        var formati = stock
            .Where(s => string.Equals(s.Material.Trim(), group.Material, StringComparison.Ordinal)
                && s.ThicknessMm.Equals(group.ThicknessMm))
            .ToList();
        var sheets = layout?.Sheets ?? [];

        var popunjeni = new List<NestedSheet>();
        var novi = new List<NestedSheet>();
        var redniBroj = 0;

        foreach (var format in formati)
        {
            // 1. Postojeći PRAZNI limovi ovog formata i stroja (redom rasporeda) — i kad je zaliha potrošena.
            foreach (var prazan in sheets.Where(s => s.MachineId == group.MachineId
                && s.SheetStockId == format.Id
                && s.Placements.Count == 0))
            {
                if (preostalo.Prazno)
                {
                    break;
                }

                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new FillSheetProgress(++redniBroj, IsNewSheet: false));
                var popunjen = Popuni(prazan, preostalo, fill, cancellationToken);
                if (popunjen is not null)
                {
                    popunjeni.Add(popunjen);
                }
            }

            // 2. Novi limovi dok zaliha dopušta (razina SheetStock, svi strojevi).
            var dopusteno = DopustenoNovih(format, layout, stock);
            var napravljeno = 0;
            while (!preostalo.Prazno && (dopusteno is null || napravljeno < dopusteno))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var lim = sheetTemplate(format) with
                {
                    Id = newSheetId(),
                    SheetStockId = format.Id,
                    MachineId = group.MachineId,
                    Placements = [],
                };

                progress?.Report(new FillSheetProgress(++redniBroj, IsNewSheet: true));
                var popunjen = Popuni(lim, preostalo, fill, cancellationToken);
                if (popunjen is null)
                {
                    break;   // novi lim ne prima ništa od preostalog → odbacuje se; format je iscrpljen za ovaj skup
                }

                novi.Add(popunjen);
                napravljeno++;
            }

            if (preostalo.Prazno)
            {
                break;
            }
        }

        return new FillOperationResult
        {
            FilledSheets = popunjeni,
            NewSheets = novi,
            Remaining = Razlozi(group, sheets, formati, preostalo, sheetTemplate, fitsAlone),
        };
    }

    /// <summary>
    /// Popuni jedan lim preostalim. <c>null</c> kad ništa nije smješteno. Rezultat isporučene funkcije se provjerava
    /// (ugovor): po dijelu smješteno + preostalo = traženo; placementi nose <c>SheetId</c> tog lima.
    /// </summary>
    private static NestedSheet? Popuni(
        NestedSheet lim,
        Preostalo preostalo,
        Func<NestedSheet, IReadOnlyList<RemainingPart>, CancellationToken, SheetFillResult> fill,
        CancellationToken cancellationToken)
    {
        var trazeno = preostalo.Snimka();
        var rezultat = fill(lim, trazeno, cancellationToken);

        var smjesteno = rezultat.Placements.GroupBy(p => p.PartId).ToDictionary(g => g.Key, g => g.Count());
        var ostalo = rezultat.Remaining.ToDictionary(r => r.PartId, r => r.Quantity);
        foreach (var t in trazeno)
        {
            var s = smjesteno.GetValueOrDefault(t.PartId);
            var o = ostalo.GetValueOrDefault(t.PartId);
            if (s + o != t.Quantity)
            {
                throw new InvalidOperationException(FormattableString.Invariant(
                    $"Fill ugovor: za dio {t.PartId} traženo {t.Quantity}, smješteno {s} + preostalo {o}."));
            }
        }

        if (smjesteno.Keys.Concat(ostalo.Keys).Any(id => !trazeno.Any(t => t.PartId == id)))
        {
            throw new InvalidOperationException("Fill ugovor: rezultat sadrži dio koji nije tražen.");
        }

        if (rezultat.Placements.Any(p => p.SheetId != lim.Id))
        {
            throw new InvalidOperationException("Fill ugovor: placement ne pripada limu koji se puni.");
        }

        if (rezultat.Placements.Count == 0)
        {
            return null;
        }

        foreach (var (partId, broj) in smjesteno)
        {
            preostalo.Oduzmi(partId, broj);
        }

        return lim with { Placements = rezultat.Placements };
    }

    /// <summary><c>null</c> = neograničeno; inače broj novih limova koje zaliha još dopušta (nikad negativan).</summary>
    private static int? DopustenoNovih(SheetStock format, NestingLayout? layout, IReadOnlyList<SheetStock> stock)
    {
        var potrosnja = StockConsumption.For(format.Id, layout, stock);
        if (potrosnja is null || potrosnja.IsUnlimited)
        {
            return format.Quantity <= 0 ? null : format.Quantity;
        }

        return Math.Max(0, potrosnja.Available - potrosnja.Materialized);
    }

    /// <summary>§3.3: razlog po dijelu — „stane sam" na barem jedan format grupe (novi ili postojeći prazan lim).</summary>
    private static List<FillRemainder> Razlozi(
        ManufacturingGroupKey group,
        IReadOnlyList<NestedSheet> sheets,
        List<SheetStock> formati,
        Preostalo preostalo,
        Func<SheetStock, NestedSheet> sheetTemplate,
        Func<NestedSheet, Guid, bool> fitsAlone)
    {
        var ostalo = preostalo.Snimka();
        if (ostalo.Count == 0)
        {
            return [];
        }

        // Limovi na kojima se provjerava „stane sam": predložak svakog formata (i kad je zaliha potrošena) + postojeći
        // prazni limovi grupe tog formata (vlastita margina, M6).
        var probni = new List<NestedSheet>();
        foreach (var format in formati)
        {
            probni.Add(sheetTemplate(format) with { SheetStockId = format.Id, MachineId = group.MachineId, Placements = [] });
            probni.AddRange(sheets.Where(s => s.MachineId == group.MachineId && s.SheetStockId == format.Id && s.Placements.Count == 0));
        }

        return [.. ostalo.Select(r => new FillRemainder(
            r.PartId,
            r.Quantity,
            probni.Any(lim => fitsAlone(lim, r.PartId))
                ? FillRemainderReason.StockExhausted
                : FillRemainderReason.DoesNotFitAnyFormat))];
    }

    /// <summary>Preostalo po dijelu, poredak ulaza; samo pozitivne količine.</summary>
    private sealed class Preostalo
    {
        private readonly List<Guid> _poredak = [];
        private readonly Dictionary<Guid, int> _kolicine = new();

        public Preostalo(IReadOnlyList<RemainingPart> ulaz)
        {
            foreach (var r in ulaz.Where(r => r.Quantity > 0))
            {
                if (_kolicine.TryGetValue(r.PartId, out var q))
                {
                    _kolicine[r.PartId] = q + r.Quantity;
                }
                else
                {
                    _poredak.Add(r.PartId);
                    _kolicine[r.PartId] = r.Quantity;
                }
            }
        }

        public bool Prazno => _kolicine.Values.All(q => q <= 0);

        public List<RemainingPart> Snimka()
            => [.. _poredak.Where(id => _kolicine[id] > 0).Select(id => new RemainingPart(id, _kolicine[id]))];

        public void Oduzmi(Guid partId, int broj) => _kolicine[partId] -= broj;
    }
}
