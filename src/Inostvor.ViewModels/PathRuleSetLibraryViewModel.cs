using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inostvor.Core.Abstractions;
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
    private PathRuleSetEditorViewModel? _watchedEditor;

    public PathRuleSetLibraryViewModel(IPathRuleSetRepository repository, ITechnologyRepository technologies)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(technologies);
        _repository = repository;
        _technologies = technologies;
        Refresh(); // učitava zapise I preračunava statuse tehnologija
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditorSaved))]
    [NotifyPropertyChangedFor(nameof(CanApplyToTechnology))]
    [NotifyPropertyChangedFor(nameof(ApplyBlockedReason))]
    [NotifyCanExecuteChangedFor(nameof(ApplyToTechnologyCommand))]
    private IReadOnlyList<PathRuleSetEntry> _entries = [];

    [ObservableProperty]
    private PathRuleSetEntry? _selectedEntry;

    /// <summary>Editor odabranog (ili novog) ruleseta; <c>null</c> = ništa se ne uređuje.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEditor))]
    [NotifyPropertyChangedFor(nameof(IsEditorSaved))]
    [NotifyPropertyChangedFor(nameof(CanApplyToTechnology))]
    [NotifyPropertyChangedFor(nameof(ApplyBlockedReason))]
    [NotifyCanExecuteChangedFor(nameof(ApplyToTechnologyCommand))]
    private PathRuleSetEditorViewModel? _editor;

    /// <summary>
    /// Tehnologije za „Primijeni na tehnologiju", SVAKA s oznakom statusa (A-8.3.6d): je li ovaj ruleset tamo
    /// već primijenjen, u kojoj verziji, i bi li primjena prebrisala tuđa pravila.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedTechnologyOption))]
    private IReadOnlyList<TechnologyApplyOption> _technologyOptions = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanApplyToTechnology))]
    [NotifyPropertyChangedFor(nameof(ApplyBlockedReason))]
    [NotifyPropertyChangedFor(nameof(SelectedTechnologyText))]
    [NotifyPropertyChangedFor(nameof(SelectedTechnologyOption))]
    [NotifyCanExecuteChangedFor(nameof(ApplyToTechnologyCommand))]
    private TechnologyEntry? _selectedTechnology;

    /// <summary>
    /// A-8.3.6d: odabrana STAVKA izbornika (za ComboBox.SelectedItem, OneWay). Izvedena po Id-u iz
    /// <see cref="SelectedTechnology"/>, pa selekcija preživi rekreiranje liste pri osvježavanju statusa.
    /// </summary>
    public TechnologyApplyOption? SelectedTechnologyOption
        => SelectedTechnology is null
            ? null
            : TechnologyOptions.FirstOrDefault(o => o.Entry.Id == SelectedTechnology.Id);

    /// <summary>A-8.3.6a: ime tehnologije na koju ide primjena — korisnik mora vidjeti METU, ne samo gumb.</summary>
    public string SelectedTechnologyText
        => SelectedTechnology is null ? "⚠ Nije odabrana tehnologija" : SelectedTechnology.Name;

    public bool HasEditor => Editor is not null;

    /// <summary>Postoji li uređivani ruleset u biblioteci (izvedeno — novi ruleset nije spremljen dok se ne pozove Save).</summary>
    public bool IsEditorSaved => Editor is not null && Entries.Any(e => e.Id == Editor.Id);

    /// <summary>
    /// ADR-045 A-8.3.5: „Primijeni" kopira SPREMLJENI ruleset. Zato je dopušten SAMO kad je ruleset spremljen i bez
    /// nespremljenih izmjena — inače bi se tiho primijenila stara verzija (ili se ne bi dogodilo ništa).
    /// </summary>
    public bool CanApplyToTechnology
        => Editor is not null && SelectedTechnology is not null && IsEditorSaved && !Editor.IsDirty;

    /// <summary>Razlog zašto „Primijeni" nije dostupan (za UI); prazno kad je dostupan.</summary>
    public string ApplyBlockedReason
    {
        get
        {
            if (Editor is null)
            {
                return "Odaberi ruleset.";
            }

            if (!IsEditorSaved)
            {
                return "Prvo spremi ruleset.";
            }

            if (Editor.IsDirty)
            {
                return "Ruleset ima nespremljene izmjene — prvo spremi.";
            }

            return SelectedTechnology is null ? "Odaberi tehnologiju." : string.Empty;
        }
    }

    public void Refresh()
    {
        Entries = _repository.GetAll();
        RefreshTechnologies(); // A-8.3.6d: statusi ovise o SPREMLJENOM rulesetu, koji se upravo mogao promijeniti
    }

    /// <summary>
    /// A-8.3.6d: preračunava oznake statusa. Usporedba ide prema SPREMLJENOM zapisu uređivanog ruleseta
    /// (iz <see cref="Entries"/>), ne prema <see cref="Editor"/> — nespremljena izmjena ne smije lažno
    /// prikazati tehnologije kao „starija verzija".
    /// </summary>
    private void RefreshTechnologies()
    {
        var saved = Editor is null ? null : Entries.FirstOrDefault(e => e.Id == Editor.Id);
        TechnologyOptions = [.. _technologies.GetAll().Select(t => TechnologyApplyOption.For(t, saved))];
    }

    /// <summary>Promjena selekcije stvara NOVI editor iz odabranog zapisa (uređivanja se odbacuju — nema dirty-prompta).</summary>
    partial void OnSelectedEntryChanged(PathRuleSetEntry? value)
        => Editor = value is null ? null : new PathRuleSetEditorViewModel(value);

    // A-8.3.5: prati promjene U editoru (IsDirty je izveden) da se „Primijeni" gejta uživo.
    partial void OnEditorChanged(PathRuleSetEditorViewModel? value)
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

        RefreshTechnologies(); // A-8.3.6d: statusi su relativni na UREĐIVANI ruleset → prate promjenu editora
    }

    private void OnEditorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PathRuleSetEditorViewModel.IsDirty) or nameof(PathRuleSetEditorViewModel.IsValid))
        {
            OnPropertyChanged(nameof(CanApplyToTechnology));
            OnPropertyChanged(nameof(ApplyBlockedReason));

            // A-8.3.6a: CanExecute mora pratiti IsDirty UŽIVO, inače gumb ostane omogućen nakon izmjene u editoru.
            ApplyToTechnologyCommand.NotifyCanExecuteChanged();
        }
    }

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

    /// <summary>
    /// Primijeni ODABRANI (spremljeni) ruleset na ODABRANU tehnologiju → kopija + Save (snapshot, bez live linka).
    /// A-8.3.5: gejtano <see cref="CanApplyToTechnology"/> — nikad tiha primjena stare verzije ni tihi no-op.
    /// A-8.3.6a: isti uvjet je sada i <c>CanExecute</c>, pa je gumb u UI-ju ONEMOGUĆEN umjesto da tiho ne radi ništa.
    /// Provjera u tijelu OSTAJE (obrana ako netko pozove komandu programski).
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanApplyToTechnology))]
    private void ApplyToTechnology()
    {
        if (!CanApplyToTechnology || SelectedEntry is null || SelectedTechnology is null)
        {
            return;
        }

        var updated = PathRuleSetApplication.ApplyToTechnology(SelectedTechnology, SelectedEntry);
        _technologies.Save(updated);
        RefreshTechnologies();
    }
}
