using CommunityToolkit.Mvvm.ComponentModel;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.ViewModels;

/// <summary>
/// ADR-040 A-5: editabilni redak JEDNOG path-pravila. Model (<see cref="PathRuleDef"/>) drži <c>FeedFactor</c>
/// 0..1 (A-3 semantika NETAKNUTA); UI prikazuje BRZINU U POSTOTKU. Oznake su LJUDSKE (Promjer ≤ / Kut ≤),
/// bez P1/P2. Nepoznat <see cref="PathRuleKind"/> NE ruši editor (generički fallback).
/// </summary>
public sealed partial class PathRuleDefEditorViewModel : ObservableObject
{
    // Izvorni def se čuva da ToDef zadrži polja koja editor ne izlaže (npr. A-7.1 distance).
    private readonly PathRuleDef _source;

    public PathRuleDefEditorViewModel(PathRuleDef def)
    {
        ArgumentNullException.ThrowIfNull(def);
        _source = def;
        _kind = def.Kind;
        _threshold = def.Threshold;
        _feedPercent = Math.Round(def.FeedFactor * 100.0, 2); // 0.6 → 60 (bez float-šuma pri round-tripu)
        _appliesTo = def.AppliesTo;
    }

    /// <summary>Opcije tipa pravila (ComboBox); ljudske oznake daje konverter u XAML-u.</summary>
    public IReadOnlyList<PathRuleKind> KindOptions { get; } = Enum.GetValues<PathRuleKind>();

    /// <summary>A-7.2b: opcije opsega (Sve/Rupe/Vanjske/Otvorene); ljudske oznake daje konverter u XAML-u.</summary>
    public IReadOnlyList<RuleScope> ScopeOptions { get; } = Enum.GetValues<RuleScope>();

    /// <summary>A-7.2b: na koje se konture pravilo primjenjuje.</summary>
    [ObservableProperty]
    private RuleScope _appliesTo;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ThresholdLabel))]
    [NotifyPropertyChangedFor(nameof(ThresholdUnit))]
    private PathRuleKind _kind;

    /// <summary>Prag: promjer [mm] (SmallCircle) ili kut [°] (SharpCorner).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    private double _threshold;

    /// <summary>Brzina rezanja u POSTOTKU nominalnog feeda (0–100). Model čuva 0..1.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    private double _feedPercent;

    public string ThresholdLabel => Kind switch
    {
        PathRuleKind.SmallCircle => "Ako je promjer ≤",
        PathRuleKind.SharpCorner => "Ako je kut ≤",
        PathRuleKind.SmallHole => "Ako je veličina otvora ≤",
        _ => "Ako je vrijednost ≤",
    };

    public string ThresholdUnit => Kind switch
    {
        PathRuleKind.SmallCircle => "mm",
        PathRuleKind.SharpCorner => "°",
        PathRuleKind.SmallHole => "mm",
        _ => "",
    };

    /// <summary>Prag mora biti &gt; 0 i feed 0–100 %.</summary>
    public bool IsValid => Threshold > 0 && FeedPercent is >= 0 and <= 100;

    /// <summary>Gradi model iz uređenih polja: % → FeedFactor 0..1. Preko izvornog defa (<c>with</c>) da zadrži
    /// polja koja editor ne izlaže (A-7.1 distance), uz A-7.2b <see cref="AppliesTo"/>.</summary>
    public PathRuleDef ToDef() => _source with
    {
        Kind = Kind,
        Threshold = Threshold,
        FeedFactor = FeedPercent / 100.0,
        AppliesTo = AppliesTo,
    };
}
