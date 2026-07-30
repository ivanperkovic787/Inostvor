using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Project;

namespace Inostvor.ViewModels;

/// <summary>
/// Spremnost dijela za rezanje (živi status u Project Exploreru). Izvedeno IZ backend
/// rezultata (validacija + Manufacturing Review), nikad računato u UI-u.
/// </summary>
public enum PartStatus
{
    /// <summary>Rezultat još nije izračunat (dio tek dodan).</summary>
    Pending = 0,

    /// <summary>Bez grešaka i bez proizvodnih upozorenja — spremno za rez.</summary>
    Ready = 1,

    /// <summary>Ima proizvodnih upozorenja (Review) — operater odlučuje.</summary>
    Warning = 2,

    /// <summary>Validacija javlja geometrijske greške — rez blokiran.</summary>
    Error = 3,
}

/// <summary>
/// Jedan redak "Dijelovi" u Project Exploreru: DEFINICIJA dijela (<see cref="Project.Part"/>)
/// + njezino IZVEDENO stanje iz backenda (<see cref="PartResult"/>). Uredive vrijednosti
/// (količina, materijal, debljina) pišu natrag u definiciju i javljaju
/// <see cref="JobViewModel"/>-u da ponovno obradi posao. Statistika, nalazi, vrijeme i
/// broj pierceva ČITAJU SE iz <see cref="PartResult"/> — UI ništa ne preračunava
/// (backend to već ima; ADR-010).
/// </summary>
public sealed partial class PartItemViewModel : ObservableObject
{
    private Part _part;
    private readonly Action<PartItemViewModel>? _onEdit;
    private PartResult? _result;
    private bool _suppressEdit;

    /// <param name="part">Definicija dijela (izvor istine ovog retka).</param>
    /// <param name="onEdit">Poziva se kad korisnik promijeni uredivo polje (JobViewModel → reobrada).</param>
    public PartItemViewModel(Part part, Action<PartItemViewModel>? onEdit = null)
    {
        ArgumentNullException.ThrowIfNull(part);
        _part = part;
        _onEdit = onEdit;
        _quantity = part.Quantity;
        _material = part.Material;
        _thicknessMm = part.ThicknessMm;
        _technologyName = "—";
    }

    /// <summary>Stabilan Id dijela (ADR-006) — spona s <see cref="PartResult.PartId"/>.</summary>
    public Guid Id => _part.Id;

    /// <summary>Aktualna definicija dijela — koristi ju JobViewModel pri sastavljanju dokumenta.</summary>
    public Part Part => _part;

    public string Name => _part.Name;

    /// <summary>Izvor geometrije (DXF ili parametarski oblik).</summary>
    public PartSourceKind Kind => _part.Source.Kind;

    /// <summary>Kratka oznaka tipa za prikaz.</summary>
    public string TypeLabel => _part.Source.Kind == PartSourceKind.Dxf ? "DXF" : "Oblik";

    [ObservableProperty]
    private int _quantity;

    [ObservableProperty]
    private string _material;

    [ObservableProperty]
    private double _thicknessMm;

    /// <summary>Naziv tehnologije (iz biblioteke) za prikaz; "—" ako je ručno/nepostavljeno.</summary>
    [ObservableProperty]
    private string _technologyName;

    /// <summary>NumberBox-friendly (double) pogled na <see cref="Quantity"/> — WinUI NumberBox.Value je double.</summary>
    public double QuantityValue
    {
        get => Quantity;
        set => Quantity = (int)Math.Round(value);
    }

    partial void OnQuantityChanged(int value)
    {
        Edit(_part with { Quantity = Math.Max(1, value) });
        OnPropertyChanged(nameof(QuantityValue));
    }

    partial void OnMaterialChanged(string value) => Edit(_part with { Material = value });

    partial void OnThicknessMmChanged(double value) => Edit(_part with { ThicknessMm = value });

    /// <summary>Primjenjuje tehnologiju iz biblioteke: kopira parametre + materijal/debljinu u dio.</summary>
    internal void ApplyTechnology(TechnologyEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        _part = _part with
        {
            TechnologyId = entry.Id,
            Technology = entry.Settings,
            Material = entry.Material,
            ThicknessMm = entry.ThicknessMm,
        };

        _suppressEdit = true;
        Material = entry.Material;
        ThicknessMm = entry.ThicknessMm;
        TechnologyName = entry.Name;
        _suppressEdit = false;

        _onEdit?.Invoke(this);
    }

    /// <summary>JobViewModel upisuje izvedeni rezultat nakon obrade posla (ili null kad nema).</summary>
    internal void SetResult(PartResult? result)
    {
        _result = result;
        OnPropertyChanged(nameof(HasResult));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(PierceCount));
        OnPropertyChanged(nameof(CutLengthMm));
        OnPropertyChanged(nameof(EstimatedTime));
        OnPropertyChanged(nameof(FindingCount));
        OnPropertyChanged(nameof(Findings));
    }

    private void Edit(Part updated)
    {
        if (_suppressEdit)
        {
            return;
        }

        _part = updated;
        _onEdit?.Invoke(this);
    }

    public bool HasResult => _result is not null;

    /// <summary>Živi status — izveden iz najteže dijagnostike backenda (ne računa se u UI-u).</summary>
    public PartStatus Status =>
        _result is null ? PartStatus.Pending
        : _result.Validation.HasErrors ? PartStatus.Error
        : _result.Review.Count > 0 ? PartStatus.Warning
        : PartStatus.Ready;

    public string StatusLabel => Status switch
    {
        PartStatus.Ready => "Ready",
        PartStatus.Warning => "Warning",
        PartStatus.Error => "Error",
        _ => "…",
    };

    /// <summary>Broj probijanja — čita se iz toolpath statistike backenda.</summary>
    public int PierceCount => _result?.Toolpaths.Sum(t => t.Program.Statistics.PierceCount) ?? 0;

    /// <summary>Duljina reza [mm] — iz backend statistike.</summary>
    public double CutLengthMm => _result?.Toolpaths.Sum(t => t.Program.Statistics.CutLength) ?? 0.0;

    /// <summary>Procijenjeno vrijeme rezanja jednog komada — iz backend statistike.</summary>
    public string EstimatedTime => FormatTime(
        _result?.Toolpaths.Sum(t => t.Program.Statistics.TotalTimeSeconds) ?? 0.0);

    /// <summary>Broj proizvodnih nalaza (Manufacturing Findings).</summary>
    public int FindingCount => _result?.Review.Count ?? 0;

    /// <summary>Poruke proizvodnih nalaza za desni panel (Manufacturing Findings).</summary>
    public IReadOnlyList<string> Findings =>
        _result?.Review.Select(f => f.Message).ToList() ?? [];

    private static string FormatTime(double totalSeconds)
    {
        var total = (int)Math.Round(totalSeconds);
        return FormattableString.Invariant($"{total / 60} min {total % 60} s");
    }
}
