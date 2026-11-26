using System.Globalization;

namespace Inostvor.Core.Model.Project;

/// <summary>
/// Identitet proizvodne grupe: <c>Stroj · Materijal · Debljina</c>.
///
/// Pojam nije nov — XML dokumentacija na <see cref="Part.Machine"/> ga već imenuje: „JOB smije imati Partove
/// s različitim strojevima (Manufacturing Group = Machine+Material+Thickness)". Ovdje dobiva tip.
///
/// ZAŠTO JE STROJ U KLJUČU: odluka korisnika uz zatvaranje nalaza 10.8 — „ne smiju se miješati na nestingu
/// partovi sa različitih strojeva; lim ima jedan stroj". Da stroj nije dio ključa, jednostrojnost bi bila
/// provjera koju netko mora ZVATI, pa bi se mogla i zaboraviti. Ovako je **posljedica grupiranja**: dijelovi
/// različitih strojeva fizički ne mogu završiti u istoj grupi, pa ni na istom limu.
///
/// Ključ nosi SAMO identitet stroja (<see cref="MachineId"/>), ne i naziv — naziv se mijenja u biblioteci, a
/// grupa se zbog preimenovanja ne smije raspasti.
/// </summary>
/// <param name="MachineId">Id stroja dijela (<see cref="Part.Machine"/>).</param>
/// <param name="Material">Materijal, normaliziran (trim). Usporedba je ordinalna — vrijednosti dolaze iz
/// biblioteke tehnologija, ne iz slobodnog unosa.</param>
/// <param name="ThicknessMm">Debljina lima. [mm]</param>
public sealed record ManufacturingGroupKey(Guid MachineId, string Material, double ThicknessMm);

/// <summary>Jedna proizvodna grupa — dijelovi koji smiju zajedno na isti lim.</summary>
public sealed record ManufacturingGroup
{
    public required ManufacturingGroupKey Key { get; init; }

    /// <summary>Naziv stroja u trenutku grupiranja — SAMO za prikaz, nije dio identiteta.</summary>
    public required string MachineName { get; init; }

    public required IReadOnlyList<Part> Parts { get; init; }

    /// <summary>Ukupan broj komada u grupi (zbroj <see cref="Part.Quantity"/>).</summary>
    public int TotalQuantity => Parts.Sum(p => p.Quantity);
}

/// <summary>
/// Dio koji NE može ući ni u jednu grupu jer mu klasifikacija nije potpuna. Ne izbacuje se iz prikaza —
/// mora se vidjeti, zajedno s razlogom. Obrazac koji već koristimo kod blokiranog izvoza: zasivljeno
/// bez objašnjenja je samo drugi način da korisnik ne zna što se dogodilo.
/// </summary>
public sealed record UnclassifiedPart
{
    public required Part Part { get; init; }

    /// <summary>Što nedostaje, nabrojano (npr. „nema stroja · nema debljine").</summary>
    public required string Reason { get; init; }
}

/// <summary>Rezultat grupiranja dijelova posla u proizvodne grupe.</summary>
public sealed record ManufacturingGrouping
{
    public IReadOnlyList<ManufacturingGroup> Groups { get; init; } = [];

    public IReadOnlyList<UnclassifiedPart> Unclassified { get; init; } = [];

    /// <summary>
    /// Grupira dijelove po <c>Stroj · Materijal · Debljina</c>. Čista funkcija — bez UI-ja, bez CAM-a,
    /// bez ijednog izračuna putanje.
    ///
    /// Kriterij „klasificiran" je NAMJERNO isti kao gate G3 u <c>ReadyForGCodeEvaluator</c>
    /// (materijal neprazan, debljina &gt; 0, stroj postoji). Da su dva kriterija, Nesting i checklist
    /// spremnosti mogli bi tvrditi različito o istom dijelu.
    ///
    /// Redoslijed izlaza je determinističan (materijal → debljina → stroj), da isti ulaz uvijek daje isti
    /// prikaz bez obzira na redoslijed dijelova u poslu.
    /// </summary>
    public static ManufacturingGrouping From(IReadOnlyList<Part> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);

        var groups = new Dictionary<ManufacturingGroupKey, List<Part>>();
        var names = new Dictionary<ManufacturingGroupKey, string>();
        var unclassified = new List<UnclassifiedPart>();

        foreach (var part in parts)
        {
            var reason = MissingClassification(part);
            if (reason.Length > 0)
            {
                unclassified.Add(new UnclassifiedPart { Part = part, Reason = reason });
                continue;
            }

            var key = new ManufacturingGroupKey(part.Machine!.Id, part.Material.Trim(), part.ThicknessMm);
            if (!groups.TryGetValue(key, out var list))
            {
                list = [];
                groups[key] = list;
                names[key] = part.Machine.Name;
            }

            list.Add(part);
        }

        var ordered = groups
            .OrderBy(g => g.Key.Material, StringComparer.Ordinal)
            .ThenBy(g => g.Key.ThicknessMm)
            .ThenBy(g => g.Key.MachineId)
            .Select(g => new ManufacturingGroup
            {
                Key = g.Key,
                MachineName = names[g.Key],
                Parts = g.Value,
            })
            .ToList();

        return new ManufacturingGrouping { Groups = ordered, Unclassified = unclassified };
    }

    /// <summary>
    /// Nabraja SVE što nedostaje, ne samo prvo — operater inače popravi jedno pa opet dobije isti dio kao
    /// nedefiniran. Prazan rezultat = dio je klasificiran.
    /// </summary>
    private static string MissingClassification(Part part)
    {
        var missing = new List<string>(3);
        if (part.Machine is null)
        {
            missing.Add("nema stroja");
        }

        if (string.IsNullOrWhiteSpace(part.Material))
        {
            missing.Add("nema materijala");
        }

        if (part.ThicknessMm <= 0.0)
        {
            missing.Add("nema debljine");
        }

        // „Zadrži lim": proizvod je lim s otvorom, a ne komad — nema smisla raspoređivati ga kao komad. NE briše se i
        // NE mijenja geometriju: pozicija ostaje vidljiva u „Nije za nesting" s razlogom, a rezat će se (Single Part).
        // „Rez po liniji" ostaje raspoređiv (nominalna geometrija je ista; razlika je samo u kerfu pri rezu).
        if (part.KeepSheetContourIds.Count > 0)
        {
            missing.Add("namjena „Zadrži lim“ (rub lima, ne komad)");
        }

        return string.Join(" · ", missing);
    }

    /// <summary>Naziv grupe za prikaz: <c>Stroj · Materijal · Debljina mm</c>.</summary>
    public static string DisplayName(ManufacturingGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        return string.Create(CultureInfo.InvariantCulture,
            $"{group.MachineName} · {group.Key.Material} · {group.Key.ThicknessMm:0.#} mm");
    }
}
