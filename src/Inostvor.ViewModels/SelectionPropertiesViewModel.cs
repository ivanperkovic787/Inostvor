using CommunityToolkit.Mvvm.ComponentModel;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;

namespace Inostvor.ViewModels;

/// <summary>
/// ADR-036 (Inkrement 2) — Properties NAD SELEKCIJOM (AutoCAD-stil). Agregira odabrane
/// <see cref="PartItemViewModel"/>-e: po polju „svi isti → stvarna vrijednost, različiti → Mixed"
/// (getter vraća <c>null</c>, <c>*Mixed</c> zastavica je <c>true</c>; UI prikaže „— različito —").
/// Set → JEDNA batch transakcija kroz <see cref="JobViewModel"/> motor (Inkrement 1). VM ne posjeduje
/// domensko stanje — čita iz Partova, piše kroz Job. Batchabilno: Material/Thickness/Machine/Quantity
/// (ADR-036 A); promjena klasifikacije NIKAD ne dira tehnologiju (ADR-034), G2 se preračuna po dijelu kroz
/// reprocess. Tehnologija se mijenja SAMO izričitim izborom (N6.1), uz isti materijal i debljinu svih odabranih.
/// </summary>
public sealed class SelectionPropertiesViewModel : ObservableObject
{
    private readonly JobViewModel _job;
    private readonly IReadOnlyList<PartItemViewModel> _selection;

    public SelectionPropertiesViewModel(JobViewModel job, IReadOnlyList<PartItemViewModel> selection)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(selection);
        _job = job;
        _selection = selection;
    }

    /// <summary>Broj odabranih dijelova (UI: „N odabrano").</summary>
    public int Count => _selection.Count;

    /// <summary>Zaglavlje panela („Odabrano: N").</summary>
    public string Header => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Odabrano: {Count}");

    /// <summary>NumberBox-friendly (double) Debljina: <c>NaN</c> = Mixed (NumberBox prikaže PlaceholderText).</summary>
    public double ThicknessValue
    {
        get => ThicknessMm ?? double.NaN;
        set => ThicknessMm = double.IsNaN(value) ? null : value;
    }

    /// <summary>NumberBox-friendly (double) Količina: <c>NaN</c> = Mixed.</summary>
    public double QuantityValue
    {
        get => Quantity ?? double.NaN;
        set => Quantity = double.IsNaN(value) ? null : (int)Math.Round(value);
    }

    /// <summary>Materijali iz biblioteke tehnologija (§6.1) — isti za sve; uzimamo iz prvog.</summary>
    public IReadOnlyList<string> AvailableMaterials => _selection.Count > 0 ? _selection[0].AvailableMaterials : [];

    /// <summary>Strojevi iz biblioteke — isti za sve; uzimamo iz prvog.</summary>
    public IReadOnlyList<MachineProfile> AvailableMachines => _selection.Count > 0 ? _selection[0].AvailableMachines : [];

    // ---- Material ----
    public bool MaterialMixed => !AllSame(p => p.Part.Material);

    public string? Material
    {
        get => MaterialMixed || _selection.Count == 0 ? null : _selection[0].Part.Material;
        set
        {
            // Guard: prazno/Mixed sentinel ILI već zajednička vrijednost → no-op. Bez ovoga WinIU ComboBox
            // pri vezanju upiše natrag trenutnu vrijednost → batch → RaiseAll → ponovni upis → beskonačna petlja.
            if (string.IsNullOrEmpty(value) || value == Material)
            {
                return;
            }

            _job.BatchSetMaterial(_selection, value);
            RaiseAll();
        }
    }

    // ---- Thickness ----
    public bool ThicknessMixed => !AllSame(p => p.Part.ThicknessMm);

    public double? ThicknessMm
    {
        get => ThicknessMixed || _selection.Count == 0 ? null : _selection[0].Part.ThicknessMm;
        set
        {
            if (value is not double thickness || thickness == ThicknessMm) // guard: ista vrijednost → no-op (anti-petlja)
            {
                return;
            }

            _job.BatchSetThickness(_selection, thickness);
            RaiseAll();
        }
    }

    // ---- Machine ---- (usporedba po Id-u; ADR-033: record-jednakost MachineProfile nije pouzdana)
    public bool MachineMixed => !AllSame(p => p.Part.Machine?.Id);

    public MachineProfile? Machine
    {
        get => MachineMixed || _selection.Count == 0 ? null : _selection[0].Part.Machine;
        set
        {
            if (!MachineMixed && value?.Id == Machine?.Id) // guard: ista vrijednost → no-op (anti-petlja)
            {
                return;
            }

            _job.BatchSetMachine(_selection, value);
            RaiseAll();
        }
    }

    /// <summary>Id odabranog stroja za ComboBox (SelectedValuePath="Id") — robusno vezanje po Id-u.</summary>
    public Guid? MachineId
    {
        get => Machine?.Id;
        set
        {
            if (value is not Guid id || (!MachineMixed && id == MachineId)) // guard: ista vrijednost → no-op (anti-petlja)
            {
                return;
            }

            var machine = AvailableMachines.FirstOrDefault(m => m.Id == id);
            if (machine is not null)
            {
                _job.BatchSetMachine(_selection, machine);
                RaiseAll();
            }
        }
    }

    // ---- Technology ---- (N6.1: IZRIČITA grupna dodjela; samo uz isti materijal I debljinu svih odabranih)

    /// <summary>Grupna dodjela je moguća samo kad su materijal i debljina svima isti (inače bi se ponudio krivi recept).</summary>
    public bool CanSetTechnology => _selection.Count > 0 && !MaterialMixed && !ThicknessMixed;

    /// <summary>Objašnjenje kad je birač onemogućen; prazno kad je dodjela moguća.</summary>
    public string TechnologyHint => CanSetTechnology
        ? ""
        : "Za tehnologiju odaberi pozicije istog materijala i debljine.";

    /// <summary>Kompatibilne tehnologije (isti kriterij kao za jedan dio); prazno kad se materijal ili debljina razlikuju.</summary>
    public IReadOnlyList<TechnologyEntry> AvailableTechnologies
        => CanSetTechnology ? _selection[0].AvailableTechnologies : [];

    public bool TechnologyMixed => !AllSame(p => p.Part.TechnologyId);

    /// <summary>Id tehnologije za ComboBox (SelectedValuePath="Id"). <c>null</c> = različito ili bez tehnologije.</summary>
    public Guid? TechnologyId
    {
        get => TechnologyMixed || _selection.Count == 0 || _selection[0].Part.TechnologyId == Guid.Empty
            ? null
            : _selection[0].Part.TechnologyId;
        set
        {
            if (value is not Guid id || !CanSetTechnology || (!TechnologyMixed && id == TechnologyId)) // anti-petlja
            {
                return;
            }

            var entry = AvailableTechnologies.FirstOrDefault(t => t.Id == id);
            if (entry is not null)
            {
                _job.BatchSetTechnology(_selection, entry);
                RaiseAll();
            }
        }
    }

    // ---- Quantity ---- (NIJE u Technology lookup ključu; ADR-034: ne dira tehnologiju)
    public bool QuantityMixed => !AllSame(p => p.Part.Quantity);

    public int? Quantity
    {
        get => QuantityMixed || _selection.Count == 0 ? null : _selection[0].Part.Quantity;
        set
        {
            if (value is not int quantity || quantity == Quantity) // guard: ista vrijednost → no-op (anti-petlja)
            {
                return;
            }

            _job.BatchSetQuantity(_selection, Math.Max(1, quantity));
            RaiseAll();
        }
    }

    // ---- Namjena konture ---- (vrijedi samo za pozicije s izračunatom geometrijom; ostale se preskaču)

    /// <summary>Opcije za birač (isti redoslijed kao u izborniku).</summary>
    public IReadOnlyList<string> ContourPurposeOptions { get; } = ["Zadrži komad", "Zadrži lim", "Rez po liniji"];

    /// <summary>Svaka odabrana pozicija ima geometriju koju je moguće označiti.</summary>
    public bool CanSetContourPurpose => _selection.Count > 0 && _selection.All(p => p.HasResult);

    public bool ContourPurposeMixed => !AllSame(p => p.ContourPurposeValue);

    /// <summary>Indeks odabrane opcije za ComboBox; −1 = pomiješano.</summary>
    public int ContourPurposeIndex
    {
        get => ContourPurposeMixed || _selection.Count == 0 || _selection[0].ContourPurposeValue is not { } purpose
            ? -1
            : (int)purpose;
        set
        {
            if (value < 0 || value > (int)ContourPurpose.CutOnLine || !CanSetContourPurpose
                || (!ContourPurposeMixed && value == ContourPurposeIndex)) // anti-petlja
            {
                return;
            }

            _job.BatchSetContourPurpose(_selection, (ContourPurpose)value);
            RaiseAll();
        }
    }

    // ---- Strana lead-in/out ---- (neovisna o namjeni konture i o strani kerfa)

    /// <summary>Opcije za birač strane lead-in/out.</summary>
    public IReadOnlyList<string> LeadSideOptions { get; } = ["Automatski", "Unutra", "Izvana"];

    public bool LeadSideMixed => !AllSame(p => p.LeadSideValue);

    /// <summary>Indeks odabrane opcije za ComboBox; −1 = pomiješano.</summary>
    public int LeadSideIndex
    {
        get => LeadSideMixed || _selection.Count == 0 ? -1 : (int)_selection[0].LeadSideValue;
        set
        {
            if (value < 0 || value > (int)LeadSide.Outside || _selection.Count == 0
                || (!LeadSideMixed && value == LeadSideIndex)) // anti-petlja
            {
                return;
            }

            _job.BatchSetLeadSide(_selection, (LeadSide)value);
            RaiseAll();
        }
    }

    private bool AllSame<T>(Func<PartItemViewModel, T> selector)
    {
        if (_selection.Count == 0)
        {
            return true;
        }

        var first = selector(_selection[0]);
        var comparer = EqualityComparer<T>.Default;
        for (var i = 1; i < _selection.Count; i++)
        {
            if (!comparer.Equals(selector(_selection[i]), first))
            {
                return false;
            }
        }

        return true;
    }

    private void RaiseAll()
    {
        OnPropertyChanged(nameof(Material));
        OnPropertyChanged(nameof(MaterialMixed));
        OnPropertyChanged(nameof(ThicknessMm));
        OnPropertyChanged(nameof(ThicknessValue));
        OnPropertyChanged(nameof(ThicknessMixed));
        OnPropertyChanged(nameof(Machine));
        OnPropertyChanged(nameof(MachineId));
        OnPropertyChanged(nameof(MachineMixed));
        OnPropertyChanged(nameof(Quantity));
        OnPropertyChanged(nameof(QuantityValue));
        OnPropertyChanged(nameof(QuantityMixed));
        OnPropertyChanged(nameof(CanSetTechnology));
        OnPropertyChanged(nameof(TechnologyHint));
        OnPropertyChanged(nameof(AvailableTechnologies));
        OnPropertyChanged(nameof(TechnologyMixed));
        OnPropertyChanged(nameof(TechnologyId));
        OnPropertyChanged(nameof(CanSetContourPurpose));
        OnPropertyChanged(nameof(ContourPurposeMixed));
        OnPropertyChanged(nameof(ContourPurposeIndex));
        OnPropertyChanged(nameof(LeadSideMixed));
        OnPropertyChanged(nameof(LeadSideIndex));
    }
}
