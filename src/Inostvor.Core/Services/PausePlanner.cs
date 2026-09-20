using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Core.Services;

/// <summary>
/// ADR-027: machine-agnostic planer periodičnih pauza. Iz <see cref="ToolpathProgram"/> +
/// <see cref="PausePolicy"/> vraća indekse sekvenci NAKON kojih se — na SIGURNOJ TOČKI (baklja
/// ugašena, granica reznih sekvenci) — ubacuje pauza. Postprocesor (machine-specific) samo emitira
/// pauzu na tim indeksima, pa svi dijalekti dijele istu odluku.
///
/// PRAVILA (ADR-027):
/// • Broji se UKUPNO VRIJEME RADA stroja: rapid (brzi hod) + pierce dwell + rezni potezi
///   (<see cref="CutMove.Duration"/>). Zrak se troši NON-STOP (kompresor, hlađenje, pilot), a baklja/
///   potrošni dio se termalno cikliraju i tijekom rapida — zato se rapid UKLJUČUJE, ne izostavlja.
/// • Pauza NIKAD usred sekvence: akumulator se provjerava tek NAKON završene sekvence, pa se dugačka
///   sekvenca (dulja od intervala) ne prekida — pauza ide na prvu sigurnu točku NAKON prekoračenja.
/// • Ne pauzira se nakon ZADNJE sekvence (program ionako završava).
/// • Deterministički: isti program + politika → identičan plan.
/// </summary>
public static class PausePlanner
{
    /// <summary>Indeksi sekvenci nakon kojih slijedi pauza (prazno ako je politika isključena).</summary>
    public static IReadOnlyList<int> PlanPauses(ToolpathProgram program, PausePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(policy);

        if (!policy.Enabled || policy.IntervalMinutes <= 0.0 || program.Sequences.Count == 0)
        {
            return [];
        }

        var intervalSeconds = policy.IntervalMinutes * 60.0;
        var rapidRate = program.Technology.RapidRate; // mm/min — opisuje PRIJELAZ, ostaje na razini programa

        var pauses = new List<int>();
        var accumulated = 0.0;
        for (var i = 0; i < program.Sequences.Count; i++)
        {
            // Jedinica i: brzi dolazak (Rapids[i]) → pierce → rezni potezi (Sequences[i]).
            if (i < program.Rapids.Count)
            {
                accumulated += RapidSeconds(program.Rapids[i], rapidRate);
            }

            // T2: pierce vrijeme PO SEKVENCI — inače bi planer nakon N4b lančanja ostao skriveni drugi izvor
            // istine koji svakoj sekvenci lima pripisuje vrijeme prvog komada.
            accumulated += program.Sequences[i].PierceTime;
            foreach (var move in program.Sequences[i].Moves)
            {
                accumulated += move.Duration;
            }

            // Pauza na PRVOJ sigurnoj točki nakon prekoračenja — NAKON tekuće sekvence (nikad usred).
            // Zadnja sekvenca se preskače (nema smisla pauzirati na samom kraju programa).
            if (accumulated >= intervalSeconds && i < program.Sequences.Count - 1)
            {
                pauses.Add(i);
                accumulated = 0.0;
            }
        }

        return pauses;
    }

    /// <summary>Trajanje brzog hoda pri zadanom rapid rate-u; 0 ako rate nije poznat. [s]</summary>
    private static double RapidSeconds(RapidMove rapid, double rapidRateMmMin)
        => rapidRateMmMin > 0.0 ? rapid.Length / rapidRateMmMin * 60.0 : 0.0;
}
