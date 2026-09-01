using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;

namespace Inostvor.ViewModels;

/// <summary>
/// ADR-040 A-5 / ADR-045 A-8.3.3: biblioteka Path Rules skupova + LIFECYCLE pravog „KADA/TADA" editora.
/// Selekcija stvara <see cref="Editor"/> (<see cref="PathRuleSetEditorViewModel"/>); <c>New</c> otvara NESPREMLJEN
/// ruleset (novi Id, neutralno pravilo 100 %); <c>Save</c> je gejtan <c>Editor.IsValid</c> (Core validator) i tek
/// tada dira repozitorij → Refresh → reselect po Id-u. Bez dirty-statea: promjena selekcije odbacuje uređivanja.
///
/// NAPOMENA (A-8.3.3): <see cref="SelectedRuleSummaries"/> je PRIVREMENI kompatibilnostni adapter za postojeći
/// read-only XAML — izvodi se iz <see cref="Editor"/> (jedan semantički izvor), NE iz <c>SelectedEntry</c>.
/// Briše se u A-8.3.4 kad XAML dobije prave editor kontrole.
/// </summary>
public sealed partial class PathRuleSetLibraryViewModel : ObservableObject
{
    private readonly IPathRuleSetRepository _repository;
    private readonly ITechnologyRepository _technologies;

    public PathRuleSetLibraryViewModel(IPathRuleSetRepository repository, ITechnologyRepository technologies)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(technologies);
        _repository = repository;
        _technologies = technologies;
        Refresh();
        RefreshTechnologies();
    }

    [ObservableProperty]
    private IReadOnlyList<PathRuleSetEntry> _entries = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private PathRuleSetEntry? _selectedEntry;

    /// <summary>Editor odabranog (ili novog) ruleseta; <c>null</c> = ništa se ne uređuje.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEditor))]
    [NotifyPropertyChangedFor(nameof(SelectedRuleSummaries))]
    private PathRuleSetEditorViewModel? _editor;

    /// <summary>Tehnologije za „Primijeni na tehnologiju" (kopija ruleseta u odabranu).</summary>
    [ObservableProperty]
    private IReadOnlyList<TechnologyEntry> _technologyOptions = [];

    [ObservableProperty]
    private TechnologyEntry? _selectedTechnology;

    public bool HasSelection => SelectedEntry is not null;

    public bool HasEditor => Editor is not null;

    /// <summary>A-8.3.3 PRIVREMENI adapter za postojeći read-only XAML: „KADA … → TADA …" sažetak izveden iz
    /// <see cref="Editor"/> (jedini semantički izvor). Uklanja se u A-8.3.4 zajedno sa starim read-only prikazom.</summary>
    public IReadOnlyList<string> SelectedRuleSummaries
        => Editor is null ? [] : [.. Editor.Rules.Select(r => Summarize(r.ToConditionRuleDef()))];

    public void Refresh() => Entries = _repository.GetAll();

    private void RefreshTechnologies() => TechnologyOptions = _technologies.GetAll();

    /// <summary>Promjena selekcije stvara NOVI editor iz odabranog zapisa (bez dirty-statea — uređivanja se odbacuju).</summary>
    partial void OnSelectedEntryChanged(PathRuleSetEntry? value)
        => Editor = value is null ? null : new PathRuleSetEditorViewModel(value);

    /// <summary>Novi ruleset — otvara se u editoru, ali se NE sprema dok korisnik ne pozove Save (novi stabilan Id).</summary>
    [RelayCommand]
    private void New()
    {
        SelectedEntry = null; // odznači (postavlja Editor = null kroz OnSelectedEntryChanged)
        Editor = new PathRuleSetEditorViewModel(new PathRuleSetEntry
        {
            Name = "Novi ruleset",
            Rules = [new ConditionRuleDef { FeedFactor = 1.0 }], // neutralno: bez uvjeta („svi potezi"), 100 %
        });
    }

    /// <summary>Spremi uređivani ruleset: NEVALJAN editor NE dira repozitorij. Zatim Refresh + reselect po Id-u.</summary>
    [RelayCommand]
    private void Save()
    {
        if (Editor is null || !Editor.IsValid)
        {
            return; // prazan naziv ili nevaljano pravilo (Core validator) → bez zapisa
        }

        var entry = Editor.ToEntry();
        _repository.Save(entry); // upsert po stabilnom Id-u (New i Edit idu istim putem)
        Refresh();
        SelectedEntry = Entries.FirstOrDefault(e => e.Id == entry.Id); // reselect → svjež editor iz spremljenog stanja
    }

    /// <summary>Dupliciraj odabrani ruleset (novi Id, neovisna lista) i spremi.</summary>
    [RelayCommand]
    private void Duplicate()
    {
        if (SelectedEntry is null)
        {
            return;
        }

        var copy = PathRuleSetApplication.Duplicate(SelectedEntry, SelectedEntry.Name + " (kopija)");
        _repository.Save(copy);
        Refresh();
        SelectedEntry = Entries.FirstOrDefault(e => e.Id == copy.Id);
    }

    /// <summary>Obriši odabrani ruleset (stabilan Id).</summary>
    [RelayCommand]
    private void Delete()
    {
        if (SelectedEntry is null)
        {
            return;
        }

        _repository.Delete(SelectedEntry.Id);
        SelectedEntry = null;
        Refresh();
    }

    /// <summary>Primijeni ODABRANI ruleset na ODABRANU tehnologiju → kopija + Save (bez live linka).</summary>
    [RelayCommand]
    private void ApplyToTechnology()
    {
        if (SelectedEntry is null || SelectedTechnology is null)
        {
            return;
        }

        var updated = PathRuleSetApplication.ApplyToTechnology(SelectedTechnology, SelectedEntry);
        _technologies.Save(updated);
        RefreshTechnologies();
    }

    // Read-only ljudski sažetak jednog pravila (KADA uvjeti → TADA akcija). Zamjenjuje ga pravi editor u A-8.3.
    private static string Summarize(ConditionRuleDef rule)
    {
        var when = new List<string>();
        if (rule.Kind is { } k)
        {
            when.Add(KindText(k));
        }

        if (rule.Shape is { } sh)
        {
            when.Add(ShapeText(sh));
        }

        if (rule.MinSize is { } min)
        {
            when.Add(FormattableString.Invariant($"min. dimenzija ≤ {min:0.##} mm"));
        }

        if (rule.MaxSize is { } max)
        {
            when.Add(FormattableString.Invariant($"maks. dimenzija ≤ {max:0.##} mm"));
        }

        if (rule.MaxArcDiameter is { } arc)
        {
            when.Add(FormattableString.Invariant($"promjer ≤ {arc:0.##} mm"));
        }

        if (rule.MaxCornerAngleDeg is { } ang)
        {
            when.Add(FormattableString.Invariant($"kut ≤ {ang:0.##}°"));
        }

        var kada = when.Count == 0 ? "bilo koja kontura" : string.Join(", ", when);
        var tada = FormattableString.Invariant($"{rule.FeedFactor * 100.0:0.#} % brzine");
        if (rule.DistanceBeforeMm > 0.0 || rule.DistanceAfterMm > 0.0)
        {
            tada += FormattableString.Invariant($" (zona {rule.DistanceBeforeMm:0.##}/{rule.DistanceAfterMm:0.##} mm oko kuta)");
        }

        var name = string.IsNullOrWhiteSpace(rule.Name) ? "" : rule.Name + ": ";
        return $"{name}KADA {kada} → TADA {tada}";
    }

    private static string KindText(ContourKind kind) => kind switch
    {
        ContourKind.Hole => "rupa",
        ContourKind.Outer => "vanjska kontura",
        ContourKind.Open => "otvorena putanja",
        _ => kind.ToString(),
    };

    private static string ShapeText(ContourShape shape) => shape switch
    {
        ContourShape.Circular => "kružni oblik",
        ContourShape.Polygonal => "poligonalni oblik",
        ContourShape.Open => "otvoreni oblik",
        _ => shape.ToString(),
    };
}
