using CommunityToolkit.Mvvm.ComponentModel;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;

namespace Inostvor.ViewModels;

/// <summary>
/// ADR-045 A-8.3: editabilni omotač JEDNOG „WHEN → THEN" pravila (<see cref="ConditionRuleDef"/>).
///
/// WHEN veličine (Min/Max/Ø luka/Kut) su <c>double</c> gdje <c>NaN</c> = „prazno / nije bitno"; <see cref="ToConditionRuleDef"/>
/// ih preslikava <c>NaN ↔ null</c> (to mapiranje živi U VM-u, ne u modelu). Brzina se prikazuje u POSTOTKU
/// (FeedFactor 0..1 ↔ 0..100 %), bez zaokruživanja koje bi promijenilo vrijednost. Valjanost je ISKLJUČIVO Core
/// <see cref="ConditionRuleDefValidator"/> — VM NE duplicira pravila. <c>Name</c> pravila je opcionalan (round-trip).
/// </summary>
public sealed partial class ConditionRuleEditorViewModel : ObservableObject
{
    private readonly ConditionRuleDef _source;

    public ConditionRuleEditorViewModel(ConditionRuleDef rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        _source = rule;
        _name = rule.Name;
        _kind = rule.Kind;
        _shape = rule.Shape;
        _minSize = rule.MinSize ?? double.NaN;            // null → NaN (prazno)
        _maxSize = rule.MaxSize ?? double.NaN;
        _maxArcDiameter = rule.MaxArcDiameter ?? double.NaN;
        _maxCornerAngleDeg = rule.MaxCornerAngleDeg ?? double.NaN;
        _feedPercent = Math.Round(rule.FeedFactor * 100.0, 6); // 0.6 → 60 (skida float-šum, čuva vrijednost)
        _distanceBeforeMm = rule.DistanceBeforeMm;
        _distanceAfterMm = rule.DistanceAfterMm;
    }

    /// <summary>Opcionalan naziv pravila (provenance/legenda). Prazno je dozvoljeno.</summary>
    [ObservableProperty]
    private string? _name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    private ContourKind? _kind;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    private ContourShape? _shape;

    /// <summary>Najmanja dimenzija ≤ [mm]; <c>NaN</c> = uvjet se ne primjenjuje.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    private double _minSize;

    /// <summary>Najveća dimenzija ≤ [mm]; <c>NaN</c> = uvjet se ne primjenjuje.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    private double _maxSize;

    /// <summary>Promjer luka ≤ [mm]; <c>NaN</c> = uvjet se ne primjenjuje.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    private double _maxArcDiameter;

    /// <summary>Kut ≤ [°]; <c>NaN</c> = uvjet se ne primjenjuje.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    private double _maxCornerAngleDeg;

    /// <summary>Brzina rezanja u POSTOTKU nominalnog feeda (model čuva 0..1).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    private double _feedPercent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    private double _distanceBeforeMm;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    private double _distanceAfterMm;

    /// <summary>Valjanost = JEDINI Core validator nad rezultatom <see cref="ToConditionRuleDef"/>.</summary>
    public bool IsValid => ConditionRuleDefValidator.Validate(ToConditionRuleDef()).IsValid;

    /// <summary>Prva validacijska poruka (za UI) ili prazno ako je valjano.</summary>
    public string ValidationMessage => ConditionRuleDefValidator.Validate(ToConditionRuleDef()).FirstMessage;

    /// <summary>Gradi <see cref="ConditionRuleDef"/> iz uređenih polja: NaN→null (WHEN), NaN→0 (distance),
    /// % → FeedFactor. Preko <c>with</c> nad izvornikom (bez gubitka eventualnih budućih neizloženih polja).</summary>
    public ConditionRuleDef ToConditionRuleDef() => _source with
    {
        Kind = Kind,
        Shape = Shape,
        MinSize = NullIfNaN(MinSize),
        MaxSize = NullIfNaN(MaxSize),
        MaxArcDiameter = NullIfNaN(MaxArcDiameter),
        MaxCornerAngleDeg = NullIfNaN(MaxCornerAngleDeg),
        FeedFactor = double.IsNaN(FeedPercent) ? 0.0 : FeedPercent / 100.0, // prazna brzina → 0 → nevaljano (validator gejta)
        DistanceBeforeMm = ZeroIfNaN(DistanceBeforeMm),
        DistanceAfterMm = ZeroIfNaN(DistanceAfterMm),
        Name = string.IsNullOrWhiteSpace(Name) ? null : Name,
    };

    private static double? NullIfNaN(double value) => double.IsNaN(value) ? null : value;

    private static double ZeroIfNaN(double value) => double.IsNaN(value) ? 0.0 : value;
}
