using CommunityToolkit.Mvvm.ComponentModel;
using Inostvor.Core.Model.Machines;

namespace Inostvor.ViewModels;

/// <summary>
/// ADR-033 korak 4: VM dijaloga klasifikacije uvoza. Stroj iz biblioteke strojeva (kontroler/postprocesor);
/// materijal iz distinktnih materijala biblioteke tehnologija (§6.1 — bira se, ne pogađa). Vrijednosti su
/// batch default za sve DXF-ove tog uvoza. §10: stroj je OBAVEZAN ako biblioteka strojeva nije prazna.
/// </summary>
public sealed partial class ImportClassificationViewModel : ObservableObject
{
    public ImportClassificationViewModel(
        IReadOnlyList<MachineProfile> machines,
        IReadOnlyList<string> materials,
        MachineProfile? defaultMachine = null,
        string defaultMaterial = "",
        double defaultThicknessMm = 2.0,
        int defaultQuantity = 1)
    {
        ArgumentNullException.ThrowIfNull(machines);
        ArgumentNullException.ThrowIfNull(materials);

        AvailableMachines = machines;
        AvailableMaterials = materials;
        _selectedMachine = defaultMachine ?? (machines.Count > 0 ? machines[0] : null);
        _material = defaultMaterial;
        _thicknessMm = double.IsFinite(defaultThicknessMm) && defaultThicknessMm >= 0.0 ? defaultThicknessMm : 2.0;
        _lastValidThicknessMm = _thicknessMm;
        _quantity = defaultQuantity;
    }

    /// <summary>Strojevi (kontroleri) iz biblioteke — izbor određuje postprocesor/G-kod.</summary>
    public IReadOnlyList<MachineProfile> AvailableMachines { get; }

    /// <summary>Distinktni materijali iz biblioteke tehnologija (§6.1) — materijal se bira, ne pogađa.</summary>
    public IReadOnlyList<string> AvailableMaterials { get; }

    [ObservableProperty] private MachineProfile? _selectedMachine;
    [ObservableProperty] private string _material;
    [ObservableProperty] private double _thicknessMm;
    [ObservableProperty] private int _quantity;

    /// <summary>
    /// Nalaz 3.1, treći ulaz istog razreda kvara: ovaj VM NEMA model iza sebe (on JEST međuspremnik dijaloga),
    /// pa se zadnja valjana debljina mora pamtiti ovdje da se prikaz ima na što vratiti.
    /// </summary>
    private double _lastValidThicknessMm;

    /// <summary>
    /// Nalaz 3.1: prazan <c>NumberBox</c> daje <c>double.NaN</c>, koji bi kroz <see cref="ToClassification"/>
    /// ušao u svaki uvezeni <c>Part</c> i srušio SPREMANJE PROJEKTA (<c>JsonSerializer</c> ne piše NaN/∞).
    /// Isti princip kao <c>PartItemViewModel.ThicknessMm</c>: nevaljan unos se ODBIJA, prikaz se vraća na zadnju
    /// valjanu vrijednost — bez izmišljanja nule koju korisnik nikad nije upisao.
    /// </summary>
    partial void OnThicknessMmChanged(double value)
    {
        if (!double.IsFinite(value) || value < 0.0)
        {
            ThicknessMm = _lastValidThicknessMm; // rekurzija staje: vraćena vrijednost je po definiciji valjana
            return;
        }

        _lastValidThicknessMm = value;
    }

    /// <summary>Količina za NumberBox (double); zaokružuje na cijeli ≥ 1.</summary>
    public double QuantityValue
    {
        get => Quantity;
        set => Quantity = Math.Max(1, (int)Math.Round(value));
    }

    partial void OnQuantityChanged(int value) => OnPropertyChanged(nameof(QuantityValue));

    /// <summary>
    /// Id odabranog stroja za ComboBox (SelectedValuePath="Id"). Vezanje po Id-u je ROBUSNO — izbjegava
    /// record-jednakost <see cref="MachineProfile"/> i WinUI null-out SelectedItema na učitavanju.
    /// </summary>
    public Guid? SelectedMachineId
    {
        get => SelectedMachine?.Id;
        set
        {
            if (value == SelectedMachine?.Id)
            {
                return; // isti stroj → no-op; prekida moguću binding re-entrancy
            }

            SelectedMachine = value is Guid id ? AvailableMachines.FirstOrDefault(m => m.Id == id) : null;
        }
    }

    /// <summary>ADR-033 §10: stroj obavezan ako biblioteka strojeva nije prazna; prazna biblioteka = dopušteno bez stroja.</summary>
    public bool CanImport => AvailableMachines.Count == 0 || SelectedMachine is not null;

    partial void OnSelectedMachineChanged(MachineProfile? value)
    {
        OnPropertyChanged(nameof(CanImport));
        OnPropertyChanged(nameof(SelectedMachineId));
    }

    public ImportClassification ToClassification() => new()
    {
        Machine = SelectedMachine,
        Material = Material,
        ThicknessMm = ThicknessMm,
        Quantity = Quantity,
    };
}
