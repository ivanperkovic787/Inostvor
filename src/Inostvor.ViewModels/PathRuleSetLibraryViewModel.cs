using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;

namespace Inostvor.ViewModels;

/// <summary>
/// ADR-040 A-5 / ADR-045 A-8.2b.3: biblioteka Path Rules skupova. PRIVREMENO READ-ONLY: nakon storage swapa na
/// <see cref="ConditionRuleDef"/> (WHEN→THEN), stari <see cref="PathRuleDef"/>-editor više nije primjenjiv (nema
/// inverznog mapiranja), a pravi „KADA/TADA" editor dolazi u A-8.3. Do tada: lista + read-only prikaz pravila +
/// Dupliciraj/Obriši/Primijeni. NEMA konstrukcije pravila iz UI-ja. (SQLite legacy granica ostaje A-8.2b.4.)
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
    [NotifyPropertyChangedFor(nameof(SelectedRuleSummaries))]
    private PathRuleSetEntry? _selectedEntry;

    /// <summary>Tehnologije za „Primijeni na tehnologiju" (kopija ruleseta u odabranu).</summary>
    [ObservableProperty]
    private IReadOnlyList<TechnologyEntry> _technologyOptions = [];

    [ObservableProperty]
    private TechnologyEntry? _selectedTechnology;

    public bool HasSelection => SelectedEntry is not null;

    /// <summary>Read-only prikaz pravila odabranog ruleseta u „KADA … → TADA …" obliku (A-8.2b.3: editor je
    /// privremeno read-only; pravi WHEN→THEN editor dolazi u A-8.3). Prazna lista kad ništa nije odabrano.</summary>
    public IReadOnlyList<string> SelectedRuleSummaries
        => SelectedEntry is null ? [] : [.. SelectedEntry.Rules.Select(Summarize)];

    public void Refresh() => Entries = _repository.GetAll();

    private void RefreshTechnologies() => TechnologyOptions = _technologies.GetAll();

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
