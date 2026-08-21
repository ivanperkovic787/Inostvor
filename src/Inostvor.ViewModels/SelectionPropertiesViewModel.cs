using CommunityToolkit.Mvvm.ComponentModel;
using Inostvor.Core.Model.Machines;

namespace Inostvor.ViewModels;

/// <summary>
/// ADR-036 (Inkrement 2) — Properties NAD SELEKCIJOM (AutoCAD-stil). Agregira odabrane
/// <see cref="PartItemViewModel"/>-e: po polju „svi isti → stvarna vrijednost, različiti → Mixed"
/// (getter vraća <c>null</c>, <c>*Mixed</c> zastavica je <c>true</c>; UI prikaže „— različito —").
/// Set → JEDNA batch transakcija kroz <see cref="JobViewModel"/> motor (Inkrement 1). VM ne posjeduje
/// domensko stanje — čita iz Partova, piše kroz Job. Batchabilno: Material/Thickness/Machine/Quantity
/// (ADR-036 A); Technology se NIKAD ne dira (ADR-034), G2 se preračuna po dijelu kroz reprocess.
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
    }
}
