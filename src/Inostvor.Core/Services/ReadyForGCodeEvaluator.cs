using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Validation;

namespace Inostvor.Core.Services;

/// <summary>
/// ADR-032: hard-gate evaluator za Single Part. Kumulativno prema G-kodu — <c>ReadyForGCode</c> je istinit
/// samo kad SVIH šest gate-ova drži. Čist, deterministički; ne generira ništa, samo presuđuje.
///
/// G1 čista geometrija · G2 tehnologija · G3 klasifikacija (materijal+debljina+stroj) · G4 stane na lim ·
/// G5 svježina · G6 rezni integritet (auto-izostavljanja NIKAD tiha — odluka E).
/// </summary>
public static class ReadyForGCodeEvaluator
{
    public static SinglePartReadiness Evaluate(SinglePartReadinessInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var excluded = new HashSet<int>(input.ExcludedContourIds);
        var unresolvedErrors = 0;
        foreach (var issue in input.Validation.Issues)
        {
            // Error na konturi koja je svjesno isključena iz reza = riješen odlukom; ostali su neriješeni.
            var resolvedByExclusion = issue.ContourId >= 0 && excluded.Contains(issue.ContourId);
            if (issue.Severity == ValidationSeverity.Error && !resolvedByExclusion)
            {
                unresolvedErrors++;
            }
        }

        var g1 = unresolvedErrors == 0;
        // ADR-033: G2 = dodijeljen I KOMPATIBILAN snapshot za trenutnu klasifikaciju (ne samo „postoji").
        var g2 = input.HasTechnology && input.TechnologyCompatible;
        var g3 = !string.IsNullOrWhiteSpace(input.Material) && input.ThicknessMm > 0.0 && input.MachineId != Guid.Empty;
        var g4 = input.FitsOnSheet;
        var g5 = input.IsFresh;
        var g6 = input.HasToolpath;

        // Nalaz 7.5 (G7): rezultat koji NEĆE odgovarati DXF-u ne smije tiho izaći na stroj. Odluka korisnika:
        // ne tvrda zabrana nego IZRIČITA POTVRDA — operater ponekad svjesno reže komad znajući da sitni detalji
        // otpadaju, i CAM ne smije odlučivati umjesto njega. Bez nalaza ovaj gate je trivijalno prolazan.
        // Severity nalaza se NE koristi kao kriterij (ADR-007 ostaje Warning) — gejt je zasebna odluka nad
        // KLASOM nalaza, da se RC1 model dijagnostike ne pomiješa s poslovnom odlukom o izvozu.
        var g7 = input.DeviatingFindingCount == 0 || input.DeviationAcknowledged;

        var gates = new List<ReadinessGate>
        {
            Gate("G1", g1, g1 ? "Geometrija čista"
                : FormattableString.Invariant($"{unresolvedErrors} neriješenih grešaka geometrije")),
            Gate("G2", g2, G2Message(input)),
            // Nalaz 7.1 (M4): G3 provjerava SAMO da su polja klasifikacije popunjena. Stari tekst
            // („Materijal / debljina / stroj OK") čitao se kao tvrdnja o kompatibilnosti i izravno je
            // proturječio crvenom G2 retku iznad. Logika je nepromijenjena — samo tekst kaže što doista mjeri.
            Gate("G3", g3, g3 ? "Klasifikacija popunjena (materijal, debljina, stroj)"
                : "Nedostaje materijal, debljina ili stroj"),
            Gate("G4", g4, g4 ? "Stane na lim" : "Ne stane na lim"),
            Gate("G5", g5, g5 ? "Putanja aktualna" : "Potrebno ponovno izračunati"),
            Gate("G6", g6, G6Message(input)),
            Gate("G7", g7, G7Message(input)),
        };

        var ready = g1 && g2 && g3 && g4 && g5 && g6 && g7;
        return new SinglePartReadiness { Gates = gates, ReadyForGCode = ready };
    }

    private static ReadinessGate Gate(string code, bool passed, string message)
        => new() { Code = code, Passed = passed, Message = message };

    private static string G2Message(SinglePartReadinessInput input)
    {
        if (!input.HasTechnology)
        {
            return "Nema tehnologije (profil)";
        }

        // ADR-033: klasifikacija se promijenila → snapshot više ne odgovara. NIKAD auto-prebacivanje.
        return input.TechnologyCompatible
            ? "Tehnologija dodijeljena"
            : "Tehnologija nije kompatibilna s klasifikacijom — odaberite odgovarajući profil";
    }

    private static string G7Message(SinglePartReadinessInput input)
    {
        if (input.DeviatingFindingCount == 0)
        {
            return "Rezultat odgovara DXF-u";
        }

        return input.DeviationAcknowledged
            ? FormattableString.Invariant(
                $"Odstupanje od DXF-a potvrđeno ({input.DeviatingFindingCount} nalaza)")
            : FormattableString.Invariant(
                $"Rezultat se razlikuje od DXF-a ({input.DeviatingFindingCount} nalaza) — potrebna potvrda");
    }

    private static string G6Message(SinglePartReadinessInput input)
    {
        if (!input.HasToolpath)
        {
            return "Nema valjanog reza";
        }

        // Odluka E: auto-izostavljanje NIKAD tiho.
        return input.AutoExcludedCount > 0
            ? FormattableString.Invariant($"Rez ispravan — {input.AutoExcludedCount} kontura auto-izostavljeno (samopresjek)")
            : "Rez ispravan";
    }
}
