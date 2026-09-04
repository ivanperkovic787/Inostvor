using System.ComponentModel;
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

    // Dijeljene (nepromjenjive) liste opcija; izložene INSTANCNO jer klasični {Binding} u DataTemplate-u ne
    // razrješava statične članove.
    // A-8.3.6c: ContourKind.Unclassified NIJE u ponudi — ToolpathGenerator takvu konturu preskače prije evaluacije
    // pravila (`if (contour.Kind == ContourKind.Unclassified) continue;`), pa bi pravilo s njom bilo tiho mrtvo.
    private static readonly IReadOnlyList<ContourKindOption> SharedKindOptions =
    [
        new("Bilo koja", null, RuleGlyph.None, "Uvjet se ne primjenjuje na vrstu konture."),
        new("Otvorena putanja", ContourKind.Open, RuleGlyph.OpenPath, "Putanja koja nije zatvorena (npr. gravura ili rez do ruba)."),
        new("Vanjska kontura", ContourKind.Outer, RuleGlyph.Outer, "Vanjski obris dijela."),
        new("Rupa", ContourKind.Hole, RuleGlyph.Hole, "Zatvorena kontura unutar dijela."),
    ];

    // A-8.3.6c: ContourShape.Unknown NIJE u ponudi — ContourClass.DetectShape vraća isključivo Open/Polygonal/Circular.
    //
    // A-8.3.10: ni ContourShape.Open NIJE u ponudi. DetectShape za otvorenu konturu izlazi ODMAH s Open, prije
    // ikakve analize geometrije, a Outer/Hole su uvijek zatvoreni — pa je „Oblik = Otvoreni" u praksi isti skup
    // kontura kao „Vrsta = Otvorena putanja". Redundantan izbor koji je samo omogućavao nemoguće kombinacije.
    //
    // PODJELA ODGOVORNOSTI (zaključano): Vrsta = topologija (otvoreno/vanjsko/rupa), Oblik = geometrija ZATVORENE
    // konture. Razvrstavanje otvorenih putanja po geometriji (luk vs. ravno) je zaseban budući inkrement — mijenja
    // skup pogođenih kontura, dakle i G-kod, pa traži vlastiti ADR i PipelineVersion bump.
    private static readonly IReadOnlyList<ContourShapeOption> SharedShapeOptions =
    [
        new("Bilo koji", null, RuleGlyph.None, "Uvjet se ne primjenjuje na oblik konture."),
        new("Kružni", ContourShape.Circular, RuleGlyph.Circular, "Zatvorena kontura koja je kružnica."),
        new("Poligonalni", ContourShape.Polygonal, RuleGlyph.Polygonal, "Zatvorena kontura od ravnih stranica."),
    ];

    /// <summary>A-8.3.4: opcije uvjeta „Vrsta" — prva je „Bilo koja" (null = uvjet se ne primjenjuje), zatim SVE
    /// vrijednosti enuma (bez skrivenog filtriranja u UI-ju). Redoslijed je deterministički.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance", "CA1822:Mark members as static",
        Justification = "Klasični {Binding} u DataTemplate-u razrješava SAMO instancne članove; static bi razbio ComboBox.ItemsSource.")]
    public IReadOnlyList<ContourKindOption> KindOptions => SharedKindOptions;

    /// <summary>A-8.3.4: opcije uvjeta „Oblik" — prva je „Bilo koji" (null), zatim SVE vrijednosti enuma.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance", "CA1822:Mark members as static",
        Justification = "Klasični {Binding} u DataTemplate-u razrješava SAMO instancne članove; static bi razbio ComboBox.ItemsSource.")]
    public IReadOnlyList<ContourShapeOption> ShapeOptions => SharedShapeOptions;

    /// <summary>Opcionalan naziv pravila (provenance/legenda). Prazno je dozvoljeno.</summary>
    [ObservableProperty]
    private string? _name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    [NotifyPropertyChangedFor(nameof(SelectedKindOption))]
    private ContourKind? _kind;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    [NotifyPropertyChangedFor(nameof(SelectedShapeOption))]
    private ContourShape? _shape;

    /// <summary>
    /// Trenutno odabrana opcija „Vrsta" (za ComboBox.SelectedItem, OneWay).
    /// A-8.3.6c: <c>FirstOrDefault</c>, NE <c>First</c> — pravilo spremljeno prije uklanjanja mrtvih opcija može
    /// nositi vrijednost koje više nema u ponudi; <c>First</c> bi tada bacio iznimku pri otvaranju ruleseta.
    /// Prikaz pada natrag na „Bilo koja", ali se MODEL ne mijenja tiho (vrijednost ostaje u <see cref="ToConditionRuleDef"/>).
    /// </summary>
    public ContourKindOption SelectedKindOption
        => KindOptions.FirstOrDefault(o => o.Value == Kind) ?? KindOptions[0];

    /// <summary>Trenutno odabrana opcija „Oblik" (za ComboBox.SelectedItem, OneWay). Isti fallback kao za Vrstu.</summary>
    public ContourShapeOption SelectedShapeOption
        => ShapeOptions.FirstOrDefault(o => o.Value == Shape) ?? ShapeOptions[0];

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

    /// <summary>
    /// A-8.3.6b: ikona trake sažetka — IZVEDENA iz trenutne definicije, ne pohranjena. Zato pravilo nastalo iz
    /// preseta i ručno složeno pravilo s istim uvjetima izgledaju identično.
    /// </summary>
    public RuleGlyph Glyph => RuleGlyphs.For(ToConditionRuleDef());

    /// <summary>A-8.3.6b: čitljiv opis pravila („KADA rupa, kružni oblik, maks ≤ 15 mm → TADA 60 %").
    /// Delegira <see cref="ConditionRuleText"/> — jedini dom tog teksta, bez duplikata u XAML-u.</summary>
    public string SummaryText => ConditionRuleText.Describe(ToConditionRuleDef());

    /// <summary>Valjanost = JEDINI Core validator nad rezultatom <see cref="ToConditionRuleDef"/>.</summary>
    public bool IsValid => ConditionRuleDefValidator.Validate(ToConditionRuleDef()).IsValid;

    /// <summary>
    /// Traka sažetka ovisi o SVAKOM polju pravila, pa se osvježava na bilo koju promjenu umjesto da se nabraja
    /// deset <c>NotifyPropertyChangedFor</c> atributa (koje bi budući autor lako zaboravio dopuniti).
    /// </summary>
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        if (e.PropertyName is nameof(Glyph) or nameof(SummaryText))
        {
            return; // prekid rekurzije
        }

        OnPropertyChanged(nameof(Glyph));
        OnPropertyChanged(nameof(SummaryText));
    }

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
