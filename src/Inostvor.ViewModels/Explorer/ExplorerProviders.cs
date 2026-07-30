using Inostvor.Core.Abstractions;

namespace Inostvor.ViewModels.Explorer;

/// <summary>
/// Doprinos čvorova stablu (ADR-013 rev.2) — OTVOREN SKUP (isti obrazac kao IReportContributor /
/// IPostProcessorPlugin). Provider ovisnosti dobiva preko DI (SVOJ modul), NIKAD preko konteksta
/// koji imenuje tuđi ViewModel; <see cref="Order"/> daje deterministički redoslijed sekcija.
/// </summary>
internal interface IExplorerNodeProvider
{
    int Order { get; }

    IReadOnlyList<IExplorerNode> CreateNodes();
}

/// <summary>
/// Sekcije „Dijelovi" i „Limovi" iz vlastitog modula (<see cref="JobViewModel"/>). Komande čvorova
/// (ADR-013 rev.2 §11.5) idu kroz SERVISNI SEAM: „Dodaj DXF" preko <see cref="IFilePickerService"/>,
/// „Obriši" uz potvrdu preko <see cref="IMessageService"/>; sve mutira posao (facade), ne servise.
/// </summary>
internal sealed class JobExplorerProvider : IExplorerNodeProvider
{
    private static readonly string[] DxfExtensions = [".dxf"];

    private readonly JobViewModel _job;
    private readonly IFilePickerService _picker;
    private readonly IMessageService _messages;

    public JobExplorerProvider(JobViewModel job, IFilePickerService picker, IMessageService messages)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(picker);
        ArgumentNullException.ThrowIfNull(messages);
        _job = job;
        _picker = picker;
        _messages = messages;
    }

    public int Order => 10;

    public IReadOnlyList<IExplorerNode> CreateNodes()
    {
        var partCommands = new List<ExplorerCommand>
        {
            new("Dodaj DXF", "", AddDxfAsync),
        };
        foreach (var template in _job.ShapeTemplates)
        {
            var id = template.Id;
            partCommands.Add(new ExplorerCommand(
                FormattableString.Invariant($"Dodaj: {template.DisplayName}"),
                "",
                () => _job.AddShapePart(id)));
        }

        var parts = new SectionNode("Dijelovi", "", partCommands);
        SyncParts(parts);
        _job.Parts.CollectionChanged += (_, _) => SyncParts(parts);

        var sheets = new SectionNode("Limovi", "");
        SyncSheets(sheets);
        _job.Sheets.CollectionChanged += (_, _) => SyncSheets(sheets);

        return [parts, sheets];
    }

    private void SyncParts(SectionNode section)
    {
        section.Children.Clear();
        foreach (var part in _job.Parts)
        {
            section.Children.Add(new PartNode(part, [DeleteCommand(part)]));
        }
    }

    private void SyncSheets(SectionNode section)
    {
        section.Children.Clear();
        foreach (var sheet in _job.Sheets)
        {
            section.Children.Add(new SheetNode(sheet));
        }
    }

    private ExplorerCommand DeleteCommand(PartItemViewModel part)
    {
        Func<Task> confirm = () => ConfirmDeleteAsync(part);
        return new ExplorerCommand("Obriši", "", confirm);
    }

    private async Task AddDxfAsync()
    {
        var path = await _picker.PickOpenFileAsync(DxfExtensions).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(path))
        {
            _job.AddDxfPart(path);
        }
    }

    private async Task ConfirmDeleteAsync(PartItemViewModel part)
    {
        var ok = await _messages.ConfirmAsync(
            "Brisanje dijela",
            FormattableString.Invariant($"Obrisati dio \"{part.Name}\"?")).ConfigureAwait(true);
        if (ok)
        {
            _job.RemovePart(part);
        }
    }
}

/// <summary>Sekcije „Tehnologije" i „Profili strojeva" iz biblioteka (SQLite), injektiranih preko DI.</summary>
internal sealed class LibraryExplorerProvider : IExplorerNodeProvider
{
    private readonly ITechnologyRepository _technologies;
    private readonly IMachineProfileRepository _machines;

    public LibraryExplorerProvider(ITechnologyRepository technologies, IMachineProfileRepository machines)
    {
        ArgumentNullException.ThrowIfNull(technologies);
        ArgumentNullException.ThrowIfNull(machines);
        _technologies = technologies;
        _machines = machines;
    }

    public int Order => 20;

    public IReadOnlyList<IExplorerNode> CreateNodes()
    {
        var technologies = new SectionNode("Tehnologije", "");
        foreach (var entry in _technologies.GetAll())
        {
            technologies.Children.Add(new TechnologyNode(entry));
        }

        var machines = new SectionNode("Profili strojeva", "");
        foreach (var profile in _machines.GetAll())
        {
            machines.Children.Add(new MachineProfileNode(profile));
        }

        return [technologies, machines];
    }
}

/// <summary>Čvor „Manufacturing Report" (opseg Job) iz vlastitog modula.</summary>
internal sealed class ReportExplorerProvider : IExplorerNodeProvider
{
    private readonly JobViewModel _job;

    public ReportExplorerProvider(JobViewModel job)
    {
        ArgumentNullException.ThrowIfNull(job);
        _job = job;
    }

    public int Order => 30;

    public IReadOnlyList<IExplorerNode> CreateNodes() => [new ReportNode(_job)];
}
