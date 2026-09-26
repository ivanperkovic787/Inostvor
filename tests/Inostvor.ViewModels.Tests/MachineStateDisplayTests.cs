using NSubstitute;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// E1b-3 — PRIKAZ stanja snimka stroja. Ovaj sloj samo čita; projekt se ne mijenja (mutacija je E1b-4).
///
/// <para>Najvažniji test nije nijedan od onih koji provjeravaju vrijednost svojstva, nego
/// <see cref="PromjenaBiblioteke_OdmahMijenjaStanje_BezPromjeneSelekcije"/>. Bez pretplate na biblioteku
/// getter se nikad ne pročita ponovno, pa bi cijeli inkrement izgledao zeleno dok korisnik ne vidi ništa
/// do promjene selekcije. Isti razred kvara ADR-045 A-8.3.6e je već jednom popravio za tehnologije.</para>
/// </summary>
public sealed class MachineStateDisplayTests
{
    private static readonly Guid MachineGuid = Guid.Parse("3f2b6f0e-6c44-4f8f-9f2f-1c1d9a7e55b1");

    private static MachineProfile Machine(string probe = "") => new()
    {
        Id = MachineGuid,
        Name = "UC300ETH Plasma",
        PostProcessorId = "inostvor.post.mach3",
        SafeZ = 30.0,
        ProbeMacro = probe,
    };

    /// <summary>
    /// Biblioteka u memoriji koja DOISTA diže <c>Changed</c> — upravo je taj događaj predmet mjerenja,
    /// pa ga se ne smije simulirati pozivom na view-model.
    /// </summary>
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

    private static PartItemViewModel PartWith(IMachineProfileRepository machines, MachineProfile? snapshot)
    {
        var job = BuildJob(machines);
        job.LoadDocument(new ProjectDocument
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
        });

        return job.Parts[0];
    }

    // ---- Stanja --------------------------------------------------------------------------------------

    [Fact]
    public void SnimakJednakBiblioteci_NemaUpozorenja()
    {
        var machines = new FakeMachines();
        machines.Save(Machine());

        var part = PartWith(machines, Machine());

        part.MachineState.ShouldBe(MachineProfileState.Current);
        part.IsMachineStale.ShouldBeFalse();
        part.IsMachineUnknown.ShouldBeFalse();
    }

    /// <summary>Ivanov slučaj nakon E1b-0: makro upisan u biblioteku, projekt nosi stari snimak.</summary>
    [Fact]
    public void BibliotekaSePromijenila_JeStale()
    {
        var machines = new FakeMachines();
        machines.Save(Machine(probe: "M31"));

        var part = PartWith(machines, Machine());

        part.IsMachineStale.ShouldBeTrue();
        part.IsMachineUnknown.ShouldBeFalse();
    }

    [Fact]
    public void StrojaNemaUBiblioteci_JeUnknown()
    {
        var part = PartWith(new FakeMachines(), Machine());

        part.IsMachineUnknown.ShouldBeTrue();
        part.IsMachineStale.ShouldBeFalse();   // nema profila koji bi se primijenio
    }

    /// <summary>
    /// UGOVOR, ne pretpostavka. Kroz <c>LoadDocument</c> dio NIKADA ne ostane bez snimka stroja:
    /// <c>PartMachineMigration</c> mu upiše <c>ProjectDocument.Machine</c>, a to polje nije nullable —
    /// nosi default profil „Nepoznat stroj". Biblioteka ga nema, pa je ishod <c>Unknown</c>.
    ///
    /// <para>Prvotna verzija ovog testa tvrdila je <c>MachineState == null</c> i pala. Jezgra je bila
    /// ispravna (<c>MachineApplicationTests.BezStroja_NemaStanja</c> je zelen); pogrešna je bila premisa da
    /// se do dijela bez stroja uopće može doći ovim putem.</para>
    ///
    /// <para>POSLJEDICA koja se ovdje NE popravlja (nalaz uz ADR-033): „nikad klasificiran" i „ranije
    /// klasificiran, profil je obrisan" oba završe u <c>Unknown</c>, pa im sučelje nudi istu poruku premda
    /// im je uzrok različit. Tko to bude rješavao, neka NE pretpostavi da je Id default profila stabilan —
    /// identitet „Nepoznatog stroja" treba prvo utvrditi.</para>
    /// </summary>
    [Fact]
    public void DioBezStroja_MigracijaMuDaSnimak_PaJeUnknown()
    {
        var machines = new FakeMachines();
        machines.Save(Machine());

        var part = PartWith(machines, snapshot: null);

        part.Part.Machine.ShouldNotBeNull();          // migracija je materijalizirala default
        part.MachineState.ShouldBe(MachineProfileState.Unknown);
        part.IsMachineStale.ShouldBeFalse();
    }

    // ---- JEZGRA INKREMENTA: osvježavanje bez promjene selekcije ---------------------------------------

    /// <summary>
    /// Scenarij je doslovno onaj iz E1b-0: operater u DRUGOM panelu upiše probe makro, a upozorenje na
    /// poziciji mora se pojaviti odmah — bez klika na drugu poziciju i natrag.
    ///
    /// <para>Provjerava se i sama notifikacija, ne samo vrijednost svojstva: bez <c>PropertyChanged</c>
    /// WinUI ne čita getter ponovno, pa bi test nad vrijednošću bio zelen dok sučelje šuti. To je točno
    /// ona vrsta lažno zelenog testa na koju je smoke E1b-0 već jednom naletio.</para>
    /// </summary>
    [Fact]
    public void PromjenaBiblioteke_OdmahMijenjaStanje_BezPromjeneSelekcije()
    {
        var machines = new FakeMachines();
        machines.Save(Machine());                     // biblioteka = snimak → Current

        var part = PartWith(machines, Machine());
        part.IsMachineStale.ShouldBeFalse();

        var notificirano = new List<string>();
        part.PropertyChanged += (_, e) => notificirano.Add(e.PropertyName ?? "");

        machines.Save(Machine(probe: "M31"));         // upis makroa u uređivaču stroja

        part.IsMachineStale.ShouldBeTrue();
        notificirano.ShouldContain(nameof(PartItemViewModel.IsMachineStale));
    }

    /// <summary>Brisanje stroja iz biblioteke daje <c>Unknown</c>, također bez promjene selekcije.</summary>
    [Fact]
    public void BrisanjeIzBiblioteke_OdmahDajeUnknown()
    {
        var machines = new FakeMachines();
        machines.Save(Machine());

        var part = PartWith(machines, Machine());
        part.MachineState.ShouldBe(MachineProfileState.Current);

        machines.Delete(MachineGuid);

        part.IsMachineUnknown.ShouldBeTrue();
    }

    /// <summary>
    /// Odabir stroja iz biblioteke daje svjež snimak, pa upozorenje mora nestati odmah. Ovo je jedina
    /// putanja kojom u E1b-3 <c>Stale</c> može prestati — namjerno, jer mutacija snimka dolazi u E1b-4.
    /// </summary>
    [Fact]
    public void OdabirStrojaIzBiblioteke_GasiUpozorenje()
    {
        var machines = new FakeMachines();
        machines.Save(Machine(probe: "M31"));

        var part = PartWith(machines, Machine());
        part.IsMachineStale.ShouldBeTrue();

        part.Machine = machines.GetAll()[0];   // ponovni odabir istog stroja u biraču

        part.IsMachineStale.ShouldBeFalse();
        part.MachineState.ShouldBe(MachineProfileState.Current);
    }
}
