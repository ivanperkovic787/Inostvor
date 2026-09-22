using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// E1 — dopuna postojećih profila iz ugrađenih predložaka.
///
/// <para><b>Nalaz (Ivan):</b> G-kod za plazmu s plutajućom glavom izlazio je bez <c>M31</c>. Postprocesor je
/// bio ispravan; profil u korisnikovoj biblioteci nije imao <c>ProbeMacro</c>, jer se biblioteka puni
/// ugrađenim profilima SAMO na prvom pokretanju. M31 je bio simptom — problem je migracija podataka između
/// verzija.</para>
///
/// <para>Težište ovih testova je na onome što se NE SMIJE dogoditi: korisnikova vrijednost se ne prepisuje,
/// numerička polja se ne diraju, i profil bez plutajuće glave ne dobiva tuđi makro.</para>
/// </summary>
public sealed class MachineProfileMigrationTests
{
    /// <summary>Današnji ugrađeni predložak — plutajuća glava + M31 (zrcali <c>Uc300EthPlasma</c>).</summary>
    private static readonly MachineProfile FloatingHeadTemplate = new()
    {
        Name = "UC300ETH / UCCNC Plasma (floating head)",
        PostProcessorId = "inostvor.post.mach3",
        Process = CutProcess.Plasma,
        Capabilities = [MachineCapability.FloatingHead],
        ProbeMacro = "M31",
        SafeZ = 10.0,
    };

    /// <summary>Plazma BEZ plutajuće glave — nema probe makroa (zrcali <c>Mach3Plasma</c>).</summary>
    private static readonly MachineProfile PlainPlasmaTemplate = new()
    {
        Name = "Mach3 Plasma",
        PostProcessorId = "inostvor.post.mach3",
        Process = CutProcess.Plasma,
    };

    private static readonly MachineProfile RouterTemplate = new()
    {
        Name = "Mach3 Router",
        PostProcessorId = "inostvor.post.mach3",
        Process = CutProcess.Router,
        SafeZ = 20.0,
    };

    private static readonly IReadOnlyList<MachineProfile> BuiltIns =
        [PlainPlasmaTemplate, RouterTemplate, FloatingHeadTemplate];

    /// <summary>Zastarjeli zapis kakav stoji u korisnikovoj bazi: ime iz starije verzije, svoj SafeZ.</summary>
    private static MachineProfile Stored(string probe = "", double safeZ = 30.0) => new()
    {
        Name = "UC300ETH Plasma",
        PostProcessorId = "inostvor.post.mach3",
        Process = CutProcess.Plasma,
        Capabilities = [MachineCapability.FloatingHead],
        ProbeMacro = probe,
        SafeZ = safeZ,
    };

    // ---- Dopuna --------------------------------------------------------------------------------------

    [Fact]
    public void PrazanProbeMacro_DobivaMakroIzPredloska()
        => MachineProfileMigration.Fill(Stored(), BuiltIns).ProbeMacro.ShouldBe("M31");

    /// <summary>Idempotentno: drugi prolaz nad već dopunjenim profilom ne mijenja ništa.</summary>
    [Fact]
    public void VecDopunjen_DrugiProlazNeMijenjaNista()
    {
        var once = MachineProfileMigration.Fill(Stored(), BuiltIns);

        MachineProfileMigration.Fill(once, BuiltIns).ShouldBe(once);
    }

    // ---- JEZGRA: korisnikova vrijednost je zakon -----------------------------------------------------

    [Fact]
    public void IstiMakro_OstajeIsti()
        => MachineProfileMigration.Fill(Stored(probe: "M31"), BuiltIns).ProbeMacro.ShouldBe("M31");

    /// <summary>
    /// VLASTITI makro se NE prepisuje ugrađenim. Operater koji je upisao svoju naredbu donio je odluku o
    /// stroju; migracija koja bi je pregazila tiho bi promijenila ono što izlazi na stol.
    /// </summary>
    [Fact]
    public void VlastitiMakro_NijePregazen()
        => MachineProfileMigration.Fill(Stored(probe: "MOJ_PROBE"), BuiltIns).ProbeMacro.ShouldBe("MOJ_PROBE");

    /// <summary>
    /// SafeZ se NE dira, iako današnji predložak nosi 10. Broj nema stanje „nije zadano" — 30 je odluka,
    /// a ne praznina, pa dopuna nad njim nije moguća bez pogađanja.
    /// </summary>
    [Fact]
    public void SafeZ_OstajeKorisnikov()
        => MachineProfileMigration.Fill(Stored(safeZ: 30.0), BuiltIns).SafeZ.ShouldBe(30.0);

    [Fact]
    public void Dopuna_NeDiraOstalaPolja()
    {
        var stored = Stored();

        var filled = MachineProfileMigration.Fill(stored, BuiltIns);

        filled.ShouldBe(stored with { ProbeMacro = "M31" });   // razlika je TOČNO jedno polje
    }

    // ---- Spajanje: kome makro NE pripada -------------------------------------------------------------

    /// <summary>Bez plutajuće glave nema touch-offa — profil ne smije pokupiti tuđi makro.</summary>
    [Fact]
    public void BezPlutajuceGlave_NeDobivaMakro()
    {
        var stored = Stored() with { Capabilities = [] };

        MachineProfileMigration.Fill(stored, BuiltIns).ProbeMacro.ShouldBe("");
    }

    /// <summary>Glodalica dijeli dijalekt s plazmom — spajanje mora gledati i proces, ne samo postprocesor.</summary>
    [Fact]
    public void Router_NeDobivaPlazmeniMakro()
    {
        var stored = Stored() with { Process = CutProcess.Router };

        MachineProfileMigration.Fill(stored, BuiltIns).ProbeMacro.ShouldBe("");
    }

    [Fact]
    public void DrugiPostprocesor_NeDobivaMakro()
    {
        var stored = Stored() with { PostProcessorId = "inostvor.post.ec300" };

        MachineProfileMigration.Fill(stored, BuiltIns).ProbeMacro.ShouldBe("");
    }

    // ---- Cijela biblioteka ---------------------------------------------------------------------------

    /// <summary>Vraćaju se SAMO izmijenjeni — pozivatelj ne smije nepotrebno pisati u bazu.</summary>
    [Fact]
    public void FillAll_VracaSamoIzmijenjene()
    {
        var library = new[] { Stored(), Stored(probe: "M31"), PlainPlasmaTemplate };

        var changed = MachineProfileMigration.FillAll(library, BuiltIns);

        changed.Count.ShouldBe(1);
        changed[0].ProbeMacro.ShouldBe("M31");
        changed[0].Name.ShouldBe("UC300ETH Plasma");
    }

    [Fact]
    public void FillAll_BezPromjena_VracaPrazno()
        => MachineProfileMigration.FillAll([Stored(probe: "M31")], BuiltIns).ShouldBeEmpty();
}
