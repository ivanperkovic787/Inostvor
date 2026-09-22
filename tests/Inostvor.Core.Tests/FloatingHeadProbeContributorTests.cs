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
/// E2 — PRAVA BRANA: plutajuća glava bez probe makroa.
///
/// <para>Migracija (E1) popravlja profile koji postoje danas, ali stroj koji korisnik napravi sutra ne može
/// dohvatiti. Zato se ovdje provjerava stanje koje ULAZI U EMISIJU, pri svakom izvještaju, neovisno o tome
/// odakle je profil došao.</para>
///
/// <para>Ovo je i razlika koju vrijedi držati na oku: unit test može čuvati samo UGRAĐENE profile, jer su
/// kod. Korisnički profil je podatak u bazi i nijedan test ga ne doseže — njega čuva ovaj nalaz.</para>
/// </summary>
public sealed class FloatingHeadProbeContributorTests
{
    private static MachineProfile Machine(bool floatingHead, string probe) => new()
    {
        Name = "UC300ETH Plasma",
        PostProcessorId = "inostvor.post.mach3",
        Process = CutProcess.Plasma,
        Capabilities = floatingHead ? [MachineCapability.FloatingHead] : [],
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
        => new FloatingHeadProbeContributor().Contribute(Context(m)).Warnings;

    [Fact]
    public void PlutajucaGlavaBezMakroa_DajeUpozorenje()
    {
        var warnings = Warn(Machine(floatingHead: true, probe: ""));

        var finding = warnings.ShouldHaveSingleItem();
        finding.Code.ShouldBe(FloatingHeadProbeContributor.Code);
        finding.Severity.ShouldBe(ValidationSeverity.Warning);
    }

    /// <summary>
    /// Poruka mora reći i ŠTO nedostaje i KAKVA JE POSLJEDICA — inače operater vidi kod nalaza i ne zna
    /// treba li ga shvatiti ozbiljno. Provjerava se sadržaj, ne točan tekst.
    /// </summary>
    [Fact]
    public void Poruka_ImenujeStrojIPosljedicu()
    {
        var message = Warn(Machine(floatingHead: true, probe: "")).ShouldHaveSingleItem().Message;

        message.ShouldContain("UC300ETH Plasma");
        message.ShouldContain("touch-off");
    }

    [Fact]
    public void SMakroom_NemaUpozorenja()
        => Warn(Machine(floatingHead: true, probe: "M31")).ShouldBeEmpty();

    /// <summary>Bez plutajuće glave touch-off nije ni potreban — prazan makro tada nije propust.</summary>
    [Fact]
    public void BezPlutajuceGlave_NemaUpozorenja()
        => Warn(Machine(floatingHead: false, probe: "")).ShouldBeEmpty();

    /// <summary>
    /// Deset pozicija na ISTOM stroju je jedan propust. Deset identičnih nalaza zatrpalo bi popis i
    /// sakrilo ostale — grupira se po stroju.
    /// </summary>
    [Fact]
    public void ViseDijelovaIstiStroj_JedanNalaz()
    {
        var machine = Machine(floatingHead: true, probe: "");

        Warn(machine, machine, machine).Count.ShouldBe(1);
    }

    [Fact]
    public void DvaRazlicitaStroja_DvaNalaza()
        => Warn(Machine(floatingHead: true, probe: ""), Machine(floatingHead: true, probe: "")).Count.ShouldBe(2);

    /// <summary>Nalaz je stvar stroja, ne opsega — vrijedi i za Job i za lim (nesting).</summary>
    [Fact]
    public void BezPosla_NemaNalaza()
        => new FloatingHeadProbeContributor()
            .Contribute(new ReportContext { Scope = ReportScope.Job })
            .Warnings.ShouldBeEmpty();
}
