using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Toolpath;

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
        Rules.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsValid));
    }

    /// <summary>Stabilan identitet (ADR-006) — preživljava spremanje.</summary>
    public Guid Id => _original.Id;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    private string _name;

    public ObservableCollection<ConditionRuleEditorViewModel> Rules { get; }

    /// <summary>Naziv ruleseta nije prazan I svako PRISUTNO pravilo je valjano (prazan ruleset je valjan).</summary>
    public bool IsValid => !string.IsNullOrWhiteSpace(Name) && Rules.All(r => r.IsValid);

    /// <summary>Dodaj novo pravilo — neutralan default (100 %, bez uvjeta = „Svi potezi"); korisnik ga uređuje.</summary>
    [RelayCommand]
    private void AddRule() => Rules.Add(Wrap(new ConditionRuleDef { FeedFactor = 1.0 }));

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
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ConditionRuleEditorViewModel.IsValid))
            {
                OnPropertyChanged(nameof(IsValid));
            }
        };
        return vm;
    }
}
