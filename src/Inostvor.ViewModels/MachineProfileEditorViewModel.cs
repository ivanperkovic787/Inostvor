using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Machines;

namespace Inostvor.ViewModels;

/// <summary>
/// E1b-0 — UREDIV <c>ProbeMacro</c> na profilu stroja.
///
/// <para><b>Zašto uopće postoji:</b> <see cref="MachineProfile"/> je <c>record</c> s <c>init</c>
/// svojstvima, pa se na njega ne može vezati <c>TwoWay</c>. Ovo je zato EDIT-BUFFER: drži izmijenjenu
/// vrijednost dok korisnik tipka i tek na <c>Spremi</c> gradi novi zapis i šalje ga u biblioteku.</para>
///
/// <para><b>Zašto samo probe makro:</b> vrijednost je postojala u modelu i emitirala se, ali je nigdje
/// nije bilo moguće unijeti — pa je stroj s plutajućom glavom tiho rezao bez touch-offa. Puni editor
/// stroja (SafeZ, radno područje, sposobnosti, tehnologija) je zaseban posao i pripada
/// <see cref="MachineProfileManagerViewModel"/>; ovdje se namjerno ne dira ništa drugo.</para>
///
/// <para><b>Granica koja se NE smije prekršiti:</b> spremanje mijenja SAMO biblioteku. Snimak stroja u
/// projektu (<c>Part.Machine</c>) ostaje netaknut — on je autoritet za taj projekt (ADR-031/033) i smije
/// se promijeniti isključivo izričitom korisnikovom odlukom. Upravo ta razlika kasnije daje stanje
/// „biblioteka je novija od projekta", koje se prijavljuje, a ne rješava potajno.</para>
/// </summary>
public sealed partial class MachineProfileEditorViewModel : ObservableObject
{
    private readonly IMachineProfileRepository _repository;
    private MachineProfile _profile;

    public MachineProfileEditorViewModel(MachineProfile profile, IMachineProfileRepository repository)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(repository);
        _profile = profile;
        _repository = repository;
        _probeMacro = profile.ProbeMacro;
    }

    /// <summary>Spremljeni profil — izvor read-only prikaza i osnova za sljedeće spremanje.</summary>
    public MachineProfile Profile => _profile;

    public string Name => _profile.Name;

    public string Manufacturer => _profile.Manufacturer;

    public string PostProcessorId => _profile.PostProcessorId;

    /// <summary>
    /// Naredba touch-offa, npr. <c>M31</c>. Prazno znači da se ne emitira ništa.
    ///
    /// <para>Makro, a ne <c>G31</c>: sam G31 stane na okidanju senzora i ne postavlja radnu nulu; nulu
    /// tek daju <c>G92</c> s hodom sklopke i spuštanje na površinu. Taj je hod svojstvo glave, koje
    /// <see cref="MachineProfile"/> nema, pa makro ostaje na kontroleru (ADR-042 §13.2).</para>
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _probeMacro;

    /// <summary>Ima li neespremljenih izmjena — gumb je onemogućen dok ih nema.</summary>
    public bool IsDirty => !string.Equals(ProbeMacro.Trim(), _profile.ProbeMacro, StringComparison.Ordinal);

    [RelayCommand(CanExecute = nameof(IsDirty))]
    private void Save()
    {
        // Trim namjerno: razmak na kraju makroa nevidljiv je u polju, a u G-kodu bi izašao kao dio
        // naredbe. Prazan niz ostaje legitiman — znači „stroj nema touch-off".
        _profile = _profile with { ProbeMacro = ProbeMacro.Trim() };
        _repository.Save(_profile);

        ProbeMacro = _profile.ProbeMacro;   // poravnaj buffer sa spremljenim stanjem
        OnPropertyChanged(nameof(Profile));
        OnPropertyChanged(nameof(IsDirty));
        SaveCommand.NotifyCanExecuteChanged();
    }
}
