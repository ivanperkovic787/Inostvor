using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// E1b-1 — odnos snimka stroja u projektu prema biblioteci.
///
/// <para><b>Nalaz iza ovoga:</b> nakon što je operater u biblioteku upisao <c>M31</c> (E1b-0), njegov
/// postojeći projekt i dalje reže bez touch-offa, jer nosi vlastiti snimak stroja. Snimak je autoritet po
/// ADR-031/033 i to je namjerno — ali razlika mora biti VIDLJIVA, a ne tiha.</para>
///
/// <para>Ovaj sloj samo USPOREĐUJE. Ne mijenja projekt; promjena je izričita odluka korisnika (E1b-4).</para>
/// </summary>
public sealed class MachineApplicationTests
{
    private static readonly Guid ProfileId = Guid.Parse("a9f7bda9-eeb3-4993-b8ba-e7bca6232871");

    private static MachineProfile Profile() => new()
    {
        Id = ProfileId,
        Name = "UC300ETH Plasma",
        PostProcessorId = "inostvor.post.mach3",
        Process = CutProcess.Plasma,
        SafeZ = 30.0,
        ProbeMacro = "",
    };

    private static Part PartWith(MachineProfile? machine) => new()
    {
        Name = "Pozicija 1",
        Source = PartSource.FromDxf(Guid.NewGuid()),
        Machine = machine,
    };

    private static MachineProfileState? State(MachineProfile? snapshot, params MachineProfile[] library)
        => MachineApplication.Resolve(PartWith(snapshot), library);

    // ---- Current -------------------------------------------------------------------------------------

    [Fact]
    public void IstiSnimakIProfil_JeCurrent()
        => State(Profile(), Profile()).ShouldBe(MachineProfileState.Current);

    /// <summary>
    /// NAMJERNA I PROTUINTUITIVNA POSLJEDICA (E1b-2): <c>TouchOff</c> nije dio proizvodne usporedbe, pa
    /// promjena samo tog polja NE čini snimak zastarjelim.
    ///
    /// <para>Ispravno je jer <c>TouchOff</c> ne mijenja nijedan redak G-koda — emisija ovisi isključivo o
    /// <c>ProbeMacro</c>. Ali lako se pročita kao propust, pa stoji zaključano testom: tko ovo ikad
    /// promijeni, mijenja odluku, a ne popravlja previd.</para>
    /// </summary>
    [Fact]
    public void PromijenjenSamoTouchOff_OstajeCurrent()
        => State(Profile(), Profile() with { TouchOff = TouchOffMode.Macro })
            .ShouldBe(MachineProfileState.Current);

    // ---- Stale: polja koja post STVARNO čita ---------------------------------------------------------

    [Fact]
    public void PromijenjenSafeZ_JeStale()
        => State(Profile(), Profile() with { SafeZ = 10.0 }).ShouldBe(MachineProfileState.Stale);

    [Fact]
    public void PromijenjenPostProcessorId_JeStale()
        => State(Profile(), Profile() with { PostProcessorId = "inostvor.post.ec300" })
            .ShouldBe(MachineProfileState.Stale);

    /// <summary>JEZGRA INKREMENTA: upravo ovo je Ivanov slučaj nakon E1b-0.</summary>
    [Fact]
    public void PromijenjenProbeMacro_JeStale()
        => State(Profile(), Profile() with { ProbeMacro = "M31" }).ShouldBe(MachineProfileState.Stale);

    /// <summary>
    /// ADR-046 §5.4: prag re-referenciranja mijenja BROJ sondiranja u programu, dakle je dio proizvodnog
    /// identiteta stroja.
    ///
    /// <para>Provjerava se SIMETRIČNO, u oba smjera. Razlog: <c>0</c> nije „nepostavljeno" nego valjana
    /// vrijednost sa značenjem „prije svakog proboda". Kad bi se tretirao kao odsutnost, prijelaz
    /// <c>250 → 0</c> tiho bi prošao kao „ništa se nije promijenilo", a to je promjena koja brojku
    /// sondiranja vraća na najveću moguću.</para>
    /// </summary>
    [Theory]
    [InlineData(0.0, 250.0)]
    [InlineData(250.0, 0.0)]
    [InlineData(250.0, 75.0)]
    public void PromijenjenPragReference_JeStale(double snimak, double biblioteka)
        => State(Profile() with { ReferenceDistanceMm = snimak },
                 Profile() with { ReferenceDistanceMm = biblioteka })
            .ShouldBe(MachineProfileState.Stale);

    [Theory]
    [InlineData(0.0)]
    [InlineData(250.0)]
    public void IstiPragReference_OstajeCurrent(double prag)
        => State(Profile() with { ReferenceDistanceMm = prag },
                 Profile() with { ReferenceDistanceMm = prag })
            .ShouldBe(MachineProfileState.Current);

    [Fact]
    public void PromijenjenNaziv_JeStale()
        => State(Profile(), Profile() with { Name = "UC300ETH / UCCNC Plasma (floating head)" })
            .ShouldBe(MachineProfileState.Stale);

    // ---- Unknown -------------------------------------------------------------------------------------

    [Fact]
    public void IdKojegNemaUBiblioteci_JeUnknown()
        => State(Profile(), Profile() with { Id = Guid.NewGuid() }).ShouldBe(MachineProfileState.Unknown);

    [Fact]
    public void PraznaBiblioteka_JeUnknown()
        => State(Profile()).ShouldBe(MachineProfileState.Unknown);

    /// <summary>
    /// UGOVOR, ne implementacijski detalj: <c>Unknown</c> se NE SMIJE svesti na <c>Stale</c>.
    ///
    /// <para>Popravak je različit — kod <c>Stale</c> postoji profil koji se primjenjuje, kod
    /// <c>Unknown</c> ga nema, pa bi ponuda „Primijeni trenutni profil" bila lažna.</para>
    /// </summary>
    [Fact]
    public void Unknown_NijeStale()
    {
        var stranac = Profile() with { Id = Guid.NewGuid() };

        State(Profile(), stranac).ShouldBe(MachineProfileState.Unknown);
        MachineApplication.IsStale(PartWith(Profile()), [stranac]).ShouldBeFalse();
    }

    /// <summary>Traženje ide po stabilnom Id-u (ADR-006) — preimenovanje ne smije dati <c>Unknown</c>.</summary>
    [Fact]
    public void Preimenovan_JeStaleAneUnknown()
        => State(Profile(), Profile() with { Name = "Drugo ime" }).ShouldBe(MachineProfileState.Stale);

    /// <summary>Profil se nalazi i kad biblioteka nosi više strojeva.</summary>
    [Fact]
    public void BirajIzViseProfila_PoIdu()
    {
        var drugi = Profile() with { Id = Guid.NewGuid(), Name = "Mach3 Plasma" };

        State(Profile(), drugi, Profile() with { ProbeMacro = "M31" }, drugi)
            .ShouldBe(MachineProfileState.Stale);
    }

    // ---- Neklasificiran dio --------------------------------------------------------------------------

    /// <summary>
    /// Dio bez stroja nema snimak koji bi se s nečim uspoređivao — to je ODSUTNOST stanja, ne stanje.
    /// Zato <c>null</c>, a ne <c>Unknown</c>: <c>Unknown</c> znači „imam snimak, ali mu ne znam profil".
    /// </summary>
    [Fact]
    public void BezStroja_NemaStanja()
        => State(null, Profile()).ShouldBeNull();

    [Fact]
    public void BezStroja_NijeStale()
        => MachineApplication.IsStale(PartWith(null), [Profile()]).ShouldBeFalse();

    // ---- IsStale kao praktični oblik -----------------------------------------------------------------

    [Fact]
    public void IsStale_PratiResolve()
    {
        var biblioteka = new[] { Profile() with { ProbeMacro = "M31" } };

        MachineApplication.IsStale(PartWith(Profile()), biblioteka).ShouldBeTrue();
        MachineApplication.IsStale(PartWith(Profile() with { ProbeMacro = "M31" }), biblioteka).ShouldBeFalse();
    }
}
