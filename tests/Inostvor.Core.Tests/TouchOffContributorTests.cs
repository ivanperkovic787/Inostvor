using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// E1b-2 — nalaz o touch-offu, ISPISAN IZNOVA.
///
/// <para><b>Zašto stare tvrdnje nisu prenesene:</b> ovaj je razred prije provjeravao uvjet
/// „<c>FloatingHead</c> i prazan <c>ProbeMacro</c>". Taj uvjet više ne postoji — i to ne zato što je
/// implementacija promijenjena, nego zato što je bio KRIV. Promašivao je upravo profil zbog kojeg je
/// nastao (zatečeni <c>UC300ETH Plasma</c> ne deklarira nijednu sposobnost, pa je brana šutjela dok je
/// stroj rezao bez sondiranja), a proširenje na „svaka plazma bez makroa" dalo bi lažne nalaze na
/// strojevima koji sondu doista nemaju.</para>
///
/// <para>Nova tvrdnja je o DEKLARACIJI: <see cref="MachineProfile.TouchOff"/> razlikuje neodređeno,
/// namjerno bez touch-offa i deklarirano-ali-nepotpuno. Testovi zato mjere ta tri stanja, a ne
/// sposobnosti stroja.</para>
/// </summary>
public sealed class TouchOffContributorTests
{
    private static MachineProfile Machine(
        TouchOffMode touchOff, string probe = "", bool floatingHead = false, string name = "UC300ETH Plasma") => new()
    {
        Name = name,
        PostProcessorId = "inostvor.post.mach3",
        Process = CutProcess.Plasma,
        Capabilities = floatingHead ? [MachineCapability.FloatingHead] : [],
        TouchOff = touchOff,
        ProbeMacro = probe,
    };

    private static ReportContext Context(params MachineProfile[] machines) => new()
    {
        Scope = ReportScope.Job,
        Job = new JobResult
        {
            Parts = [.. machines.Select((m, i) => new JobPartResult
            {
                Part = new Part
                {
                    Name = FormattableString.Invariant($"Dio {i + 1}"),
                    Source = PartSource.FromDxf(Guid.NewGuid()),
                    Machine = m,
                },
                Result = new PartResult
                {
                    PartId = Guid.NewGuid(),
                    Validation = new ValidationReport([]),
                    Contours = [],
                    Review = [],
                },
            })],
        },
    };

    private static IReadOnlyList<Inostvor.Core.Model.Review.ManufacturingFinding> Warn(params MachineProfile[] m)
        => new TouchOffContributor().Contribute(Context(m)).Warnings;

    // ---- Tri stanja deklaracije ----------------------------------------------------------------------

    /// <summary>
    /// JEZGRA INKREMENTA: zatečeni profil bez izričite odluke. Ovo je Ivanov `UC300ETH Plasma` — nema
    /// sposobnosti, nema makroa, i po starom uvjetu nije davao nikakav nalaz.
    /// </summary>
    [Fact]
    public void NotSet_DajeNalaz()
    {
        var finding = Warn(Machine(TouchOffMode.NotSet)).ShouldHaveSingleItem();

        finding.Code.ShouldBe(TouchOffContributor.NotSetCode);
        finding.Severity.ShouldBe(ValidationSeverity.Warning);
    }

    /// <summary>Namjerno bez touch-offa je LEGITIMNO — inače bi upozorenje postalo šum koji se ignorira.</summary>
    [Fact]
    public void None_NemaNalaza()
        => Warn(Machine(TouchOffMode.None)).ShouldBeEmpty();

    [Fact]
    public void Macro_SMakroom_NemaNalaza()
        => Warn(Machine(TouchOffMode.Macro, probe: "M31")).ShouldBeEmpty();

    /// <summary>
    /// Deklarirano sondiranje bez naredbe je nepotpuna konfiguracija — i to DRUGI propust od neodređenog,
    /// s drugim popravkom, pa nosi vlastiti kod.
    /// </summary>
    [Fact]
    public void Macro_BezMakroa_DajeDrugiNalaz()
        => Warn(Machine(TouchOffMode.Macro)).ShouldHaveSingleItem()
            .Code.ShouldBe(TouchOffContributor.MacroMissingCode);

    // ---- Sposobnosti NISU kriterij -------------------------------------------------------------------

    /// <summary>
    /// Plutajuća glava ne određuje ništa: postoje kontroleri koji je referenciraju vlastitim ciklusom.
    /// Da je sposobnost ostala kriterij, ovo bi dalo lažan nalaz.
    /// </summary>
    [Fact]
    public void PlutajucaGlava_SNone_NemaNalaza()
        => Warn(Machine(TouchOffMode.None, floatingHead: true)).ShouldBeEmpty();

    /// <summary>I obrnuto: odsutnost sposobnosti ne opravdava neodređenu odluku.</summary>
    [Fact]
    public void BezPlutajuceGlave_SNotSet_DajeNalaz()
        => Warn(Machine(TouchOffMode.NotSet, floatingHead: false)).Count.ShouldBe(1);

    // ---- Poruka i grupiranje -------------------------------------------------------------------------

    /// <summary>
    /// Poruka mora reći i ŠTO nedostaje i KAKVA JE POSLJEDICA — inače operater vidi kod nalaza i ne zna
    /// treba li ga shvatiti ozbiljno. Provjerava se sadržaj, ne točan tekst.
    /// </summary>
    [Fact]
    public void Poruka_ImenujeStrojIPosljedicu()
    {
        var message = Warn(Machine(TouchOffMode.NotSet)).ShouldHaveSingleItem().Message;

        message.ShouldContain("UC300ETH Plasma");
        message.ShouldContain("nule");
    }

    /// <summary>Deset pozicija na ISTOM stroju je jedan propust — grupira se po stroju.</summary>
    [Fact]
    public void ViseDijelovaIstiStroj_JedanNalaz()
    {
        var machine = Machine(TouchOffMode.NotSet);

        Warn(machine, machine, machine).Count.ShouldBe(1);
    }

    [Fact]
    public void DvaRazlicitaStroja_DvaNalaza()
        => Warn(Machine(TouchOffMode.NotSet), Machine(TouchOffMode.Macro)).Count.ShouldBe(2);

    /// <summary>Miješan posao: samo neodređeni stroj daje nalaz, ispravni ne.</summary>
    [Fact]
    public void MijesaniPosao_NalazSamoZaNeodredeni()
    {
        var warnings = Warn(
            Machine(TouchOffMode.Macro, probe: "M31", name: "Ispravan"),
            Machine(TouchOffMode.None, name: "Bez sonde"),
            Machine(TouchOffMode.NotSet, name: "Zatecen"));

        warnings.ShouldHaveSingleItem().Message.ShouldContain("Zatecen");
    }

    [Fact]
    public void BezPosla_NemaNalaza()
        => new TouchOffContributor()
            .Contribute(new ReportContext { Scope = ReportScope.Job })
            .Warnings.ShouldBeEmpty();
}
