using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;

namespace Inostvor.ViewModels;

/// <summary>
/// ADR-045 A-8.3: editabilni omotač jednog <see cref="PathRuleSetEntry"/> (immutable record). Uređuje naziv ruleseta
/// + listu „WHEN → THEN" pravila (<see cref="ConditionRuleEditorViewModel"/>). <see cref="ToEntry"/> gradi novi record
/// ČUVAJUĆI Id (duboka kopija liste). Valjanost = naziv ruleseta nije prazan I svako pravilo je valjano po Core
/// <c>ConditionRuleDefValidator</c> — parent NE duplicira validacijsku logiku. Prazan ruleset je valjan.
/// </summary>
public sealed partial class PathRuleSetEditorViewModel : ObservableObject
{
    private readonly PathRuleSetEntry _original;

    public PathRuleSetEditorViewModel(PathRuleSetEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        _original = entry;
        _name = entry.Name;
        Rules = new ObservableCollection<ConditionRuleEditorViewModel>(entry.Rules.Select(Wrap));
        Rules.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsValid));
            OnPropertyChanged(nameof(IsDirty));
        };
    }

    /// <summary>Stabilan identitet (ADR-006) — preživljava spremanje.</summary>
    public Guid Id => _original.Id;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    private string _name;

    public ObservableCollection<ConditionRuleEditorViewModel> Rules { get; }

    /// <summary>Naziv ruleseta nije prazan I svako PRISUTNO pravilo je valjano (prazan ruleset je valjan).</summary>
    public bool IsValid => !string.IsNullOrWhiteSpace(Name) && Rules.All(r => r.IsValid);

    /// <summary>
    /// ADR-045 A-8.3.5: ima li editor NESPREMLJENIH izmjena. IZVEDENO iz <see cref="ToEntry"/> vs. izvornika —
    /// NEMA pohranjenog flaga, pa nema ni reseta na New/Save/Duplicate/selekciji (svaki od tih tokova ionako
    /// stvara SVJEŽ editor iz nekog zapisa, čime se baseline resetira sam).
    /// Usporedba je STRUKTURNA: <see cref="PathRuleSetEntry"/> je record s <c>IReadOnlyList</c>, pa bi record-jednakost
    /// uspoređivala reference; <see cref="ConditionRuleDef"/> je skalarni record → value-jednakost po elementu.
    /// </summary>
    public bool IsDirty
        => !string.Equals(Name.Trim(), _original.Name.Trim(), StringComparison.Ordinal)
            || !Rules.Select(r => r.ToConditionRuleDef()).SequenceEqual(_original.Rules);

    /// <summary>
    /// A-8.3.5c: katalog preseta (sjeme za novo pravilo). Tanki prolaz kroz Core — VM ne definira vrijednosti.
    /// Izložen instancno jer klasični <c>{Binding}</c> ne razrješava statične članove.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance", "CA1822:Mark members as static",
        Justification = "Klasični {Binding} u MenuFlyout ItemsSource razrješava SAMO instancne članove.")]
    public IReadOnlyList<ConditionRulePreset> Presets => ConditionRulePresets.All;

    /// <summary>Dodaj novo pravilo — neutralan default (100 %, bez uvjeta = „Svi potezi"); korisnik ga uređuje.</summary>
    [RelayCommand]
    private void AddRule() => Rules.Add(Wrap(new ConditionRuleDef { FeedFactor = 1.0 }));

    /// <summary>
    /// A-8.3.5c: dodaj pravilo IZ PRESETA. Preset je samo početno stanje — dodano pravilo je običan
    /// <see cref="ConditionRuleEditorViewModel"/>, bez ikakvog traga o presetu iz kojeg je nastalo, pa se dalje
    /// uređuje kao i svako drugo. <c>ConditionRuleDef</c> je record → nema dijeljenog stanja među dodavanjima.
    /// </summary>
    [RelayCommand]
    private void AddPreset(ConditionRulePreset? preset)
    {
        if (preset is not null)
        {
            Rules.Add(Wrap(preset.Def));
        }
    }

    [RelayCommand]
    private void RemoveRule(ConditionRuleEditorViewModel? rule)
    {
        if (rule is not null)
        {
            Rules.Remove(rule);
        }
    }

    /// <summary>Gradi novi <see cref="PathRuleSetEntry"/> (čuva Id) s DUBOKO kopiranom listom <see cref="ConditionRuleDef"/>.</summary>
    public PathRuleSetEntry ToEntry()
        => _original with { Name = Name.Trim(), Rules = [.. Rules.Select(r => r.ToConditionRuleDef())] };

    private ConditionRuleEditorViewModel Wrap(ConditionRuleDef def)
    {
        var vm = new ConditionRuleEditorViewModel(def);

        // A-8.3.5: propagiraj BILO KOJU promjenu djeteta — IsDirty ovisi o SVIM poljima pravila, ne samo o IsValid.
        vm.PropertyChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsValid));
            OnPropertyChanged(nameof(IsDirty));
        };
        return vm;
    }
}
