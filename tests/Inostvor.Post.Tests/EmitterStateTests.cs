using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Inostvor.Post.Emission;
using Inostvor.Post.Plugins;
using Inostvor.Sdk.Post;
using Shouldly;
using Xunit;

namespace Inostvor.Post.Tests;

/// <summary>
/// 042-1c — modalno stanje izvučeno iz privatnih polja u <see cref="EmitterState"/>.
///
/// <para>Refaktor NE SMIJE promijeniti nijedan bajt izlaza; to čuva šest zlatnih datoteka. Ovi testovi
/// čuvaju nešto drugo: da stanje i dalje ZNAČI isto. Zlatna datoteka pada i kad se pokvari formatiranje,
/// pa sama po sebi ne kaže je li modalnost i dalje ispravna — zato su tvrdnje ovdje izrečene izravno.</para>
///
/// <para>Ono što se NIJE promijenilo i ne smije se ovdje „usput popraviti": EC300 i dalje NE resetira
/// posmak nakon probe makroa. To je nalaz iz ADR-042 §13; popravak je otkazan jer je EC300 zamrznut
/// (§13.3). Test
/// <see cref="Ec300_NeResetiraPosmak_ZamrznutoStanje"/> ga drži vidljivim, da popravak ne
/// prođe slučajno i neprimijećeno unutar nekog drugog inkrementa.</para>
/// </summary>
public sealed class EmitterStateTests
{
    private static readonly MachineProfile ProbingPlasma = new()
    {
        Name = "Golden Probe Plasma",
        PostProcessorId = "inostvor.post.mach3",
        ProbeMacro = "M31",
        SafeZ = 10.0,
    };

    private static readonly MachineProfile PlainPlasma = new()
    {
        Name = "Plain Plasma",
        PostProcessorId = "inostvor.post.mach3",
        SafeZ = 10.0,
    };

    private static List<string> Lines(string gcode)
        => [.. gcode.Split('\n').Select(l => l.TrimEnd('\r'))];

    private static List<string> Emit(MachineProfile profile)
    {
        var plugin = new Mach3PostPlugin();
        return Lines(plugin.Create(plugin.DefaultDialect, profile).Generate(GoldenTestProgram.Build()).GCode);
    }

    // ---- Početno stanje ------------------------------------------------------------------------------

    /// <summary>
    /// Stanje nastaje prazno: nema „zadnjeg" motion koda ni posmaka, a nul-točka je ishodište. Da je
    /// ijedno od toga imalo početnu vrijednost, prvi bi redak programa mogao izostaviti nešto što stroj
    /// još ne zna.
    /// </summary>
    [Fact]
    public void NovoStanje_JePrazno()
    {
        var state = new EmitterState();

        state.LastMotionCode.ShouldBeNull();
        state.LastFeed.ShouldBeNull();
        state.WorkOrigin.ShouldBe(Point2.Origin);
    }

    /// <summary>Reset je jedina točka nastanka stanja — mora obrisati SVE, ne samo nul-točku.</summary>
    [Fact]
    public void Reset_BriseModalnoStanjeIPostavljaNulTocku()
    {
        var state = new EmitterState { LastMotionCode = "G01", LastFeed = 3000.0 };

        state.Reset(new Point2(50, 25));

        state.LastMotionCode.ShouldBeNull();
        state.LastFeed.ShouldBeNull();
        state.WorkOrigin.ShouldBe(new Point2(50, 25));
    }

    /// <summary>
    /// Dvije uzastopne emisije istim postprocesorom moraju dati identičan izlaz. Da stanje preživi poziv,
    /// druga bi emisija izostavila modalne riječi koje kontroler u novom programu nema odakle znati.
    /// </summary>
    [Fact]
    public void DvijeEmisije_IstimPostom_DajuIstiIzlaz()
    {
        var plugin = new Mach3PostPlugin();
        var post = plugin.Create(plugin.DefaultDialect, ProbingPlasma);

        var prva = post.Generate(GoldenTestProgram.Build()).GCode;
        var druga = post.Generate(GoldenTestProgram.Build()).GCode;

        druga.ShouldBe(prva);
    }

    // ---- Rotacija sustava stroja ---------------------------------------------------------------------

    /// <summary>
    /// Rotacija 0° je zadano i NE smije promijeniti račun: <c>p − nula</c>, bez trigonometrije. Ostali kutovi su točni umnošci 90°
    /// (<c>R(−θ)·(p − nula)</c>), pa su brojevi izvedeni po definiciji, a ne zaokruženi. Točka (30,20), nula (10,5) → d = (20,15).
    /// </summary>
    [Theory]
    [InlineData(0, 20.0, 15.0)]
    [InlineData(90, 15.0, -20.0)]
    [InlineData(180, -20.0, -15.0)]
    [InlineData(270, -15.0, 20.0)]
    public void ToMachine_Rotacije(int degrees, double expectedX, double expectedY)
    {
        var state = new EmitterState();
        state.Reset(new Point2(10, 5), degrees);

        var m = state.ToMachine(new Point2(30, 20));

        m.X.ShouldBe(expectedX);
        m.Y.ShouldBe(expectedY);
    }

    /// <summary>Vektor (npr. I/J luka) se samo rotira, nula ga ne pomiče.</summary>
    [Theory]
    [InlineData(0, 3.0, 4.0)]
    [InlineData(90, 4.0, -3.0)]
    [InlineData(180, -3.0, -4.0)]
    [InlineData(270, -4.0, 3.0)]
    public void ToMachineVector_SamoRotira(int degrees, double expectedX, double expectedY)
    {
        var state = new EmitterState();
        state.Reset(new Point2(100, 100), degrees);

        var v = state.ToMachineVector(3.0, 4.0);

        v.X.ShouldBe(expectedX);
        v.Y.ShouldBe(expectedY);
    }

    /// <summary>
    /// Ishodište gore lijevo, X dolje, Y udesno (primjer Ivana) = 270°: točka koja je na limu desno od nule ima Y stroja &gt; 0, a točka
    /// ispod nule (manji Y lima) ima X stroja &gt; 0.
    /// </summary>
    [Fact]
    public void Rotacija270_IshodisteGoreLijevo_XDolje_YUdesno()
    {
        var state = new EmitterState();
        state.Reset(new Point2(0, 100), 270);   // nula u gornjem lijevom kutu lima visine 100

        var desno = state.ToMachine(new Point2(30, 100));   // 30 desno od nule
        var dolje = state.ToMachine(new Point2(0, 60));     // 40 ispod nule

        desno.X.ShouldBe(0.0);
        desno.Y.ShouldBe(30.0);
        dolje.X.ShouldBe(40.0);
        dolje.Y.ShouldBe(0.0);
    }

    [Fact]
    public void Reset_BezRotacije_PostavljaNulu()
    {
        var state = new EmitterState { WorkRotationDegrees = 90 };

        state.Reset(new Point2(1, 2));

        state.WorkRotationDegrees.ShouldBe(0);
    }

    // ---- LastFeed ------------------------------------------------------------------------------------

    /// <summary>
    /// JEZGRA §13: probe makro čini posmak prljavim, pa ga svaka sekvenca mora ponovno objaviti. Ovdje
    /// se traži i to da <c>F</c> stoji na PRVOM REZNOM POTEZU sekvence — ne bilo gdje u njoj.
    /// </summary>
    [Fact]
    public void ProbeMacro_PosmakSeObjavljujeNaPrvomReznomPotezu()
    {
        var lines = Emit(ProbingPlasma);

        var prviPotezi = lines
            .Where(l => l.StartsWith("G01 ", StringComparison.Ordinal)
                     || l.StartsWith("G03 ", StringComparison.Ordinal))
            .ToList();

        prviPotezi.Count.ShouldBe(2);                                              // po jedan u svakoj sekvenci
        prviPotezi.ShouldAllBe(l => l.EndsWith("F3000", StringComparison.Ordinal));
    }

    /// <summary>
    /// Bez probe makroa posmak ostaje modalan — druga sekvenca NE ponavlja <c>F</c>. Ovo je naličje
    /// gornjeg testa: da je reset bezuvjetan, ovaj bi pao i <c>mach3_basic.tap</c> s njim.
    /// </summary>
    [Fact]
    public void BezProbeMacroa_PosmakOstajeModalan()
        => Emit(PlainPlasma).Count(l => l.Contains("F3000", StringComparison.Ordinal)).ShouldBe(1);

    /// <summary>
    /// ADR-042 §13, NEPOPRAVLJENO STANJE: EC300 nadjačava pierce sekvencu i pritom ne dira posmak, pa
    /// nakon probe makroa prvi rez ide brzinom sondiranja. EC300 je zamrznut (§13.3) pa se to NE popravlja —
    /// bez hardvera tvrdnja o tom kontroleru nije provjerljiva. Test stoji da kvar ne bude nevidljiv i da
    /// se stanje ne promijeni slučajno.
    /// </summary>
    [Fact]
    public void Ec300_NeResetiraPosmak_ZamrznutoStanje()
    {
        var plugin = new Ec300PostPlugin();
        var lines = Lines(plugin.Create(plugin.DefaultDialect, ProbingPlasma)
            .Generate(GoldenTestProgram.Build()).GCode);

        lines.Count(l => l == "M31").ShouldBe(2);                                    // probe se emitira
        lines.Count(l => l.Contains("F3000", StringComparison.Ordinal)).ShouldBe(1); // a posmak se NE obnavlja
    }

    // ---- LastMotionCode ------------------------------------------------------------------------------

    /// <summary>
    /// Modalni motion kod: unutar sekvence <c>G01</c> stoji samo na prvom potezu, a sljedeći su goli
    /// <c>X Y</c>. Fixture ima tri uzastopna linearna poteza u prvoj sekvenci.
    /// </summary>
    [Fact]
    public void ModalniMotionKod_NePonavljaSeUnutarSekvence()
    {
        var lines = Emit(ProbingPlasma);

        lines.Count(l => l.StartsWith("G01 ", StringComparison.Ordinal)).ShouldBe(1);
        lines.Count(l => l.StartsWith("X60 ", StringComparison.Ordinal)).ShouldBe(2);   // bez koda
    }

    /// <summary>
    /// Brzi hod do proboda postavlja motion kod na <c>G00</c>, pa ga prvi rezni potez sljedeće sekvence
    /// mora ponovno emitirati. Inače bi kontroler nastavio rezati u brzom hodu.
    /// </summary>
    [Fact]
    public void NakonBrzogHoda_RezniPotezPonovnoEmitiraKod()
    {
        var lines = Emit(ProbingPlasma);

        // Druga sekvenca počinje lukom; G03 je ionako drugi kod, pa se traži i sam redoslijed:
        // zadnji G00 prije njega dolazi iz pierce sekvence, dakle kod se doista promijenio.
        var luk = lines.FindIndex(l => l.StartsWith("G03 ", StringComparison.Ordinal));
        luk.ShouldBeGreaterThan(0);
        lines[luk - 1].ShouldStartWith("G00 Z");
    }

    /// <summary>
    /// Nul-točka živi u istom stanju, pa i ona mora nestati između emisija. Isti postprocesor prvo
    /// emitira lim s pomakom, zatim dio — dio ne smije naslijediti tuđu nulu.
    /// </summary>
    [Fact]
    public void NulTocka_NePreziviSljedecuEmisiju()
    {
        var plugin = new Mach3PostPlugin();
        var post = plugin.Create(plugin.DefaultDialect, ProbingPlasma);

        post.Generate(new Inostvor.Core.Abstractions.SheetProgram
        {
            SheetId = Guid.NewGuid(),
            WorkOrigin = new Point2(50, 25),
            Operations = [new Inostvor.Core.Abstractions.PlacementOperation
            {
                PlacementId = Guid.NewGuid(),
                Toolpath = GoldenTestProgram.Build(),
            }],
            Statistics = new Inostvor.Core.Abstractions.SheetStatistics(0, 0, 0, 0, 0, 0, 1),
        });

        Lines(post.Generate(GoldenTestProgram.Build()).GCode)
            .ShouldContain("G00 X10 Y15");   // neponišteno ishodište, ne X-40 Y-10
    }
}
