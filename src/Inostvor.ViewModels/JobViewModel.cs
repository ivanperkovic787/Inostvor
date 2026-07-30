using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Project;

namespace Inostvor.ViewModels;

/// <summary>
/// JEDINA ulazna točka UI-a u posao (ADR-010/011/012): Project Explorer i svi paneli idu
/// ISKLJUČIVO kroz ovaj VM — nikad izravno na servise. Drži živo stanje posla (dijelovi,
/// limovi) i orkestrira postojeće backend servise: <see cref="IJobProcessor"/> (živi status
/// + rezultati po dijelu), <see cref="IManufacturingReportBuilder"/> (izvještaj),
/// <see cref="IShapeTemplateCatalog"/> (katalog oblika) i <see cref="ITechnologyRepository"/>
/// (biblioteka tehnologija). Izvedeni podaci se ČITAJU iz backend rezultata — VM ništa ne
/// preračunava.
///
/// Trajna struktura (V3/V4-ready): dijelovi, limovi, nesting i višestruki poslovi dodaju se
/// BEZ promjene ovog sučelja — nova stavka = nova metoda/kolekcija, ne novi model.
/// </summary>
public sealed partial class JobViewModel : ObservableObject
{
    private readonly IJobProcessor _jobProcessor;
    private readonly IShapeTemplateCatalog _shapeCatalog;
    private readonly ITechnologyRepository _technologies;
    private readonly IManufacturingReportBuilder _reportBuilder;
    private readonly IFileHashService _fileHash;

    private readonly List<ProjectDxfSource> _dxfSources = [];
    private bool _reprocessing;

    public JobViewModel(
        IJobProcessor jobProcessor,
        IShapeTemplateCatalog shapeCatalog,
        ITechnologyRepository technologies,
        IManufacturingReportBuilder reportBuilder,
        IFileHashService fileHash)
    {
        ArgumentNullException.ThrowIfNull(jobProcessor);
        ArgumentNullException.ThrowIfNull(shapeCatalog);
        ArgumentNullException.ThrowIfNull(technologies);
        ArgumentNullException.ThrowIfNull(reportBuilder);
        ArgumentNullException.ThrowIfNull(fileHash);
        _jobProcessor = jobProcessor;
        _shapeCatalog = shapeCatalog;
        _technologies = technologies;
        _reportBuilder = reportBuilder;
        _fileHash = fileHash;
    }

    /// <summary>Dijelovi posla — čvor "Dijelovi" u Project Exploreru.</summary>
    public ObservableCollection<PartItemViewModel> Parts { get; } = [];

    /// <summary>Raspoloživi limovi — čvor "Limovi". Add-sheet UI dolazi s nesting inkrementom.</summary>
    public ObservableCollection<SheetStock> Sheets { get; } = [];

    [ObservableProperty]
    private string _projectName = "Bez naziva";

    [ObservableProperty]
    private PartItemViewModel? _selectedPart;

    /// <summary>Manufacturing Report opsega Job — čvor "Manufacturing Report".</summary>
    [ObservableProperty]
    private ManufacturingReport? _report;

    /// <summary>Katalog oblika za "Dodaj oblik" — otvoren skup (ADR-010).</summary>
    public IReadOnlyList<IShapeTemplate> ShapeTemplates => _shapeCatalog.Templates;

    /// <summary>Biblioteka tehnologija za "Promijeni tehnologiju" i čvor "Tehnologije".</summary>
    public IReadOnlyList<TechnologyEntry> Technologies => _technologies.GetAll();

    /// <summary>Dodaje dio iz DXF datoteke: registrira izvor (s hashom) i stvara dio koji ga referencira.</summary>
    public PartItemViewModel AddDxfPart(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var source = ProjectDxfSource.Create(
            Path.GetFileName(filePath), filePath, _fileHash.HashFile(filePath));
        _dxfSources.Add(source);

        return AddPart(new Part
        {
            Name = Path.GetFileNameWithoutExtension(filePath),
            Source = PartSource.FromDxf(source.Id),
        });
    }

    /// <summary>Dodaje dio iz kataloga oblika s DEFAULT parametrima templatea.</summary>
    public PartItemViewModel AddShapePart(string templateId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateId);
        var template = _shapeCatalog.Find(templateId)
            ?? throw new InvalidOperationException(
                FormattableString.Invariant($"Nepoznat oblik: '{templateId}'."));

        var parameters = template.Parameters.ToDictionary(
            p => p.Key, p => p.Default, StringComparer.Ordinal);

        return AddPart(new Part
        {
            Name = template.DisplayName,
            Source = PartSource.FromShape(templateId, parameters),
        });
    }

    /// <summary>Briše dio; nepovezani DXF izvori se čiste. Zatim ponovna obrada posla.</summary>
    public void RemovePart(PartItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!Parts.Remove(item))
        {
            return;
        }

        PruneDxfSources();
        if (ReferenceEquals(SelectedPart, item))
        {
            SelectedPart = Parts.Count > 0 ? Parts[0] : null;
        }

        Reprocess();
    }

    /// <summary>Primjenjuje tehnologiju iz biblioteke na dio (kopira parametre) i reobrađuje.</summary>
    public void ApplyTechnology(PartItemViewModel item, TechnologyEntry entry)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(entry);
        if (!Parts.Contains(item))
        {
            return; // strani dio — ignoriraj (i vezuje metodu na instancu: CA1822)
        }

        item.ApplyTechnology(entry); // ApplyTechnology zove onEdit → Reprocess
    }

    /// <summary>Sastavlja dokument iz živog stanja (za spremanje); baza nosi Id/Naziv/tehnologiju/stroj.</summary>
    public ProjectDocument ToDocument(ProjectDocument baseDocument)
    {
        ArgumentNullException.ThrowIfNull(baseDocument);

        // Union DXF izvora: čuvamo i izvore baznog dokumenta (npr. legacy „Otvori DXF" tok) i
        // izvore dijelova Explorera; dedup po stabilnom Id-u (ADR-006).
        var sources = baseDocument.DxfSources
            .Concat(_dxfSources)
            .GroupBy(s => s.Id)
            .Select(g => g.First())
            .ToList();

        return baseDocument with
        {
            DxfSources = sources,
            Parts = Parts.Select(p => p.Part).ToList(),
            Sheets = Sheets.ToList(),
        };
    }

    /// <summary>Učitava dijelove/limove iz dokumenta (nakon reotvaranja) i reobrađuje posao.</summary>
    public void LoadDocument(ProjectDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        ProjectName = document.Name;

        _dxfSources.Clear();
        _dxfSources.AddRange(document.DxfSources);

        Parts.Clear();
        foreach (var part in document.Parts)
        {
            Parts.Add(NewItem(part));
        }

        Sheets.Clear();
        foreach (var sheet in document.Sheets)
        {
            Sheets.Add(sheet);
        }

        SelectedPart = Parts.Count > 0 ? Parts[0] : null;
        Reprocess();
    }

    /// <summary>
    /// Pokreće backend obradu posla i UPISUJE rezultate po dijelu (živi status) + gradi izvještaj.
    /// Jedino mjesto gdje UI dodiruje CAM — sve ostalo čita gotove rezultate.
    /// </summary>
    public void Reprocess()
    {
        if (_reprocessing)
        {
            return; // ApplyTechnology mijenja više svojstava — spriječi rekurzivnu reobradu
        }

        _reprocessing = true;
        try
        {
            var document = ToDocument(new ProjectDocument { Name = ProjectName });
            var job = _jobProcessor.Process(document);

            var byPartId = job.Parts.ToDictionary(p => p.Part.Id, p => p.Result);
            foreach (var item in Parts)
            {
                item.SetResult(byPartId.TryGetValue(item.Id, out var result) ? result : null);
            }

            Report = _reportBuilder.Build(new ReportContext
            {
                Scope = ReportScope.Job,
                Project = document,
                Job = job,
            });
        }
        finally
        {
            _reprocessing = false;
        }
    }

    private PartItemViewModel AddPart(Part part)
    {
        var item = NewItem(part);
        Parts.Add(item);
        SelectedPart = item;
        Reprocess();
        return item;
    }

    private PartItemViewModel NewItem(Part part)
    {
        var item = new PartItemViewModel(part, _ => Reprocess())
        {
            TechnologyName = ResolveTechnologyName(part.TechnologyId),
        };
        return item;
    }

    private string ResolveTechnologyName(Guid technologyId)
    {
        if (technologyId == Guid.Empty)
        {
            return "—";
        }

        foreach (var entry in _technologies.GetAll())
        {
            if (entry.Id == technologyId)
            {
                return entry.Name;
            }
        }

        return "—";
    }

    private void PruneDxfSources()
    {
        var used = Parts
            .Where(p => p.Part.Source.Kind == PartSourceKind.Dxf)
            .Select(p => p.Part.Source.DxfSourceId)
            .ToHashSet();

        _dxfSources.RemoveAll(s => !used.Contains(s.Id));
    }
}
