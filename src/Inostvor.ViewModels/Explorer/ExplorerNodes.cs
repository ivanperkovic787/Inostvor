using System.ComponentModel;
using System.Globalization;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;

namespace Inostvor.ViewModels.Explorer;

/// <summary>Naslovljeni kontejner (Projekt, Pozicije, Limovi, Tehnologije, Profili strojeva).</summary>
internal sealed class SectionNode : ExplorerNode
{
    public SectionNode(string title, string glyph, IReadOnlyList<ExplorerCommand>? commands = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(glyph);
        Title = title;
        Glyph = glyph;
        Commands = commands ?? [];
    }

    public override string Title { get; }

    public override string Glyph { get; }

    public override IReadOnlyList<ExplorerCommand> Commands { get; }
}

/// <summary>
/// Čvor jednog dijela: naslov = naziv dijela, ikona = živi status (Ready/Warning/Error) iz
/// backenda. Properties = <see cref="PartItemViewModel"/> (isti VM koji desni panel prikazuje).
/// Prati promjene dijela i osvježava naslov/ikonu u stablu.
/// </summary>
internal sealed class PartNode : ExplorerNode
{
    private readonly PartItemViewModel _part;
    private readonly IReadOnlyList<ExplorerCommand> _commands;

    public PartNode(PartItemViewModel part, IReadOnlyList<ExplorerCommand> commands)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(commands);
        _part = part;
        _commands = commands;
        _part.PropertyChanged += OnPartChanged;
    }

    public override string Title => _part.Name;

    public override string Glyph => _part.Stage switch
    {
        PartStage.Error => "",
        PartStage.ToolpathReady => _part.Status == PartStatus.Warning ? "" : "",
        _ => "", // Draft/GeometryReady/AwaitingToolpath — nema putanje = još nije spremno za rez
    };

    /// <summary>Vizualni badge statusa (ADR-022) — izveden iz istog VM-a kao Properties i galerija.</summary>
    public override PartBadge? Badge => _part.Badge;

    /// <summary>Samo dijelovi imaju kvačicu za višestruki odabir (ne tehnologije/limovi/sekcije).</summary>
    public override bool IsCheckable => true;

    public override object? Properties => _part;

    public override object? Payload => _part.Part;

    public override IReadOnlyList<ExplorerCommand> Commands => _commands;

    private void OnPartChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Status/naziv se mijenjaju kroz izvedene property-je → osvježi prikaz u stablu.
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Glyph));
        OnPropertyChanged(nameof(Badge));
    }
}

/// <summary>Čvor jednog lima (zaliha). Properties = <see cref="SheetStock"/> (za sada čitanje).</summary>
internal sealed class SheetNode : ExplorerNode
{
    private readonly SheetStock _sheet;

    public SheetNode(SheetStock sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        _sheet = sheet;
    }

    public override string Title
    {
        get
        {
            var material = string.IsNullOrWhiteSpace(_sheet.Material) ? "Lim" : _sheet.Material;
            return FormattableString.Invariant(
                $"{material} {_sheet.Width:0}×{_sheet.Height:0} ({_sheet.ThicknessMm:0.#} mm)");
        }
    }

    public override string Glyph => "";

    public override object? Properties => _sheet;

    public override object? Payload => _sheet;
}

/// <summary>Čvor jedne tehnologije iz biblioteke. Properties = <see cref="TechnologyEntry"/>.</summary>
internal sealed class TechnologyNode : ExplorerNode
{
    private readonly TechnologyEntry _entry;

    public TechnologyNode(TechnologyEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        _entry = entry;
    }

    public override string Title => _entry.Name;

    public override string Glyph => "";

    public override object? Properties => _entry;

    public override object? Payload => _entry;
}

/// <summary>Čvor jednog profila stroja. Properties = <see cref="MachineProfile"/>.</summary>
internal sealed class MachineProfileNode : ExplorerNode
{
    private readonly MachineProfile _profile;

    public MachineProfileNode(MachineProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        _profile = profile;
    }

    public override string Title => _profile.Name;

    public override string Glyph => "";

    public override object? Properties => _profile;

    public override object? Payload => _profile;
}

/// <summary>
/// Čvor Manufacturing Reporta: Properties = živi <see cref="ManufacturingReport"/> iz
/// <see cref="JobViewModel"/>. Prati promjenu izvještaja i osvježava panel.
/// </summary>
internal sealed class ReportNode : ExplorerNode
{
    private readonly JobViewModel _job;

    public ReportNode(JobViewModel job)
    {
        ArgumentNullException.ThrowIfNull(job);
        _job = job;
        _job.PropertyChanged += OnJobChanged;
    }

    public override string Title => "Manufacturing Report";

    public override string Glyph => "";

    public override object? Properties => _job.Report;

    private void OnJobChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(JobViewModel.Report) or null)
        {
            OnPropertyChanged(nameof(Properties));
        }
    }
}
