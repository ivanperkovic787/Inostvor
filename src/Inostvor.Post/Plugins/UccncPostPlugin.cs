using Inostvor.Core.Model.Machines;
using Inostvor.Post.Emission;
using Inostvor.Sdk.Post;

namespace Inostvor.Post.Plugins;

/// <summary>
/// UCCNC (CNCdrive) — ciljna UPRAVLJAČKA PLATFORMA, ne zaseban G-code jezik.
///
/// <para><b>Zašto postoji iako emitira isto što i Mach3:</b> identitet postprocesora označava sustav koji
/// korisnik doista vozi. Operater s UC300ETH-om i UCCNC-om ne smije u profilu stroja morati odabrati
/// „Mach3" samo zato što se dva sustava trenutno slažu u izlazu. Isto će vrijediti za LinuxCNC,
/// Torchmate, FireControl, MASSO — svaki dobiva vlastiti identitet, a implementaciju dijeli dok se ne
/// pokaže stvarna razlika.</para>
///
/// <para><b>Na čemu ta odluka počiva:</b> mjerenje, ne pretpostavka. Pet SheetCAM plazma postova
/// (Mach3, UCCNC, Mach3 no Z, Mach3 THC pre-pierce, UCCNC + scriber) provučeno je kroz isti ulaz
/// (<c>tests/Inostvor.Post.Tests/SheetCamRepro</c>, artefakti u <c>artifacts/sheetcam-repro</c>).
/// Rezultat: nijedna razlika nije razlika u jeziku kontrolera. Jedina dijalektna stavka bila je
/// IZOSTAVLJENA deklaracija <c>G91.1</c> u jednom postu, dok su sve ostale razlike bile oprema stroja,
/// procesna odluka ili puki zapis iste naredbe.</para>
///
/// <para><b>Kad se ovo smije razići od Mach3:</b> tek kad se za UCCNC dokaže stvarna razlika u
/// reprezentaciji ili sekvenci. Tada se ovdje nadjačava <c>PierceSequence</c> — točno kao što
/// <see cref="Ec300PostPlugin"/> radi za jedan dodatni <c>G04</c> — bez diranja jezgre. Do tada
/// dijeljenje <see cref="GCodePostBase"/> nije lijenost nego iskaz da razlike nema.</para>
/// </summary>
internal sealed class UccncPostPlugin : IPostProcessorPlugin
{
    public string Id => "inostvor.post.uccnc";

    /// <summary>
    /// „Plasma", ne samo „UCCNC": birač mora reći i platformu i proces, jer isti kontroler vozi i
    /// router i laser, a njihove bi sekvence bile druge.
    /// </summary>
    public string DisplayName => "UCCNC Plasma";

    /// <summary>
    /// Jedina razlika u izlazu prema Mach3 je <c>Name</c>, koji ulazi u komentar zaglavlja preko
    /// <c>{POST}</c>. Namjerno: program koji dođe do stroja treba reći za koji je sustav generiran.
    /// </summary>
    public GCodeDialect DefaultDialect { get; } = new()
    {
        Name = "UCCNC",
        FileExtension = ".tap",
        Decimals = 3,
        HeaderLines =
        [
            "( Inostvor - {POST} - {MACHINE} )",
            "( Sekvenci: {SEQUENCES} | Rez: {CUTLENGTH} mm | Vrijeme: {TOTALTIME} s )",
        ],
        FooterLines = ["M05", "M30"],
    };

    public IPostProcessor Create(GCodeDialect dialect, MachineProfile profile)
        => new GCodePostBase(dialect, profile);
}
