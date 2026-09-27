using Inostvor.Core.Model.Machines;
using Inostvor.Post.Plugins;
using Inostvor.Sdk.Post;
using Shouldly;
using Xunit;

namespace Inostvor.Post.Tests;

public sealed class PostArchitectureTests
{
    private static int Count(string text, string needle) => text.Split(needle).Length - 1;

    [Fact]
    public void FeedReset_NakonProbeMacro_SvakaSekvencaPonovoEmitiraF()
    {
        // REGRESIJA (stvarni UCCNC): nakon G31 probinga (M31) kontroler zadrzava
        // probni feed. Zato SVAKA sekvenca mora ponovno emitirati rezni F nakon
        // ProbeMacroa. Program ima 2 sekvence -> tocno 2x F3000 (jednom po sekvenci).
        var plugin = new Mach3PostPlugin();
        var profile = BuiltInMachineProfiles.Mach3Plasma with { ProbeMacro = "M31" };

        var gcode = plugin.Create(plugin.DefaultDialect, profile).Generate(GoldenTestProgram.Build()).GCode;

        Count(gcode, "M31").ShouldBe(2);      // dva pierca
        Count(gcode, "F3000").ShouldBe(2);    // feed reset -> F po svakoj sekvenci

        // Nakon svakog M31, prvi redak s F mora biti F3000 (prije prvog G01/G02/G03).
        var lines = gcode.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i] != "M31") { continue; }
            var firstFeed = lines.Skip(i).First(l => l.Contains('F', StringComparison.Ordinal));
            firstFeed.ShouldContain("F3000");
        }
    }

    [Fact]
    public void BezProbeMacro_FeedOstajeModalno_JednomZaCijeliProgram()
    {
        // Bez ProbeMacroa feed se NE resetira — modalno, jednom za cijeli program
        // (ovo cuva golden ponasanje Mach3/EC300 profila).
        var plugin = new Mach3PostPlugin();

        var gcode = plugin.Create(plugin.DefaultDialect, BuiltInMachineProfiles.Mach3Plasma)
            .Generate(GoldenTestProgram.Build()).GCode;

        Count(gcode, "F3000").ShouldBe(1);
    }

    [Fact]
    public void SafeZ_IzProfila_NeHardkodiran()
    {
        var plugin = new Mach3PostPlugin();

        var low = plugin.Create(plugin.DefaultDialect, BuiltInMachineProfiles.Mach3Plasma with { SafeZ = 8.0 })
            .Generate(GoldenTestProgram.Build()).GCode;
        var high = plugin.Create(plugin.DefaultDialect, BuiltInMachineProfiles.Mach3Plasma with { SafeZ = 45.0 })
            .Generate(GoldenTestProgram.Build()).GCode;

        low.ShouldContain("G00 Z8");
        low.ShouldNotContain("Z45");
        high.ShouldContain("G00 Z45");
    }

    [Fact]
    public void DefaultSafeZ_Razuman_10mm()
    {
        // Default spusten 30 -> 10 (30 previsoko za stvarne stolove). Podesivo po stroju.
        new MachineProfile { Name = "t", PostProcessorId = "t" }.SafeZ.ShouldBe(10.0);
    }

    [Fact]
    public void Katalog_RezolucijaPoIdu()
    {
        var catalog = new PostProcessorCatalog([new Mach3PostPlugin(), new Ec300PostPlugin()]);

        catalog.Plugins.Count.ShouldBe(2);
        catalog.Find("inostvor.post.mach3")!.DisplayName.ShouldBe("Mach3");
        catalog.Find("inostvor.post.ec300").ShouldNotBeNull();
        catalog.Find("inostvor.post.nepostoji").ShouldBeNull();
    }

    [Fact]
    public void JedanDijalekt_ViseStrojeva()
    {
        // Mach3 Plasma i Mach3 Router: ISTI plugin, različiti profili → različit G-kod.
        // Razlika je STROJNA (SafeZ) — visine su sada cut-chart (tehnologija), a program
        // ovdje nosi istu (default) tehnologiju, pa se stroj razlikuje po SafeZ-u.
        var plugin = new Mach3PostPlugin();
        var program = GoldenTestProgram.Build();

        var plasma = plugin.Create(plugin.DefaultDialect, BuiltInMachineProfiles.Mach3Plasma).Generate(program).GCode;
        var router = plugin.Create(plugin.DefaultDialect, BuiltInMachineProfiles.Mach3Router).Generate(program).GCode;

        plasma.ShouldContain("G00 Z10");    // SafeZ plazme (strojno)
        router.ShouldContain("G00 Z20");    // SafeZ routera (strojno)
        plasma.ShouldNotBe(router);
    }

    [Fact]
    public void PierceCutVisina_IzTehnologije_NeIzStroja()
    {
        // ADR-009: pierce/cut visine su cut-chart (ovise o materijalu/debljini),
        // pa žive u tehnologiji. Isti stroj + druga tehnologija → drugi Z u pierce sekvenci.
        var plugin = new Mach3PostPlugin();
        var baseProgram = GoldenTestProgram.Build();
        var program = baseProgram with
        {
            Technology = baseProgram.Technology with { PierceHeight = 6.0, CutHeight = 2.0 },
        };

        var gcode = plugin.Create(plugin.DefaultDialect, BuiltInMachineProfiles.Mach3Plasma).Generate(program).GCode;

        gcode.ShouldContain("G00 Z6");     // pierce visina iz tehnologije
        gcode.ShouldContain("G00 Z2");     // cut visina iz tehnologije
        gcode.ShouldNotContain("Z3.8");    // stara (default) pierce visina se ne koristi
    }

    /// <summary>
    /// PROMJENA ODLUKE (2026-09-27). Raniji test <c>Uc300Eth_JeMach3Profil_NePosebanPost</c> tvrdio je
    /// <c>inostvor.post.mach3</c> i bio je ispravan o JEZIKU — UCCNC i Mach3 emitiraju isto, što je i
    /// izmjereno u <c>SheetCamRepro</c> eksperimentu.
    ///
    /// <para>Ali identitet postprocesora ne označava jezik nego CILJNU PLATFORMU koju operater vozi.
    /// Stroj s UC300ETH-om i UCCNC-om ne smije u profilu pisati „Mach3". Zato je stari test zamijenjen,
    /// a ne popravljen: mijenja se odluka, ne implementacija.</para>
    /// </summary>
    [Fact]
    public void Uc300Eth_JeUccncProfil()
        => BuiltInMachineProfiles.Uc300EthPlasma.PostProcessorId.ShouldBe("inostvor.post.uccnc");

    /// <summary>
    /// Druga polovica iste odluke: vlastiti identitet NE znači vlastita implementacija. Dok se ne dokaže
    /// stvarna razlika, UCCNC i Mach3 daju isti G-kod — osim naziva u zaglavlju, koji je i smisao
    /// odvojenog identiteta.
    /// </summary>
    [Fact]
    public void Uccnc_DijeliEmitterSMach3_RazlikaJeSamoZaglavlje()
    {
        var program = GoldenTestProgram.Build();
        var profile = BuiltInMachineProfiles.Uc300EthPlasma;

        var mach3 = new Mach3PostPlugin();
        var uccnc = new UccncPostPlugin();

        var a = mach3.Create(mach3.DefaultDialect, profile).Generate(program).GCode;
        var b = uccnc.Create(uccnc.DefaultDialect, profile).Generate(program).GCode;

        a.ShouldNotBe(b);                       // zaglavlje nosi naziv posta
        Bez(a).ShouldBe(Bez(b));                // sve ostalo je znak po znak isto

        static string Bez(string gcode) => string.Join('\n',
            gcode.Split('\n').Where(l => !l.StartsWith("( Inostvor", StringComparison.Ordinal)));
    }

    [Fact]
    public void Katalog_NudiUccncPodVlastitimNazivom()
    {
        var catalog = new PostProcessorCatalog([new Mach3PostPlugin(), new UccncPostPlugin(), new Ec300PostPlugin()]);

        catalog.Find("inostvor.post.uccnc")!.DisplayName.ShouldBe("UCCNC Plasma");
    }

    [Fact]
    public void ProbeMacro_IzProfila_UPierceSekvenci()
    {
        var plugin = new Ec300PostPlugin();
        var profile = BuiltInMachineProfiles.Ec300Plasma with { ProbeMacro = "M101" };

        var gcode = plugin.Create(plugin.DefaultDialect, profile).Generate(GoldenTestProgram.Build()).GCode;

        var lines = gcode.Split('\n').ToList();
        var probeIndex = lines.IndexOf("M101");
        probeIndex.ShouldBeGreaterThan(0);
        lines[probeIndex + 1].ShouldBe("G00 Z3.8"); // probe PRIJE spuštanja na pierce visinu
    }

    [Fact]
    public void Postprocesor_NeMijenjaProgram()
    {
        // Redoslijed emitiranih sekvenci == redoslijed programa (post ne smije mijenjati CAM odluke).
        var program = GoldenTestProgram.Build();
        var plugin = new Mach3PostPlugin();

        var gcode = plugin.Create(plugin.DefaultDialect, BuiltInMachineProfiles.Mach3Plasma).Generate(program).GCode;

        gcode.IndexOf("kontura #7", StringComparison.Ordinal)
            .ShouldBeLessThan(gcode.IndexOf("kontura #9", StringComparison.Ordinal));
        program.Sequences[0].SourceContourId.ShouldBe(7); // ulaz netaknut (record immutability)
    }

    // ---- E1: ugrađeni profil je izvor iz kojeg migracija dopunjuje -----------------------------------

    /// <summary>
    /// Plutajuća glava BEZ probe makroa je besmislen profil: glava se ne bi imala čime spustiti na lim.
    /// Ovaj test čuva IZVOR iz kojeg <c>MachineProfileMigration</c> dopunjuje korisničke profile — ako
    /// ugrađeni izgubi M31, migracija tiho prestane raditi, a G-kod izađe bez touch-offa.
    ///
    /// Doseg je namjerno ograničen na ugrađene profile: oni su kod. Korisnički profil živi u bazi i
    /// nijedan test ga ne doseže — njega čuva nalaz FLOATING_HEAD_NO_PROBE.
    /// </summary>
    [Fact]
    public void UgradeniProfilSPlutajucomGlavom_ImaProbeMakro()
    {
        var floating = BuiltInMachineProfiles.All
            .Where(m => m.Has(MachineCapability.FloatingHead))
            .ToList();

        floating.ShouldNotBeEmpty();   // ako ih nema, test iznad ništa ne dokazuje
        foreach (var profile in floating)
        {
            profile.ProbeMacro.ShouldNotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public void Uc300EthPlasma_ImaM31()
        => BuiltInMachineProfiles.Uc300EthPlasma.ProbeMacro.ShouldBe("M31");
}
