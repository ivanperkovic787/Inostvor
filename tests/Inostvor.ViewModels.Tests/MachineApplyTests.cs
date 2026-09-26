using NSubstitute;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// E1b-4 — PREUZIMANJE profila iz biblioteke u snimak dijela.
///
/// <para>Snimak je autoritet projekta (ADR-031/033) i nikad se ne osvježava sam; E1b-3 je razliku učinio
/// vidljivom, ovdje je korisnik svjesno prihvaća. Zato je cijeli inkrement jedna naredba nad postojećim
/// <c>Machine</c> setterom — bez vlastitog mehanizma zapisa i bez vlastite undo naredbe.</para>
///
/// <para>Undo se testira nad RUČNO sastavljenim <see cref="UndoCoordinator"/> (nema <c>MainViewModel</c>):
/// dokazuje se mehanizam snimka, ne integracija glavnog prozora.</para>
/// </summary>
public sealed class MachineApplyTests
{
    private static readonly Guid MachineGuid = Guid.Parse("b41c07a8-2d55-4c0a-9a6e-5d3f8f0a1c22");

    private static MachineProfile Machine(string probe = "") => new()
    {
        Id = MachineGuid,
        Name = "UC300ETH Plasma",
        PostProcessorId = "inostvor.post.mach3",
        SafeZ = 30.0,
        ProbeMacro = probe,
    };

    private sealed class FakeMachines : IMachineProfileRepository
    {
        private readonly List<MachineProfile> _profiles = [];

        public IReadOnlyList<MachineProfile> GetAll() => _profiles;

        public void Save(MachineProfile profile)
        {
            _profiles.RemoveAll(p => p.Id == profile.Id);
            _profiles.Add(profile);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Delete(Guid id)
        {
            _profiles.RemoveAll(p => p.Id == id);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public event EventHandler? Changed;
    }

    private static JobViewModel BuildJob(IMachineProfileRepository machines)
    {
        var processor = Substitute.For<IJobProcessor>();
        processor.Process(Arg.Any<ProjectDocument>()).Returns(new JobResult());
        var shapes = Substitute.For<IShapeTemplateCatalog>();
        shapes.Templates.Returns([]);
        var technologies = Substitute.For<ITechnologyRepository>();
        technologies.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });

        return new JobViewModel(processor, shapes, technologies, report,
            Substitute.For<IFileHashService>(), new PartStageResolver(), machines);
    }

    private static ProjectDocument Document(MachineProfile? snapshot) => new()
    {
        Name = "Test",
        Parts =
        [
            new Part
            {
                Name = "Pozicija 1",
                Source = PartSource.FromShape("s", new Dictionary<string, double>()),
                Machine = snapshot,
            },
        ],
    };

    private static PartItemViewModel PartWith(IMachineProfileRepository machines, MachineProfile? snapshot)
    {
        var job = BuildJob(machines);
        job.LoadDocument(Document(snapshot));
        return job.Parts[0];
    }

    // ---- Primjena ------------------------------------------------------------------------------------

    /// <summary>Ivanov slučaj: makro je upisan u biblioteku, dio ga preuzima svjesnom radnjom.</summary>
    [Fact]
    public void Stale_Apply_DajeCurrent()
    {
        var machines = new FakeMachines();
        machines.Save(Machine(probe: "M31"));

        var part = PartWith(machines, Machine());
        part.IsMachineStale.ShouldBeTrue();

        part.ApplyMachineProfileCommand.Execute(null);

        part.MachineState.ShouldBe(MachineProfileState.Current);
        part.IsMachineStale.ShouldBeFalse();
    }

    /// <summary>
    /// Ne dokazuje se samo stanje nego SADRŽAJ: da je preuzet baš profil iz biblioteke, a ne neki
    /// rekonstruirani ekvivalent. <c>ProbeMacro</c> je polje zbog kojega cijeli E1b lanac postoji — o njemu
    /// ovisi emitira li postprocesor touch-off.
    /// </summary>
    [Fact]
    public void Apply_UpisujeProbeMacroIzBiblioteke()
    {
        var machines = new FakeMachines();
        machines.Save(Machine(probe: "M31"));

        var part = PartWith(machines, Machine());
        part.Part.Machine!.ProbeMacro.ShouldBe("");

        part.ApplyMachineProfileCommand.Execute(null);

        part.Part.Machine!.ProbeMacro.ShouldBe("M31");
        part.Part.Machine!.Id.ShouldBe(MachineGuid);      // klasifikacija se NE mijenja, samo snimak
    }

    /// <summary>
    /// UGOVOR: kod <see cref="MachineProfileState.Unknown"/> nema profila koji bi se primijenio, pa je
    /// naredba neizvediva. To je poslovno pravilo NAREDBE — vidljivost gumba je samo njezina prezentacija,
    /// i namjerno se ovdje ne testira.
    /// </summary>
    [Fact]
    public void Unknown_NemaIzvedivuNaredbu()
    {
        var part = PartWith(new FakeMachines(), Machine());   // prazna biblioteka

        part.IsMachineUnknown.ShouldBeTrue();
        part.ApplyMachineProfileCommand.CanExecute(null).ShouldBeFalse();
    }

    [Fact]
    public void Current_NemaStoPrimijeniti()
    {
        var machines = new FakeMachines();
        machines.Save(Machine());

        var part = PartWith(machines, Machine());

        part.ApplyMachineProfileCommand.CanExecute(null).ShouldBeFalse();
    }

    /// <summary>
    /// CanExecute je izveden iz stanja koje se mijenja u DRUGOM panelu, pa mora pratiti biblioteku bez
    /// promjene selekcije — isto kao i sam prikaz (E1b-3).
    /// </summary>
    [Fact]
    public void PromjenaBiblioteke_OdmahCiniNaredbuIzvedivom()
    {
        var machines = new FakeMachines();
        machines.Save(Machine());

        var part = PartWith(machines, Machine());
        part.ApplyMachineProfileCommand.CanExecute(null).ShouldBeFalse();

        machines.Save(Machine(probe: "M31"));

        part.ApplyMachineProfileCommand.CanExecute(null).ShouldBeTrue();
    }

    /// <summary>Nakon primjene biblioteka se opet promijeni → dio je ponovno zastario.</summary>
    [Fact]
    public void NakonApply_NovaPromjenaBiblioteke_OpetStale()
    {
        var machines = new FakeMachines();
        machines.Save(Machine(probe: "M31"));

        var part = PartWith(machines, Machine());
        part.ApplyMachineProfileCommand.Execute(null);
        part.MachineState.ShouldBe(MachineProfileState.Current);

        machines.Save(Machine(probe: "G31"));

        part.IsMachineStale.ShouldBeTrue();
    }

    // ---- Undo ----------------------------------------------------------------------------------------

    /// <summary>
    /// JEZGRA INKREMENTA: primjena mora biti JEDNA poništiva gesta, i to kroz POSTOJEĆI put — nije uvedena
    /// nikakva nova undo naredba. <c>UndoCoordinator</c> snima cijeli dokument na <c>Reprocessed</c>, a
    /// <c>Machine</c> setter taj signal već okida.
    ///
    /// <para>ZAMKA koja je ovdje namjerno dokumentirana: <c>Undo</c> ide kroz <c>LoadDocument</c>, koji radi
    /// <c>Parts.Clear()</c> i gradi NOVE <see cref="PartItemViewModel"/> instance. Stara referenca nakon
    /// Undo pokazuje na odbačeni objekt, pa bi test nad njom bio lažno crven ili lažno zelen. Zato se
    /// <c>job.Parts[0]</c> dohvaća ponovno — to je ugovor postojećeg puta, ne detalj ovog testa.</para>
    /// </summary>
    [Fact]
    public void Apply_JeJednaPonistivaGesta_UndoVracaStale()
    {
        var machines = new FakeMachines();
        machines.Save(Machine(probe: "M31"));

        var job = BuildJob(machines);
        var session = new ProjectSession(Document(Machine()));
        var undo = new UndoRedoService();

        var coordinator = new UndoCoordinator(
            undo, job, session,
            () => job.ToDocument(session.Document),
            document =>
            {
                session.Update(document);
                job.LoadDocument(document);
            });

        job.LoadDocument(session.Document);
        coordinator.Reset();   // polazna točka: stanje PRIJE geste

        job.Parts[0].IsMachineStale.ShouldBeTrue();
        job.Parts[0].ApplyMachineProfileCommand.Execute(null);

        job.Parts[0].MachineState.ShouldBe(MachineProfileState.Current);
        undo.CanUndo.ShouldBeTrue();

        coordinator.Undo();

        // NOVA instanca — vidi napomenu o zamki iznad.
        var vratitel = job.Parts[0];
        vratitel.Part.Machine!.ProbeMacro.ShouldBe("");
        vratitel.IsMachineStale.ShouldBeTrue();
    }
}
