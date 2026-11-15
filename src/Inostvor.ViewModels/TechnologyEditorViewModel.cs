using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;

namespace Inostvor.ViewModels;

/// <summary>
/// Editabilni omotač jedne tehnologije. <see cref="TechnologyEntry"/> je immutable
/// record (init-only), pa forma uređuje ova promjenjiva polja i na spremanje gradi
/// novi record (<see cref="ToEntry"/>) čuvajući IDENTITET (Id) te polja koja editor
/// ne izlaže (tolerancije, RapidRate, Extra, CutOrderStrategyId…). Sva se logika
/// nalazi ovdje (testabilno); XAML samo veže na svojstva.
/// </summary>
public sealed partial class TechnologyEditorViewModel : ObservableObject
{
    private readonly TechnologyEntry _original;
    private IReadOnlyList<PathRuleSetEntry> _library;

    public TechnologyEditorViewModel(TechnologyEntry entry)
        : this(entry, [])
    {
    }

    /// <summary>
    /// A-8.3.6a: <paramref name="library"/> je SNIMAK biblioteke path-pravila u trenutku otvaranja editora — služi
    /// ISKLJUČIVO za utvrđivanje statusa snimke (<see cref="SnapshotStatus"/>). Ne stvara živu vezu: snapshot u
    /// tehnologiji ostaje netaknut bez obzira na to što je u biblioteci (ADR-031).
    /// </summary>
    public TechnologyEditorViewModel(TechnologyEntry entry, IReadOnlyList<PathRuleSetEntry> library)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(library);
        _original = entry;
        _library = library;
        var s = entry.Settings;

        _name = entry.Name;
        _material = entry.Material;
        _thicknessMm = entry.ThicknessMm;
        _gas = entry.Gas;
        _amperage = entry.Amperage;
        _defaultMachineProfileId = entry.DefaultMachineProfileId;
        _defaultPostProcessorId = entry.DefaultPostProcessorId;
        _edgeMarginMm = entry.EdgeMarginMm ?? double.NaN;
        _partSpacingMm = entry.PartSpacingMm ?? double.NaN;
        _densityKgPerM3 = entry.DensityKgPerM3 ?? double.NaN;
        _remnantModeIndex = entry.DefaultRemnantMode is { } rm && rm != RemnantMode.Manual ? (int)rm + 1 : 0;
        _remnantOffsetMm = entry.RemnantOffsetMm ?? double.NaN;
        _remnantMinWidthMm = entry.RemnantMinWidthMm ?? double.NaN;
        _remnantMinStripXMm = entry.RemnantMinStripXMm ?? double.NaN;
        _remnantMinStripYMm = entry.RemnantMinStripYMm ?? double.NaN;
        _remnantCornerRadiusMm = entry.RemnantCornerRadiusMm ?? double.NaN;
        _remnantCutInGCode = entry.RemnantCutInGCode ?? true;

        _process = s.Process;
        _kerfWidth = s.KerfWidth;
        _feedRate = s.FeedRate;
        _pierceTime = s.PierceTime;
        _pierceHeight = s.PierceHeight;
        _cutHeight = s.CutHeight;
        _thcEnabled = s.ThcEnabled;
        _leadInStyle = s.LeadInStyle;
        _leadInLength = s.LeadInLength;
        _leadOutStyle = s.LeadOutStyle;
        _leadOutLength = s.LeadOutLength;
        _overcutLength = s.OvercutLength;
        _pathRules = s.PathRules; // ADR-045 A-8.3.5: snapshot pravila je dio KONFIGURACIJE tehnologije — mora biti vidljiv
    }

    /// <summary>Stabilan identitet uređivane tehnologije (ADR-006) — preživljava spremanje.</summary>
    public Guid Id => _original.Id;

    /// <summary>Opcije za odabir procesa (ComboBox).</summary>
    public IReadOnlyList<CutProcess> ProcessOptions { get; } = Enum.GetValues<CutProcess>();

    /// <summary>Opcije za odabir stila leada (ulaz/izlaz).</summary>
    public IReadOnlyList<LeadStyle> LeadStyleOptions { get; } = Enum.GetValues<LeadStyle>();

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private string _material;

    [ObservableProperty]
    private double _thicknessMm;

    [ObservableProperty]
    private string _gas;

    [ObservableProperty]
    private double _amperage;

    [ObservableProperty]
    private Guid? _defaultMachineProfileId;

    [ObservableProperty]
    private string? _defaultPostProcessorId;

    /// <summary>
    /// N6.0 (D2): zadana margina od ruba za NOVE limove ovog materijala i debljine. <c>NaN</c> = prazno polje =
    /// nije zadano (<c>null</c> u zapisu) → novi lim uzima profil posla. Nije u <c>TechnologySettings</c>, pa ne
    /// ulazi u otisak dijela.
    /// </summary>
    [ObservableProperty]
    private double _edgeMarginMm;

    /// <summary>N6.0 (D2): zadani razmak komada za nove limove; <c>NaN</c> = nije zadano.</summary>
    [ObservableProperty]
    private double _partSpacingMm;

    /// <summary>Gustoća materijala [kg/m³] za izračun masa; <c>NaN</c> = nije zadano (mase se ne računaju).</summary>
    [ObservableProperty]
    private double _densityKgPerM3;

    /// <summary>
    /// Zadani ostatak za nove limove: 0 = nije zadano, n &gt; 0 = <see cref="RemnantMode"/> (n − 1), redom None…TwoRightFull
    /// (slobodna linija se ne zadaje u tehnologiji).
    /// </summary>
    [ObservableProperty]
    private int _remnantModeIndex;

    /// <summary>Zadani razmak linije ostatka od komada [mm]; <c>NaN</c> = nije zadano.</summary>
    [ObservableProperty]
    private double _remnantOffsetMm;

    /// <summary>Zadana najmanja širina korisnog ostatka [mm]; <c>NaN</c> = nije zadano.</summary>
    [ObservableProperty]
    private double _remnantMinWidthMm;

    /// <summary>Zadana najmanja širina trake ostatka X [mm]; <c>NaN</c> = nije zadano.</summary>
    [ObservableProperty]
    private double _remnantMinStripXMm;

    /// <summary>Zadana najmanja visina trake ostatka Y [mm]; <c>NaN</c> = nije zadano.</summary>
    [ObservableProperty]
    private double _remnantMinStripYMm;

    /// <summary>Zadani radijus zaobljenja kuta ostatka [mm]; <c>NaN</c> = nije zadano.</summary>
    [ObservableProperty]
    private double _remnantCornerRadiusMm;

    /// <summary>Ulazi li rez ostatka u G-code po zadanom (vrijedi kad je scenarij ostatka zadan).</summary>
    [ObservableProperty]
    private bool _remnantCutInGCode;

    [ObservableProperty]
    private CutProcess _process;

    [ObservableProperty]
    private double _kerfWidth;

    [ObservableProperty]
    private double _feedRate;

    /// <summary>Pierce delay / dwell (G04). [s]</summary>
    [ObservableProperty]
    private double _pierceTime;

    [ObservableProperty]
    private double _pierceHeight;

    [ObservableProperty]
    private double _cutHeight;

    [ObservableProperty]
    private bool _thcEnabled;

    [ObservableProperty]
    private LeadStyle _leadInStyle;

    [ObservableProperty]
    private double _leadInLength;

    [ObservableProperty]
    private LeadStyle _leadOutStyle;

    [ObservableProperty]
    private double _leadOutLength;

    [ObservableProperty]
    private double _overcutLength;

    /// <summary>
    /// ADR-045 A-8.3.5: SNAPSHOT path-pravila ove tehnologije (ADR-031 — kopija, ne živa referenca). Ovdje se
    /// pravila SAMO prikazuju i mogu ukloniti; uređuju se u Biblioteci Path Rules pa ponovno primijene, da ne
    /// postoje dva editora iste semantike.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPathRules))]
    [NotifyPropertyChangedFor(nameof(PathRuleSetName))]
    [NotifyPropertyChangedFor(nameof(PathRuleSummaries))]
    [NotifyPropertyChangedFor(nameof(SnapshotStatus))]
    [NotifyPropertyChangedFor(nameof(SnapshotStatusText))]
    [NotifyPropertyChangedFor(nameof(IsSnapshotDiverged))]
    private PathRuleSet _pathRules;

    /// <summary>Nosi li ova tehnologija ijedno path-pravilo (utječe na G-kod i fingerprint).</summary>
    public bool HasPathRules => !PathRules.IsEmpty;

    /// <summary>
    /// A-8.3.6a: odnos SNIMKE u ovoj tehnologiji prema izvornom rulesetu u biblioteci. Logika je u Coreu
    /// (<see cref="PathRuleSetApplication.CompareSnapshot"/>) — VM je NE duplicira, samo je izlaže.
    /// </summary>
    public PathRuleSnapshotStatus SnapshotStatus
        => PathRuleSetApplication.CompareSnapshot(PathRules, FindLibrarySource());

    /// <summary>
    /// A-8.3.6a-dorada: osvježi snimak biblioteke i preračunaj status. Biblioteka se mijenja DOK je editor
    /// tehnologije otvoren (drugi panel), pa bi status inače ostao zamrznut na stanju iz trenutka otvaranja —
    /// upravo ono zbog čega divergencija nije bila vidljiva bez zatvaranja i ponovnog otvaranja editora.
    /// </summary>
    public void UpdatePathRuleLibrary(IReadOnlyList<PathRuleSetEntry> library)
    {
        ArgumentNullException.ThrowIfNull(library);
        _library = library;

        OnPropertyChanged(nameof(SnapshotStatus));
        OnPropertyChanged(nameof(SnapshotStatusText));
        OnPropertyChanged(nameof(IsSnapshotDiverged));
    }

    /// <summary>Traži izvorni ruleset po provenance Id-u snimke; <c>null</c> = nedokaziva provenance.</summary>
    private PathRuleSetEntry? FindLibrarySource()
        => Guid.TryParse(PathRules.Id, out var id) ? _library.FirstOrDefault(e => e.Id == id) : null;

    /// <summary>
    /// Odstupa li snimka od biblioteke. <see cref="PathRuleSnapshotStatus.SourceMissing"/> je NAMJERNO uključen —
    /// nedokaziva provenance nikad se ne smije prikazati kao „sve u redu".
    /// </summary>
    public bool IsSnapshotDiverged
        => SnapshotStatus is PathRuleSnapshotStatus.LibraryChanged or PathRuleSnapshotStatus.SourceMissing;

    /// <summary>Hrvatski opis statusa snimke (jedini dom tog teksta).</summary>
    public string SnapshotStatusText => SnapshotStatus switch
    {
        PathRuleSnapshotStatus.NoRules
            => "Nema pravila. Primijeni ih iz Biblioteke Path Rules.",
        PathRuleSnapshotStatus.InSync
            => "✓ Snimka odgovara rulesetu u biblioteci.",
        PathRuleSnapshotStatus.LibraryChanged
            => "⚠ Ruleset u biblioteci je izmijenjen nakon primjene. Ova tehnologija i dalje koristi STARU snimku — "
               + "primijeni ruleset ponovno ako želiš novu verziju.",
        PathRuleSnapshotStatus.SourceMissing
            => "⚠ Izvorni ruleset nije pronađen u biblioteci (obrisan je ili snimka nema podatak o izvoru). "
               + "Pravila i dalje vrijede, ali se ne mogu usporediti s bibliotekom.",
        _ => string.Empty,
    };

    /// <summary>Naziv primijenjenog ruleseta (provenance) ili zamjenski tekst ako naziv nije spremljen.</summary>
    public string PathRuleSetName => string.IsNullOrWhiteSpace(PathRules.Name) ? "(bez naziva)" : PathRules.Name;

    /// <summary>Ljudski opis svakog pravila („KADA … → TADA …") za read-only prikaz u editoru tehnologije.</summary>
    public IReadOnlyList<string> PathRuleSummaries => [.. PathRules.Rules.Select(ConditionRuleText.Describe)];

    /// <summary>Ukloni snapshot pravila iz OVE tehnologije. Primjenjuje se tek na Spremi (kao i ostala polja).</summary>
    [RelayCommand]
    private void RemovePathRules() => PathRules = PathRuleSet.Empty;

    /// <summary>
    /// Nalaz 3.1: smije li se ovo stanje forme uopće spremiti. Logika je u Coreu
    /// (<see cref="TechnologyEntryValidator"/>) — VM je NE duplicira, samo je izlaže.
    /// </summary>
    public bool IsValid => TechnologyEntryValidator.Validate(ToEntry()).IsValid;

    /// <summary>Prva greška (razlog zašto je Spremi blokiran) ili prazan string ako je sve u redu.</summary>
    public string ValidationMessage => TechnologyEntryValidator.Validate(ToEntry()).FirstMessage;

    /// <summary>
    /// Valjanost ovisi o SVIM poljima forme, pa se preračunava na svaku promjenu — namjerno bez popisa
    /// <c>[NotifyPropertyChangedFor]</c> atributa, jer bi se novo polje lako zaboravilo dodati i NaN bi se opet
    /// provukao. Ista tehnika prekida rekurzije kao u <see cref="ConditionRuleEditorViewModel"/>.
    /// </summary>
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        if (e.PropertyName is nameof(IsValid) or nameof(ValidationMessage))
        {
            return; // prekid rekurzije
        }

        OnPropertyChanged(nameof(IsValid));
        OnPropertyChanged(nameof(ValidationMessage));
    }

    /// <summary>
    /// Gradi novi <see cref="TechnologyEntry"/> iz uređenih polja. Polja koja editor
    /// NE izlaže prenose se nepromijenjena iz izvornika (with-izraz), pa se ništa ne gubi.
    /// <see cref="PathRules"/> se piše EKSPLICITNO (A-8.3.5) — ne oslanjamo se na to da ih <c>with</c> slučajno očuva.
    /// </summary>
    public TechnologyEntry ToEntry() => _original with
    {
        Name = Name,
        Material = Material,
        ThicknessMm = ThicknessMm,
        Gas = Gas,
        Amperage = Amperage,
        DefaultMachineProfileId = DefaultMachineProfileId,
        DefaultPostProcessorId = DefaultPostProcessorId,
        EdgeMarginMm = double.IsNaN(EdgeMarginMm) ? null : EdgeMarginMm,
        PartSpacingMm = double.IsNaN(PartSpacingMm) ? null : PartSpacingMm,
        DensityKgPerM3 = double.IsNaN(DensityKgPerM3) ? null : DensityKgPerM3,
        DefaultRemnantMode = RemnantModeIndex > 0 ? (RemnantMode)(RemnantModeIndex - 1) : null,
        RemnantOffsetMm = double.IsNaN(RemnantOffsetMm) ? null : RemnantOffsetMm,
        RemnantMinWidthMm = double.IsNaN(RemnantMinWidthMm) ? null : RemnantMinWidthMm,
        RemnantMinStripXMm = double.IsNaN(RemnantMinStripXMm) ? null : RemnantMinStripXMm,
        RemnantMinStripYMm = double.IsNaN(RemnantMinStripYMm) ? null : RemnantMinStripYMm,
        RemnantCornerRadiusMm = double.IsNaN(RemnantCornerRadiusMm) ? null : RemnantCornerRadiusMm,
        RemnantCutInGCode = RemnantModeIndex > 0 ? RemnantCutInGCode : null,
        Settings = _original.Settings with
        {
            Process = Process,
            KerfWidth = KerfWidth,
            FeedRate = FeedRate,
            PierceTime = PierceTime,
            PierceHeight = PierceHeight,
            CutHeight = CutHeight,
            ThcEnabled = ThcEnabled,
            LeadInStyle = LeadInStyle,
            LeadInLength = LeadInLength,
            LeadOutStyle = LeadOutStyle,
            LeadOutLength = LeadOutLength,
            OvercutLength = OvercutLength,
            PathRules = PathRules,
        },
    };
}
