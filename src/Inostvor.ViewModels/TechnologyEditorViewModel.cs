using CommunityToolkit.Mvvm.ComponentModel;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Toolpath;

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

    public TechnologyEditorViewModel(TechnologyEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        _original = entry;
        var s = entry.Settings;

        _name = entry.Name;
        _material = entry.Material;
        _thicknessMm = entry.ThicknessMm;
        _gas = entry.Gas;
        _amperage = entry.Amperage;
        _defaultMachineProfileId = entry.DefaultMachineProfileId;
        _defaultPostProcessorId = entry.DefaultPostProcessorId;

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
    /// Gradi novi <see cref="TechnologyEntry"/> iz uređenih polja. Polja koja editor
    /// NE izlaže prenose se nepromijenjena iz izvornika (with-izraz), pa se ništa ne gubi.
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
        },
    };
}
