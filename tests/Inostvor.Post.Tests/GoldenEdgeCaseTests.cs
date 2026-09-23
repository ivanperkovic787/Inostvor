using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Inostvor.Post.Plugins;
using Inostvor.Sdk.Post;
using Shouldly;
using Xunit;

namespace Inostvor.Post.Tests;

/// <summary>
/// 042-1a — ŠIRENJE ZLATNE MREŽE NA RUBOVE, PRIJE nego se dirne emisijski model.
///
/// <para><b>Zašto prvo ovo:</b> ADR-042 §14.3 traži da deklarativna sekvenca proizvede BAJT-IDENTIČAN izlaz
/// kao današnja proceduralna. Ta tvrdnja vrijedi točno onoliko koliko je široka mreža kojom se mjeri —
/// a postojeći goldeni (<c>mach3_basic</c>, <c>ec300_basic</c>) pokrivaju samo najjednostavniji put.</para>
///
/// <para><b>Što im je nedostajalo:</b> <c>mach3_basic</c> koristi <c>Mach3Plasma</c>, koji ima PRAZAN
/// <c>ProbeMacro</c>. Zato u toj zlatnoj datoteci nema ni <c>M31</c> ni njegove nuspojave — reseta modalnog
/// posmaka. Upravo ta nuspojava je razlog postojanja ADR-042 §13: EC300 ju je prepisivanjem sekvence izgubio
/// i nije ju mogao vratiti, jer je polje <c>private</c>. Dakle rub koji novi model najlakše može tiho
/// pokvariti dosad NIJE bio pokriven bajt-testom.</para>
///
/// <para>Ovi testovi NE mijenjaju ništa u produkciji. Oni su mjerilo; promjena dolazi u 042-1b…1f.</para>
/// </summary>
public sealed class GoldenEdgeCaseTests
{
    /// <summary>
    /// Plazma s plutajućom glavom — isti stroj kao ugrađeni <c>Uc300EthPlasma</c> po svemu što emisija čita
    /// (<c>ProbeMacro</c>, <c>SafeZ</c>). Fiksiran OVDJE, a ne preuzet iz <c>BuiltInMachineProfiles</c>, da
    /// promjena ugrađenog profila ne pomakne zlatnu datoteku — golden mjeri EMITTER, ne katalog strojeva.
    /// </summary>
    private static readonly MachineProfile ProbingPlasma = new()
    {
        Name = "Golden Probe Plasma",
        PostProcessorId = "inostvor.post.mach3",
        ProbeMacro = "M31",
        SafeZ = 10.0,
    };

    private static IPostProcessor Post()
    {
        var plugin = new Mach3PostPlugin();
        return plugin.Create(plugin.DefaultDialect, ProbingPlasma);
    }

    // ---- Rub 1: ProbeMacro i njegova nuspojava -------------------------------------------------------

    /// <summary>
    /// JEZGRA 042-1a. Hvata i sam <c>M31</c> i ono što se NE vidi u jednom retku: da se <c>F</c> ponovno
    /// emitira nakon sondiranja. Bez ovog goldena deklarativna sekvenca mogla bi ispustiti reset posmaka i
    /// proći sve ostale testove — a stroj bi prvi rez vozio probnom brzinom.
    /// </summary>
    [Fact]
    public void Mach3_SProbeMacroom_GoldenFile_BajtIdentican()
        => Post().Generate(GoldenTestProgram.Build()).GCode
            .ShouldBe(GoldenFileLocator.Read("mach3_probe.tap"));

    /// <summary>
    /// Ista tvrdnja, ali NEOVISNA o zlatnoj datoteci — da se pri budućem „blessanju" goldena ne izgubi
    /// razlog zbog kojeg postoji. Svaka od dvije sekvence mora nositi svoj <c>F</c>.
    /// </summary>
    [Fact]
    public void ProbeMacro_ResetiraModalniPosmak_SvakaSekvencaImaF()
    {
        var lines = Post().Generate(GoldenTestProgram.Build()).GCode
            .Split('\n').Select(l => l.TrimEnd('\r')).ToList();

        lines.Count(l => l == "M31").ShouldBe(2);                                    // dva proboda
        lines.Count(l => l.Contains("F3000", StringComparison.Ordinal)).ShouldBe(2); // i dva posmaka
    }

    // ---- Rub 2: lim + nul-točka (korak C) ------------------------------------------------------------

    /// <summary>
    /// Lim s dvije operacije i nul-točkom IZVAN ishodišta. Pokriva drugi put kroz emitter
    /// (<c>Generate(SheetProgram)</c>) i oduzimanje <c>WorkOrigin</c> pri emisiji — čega u
    /// <c>mach3_basic</c> uopće nema.
    /// </summary>
    [Fact]
    public void Lim_SNulTockom_GoldenFile_BajtIdentican()
        => Post().Generate(Sheet(new Point2(50, 25))).GCode
            .ShouldBe(GoldenFileLocator.Read("mach3_sheet_origin.tap"));

    /// <summary>
    /// U INKREMENTALNOM režimu (današnji default) <c>I</c>/<c>J</c> su vektor od početka luka do središta,
    /// pa se pomak ishodišta pokrati i nul-točka ih ne smije dirati.
    ///
    /// <para>042-1b: ime je namjerno suženo. Dok je postojao samo jedan režim, „nul-točka ne dira I/J" je
    /// izgledalo kao opće pravilo emittera — ono to nije, nego posljedica IZBORA režima. U apsolutnom
    /// režimu vrijedi točno suprotno (vidi <see cref="Apsolutni_IJ_PratiNulTocku"/>), pa bi stara,
    /// neograničena tvrdnja bila kriva na pola dijalekata.</para>
    /// </summary>
    [Fact]
    public void Inkrementalni_IJ_NeOvisiONulTocki()
    {
        // SAMO I/J riječi iz lučnih redaka. Cijeli redak ne valja usporediti: X/Y se s nul-točkom
        // mijenjaju po definiciji, pa bi test padao upravo kad radi ono što treba.
        static List<string> Ij(string gcode) =>
            [.. gcode.Split('\n')
                .Select(l => l.TrimEnd('\r'))
                .Where(l => l.StartsWith("G02 ", StringComparison.Ordinal)
                         || l.StartsWith("G03 ", StringComparison.Ordinal))
                .SelectMany(l => l.Split(' ').Where(w => w is ['I' or 'J', ..]))];

        var bez = Ij(Post().Generate(Sheet(Point2.Origin)).GCode);
        var sNulom = Ij(Post().Generate(Sheet(new Point2(50, 25))).GCode);

        bez.ShouldNotBeEmpty();   // fixture doista ima luk
        sNulom.ShouldBe(bez);
    }

    // ---- Rub 4: apsolutno središte luka (042-1b) -----------------------------------------------------

    /// <summary>Mach3 dijalekt prebačen u apsolutni režim — jedina razlika prema <c>Post()</c>.</summary>
    private static IPostProcessor AbsolutePost(string modeCode = "G90.1")
    {
        var plugin = new Mach3PostPlugin();
        return plugin.Create(
            plugin.DefaultDialect with { ArcCenterMode = ArcCenterMode.Absolute, ArcCenterModeCode = modeCode },
            ProbingPlasma);
    }

    /// <summary>
    /// Apsolutni režim: <c>I</c>/<c>J</c> su koordinate središta (100, 10), ne više vektor (0, 10).
    /// Modalna naredba stoji u zaglavlju, odmah iza <c>G21 G90</c>.
    /// </summary>
    [Fact]
    public void ApsolutniLuk_GoldenFile_BajtIdentican()
        => AbsolutePost().Generate(GoldenTestProgram.Build()).GCode
            .ShouldBe(GoldenFileLocator.Read("mach3_abs_arc.tap"));

    /// <summary>
    /// ZRCALNA tvrdnja inkrementalnoj: kad je središte APSOLUTNA koordinata, ono je položaj kao X/Y i
    /// nul-točka lima MORA ući u njega. Ovo je jača provjera od traženja niza <c>G90.1</c> u izlazu —
    /// mjeri značenje koordinata, a ne to je li naredba emitirana.
    /// </summary>
    [Fact]
    public void Apsolutni_IJ_PratiNulTocku()
    {
        static string Arc(string gcode) =>
            gcode.Split('\n').Select(l => l.TrimEnd('\r'))
                 .First(l => l.StartsWith("G03 ", StringComparison.Ordinal));

        // Središte luka je (100, 10); nul-točka (50, 25) → I 50, J -15.
        Arc(AbsolutePost().Generate(Sheet(Point2.Origin)).GCode).ShouldContain("I100 J10");
        Arc(AbsolutePost().Generate(Sheet(new Point2(50, 25))).GCode).ShouldContain("I50 J-15");
    }

    /// <summary>
    /// Apsolutni režim BEZ modalne naredbe je proturječje: kontroler ostaje u inkrementalnom defaultu i
    /// čita koordinate središta kao pomake — luk odleti, a baklja je upaljena. G-kod se svejedno generira
    /// (dijalekt je podatak, ne validator), ali NE SMIJE proći tiho.
    /// </summary>
    [Fact]
    public void ApsolutniBezModalneNaredbe_DajeUpozorenje()
    {
        var result = AbsolutePost(modeCode: "").Generate(GoldenTestProgram.Build());

        result.GCode.ShouldNotBeEmpty();                     // nema tvrdog bloka — program postoji
        result.Warnings.ShouldHaveSingleItem().ShouldContain("G90.1");
    }

    /// <summary>Ispravno konfiguriran dijalekt nema što prijaviti — inače bi upozorenje postalo šum.</summary>
    [Fact]
    public void IspravnaKonfiguracija_BezUpozorenja()
    {
        AbsolutePost().Generate(GoldenTestProgram.Build()).Warnings.ShouldBeEmpty();
        Post().Generate(GoldenTestProgram.Build()).Warnings.ShouldBeEmpty();
    }

    private static SheetProgram Sheet(Point2 workOrigin) => new()
    {
        // Id-evi se NE emitiraju (zaglavlje nosi samo POST/MACHINE/SEQUENCES/CUTLENGTH/TOTALTIME), pa
        // golden ostaje determinističan i bez fiksiranih Guidova.
        SheetId = Guid.NewGuid(),
        WorkOrigin = workOrigin,
        Operations =
        [
            new PlacementOperation { PlacementId = Guid.NewGuid(), Toolpath = GoldenTestProgram.Build() },
            new PlacementOperation { PlacementId = Guid.NewGuid(), Toolpath = GoldenTestProgram.Build() },
        ],
        Statistics = new SheetStatistics(0.0, 0.0, 0.0, 0.0, 0.0, 0, 2),
    };

    // ---- Rub 3: operaterska pauza (ADR-027) ---------------------------------------------------------

    /// <summary>
    /// Pauza je vlastita PODSEKVENCA (dizanje na <c>SafeZ</c>, komentar, <c>M0</c>) i u 042-1d postaje
    /// zaseban korak. Bez goldena njezin bi se oblik mogao tiho promijeniti — npr. izgubiti dizanje na
    /// sigurnu visinu, što je jedino što pauzu i čini sigurnom.
    ///
    /// <para>Fixture je NAMJERNO zaseban, a ne <c>GoldenTestProgram</c>: pauzu planira <c>PausePlanner</c>
    /// po akumuliranom vremenu, pa bi golden nad programom od pet sekundi visio o zaokruživanju. Uz posmak
    /// 60 mm/min vrijedi 1 mm = 1 s i aritmetika je očita — isti obrazac koji već koristi
    /// <c>OperatorPausePostTests</c>.</para>
    /// </summary>
    [Fact]
    public void Pauza_GoldenFile_BajtIdentican()
    {
        // 3 × 180.6 s, interval 5 min (300 s): #0 = 180.6 < 300; #1 = 361.2 >= 300 → pauza NAKON druge
        // sekvence; treća je zadnja pa pauzu po ADR-027 ne dobiva. Jedna pauza, na granici sekvenci 2 i 3.
        var gcode = Post()
            .Generate(PausesProgram(), new PausePolicy { Enabled = true, IntervalMinutes = 5 })
            .GCode;

        gcode.ShouldBe(GoldenFileLocator.Read("mach3_pause.tap"));
    }

    private static ToolpathProgram PausesProgram()
    {
        // 1 mm = 1 s pri posmaku 60 mm/min → svaka sekvenca je 180 s reza.
        //
        // PAŽNJA na dva RAZLIČITA PierceTime-a: emisija (G04 P) čita tehnologiju, koja je ovdje 0, ali
        // PausePlanner po T2 čita CutSequence.PierceTime, koji ima vlastiti default 0.6 i NIJE vezan uz
        // tehnologiju. Akumulacija je zato 180.6 po sekvenci, a zlatna datoteka svejedno nosi G04 P0.
        static CutSequence Seq(int id, double seconds) => new(id, new Point2(0, 0),
            [new CutMove(new LineSeg(new Point2(0, 0), new Point2(seconds, 0)), MoveKind.Cut, 60.0)]);

        CutSequence[] sequences = [Seq(7, 180), Seq(9, 180), Seq(11, 180)];

        return new ToolpathProgram(
            sequences,
            [.. sequences.Select(_ => new RapidMove(new Point2(0, 0), new Point2(0, 0)))],
            TechnologySettings.Default with { PierceTime = 0.0, RapidRate = 60.0 },
            new ToolpathStatistics(0, 0, 0, 0, 0, sequences.Length));
    }
}
