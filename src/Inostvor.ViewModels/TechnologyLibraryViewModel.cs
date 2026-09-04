using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Library;

namespace Inostvor.ViewModels;

/// <summary>
/// Biblioteka tehnologija (npr. "Steel 2 mm") — primjenjiva na više projekata.
/// Lista + editabilni omotač (<see cref="TechnologyEditorViewModel"/>): odabir stavke
/// učita je u editor, Save gradi record i persistira, New/Delete upravljaju skupom.
/// </summary>
public sealed partial class TechnologyLibraryViewModel : ObservableObject
{
    private readonly ITechnologyRepository _repository;
    private readonly IPathRuleSetRepository? _pathRuleSets;

    public TechnologyLibraryViewModel(ITechnologyRepository repository)
        : this(repository, null)
    {
    }

    /// <summary>
    /// A-8.3.6a: <paramref name="pathRuleSets"/> se koristi ISKLJUČIVO za utvrđivanje statusa snimke path-pravila
    /// (Biblioteka → Tehnologija). Bez njega editor i dalje radi, ali svaka snimka izgleda kao „izvor nepoznat".
    /// </summary>
    public TechnologyLibraryViewModel(ITechnologyRepository repository, IPathRuleSetRepository? pathRuleSets)
    {
        ArgumentNullException.ThrowIfNull(repository);
        _repository = repository;
        _pathRuleSets = pathRuleSets;

        // A-8.3.6a-dorada: biblioteka pravila se uređuje u DRUGOM panelu dok je ovaj editor otvoren. Bez ove
        // pretplate status snimke ostaje zamrznut na stanju iz trenutka otvaranja, pa divergencija („biblioteka
        // izmijenjena nakon primjene") postane vidljiva tek nakon zatvaranja i ponovnog otvaranja editora.
        if (_pathRuleSets is not null)
        {
            _pathRuleSets.Changed += OnPathRuleLibraryChanged;
        }

        Refresh();
    }

    private void OnPathRuleLibraryChanged(object? sender, EventArgs e)
        => Editor?.UpdatePathRuleLibrary(PathRuleLibrary());

    /// <summary>Svjež snimak biblioteke pravila pri SVAKOM otvaranju editora (biblioteka se u međuvremenu mijenja).</summary>
    private IReadOnlyList<PathRuleSetEntry> PathRuleLibrary() => _pathRuleSets?.GetAll() ?? [];

    [ObservableProperty]
    private IReadOnlyList<TechnologyEntry> _entries = [];

    [ObservableProperty]
    private TechnologyEntry? _selectedEntry;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEditor))]
    private TechnologyEditorViewModel? _editor;

    /// <summary>Je li editor otvoren (za vidljivost forme u UI-u).</summary>
    public bool HasEditor => Editor is not null;

    public void Refresh() => Entries = _repository.GetAll();

    partial void OnSelectedEntryChanged(TechnologyEntry? value)
        => Editor = value is null ? null : new TechnologyEditorViewModel(value, PathRuleLibrary());

    [RelayCommand]
    private void New()
    {
        SelectedEntry = null;
        Editor = new TechnologyEditorViewModel(new TechnologyEntry { Name = "Nova tehnologija" }, PathRuleLibrary());
    }

    [RelayCommand]
    private void Save()
    {
        if (Editor is null)
        {
            return;
        }

        var entry = Editor.ToEntry();
        _repository.Save(entry);
        Refresh();
        SelectedEntry = Entries.FirstOrDefault(e => e.Id == entry.Id);
    }

    [RelayCommand]
    private void Delete()
    {
        if (Editor is null)
        {
            return;
        }

        _repository.Delete(Editor.Id);
        Editor = null;
        SelectedEntry = null;
        Refresh();
    }
}
