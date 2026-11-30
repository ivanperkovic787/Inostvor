using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;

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
/// Sekcije „Pozicije" i „Limovi" iz vlastitog modula (<see cref="JobViewModel"/>). Komande čvorova
/// (ADR-013 rev.2 §11.5) idu kroz SERVISNI SEAM: „Dodaj crtež (DXF/DWG)" preko <see cref="IFilePickerService"/>,
/// „Obriši" uz potvrdu preko <see cref="IMessageService"/>; sve mutira posao (facade), ne servise.
/// </summary>
internal sealed class JobExplorerProvider : IExplorerNodeProvider
{
    private readonly IReadOnlyList<string> _drawingExtensions;
    private readonly IDxfImporter? _importer;
    private readonly IImportStatusSink? _status;
    private readonly JobViewModel _job;
    private readonly IFilePickerService _picker;
    private readonly IMessageService _messages;
    private readonly ISelectionService _selection;
    private readonly IShapeCatalogPicker _shapeCatalog;
    private readonly IImportClassificationDialog? _importDialog;

    public JobExplorerProvider(
        JobViewModel job, IFilePickerService picker, IMessageService messages,
        ISelectionService selection, IShapeCatalogPicker shapeCatalog, IDxfImporter? importer = null,
        IImportStatusSink? status = null, IImportClassificationDialog? importDialog = null)
    {
        _importDialog = importDialog; // svaka nova pozicija pita stroj/materijal/debljinu/količinu
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(picker);
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(shapeCatalog);
        _job = job;
        _picker = picker;
        _messages = messages;
        _selection = selection;
        _shapeCatalog = shapeCatalog;

        // R3-E (R3-D20): ekstenzije iz usmjerivača uvoza (.dxf, .dwg); bez njega (testovi) samo .dxf kao prije.
        _drawingExtensions = ImportFormats.Extensions(importer);
        _importer = importer;
        _status = status;
    }

    public int Order => 10;

    public IReadOnlyList<IExplorerNode> CreateNodes()
    {
        var partCommands = new List<ExplorerCommand>
        {
            new(ImportFormats.AddDrawingLabel, "", AddDxfAsync),
        };
        partCommands.Add(new ExplorerCommand("Dodaj oblik", "", AddShapeFromCatalogAsync));

        var parts = new SectionNode("Pozicije", "", partCommands) { IsExpanded = true };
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

    /// <summary>Naslov komande brisanja dijela — po njemu tipka Delete nalazi ISTU komandu (bez drugog puta brisanja).</summary>
    internal const string DeleteTitle = "Obriši";

    private ExplorerCommand DeleteCommand(PartItemViewModel part)
    {
        Func<Task> confirm = () => ConfirmDeleteAsync(part);
        return new ExplorerCommand(DeleteTitle, "", confirm);
    }

    private void AddShape(string templateId)
    {
        var item = _job.AddShapePart(templateId);
        _selection.SelectItem(item.Part); // prikaži novi dio na canvasu (ADR-015)
    }

    private async Task AddShapeFromCatalogAsync()
    {
        // Novi katalog predložaka: odabir oblika + mjere (shema s kotama), ili crtež iz „Mojih predložaka".
        var pick = await _shapeCatalog.PickAsync().ConfigureAwait(true);
        if (pick is null || (string.IsNullOrWhiteSpace(pick.TemplateId) && string.IsNullOrWhiteSpace(pick.DrawingPath)))
        {
            return;
        }

        // Nova pozicija iz kataloga pita klasifikaciju (kao i uvoz crteža); odustanak = pozicija se ne dodaje.
        ImportClassification? classification = null;
        if (_importDialog is not null)
        {
            classification = await _importDialog.AskAsync().ConfigureAwait(true);
            if (classification is null)
            {
                return;
            }
        }

        var item = !string.IsNullOrWhiteSpace(pick.DrawingPath)
            ? _job.AddDxfPart(pick.DrawingPath, pick.Name)
            : pick.Values is { } values
                ? _job.AddShapePart(pick.TemplateId!, values, pick.Name)
                : _job.AddShapePart(pick.TemplateId!);
        if (classification is not null)
        {
            _job.ClassifyImportedParts([item], classification);
        }

        _selection.SelectItem(item.Part); // prikaži novi dio na canvasu (ADR-015)
    }

    private async Task AddDxfAsync()
    {
        // Višestruki odabir: svih N DXF-ova uđe odjednom (bulk, jedan reprocess); prikaži zadnji.
        var paths = await _picker.PickOpenFilesAsync(_drawingExtensions).ConfigureAwait(true);
        if (paths.Count == 0)
        {
            return;
        }

        // R3-E2b (R3-D21): isti statusni sažetak preskočenih entiteta kao uvoz kroz alatnu traku (koja također uvozi
        // prije dodavanja). Uvoz izvan UI dretve; razlozi su i u logu (usmjerivač).
        if (_importer is not null && _status is not null)
        {
            var importer = _importer;
            var imports = await Task.Run(() => paths.Select(p => new ImportedDrawing(p, importer.Import(p))).ToList()).ConfigureAwait(true);
            _status.ReportImported(imports);
        }

        // Nova pozicija na bilo koji način pita klasifikaciju (stroj, materijal, debljina, količina); odustanak = ništa se ne uvozi.
        ImportClassification? classification = null;
        if (_importDialog is not null)
        {
            classification = await _importDialog.AskAsync().ConfigureAwait(true);
            if (classification is null)
            {
                return;
            }
        }

        var before = _job.Parts.Count;
        var items = _job.AddDxfParts(paths);
        if (items.Count > 0 && classification is not null)
        {
            _job.ClassifyImportedParts(items, classification);
        }

        if (items.Count > 0)
        {
            _selection.SelectItem(items[^1].Part); // prikaži novi dio na canvasu (ADR-015)
        }

        // Dedup po sadržaju (Sha256): neki odabrani DXF-ovi su možda već u poslu — javi korisniku
        // da nije „nestalo" (za razliku od toolbar toka koji piše u status-traku).
        var skipped = paths.Count - (_job.Parts.Count - before);
        if (skipped > 0)
        {
            await _messages.ShowAsync(
                "Uvoz DXF-a",
                FormattableString.Invariant(
                    $"Preskočeno duplikata: {skipped} (isti DXF je već u projektu). Za više komada koristi Količinu."))
                .ConfigureAwait(true);
        }
    }

    private async Task ConfirmDeleteAsync(PartItemViewModel part)
    {
        // Ako je kliknuti dio dio VIŠESTRUKE selekcije (stablo/galerija), briši cijelu selekciju;
        // inače samo taj dio. Jedna potvrda za cijeli skup.
        var targets = ResolveDeleteTargets(part);
        var (title, message) = targets.Count > 1
            ? ("Brisanje dijelova", FormattableString.Invariant($"Obrisati {targets.Count} dijelova?"))
            : ("Brisanje dijela", FormattableString.Invariant($"Obrisati dio \"{part.Name}\"?"));

        if (await _messages.ConfirmAsync(title, message).ConfigureAwait(true))
        {
            _job.RemoveParts(targets);
        }
    }

    /// <summary>
    /// Skup dijelova za brisanje: cijela selekcija ako je kliknuti dio njezin član i ima ih više;
    /// inače samo kliknuti dio. Redoslijed prati <see cref="JobViewModel.Parts"/> (deterministički).
    /// </summary>
    private List<PartItemViewModel> ResolveDeleteTargets(PartItemViewModel clicked)
    {
        var selected = _selection.SelectedItems.OfType<Part>().ToHashSet();
        if (selected.Count > 1 && selected.Contains(clicked.Part))
        {
            return _job.Parts.Where(p => selected.Contains(p.Part)).ToList();
        }

        return [clicked];
    }
}

/// <summary>Sekcije „Tehnologije" i „Profili strojeva" iz biblioteka (SQLite), injektiranih preko DI.</summary>
internal sealed class LibraryExplorerProvider : IExplorerNodeProvider
{
    private readonly ITechnologyRepository _technologies;
    private readonly IMachineProfileRepository _machines;
    private SectionNode? _technologiesSection;
    private SectionNode? _machinesSection;

    public LibraryExplorerProvider(ITechnologyRepository technologies, IMachineProfileRepository machines)
    {
        ArgumentNullException.ThrowIfNull(technologies);
        ArgumentNullException.ThrowIfNull(machines);
        _technologies = technologies;
        _machines = machines;

        // ADR-025: izmjene biblioteke (Save/Delete iz dijaloga) → osvježi sekcije stabla uživo.
        _technologies.Changed += (_, _) => RebuildTechnologies();
        _machines.Changed += (_, _) => RebuildMachines();
    }

    public int Order => 20;

    public IReadOnlyList<IExplorerNode> CreateNodes()
    {
        var technologies = new SectionNode("Tehnologije", "");
        _technologiesSection = technologies;
        RebuildTechnologies();

        var machines = new SectionNode("Profili strojeva", "");
        _machinesSection = machines;
        RebuildMachines();

        return [technologies, machines];
    }

    private void RebuildTechnologies()
    {
        if (_technologiesSection is null)
        {
            return;
        }

        _technologiesSection.Children.Clear();
        foreach (var entry in _technologies.GetAll())
        {
            _technologiesSection.Children.Add(new TechnologyNode(entry));
        }
    }

    private void RebuildMachines()
    {
        if (_machinesSection is null)
        {
            return;
        }

        _machinesSection.Children.Clear();
        foreach (var profile in _machines.GetAll())
        {
            _machinesSection.Children.Add(new MachineProfileNode(profile));
        }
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
