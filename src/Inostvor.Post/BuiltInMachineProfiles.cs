using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Post;

/// <summary>
/// Ugrađeni profili strojeva — demonstracija odvajanja pojmova: JEDAN dijalekt,
/// VIŠE strojeva. UC300ETH namjerno NIJE poseban postprocesor nego Mach3 profil
/// (ADR-004: kontroler govori čisti Mach3 dijalekt). M8 donosi persistenciju i
/// korisničko uređivanje profila.
/// </summary>
public static class BuiltInMachineProfiles
{
    public static MachineProfile Mach3Plasma { get; } = new()
    {
        Name = "Mach3 Plasma",
        PostProcessorId = "inostvor.post.mach3",
        Process = CutProcess.Plasma,

        // E1b-2: opći predložak bez sonde — odluka JE donesena, pa nema upozorenja.
        TouchOff = TouchOffMode.None,
    };

    public static MachineProfile Mach3Router { get; } = new()
    {
        Name = "Mach3 Router",
        PostProcessorId = "inostvor.post.mach3",
        Process = CutProcess.Router,
        SafeZ = 20.0,
        TouchOff = TouchOffMode.None,
        DefaultTechnology = TechnologySettings.Default with
        {
            Process = CutProcess.Router,
            KerfWidth = 6.0,     // promjer glodala
            PierceTime = 2.0,    // spin-up vretena
            FeedRate = 1200.0,
            PierceHeight = 5.0,  // visine su sada cut-chart, ne strojne
            CutHeight = -3.0,    // dubina prolaza
        },
    };

    /// <summary>
    /// EC300 (DigitalDream) profil — POVUČEN iz zadane biblioteke strojeva (loše iskustvo), pa NIJE
    /// u <see cref="All"/>. Ostaje definiran za golden testove EC300 postprocesora i za slučaj da ga
    /// netko ručno doda; post-plugin (inostvor.post.ec300) i dalje postoji.
    /// </summary>
    public static MachineProfile Ec300Plasma { get; } = new()
    {
        Name = "EC300 Plasma (900x1200)",
        PostProcessorId = "inostvor.post.ec300",
        Process = CutProcess.Plasma,
        TableWidth = 900,
        TableHeight = 1200,

        // Nema ProbeMacro i hardver je povučen — deklarirano kao bez touch-offa.
        TouchOff = TouchOffMode.None,
    };

    /// <summary>
    /// UC300ETH kontroler + UCCNC softver, plazma s FLOATING HEADOM (bez THC-a).
    /// UCCNC govori Mach3-kompatibilan dijalekt za emitirani podskup — nije
    /// poseban post (ADR-004). Touch-off prije SVAKOG probijanja radi M31 makro
    /// u UCCNC-u: spusti glavu do okidanja prekidača, postavi Z0 uz kompenzaciju
    /// hoda prekidača (switch offset). Sadržaj makroa je odgovornost UCCNC
    /// konfiguracije — G-kod samo poziva makro, strojno specifična sekvenca
    /// živi u stroju (isti princip kao THC/IHS ciklusi drugih kontrolera).
    /// </summary>
    public static MachineProfile Uc300EthPlasma { get; } = new()
    {
        Name = "UC300ETH / UCCNC Plasma (floating head)",
        PostProcessorId = "inostvor.post.mach3", // čisti Mach3 dijalekt — nije poseban post!
        Process = CutProcess.Plasma,
        Capabilities = [MachineCapability.FloatingHead], // plutajuća glava, bez THC-a

        // E1b-2: touch-off je ODREĐEN i izvodi se makroom. Sposobnost FloatingHead je opis stroja i
        // NIJE kriterij za nalaz — postoje plazme s plutajućom glavom koje kontroler referencira sam.
        TouchOff = TouchOffMode.Macro,
        ProbeMacro = "M31",
    };

    public static IReadOnlyList<MachineProfile> All { get; } =
        [Mach3Plasma, Mach3Router, Uc300EthPlasma];
}
