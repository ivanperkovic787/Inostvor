using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Inostvor.Core.Model.Project;

namespace Inostvor.ViewModels;

/// <summary>
/// Jedna pozicija u Nesting modu. Omata postojeći <see cref="PartItemViewModel"/> — naziv, količina i
/// pregled se NE grade ponovno, nego se koristi isti model kao u galeriji i stablu.
/// </summary>
public sealed class NestingPartViewModel
{
    public required PartItemViewModel Item { get; init; }

    /// <summary>Što nedostaje da bi pozicija ušla u grupu. Prazno = klasificirana.</summary>
    public string Reason { get; init; } = "";

    /// <summary>
    /// Klasificirana pozicija se crta kao i dosad (s ispunom); neklasificirana samo obrisom — odluka
    /// korisnika: nedefinirane pozicije se VIDE, ali se moraju razlikovati.
    /// </summary>
    public bool IsClassified => Reason.Length == 0;

    /// <summary>Količina s mjernom jedinicom — gol broj u stupcu ne kaže čega je toliko.</summary>
    public string QuantityLabel => string.Create(CultureInfo.InvariantCulture, $"{Item.QuantityValue} kom");
}

/// <summary>Proizvodna grupa u prikazu: naslov, ukupna količina i pozicije koje joj pripadaju.</summary>
public sealed class NestingGroupViewModel
{
    public required string Title { get; init; }

    public required int TotalQuantity { get; init; }

    public required IReadOnlyList<NestingPartViewModel> Parts { get; init; }
}

/// <summary>
/// Nesting N1 — prikaz posla grupiranog po `Stroj · Materijal · Debljina` (Manufacturing Group).
///
/// OPSEG N1: samo prikaz. Nema algoritma slaganja, ne zove se <c>INestingService</c>, ne dira se
/// <c>SheetProgram</c>, CAM ni postprocesor. Raspored dolazi u kasnijim inkrementima.
///
/// Osvježavanje ide kroz POSTOJEĆI signal: svaka izmjena klasifikacije (Properties, Single Part) prolazi
/// kroz <c>PartItemViewModel.Edit</c> → <c>JobViewModel.Reprocess</c> → <see cref="JobViewModel.Reprocessed"/>.
/// Ne uvodi se novi notification lanac — u ovoj je sesiji izostala notifikacija šest puta bila uzrok kvara,
/// pa se vežemo na signal koji već postoji i koji se već koristi na istom mjestu (SinglePartPanel).
/// </summary>
public sealed partial class NestingViewModel : ObservableObject
{
    private readonly JobViewModel _job;

    public NestingViewModel(JobViewModel job)
    {
        ArgumentNullException.ThrowIfNull(job);
        _job = job;

        _job.Reprocessed += (_, _) => Refresh();          // promjena klasifikacije bilo gdje
        _job.Parts.CollectionChanged += (_, _) => Refresh(); // uvoz/brisanje pozicije
        _job.Sheets.CollectionChanged += (_, _) => Refresh();

        Refresh();
    }

    /// <summary>Grupe koje SMIJU na isti lim.</summary>
    public ObservableCollection<NestingGroupViewModel> Groups { get; } = [];

    /// <summary>
    /// Pozicije koje ne mogu ni u jednu grupu. NE skrivaju se — operater mora vidjeti zašto mu pozicija
    /// nedostaje na limu, umjesto da je tiho nema.
    /// </summary>
    public ObservableCollection<NestingPartViewModel> Unclassified { get; } = [];

    /// <summary>
    /// Zaliha limova. Lim je SIROVINA (materijal, debljina, dimenzije) i NEMA stroj — koji ga stroj reže
    /// određuju pozicije koje na njega stanu, a jednostrojnost je već zajamčena ključem grupe.
    /// N1 samo prikazuje; dodavanje lima („ako ga nema na lageru, kreira se na licu mjesta") je N2.
    /// </summary>
    public ObservableCollection<SheetStock> Sheets { get; } = [];

    /// <summary>Ima li posao ijednu poziciju koja se ne može nestati — za prikaz odjeljka s razlozima.</summary>
    public bool HasUnclassified => Unclassified.Count > 0;

    public bool HasGroups => Groups.Count > 0;

    /// <summary>Ponovno izgradi prikaz iz trenutnog stanja posla. Čita, ne mijenja.</summary>
    public void Refresh()
    {
        // Indeks Part.Id → PartItemViewModel: grupiranje radi nad domenskim `Part`-om (čista Core logika),
        // a prikaz treba ŽIVI VM (naziv, količina, pregled). Bez indeksa bi ovo bilo O(n²) po poziciji.
        var items = _job.Parts.ToDictionary(p => p.Part.Id);
        var grouping = ManufacturingGrouping.From([.. _job.Parts.Select(p => p.Part)]);

        Groups.Clear();
        foreach (var group in grouping.Groups)
        {
            Groups.Add(new NestingGroupViewModel
            {
                Title = ManufacturingGrouping.DisplayName(group),
                TotalQuantity = group.TotalQuantity,
                Parts = [.. group.Parts
                    .Where(p => items.ContainsKey(p.Id))
                    .Select(p => new NestingPartViewModel { Item = items[p.Id] })],
            });
        }

        Unclassified.Clear();
        foreach (var unclassified in grouping.Unclassified)
        {
            if (items.TryGetValue(unclassified.Part.Id, out var item))
            {
                Unclassified.Add(new NestingPartViewModel { Item = item, Reason = unclassified.Reason });
            }
        }

        Sheets.Clear();
        foreach (var sheet in _job.Sheets)
        {
            Sheets.Add(sheet);
        }

        OnPropertyChanged(nameof(HasUnclassified));
        OnPropertyChanged(nameof(HasGroups));
        OnPropertyChanged(nameof(Summary));
    }

    /// <summary>Kratak sažetak stanja — koliko grupa i koliko pozicija čeka klasifikaciju.</summary>
    public string Summary
    {
        get
        {
            var groups = string.Create(CultureInfo.InvariantCulture,
                $"{Groups.Count} {Plural(Groups.Count, "grupa", "grupe", "grupa")}");

            return Unclassified.Count == 0
                ? groups
                : string.Create(CultureInfo.InvariantCulture,
                    $"{groups} · {Unclassified.Count} {Plural(Unclassified.Count, "pozicija", "pozicije", "pozicija")} bez klasifikacije");
        }
    }

    /// <summary>
    /// Hrvatska množina: 1 → jednina, 2–4 → prvi oblik množine, 5+ → drugi. Iznimka su 11–14, koji uvijek
    /// idu u „mnogo" bez obzira na zadnju znamenku (11 grupa, a ne „11 grupa" po pravilu za 1).
    /// Bez ovoga sučelje piše „2 grupa", što nije hrvatski.
    /// </summary>
    private static string Plural(int count, string one, string few, string many)
    {
        if (count % 100 is >= 11 and <= 14)
        {
            return many;
        }

        return (count % 10) switch
        {
            1 => one,
            2 or 3 or 4 => few,
            _ => many,
        };
    }
}
