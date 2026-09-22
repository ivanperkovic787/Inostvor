using System.Globalization;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Validation;

namespace Inostvor.Core.Services;

/// <summary>
/// Sastavlja Manufacturing Report (ADR-010) iz svih doprinositelja za zadani opseg. Status
/// spremnosti se izvodi iz najteže severity agregiranih upozorenja (Error → NotReady).
/// Doprinositelji su otvoren skup (DI); nova metrika = novi contributor, bez refaktora.
/// </summary>
public sealed class ManufacturingReportBuilder : IManufacturingReportBuilder
{
    private readonly IEnumerable<IReportContributor> _contributors;

    public ManufacturingReportBuilder(IEnumerable<IReportContributor> contributors)
    {
        ArgumentNullException.ThrowIfNull(contributors);
        _contributors = contributors;
    }

    public ManufacturingReport Build(ReportContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var sections = new List<ReportSection>();
        var warnings = new List<ManufacturingFinding>();

        foreach (var contributor in _contributors)
        {
            var contribution = contributor.Contribute(context);
            sections.AddRange(contribution.Sections);
            warnings.AddRange(contribution.Warnings);
        }

        return new ManufacturingReport
        {
            Scope = context.Scope,
            Sections = sections,
            Warnings = warnings,
            Status = ResolveStatus(warnings),
        };
    }

    private static ReadinessStatus ResolveStatus(List<ManufacturingFinding> warnings)
    {
        if (warnings.Any(w => w.Severity == ValidationSeverity.Error))
        {
            return ReadinessStatus.NotReady;
        }

        return warnings.Count > 0 ? ReadinessStatus.ReadyWithWarnings : ReadinessStatus.Ready;
    }
}

/// <summary>
/// Jezgreni doprinositelj (opseg Job): sažetak posla — broj dijelova/komada, materijali te
/// toolpath-metrika (pierces, duljine, procjena vremena), sve množeno količinom dijela.
/// </summary>
public sealed class JobSummaryContributor : IReportContributor
{
    public ReportContribution Contribute(ReportContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Scope != ReportScope.Job || context.Job is null)
        {
            return new ReportContribution();
        }

        var parts = context.Job.Parts;
        var totalPieces = parts.Sum(p => Math.Max(1, p.Part.Quantity));
        var materials = parts.Select(p => Describe(p.Part)).Distinct(StringComparer.Ordinal).ToList();

        var pierces = 0;
        double cut = 0.0, rapid = 0.0, seconds = 0.0;
        foreach (var jp in parts)
        {
            var qty = Math.Max(1, jp.Part.Quantity);
            foreach (var toolpath in jp.Result.Toolpaths)
            {
                var s = toolpath.Program.Statistics;
                pierces += s.PierceCount * qty;
                cut += s.CutLength * qty;
                rapid += s.RapidLength * qty;
                seconds += s.TotalTimeSeconds * qty;
            }
        }

        var lines = new List<ReportLine>
        {
            new("Dijelovi (definicija)", Int(parts.Count)),
            new("Komadi ukupno", Int(totalPieces)),
            new("Materijali", materials.Count > 0 ? string.Join(", ", materials) : "—"),
            new("Pierces", Int(pierces)),
            new("Duljina reza", Mm(cut), "mm"),
            new("Brzi hod", Mm(rapid), "mm"),
            new("Procj. vrijeme", Time(seconds)),
        };

        return new ReportContribution { Sections = [new ReportSection { Title = "Sažetak posla", Lines = lines }] };
    }

    private static string Describe(Part part)
        => string.IsNullOrWhiteSpace(part.Material)
            ? FormattableString.Invariant($"{part.ThicknessMm:0.#} mm")
            : FormattableString.Invariant($"{part.Material} {part.ThicknessMm:0.#} mm");

    private static string Int(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Mm(double value) => value.ToString("0", CultureInfo.InvariantCulture);

    private static string Time(double totalSeconds)
    {
        var total = (int)Math.Round(totalSeconds);
        return FormattableString.Invariant($"{total / 60} min {total % 60} s");
    }
}

/// <summary>
/// Jezgreni doprinositelj (opseg Job): agregira proizvodna upozorenja (Review) svih dijelova i
/// sažima ih po kodu. Ako neki dio ima validacijske GREŠKE, dodaje Error-nalaz → status NotReady.
/// </summary>
public sealed class JobWarningsContributor : IReportContributor
{
    public ReportContribution Contribute(ReportContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Scope != ReportScope.Job || context.Job is null)
        {
            return new ReportContribution();
        }

        var warnings = new List<ManufacturingFinding>();
        var validationErrors = 0;

        foreach (var jp in context.Job.Parts)
        {
            warnings.AddRange(jp.Result.Review);
            validationErrors += jp.Result.Validation.ErrorCount;
        }

        if (validationErrors > 0)
        {
            warnings.Add(new ManufacturingFinding(
                ValidationSeverity.Error,
                "VALIDATION_ERRORS",
                FormattableString.Invariant($"{validationErrors} geometrijskih grešaka blokira rezanje."),
                -1,
                null,
                []));
        }

        var contribution = new ReportContribution { Warnings = warnings };

        var lines = warnings
            .GroupBy(w => w.Code, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new ReportLine(g.Key, g.Count().ToString(CultureInfo.InvariantCulture)))
            .ToList();

        return lines.Count > 0
            ? contribution with { Sections = [new ReportSection { Title = "Upozorenja", Lines = lines }] }
            : contribution;
    }
}

/// <summary>
/// Jezgreni doprinositelj: iskorištenost lima iz nesting rasporeda (broj limova, iskorištenost,
/// otpad, neraspoređeni komadi). Buduće metrike (ostatci, common/bridge/chain, vrijeme po limu)
/// = novi contributori, bez promjene modela (ADR-011).
/// </summary>
public sealed class SheetUtilizationContributor : IReportContributor
{
    public ReportContribution Contribute(ReportContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var layout = context.Nesting;
        if (layout is null)
        {
            return new ReportContribution();
        }

        var totalArea = 0.0;
        var placedArea = 0.0;
        // N2c: dimenzije lima dolaze iz ZALIHE, ne iz kopije u rasporedu — inače bi izvještaj o iskorištenju
        // računao po dimenzijama koje je operater u međuvremenu promijenio. Lim bez zalihe se preskače: bolje
        // ga izostaviti iz zbroja nego ga uračunati po zastarjeloj vrijednosti.
        var stock = context.Project?.Sheets ?? [];

        foreach (var sheet in layout.Sheets)
        {
            if (NestedSheetSize.Resolve(sheet, stock) is not { } size)
            {
                continue;
            }

            var area = size.Width * size.Height;
            totalArea += area;
            placedArea += sheet.Utilization * area;
        }

        var utilization = totalArea > 0.0 ? placedArea / totalArea : 0.0;
        var unplaced = layout.Unplaced.Sum(u => u.Quantity);

        // A1: potrošnja zalihe dolazi iz ISTOG izračuna koji čita i sučelje. Da se ovdje brojilo zasebno,
        // zaglavlje grupe i izvještaj mogli bi tvrditi različito o istoj zalihi — a izvještaj je zadnja
        // kontrolna točka prije rezanja.
        var over = StockConsumption.Evaluate(layout, stock).Where(u => u.IsOverConsumed).ToList();

        var lines = new List<ReportLine>
        {
            new("Limova", layout.Sheets.Count.ToString(CultureInfo.InvariantCulture)),
            new("Iskorištenost", Pct(utilization), "%"),
            new("Otpad", Pct(1.0 - utilization), "%"),
            new("Neraspoređeno", unplaced.ToString(CultureInfo.InvariantCulture), "kom"),
        };

        var contribution = new ReportContribution { Sections = [new ReportSection { Title = "Nesting", Lines = lines }] };

        var warnings = new List<ManufacturingFinding>();

        if (unplaced > 0)
        {
            warnings.Add(new ManufacturingFinding(
                ValidationSeverity.Warning,
                "NESTING_UNPLACED",
                FormattableString.Invariant($"{unplaced} komada nije stalo ni na jedan lim."),
                -1,
                null,
                []));
        }

        foreach (var usage in over)
        {
            var sheet = stock.First(s => s.Id == usage.StockId);

            // NAMJERNO jedan interpolirani niz, bez spajanja s `+`: konkatenacija bi ga pretvorila u obični
            // `string` i `FormattableString.Invariant` više ne bi imao odgovarajuće preopterećenje.
            var opis = FormattableString.Invariant(
                $"{sheet.Material} {sheet.ThicknessMm:0.#} mm {sheet.Width:0.#} × {sheet.Height:0.#} mm");

            warnings.Add(new ManufacturingFinding(
                ValidationSeverity.Warning,
                "NESTING_STOCK_OVER",
                FormattableString.Invariant(
                    $"Raspored traži {usage.Materialized} limova {opis}, a na zalihi ih je {usage.Available}."),
                -1,
                null,
                []));
        }

        return warnings.Count > 0 ? contribution with { Warnings = warnings } : contribution;
    }

    private static string Pct(double ratio) => (ratio * 100.0).ToString("0", CultureInfo.InvariantCulture);
}

/// <summary>
/// E2 — PLUTAJUĆA GLAVA BEZ TOUCH-OFFA.
///
/// <para>Migracija (<see cref="MachineProfileMigration"/>) popravlja profile koji već postoje, ali ne može
/// pomoći stroju koji korisnik napravi sutra. Ovo je zato prava brana: provjerava se STANJE KOJE ULAZI U
/// EMISIJU, svaki put, neovisno o tome odakle je profil došao.</para>
///
/// <para>Uvjet je čisto pitanje o stroju: ako profil TVRDI da ima plutajuću glavu, a nema makro kojim bi je
/// spustio na lim, program izlazi bez touch-offa. Visine proboda i reza tada su mjerene od PRETPOSTAVLJENE
/// nule — na uvijenom limu to je razlika između proboda i zabijanja glave u materijal.</para>
///
/// <para>Namjerno <c>Warning</c>, ne <c>Error</c>: postoje kontroleri koji touch-off rade vlastitim ciklusom
/// izvan G-koda, pa blokada izvoza ne bi bila istinita. Poruka zato kaže i ŠTO nedostaje i KAKVA JE POSLJEDICA,
/// da operater može odlučiti umjesto da pogađa.</para>
/// </summary>
public sealed class FloatingHeadProbeContributor : IReportContributor
{
    /// <summary>Stabilan kod nalaza — po njemu ga sučelje grupira i prepoznaje.</summary>
    public const string Code = "FLOATING_HEAD_NO_PROBE";

    public ReportContribution Contribute(ReportContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Job is null)
        {
            return new ReportContribution();
        }

        // Po STROJU, ne po poziciji: deset pozicija na istom stroju je jedan te isti propust, pa bi deset
        // identičnih nalaza samo zatrpalo popis. Grupiranje po Id-u, jer se ime smije ponavljati.
        var offenders = context.Job.Parts
            .Select(p => p.Part.Machine)
            .OfType<MachineProfile>()
            .Where(m => m.Has(MachineCapability.FloatingHead) && m.ProbeMacro.Length == 0)
            .GroupBy(m => m.Id)
            .Select(g => g.First())
            .OrderBy(m => m.Name, StringComparer.Ordinal)
            .ToList();

        if (offenders.Count == 0)
        {
            return new ReportContribution();
        }

        var warnings = offenders
            .Select(m => new ManufacturingFinding(
                ValidationSeverity.Warning,
                Code,
                // JEDAN interpolirani niz: spajanje s `+` daje običan string, a `Invariant` traži
                // `FormattableString`. Poruka nosi i propust i posljedicu — kod nalaza sam ne govori ništa.
                FormattableString.Invariant($"Stroj {m.Name}: plutajuća glava bez definirane probe makro naredbe. Generirani G-kod neće sadržavati touch-off, pa se visine proboda i reza računaju od pretpostavljene nule."),
                -1,
                null,
                []))
            .ToList();

        return new ReportContribution
        {
            Warnings = warnings,
            Sections =
            [
                new ReportSection
                {
                    Title = "Touch-off",
                    Lines = [.. offenders.Select(m => new ReportLine(m.Name, "bez probe makroa"))],
                },
            ],
        };
    }
}
