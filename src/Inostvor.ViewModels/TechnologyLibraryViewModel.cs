using System.ComponentModel;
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
    private TechnologyEditorViewModel? _watchedEditor;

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

    /// <summary>
    /// Nalaz 3.1: smije li se trenutno stanje editora spremiti. Autoritet je Core validator
    /// (<c>TechnologyEntryValidator</c>) preko <see cref="TechnologyEditorViewModel.IsValid"/>.
    /// </summary>
    public bool CanSave => Editor?.IsValid == true;

    /// <summary>Zašto je Spremi blokiran (prazno = nije blokiran). Gumb je zasivljen, a razlog stoji uz njega.</summary>
    public string SaveBlockedReason => Editor is null ? "Odaberi ili otvori tehnologiju." : Editor.ValidationMessage;

    public void Refresh() => Entries = _repository.GetAll();

    partial void OnSelectedEntryChanged(TechnologyEntry? value)
        => Editor = value is null ? null : new TechnologyEditorViewModel(value, PathRuleLibrary());

    /// <summary>Nalaz 3.1: valjanost se prati UŽIVO, inače Spremi ostane omogućen nakon što polje postane prazno.</summary>
    partial void OnEditorChanged(TechnologyEditorViewModel? value)
    {
        if (_watchedEditor is not null)
        {
            _watchedEditor.PropertyChanged -= OnEditorPropertyChanged;
        }

        _watchedEditor = value;

        if (_watchedEditor is not null)
        {
            _watchedEditor.PropertyChanged += OnEditorPropertyChanged;
        }

        RaiseSaveGateChanged();
        ApplyDensityToMaterialCommand.NotifyCanExecuteChanged();
    }

    private void OnEditorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TechnologyEditorViewModel.IsValid) or nameof(TechnologyEditorViewModel.ValidationMessage))
        {
            RaiseSaveGateChanged();
        }

        if (e.PropertyName is nameof(TechnologyEditorViewModel.DensityKgPerM3))
        {
            ApplyDensityToMaterialCommand.NotifyCanExecuteChanged();
        }
    }

    private void RaiseSaveGateChanged()
    {
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(SaveBlockedReason));
        SaveCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Nova tehnologija mora biti VALJANA čim se otvori — inače je Spremi zasivljen bez ikakve korisnikove greške.
    /// Debljina i Feed zato dobivaju smislen početak (Feed dolazi iz <c>TechnologySettings.Default</c> = 750).
    /// </summary>
    [RelayCommand]
    private void New()
    {
        SelectedEntry = null;
        Editor = new TechnologyEditorViewModel(
            new TechnologyEntry { Name = "Nova tehnologija", ThicknessMm = 1.0 },
            PathRuleLibrary());
    }

    /// <summary>
    /// Nalaz 3.1: NEVALJAN editor ne smije ni dotaknuti repozitorij. Prazan <c>NumberBox</c> daje
    /// <c>double.NaN</c>, koji <c>JsonSerializer</c> ne može zapisati — prije je to rušilo aplikaciju.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        if (Editor is null || !Editor.IsValid)
        {
            return; // obrana i u tijelu: CanExecute je UX, ovo je invarijanta
        }

        var entry = Editor.ToEntry();
        _repository.Save(entry);
        Refresh();
        SelectedEntry = Entries.FirstOrDefault(e => e.Id == entry.Id);
    }

    private bool CanApplyDensityToMaterial()
        => Editor is { } e && double.IsFinite(e.DensityKgPerM3) && e.DensityKgPerM3 > 0.0;

    /// <summary>
    /// Upisuje gustoću iz editora u SVE tehnologije istog materijala odjednom (spremljeno odmah; ostala polja svake
    /// tehnologije ostaju kakva jesu). Trenutna tehnologija ostaje otvorena, a njezine ostale nespremljene izmjene
    /// se spremaju tek tipkom Spremi.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanApplyDensityToMaterial))]
    private void ApplyDensityToMaterial()
    {
        if (Editor is not { } editor || !CanApplyDensityToMaterial())
        {
            return;
        }

        var gustoca = editor.DensityKgPerM3;
        var materijal = editor.Material;
        var trenutni = editor.Id;
        foreach (var entry in _repository.GetAll())
        {
            if (string.Equals(entry.Material, materijal, StringComparison.OrdinalIgnoreCase)
                && entry.DensityKgPerM3 != gustoca)
            {
                _repository.Save(entry with { DensityKgPerM3 = gustoca });
            }
        }

        Refresh();
        if (Entries.FirstOrDefault(e => e.Id == trenutni) is { } ponovno)
        {
            // Otvaranje iznova učitava spremljeno stanje trenutne tehnologije (isto kao nakon Spremi).
            SelectedEntry = ponovno;
        }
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
