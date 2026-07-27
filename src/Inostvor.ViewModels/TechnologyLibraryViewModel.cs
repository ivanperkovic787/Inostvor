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

    public TechnologyLibraryViewModel(ITechnologyRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        _repository = repository;
        Refresh();
    }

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
        => Editor = value is null ? null : new TechnologyEditorViewModel(value);

    [RelayCommand]
    private void New()
    {
        SelectedEntry = null;
        Editor = new TechnologyEditorViewModel(new TechnologyEntry { Name = "Nova tehnologija" });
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
