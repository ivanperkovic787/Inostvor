using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Machines;

namespace Inostvor.ViewModels;

/// <summary>Jedna stavka birača touch-offa: vrijednost modela + oznaka za operatera.</summary>
/// <param name="Value">Vrijednost koja se sprema u profil.</param>
/// <param name="Label">Tekst u biraču; čista prezentacija, ne ulazi u model.</param>
public sealed record TouchOffOption(TouchOffMode Value, string Label);

/// <summary>
/// Jedna stavka birača postprocesora: stabilan <paramref name="Id"/> koji se sprema + naziv platforme
/// koji operater vidi.
///
/// <para>Postoji zato što je birač dosad nudio GOLE Id nizove, pa je u sučelju pisalo
/// <c>inostvor.post.mach3</c>. Identitet posta označava ciljnu upravljačku platformu (UCCNC, Mach3,
/// LinuxCNC…), a to je ime koje operater prepoznaje; interni Id nije za njega.</para>
/// </summary>
/// <param name="Id">Vrijednost koja se sprema u <c>MachineProfile.PostProcessorId</c>.</param>
/// <param name="DisplayName">Naziv platforme u biraču; čista prezentacija.</param>
public sealed record PostProcessorOption(string Id, string DisplayName);

/// <summary>
/// Editor profila stroja — <c>Name</c>, <c>PostProcessorId</c>, <c>SafeZ</c>, <c>ProbeMacro</c>,
/// <c>TouchOff</c>.
///
/// <para><b>Zašto edit-buffer:</b> <see cref="MachineProfile"/> je <c>record</c> s <c>init</c>
/// svojstvima, pa se na njega ne može vezati <c>TwoWay</c>. Ovo drži izmijenjene vrijednosti dok korisnik
/// tipka i tek na <c>Spremi</c> gradi novi zapis i šalje ga u biblioteku.</para>
///
/// <para><b>Povijest opsega:</b> E1b-0 je ovdje otvorio SAMO <c>ProbeMacro</c>, jer se vrijednost
/// emitirala a nigdje nije bilo moguće unijeti je — stroj s plutajućom glavom tiho je rezao bez
/// touch-offa. Ovaj inkrement dodaje <c>TouchOff</c> (bez kojega <c>Macro</c> nema gdje biti izrečen) te
/// <c>Name</c>/<c>SafeZ</c>/<c>PostProcessorId</c>. NAMJERNO ostaju izvan: <c>Manufacturer</c>, dimenzije
/// stola, <c>Capabilities</c>, <c>DefaultTechnology</c>, <c>Extra</c>, te kreiranje i brisanje profila
/// (<see cref="MachineProfileManagerViewModel"/> je i dalje neiskorišten kostur).</para>
///
/// <para><b>Granica koja se NE smije prekršiti:</b> spremanje mijenja SAMO biblioteku. Snimak stroja u
/// projektu (<c>Part.Machine</c>) ostaje netaknut — on je autoritet za taj projekt (ADR-031/033) i smije
/// se promijeniti isključivo izričitom korisnikovom odlukom (E1b-4 gumb). Upravo ta razlika daje stanje
/// „biblioteka je novija od projekta", koje se prijavljuje, a ne rješava potajno.</para>
///
/// <para><b>Bez undo:</b> <c>UndoCoordinator</c> snima <c>ProjectDocument</c>, a biblioteka strojeva živi
/// u SQLite-u i nije dio dokumenta. Nijedna biblioteka danas nema undo; ovaj editor slijedi zatečeni
/// obrazac umjesto da usput dizajnira undo nad bazom.</para>
///
/// <para><b>Bez validatora:</b> <c>TouchOff = Macro</c> uz prazan <c>ProbeMacro</c> SE SMIJE spremiti.
/// Nepotpunu konfiguraciju već prijavljuje <c>TouchOffContributor</c> kodom
/// <c>TOUCH_OFF_MACRO_MISSING</c>. Editor uređuje profil, izvještaj dijagnosticira proizvodni problem —
/// podjela odgovornosti se ovdje ne mijenja.</para>
/// </summary>
public sealed partial class MachineProfileEditorViewModel : ObservableObject
{
    private readonly IMachineProfileRepository _repository;
    private MachineProfile _profile;

    /// <param name="postProcessors">
    /// Ponuda za birač; <c>null</c> ili prazno → samo trenutna vrijednost profila. Namjerno opcionalno:
    /// jedan od dva pozivatelja (<see cref="Workspace.PropertiesPanelViewModel"/>) nema katalog postova, a
    /// provlačenje kataloga kroz njega diralo bi ugovor koji je ovaj inkrement obvezao ne dirati. Bez
    /// ponude birač i dalje pokazuje ISTINU (postojeći post), umjesto da se isprazni.
    /// </param>
    public MachineProfileEditorViewModel(
        MachineProfile profile,
        IMachineProfileRepository repository,
        IReadOnlyList<PostProcessorOption>? postProcessors = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(repository);
        _profile = profile;
        _repository = repository;

        _name = profile.Name;
        _postProcessorId = profile.PostProcessorId;
        _safeZ = profile.SafeZ;
        _referenceDistanceMm = profile.ReferenceDistanceMm;
        _probeMacro = profile.ProbeMacro;
        _touchOff = profile.TouchOff;

        // Trenutni post mora biti na popisu i kad ga katalog ne poznaje (npr. profil nosi Id posta koji
        // je u međuvremenu uklonjen) — inače bi ComboBox ostao bez odabira i TwoWay bi upisao prazno.
        // Nepoznatom se kao naziv pokazuje sam Id: bolje ružno nego lažno.
        AvailablePostProcessors = postProcessors is { Count: > 0 }
            ? (postProcessors.Any(p => string.Equals(p.Id, profile.PostProcessorId, StringComparison.Ordinal))
                ? postProcessors
                : [new PostProcessorOption(profile.PostProcessorId, profile.PostProcessorId), .. postProcessors])
            : [new PostProcessorOption(profile.PostProcessorId, profile.PostProcessorId)];
    }

    /// <summary>Spremljeni profil — izvor read-only prikaza i osnova za sljedeće spremanje.</summary>
    public MachineProfile Profile => _profile;

    /// <summary>Nije uredivo u ovom inkrementu; prikazuje se da se stroj prepozna.</summary>
    public string Manufacturer => _profile.Manufacturer;

    public IReadOnlyList<PostProcessorOption> AvailablePostProcessors { get; }

    /// <summary>
    /// Ponuda za birač touch-offa. Vezanje ide na <see cref="TouchOffOption.Value"/>, pa je oznaka čisto
    /// prezentacija i ne ulazi u model — enum ostaje jedini autoritet.
    ///
    /// <para>Oznake su nužne, ne uljepšavanje: goli <c>NotSet</c> u biraču ne govori operateru ništa, a
    /// razlika između „nije postavljeno" i „nema touch-off" je cijela svrha ovog polja (E1b-2).</para>
    /// </summary>
    public IReadOnlyList<TouchOffOption> TouchOffModes { get; } =
    [
        new(TouchOffMode.NotSet, "Nije postavljeno"),
        new(TouchOffMode.None, "Nema touch-off"),
        new(TouchOffMode.Macro, "Macro"),
    ];

    /// <summary>Ime stroja. Ulazi u <c>MachineProduction.AreEquivalent</c> → promjena čini projekte zastarjelima.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _name;

    /// <summary>Dijalekt kontrolera kojim stroj govori (ADR-004). G-code-relevantno.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _postProcessorId;

    /// <summary>Sigurna visina Z za brze pomake — emitira se kao <c>G00 Z…</c>. [mm]</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private double _safeZ;

    /// <summary>
    /// ADR-046 §5.4: koliko baklja smije prijeći između dva referenciranja visine. [mm]
    ///
    /// <para><c>0</c> = referenca prije svakog proboda (zatečeno ponašanje). Veća vrijednost znači
    /// rjeđe sondiranje, uz pravilo da prvi probod uvijek referencira.</para>
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private double _referenceDistanceMm;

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

    /// <summary>
    /// Je li touch-off na ovom stroju ODREĐEN, i kako (E1b-2). Ovo polje NE ulazi u
    /// <c>MachineProduction.AreEquivalent</c> — ne mijenja nijedan redak G-koda — pa njegova promjena
    /// NEĆE postojeće projekte prijaviti kao zastarjele. Protuintuitivno, ali zaključano testom.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private TouchOffMode _touchOff;

    /// <summary>
    /// GUARD nad ComboBox biračem touch-offa. Vezanje NE smije ići izravno na <see cref="TouchOff"/>:
    /// WinUI pri izgradnji i recikliranju kontrole nakratko drži odabir na <c>null</c>, a generirani
    /// <c>x:Bind</c> tada radi <c>(TouchOffMode)null</c> i puca s <c>NullReferenceException</c>.
    ///
    /// <para>Nađeno tako što se aplikacija srušila na preimenovanju stroja: spremanje okine
    /// <c>Changed</c> → Explorer se obnovi → nastane NOVI editor → novi ComboBox → null-out. Isti guard
    /// iz istog razloga već stoji u <c>PartItemViewModel.MachineId</c>.</para>
    ///
    /// <para>Vraća objekt iz <see cref="TouchOffModes"/>, ne novi — ComboBox uspoređuje referencom.</para>
    /// </summary>
    public TouchOffOption? SelectedTouchOff
    {
        get => TouchOffModes.FirstOrDefault(o => o.Value == TouchOff);
        set
        {
            if (value is not null)
            {
                TouchOff = value.Value;
            }
        }
    }

    partial void OnTouchOffChanged(TouchOffMode value) => OnPropertyChanged(nameof(SelectedTouchOff));

    /// <summary>
    /// Isti guard za birač postprocesora. Ovdje null-out ne bi bacio iznimku (niz je referentni tip),
    /// nego bi TIHO izbrisao <c>PostProcessorId</c> — profil bi ostao bez dijalekta, a to je gore od pada.
    /// </summary>
    public string? SelectedPostProcessorId
    {
        get => PostProcessorId;
        set
        {
            if (!string.IsNullOrEmpty(value))
            {
                PostProcessorId = value;
            }
        }
    }

    partial void OnPostProcessorIdChanged(string value) => OnPropertyChanged(nameof(SelectedPostProcessorId));

    /// <summary>
    /// Ima li nespremljenih izmjena I jesu li unosi upotrebljivi — gumb je inače onemogućen.
    ///
    /// <para><c>Name</c> i <c>PostProcessorId</c> su u modelu <c>required</c>, pa prazan unos ne smije
    /// proći; <c>SafeZ</c> mora biti konačan i nenegativan, jer bi <c>NaN</c> srušio serijalizaciju, a
    /// negativna vrijednost značila zaranjanje u lim. To nije novi validator nego odbijanje unosa koji
    /// model ionako ne dopušta — <c>Macro</c> bez makroa i dalje prolazi.</para>
    /// </summary>
    public bool IsDirty => IsValid && HasChanges;

    private bool IsValid
        => !string.IsNullOrWhiteSpace(Name)
           && !string.IsNullOrWhiteSpace(PostProcessorId)
           && double.IsFinite(SafeZ)
           && SafeZ >= 0.0
           && double.IsFinite(ReferenceDistanceMm)
           && ReferenceDistanceMm >= 0.0;

    private bool HasChanges
        => !string.Equals(Name.Trim(), _profile.Name, StringComparison.Ordinal)
           || !string.Equals(PostProcessorId, _profile.PostProcessorId, StringComparison.Ordinal)
           || !SafeZ.Equals(_profile.SafeZ)
           || !ReferenceDistanceMm.Equals(_profile.ReferenceDistanceMm)
           || !string.Equals(ProbeMacro.Trim(), _profile.ProbeMacro, StringComparison.Ordinal)
           || TouchOff != _profile.TouchOff;

    [RelayCommand(CanExecute = nameof(IsDirty))]
    private void Save()
    {
        // Trim namjerno: razmak na kraju makroa nevidljiv je u polju, a u G-kodu bi izašao kao dio
        // naredbe. Prazan niz ostaje legitiman — znači „stroj nema touch-off".
        _profile = _profile with
        {
            Name = Name.Trim(),
            PostProcessorId = PostProcessorId,
            SafeZ = SafeZ,
            ReferenceDistanceMm = ReferenceDistanceMm,
            ProbeMacro = ProbeMacro.Trim(),
            TouchOff = TouchOff,
        };
        _repository.Save(_profile);

        // Poravnaj buffer sa spremljenim stanjem (Trim je mogao promijeniti unos).
        Name = _profile.Name;
        ProbeMacro = _profile.ProbeMacro;

        OnPropertyChanged(nameof(Profile));
        OnPropertyChanged(nameof(IsDirty));
        SaveCommand.NotifyCanExecuteChanged();
    }
}
