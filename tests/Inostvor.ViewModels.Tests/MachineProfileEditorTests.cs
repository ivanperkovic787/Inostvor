using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.ViewModels;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// E1b-0 — probe makro postaje uredljiv.
///
/// <para><b>Nalaz iza ovoga:</b> <c>ProbeMacro</c> je postojao u modelu i emitirao se, ali ga nigdje
/// nije bilo moguće unijeti. Stroj s plutajućom glavom zato je tiho rezao bez touch-offa, a migracija
/// ga nije mogla popuniti jer stari profil nema deklariranu sposobnost.</para>
///
/// <para><b>Granica koju testovi čuvaju:</b> spremanje mijenja SAMO biblioteku. Snimak stroja u
/// projektu (<c>Part.Machine</c>) ostaje netaknut — to je preduvjet za kasniji korak, gdje se razlika
/// između biblioteke i projekta prijavljuje i rješava izričitom odlukom, a ne potajno.</para>
/// </summary>
public sealed class MachineProfileEditorTests
{
    /// <summary>Biblioteka u memoriji — dovoljna za ovaj sloj, bez SQLitea.</summary>
    private sealed class FakeRepository : IMachineProfileRepository
    {
        private readonly List<MachineProfile> _profiles = [];

        public int SaveCount { get; private set; }

        public IReadOnlyList<MachineProfile> GetAll() => _profiles;

        public void Save(MachineProfile profile)
        {
            SaveCount++;
            _profiles.RemoveAll(p => p.Id == profile.Id);
            _profiles.Add(profile);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Delete(Guid id) => _profiles.RemoveAll(p => p.Id == id);

        public event EventHandler? Changed;
    }

    /// <summary>Zatečeni profil iz starije verzije: bez sposobnosti i bez makroa — točno Ivanov slučaj.</summary>
    private static MachineProfile Legacy() => new()
    {
        Name = "UC300ETH Plasma",
        PostProcessorId = "inostvor.post.mach3",
        Process = CutProcess.Plasma,
        SafeZ = 30.0,
    };

    // ---- Uređivanje ----------------------------------------------------------------------------------

    [Fact]
    public void PocetnoStanje_PreuzimaVrijednostProfila()
    {
        var editor = new MachineProfileEditorViewModel(Legacy() with { ProbeMacro = "M31" }, new FakeRepository());

        editor.ProbeMacro.ShouldBe("M31");
        editor.IsDirty.ShouldBeFalse();
    }

    /// <summary>
    /// JEZGRA: upis pa spremanje doista dolazi do biblioteke. Bez ovoga cijeli inkrement nema svrhu —
    /// profil ostaje neuredljiv kao što je i bio.
    /// </summary>
    [Fact]
    public void Spremi_PisePromjenuUBiblioteku()
    {
        var repository = new FakeRepository();
        var editor = new MachineProfileEditorViewModel(Legacy(), repository);

        editor.ProbeMacro = "M31";
        editor.SaveCommand.Execute(null);

        repository.GetAll().ShouldHaveSingleItem().ProbeMacro.ShouldBe("M31");
    }

    /// <summary>
    /// Vrijednost preživljava ponovno čitanje biblioteke — dakle spremljena je, a ne samo prikazana.
    /// Ovo je testni ekvivalent koraka „zatvori i otvori".
    /// </summary>
    [Fact]
    public void Spremljeno_PrezivljavaPonovnoUcitavanje()
    {
        var repository = new FakeRepository();
        var prvi = new MachineProfileEditorViewModel(Legacy(), repository);

        prvi.ProbeMacro = "M31";
        prvi.SaveCommand.Execute(null);

        var drugi = new MachineProfileEditorViewModel(repository.GetAll()[0], repository);
        drugi.ProbeMacro.ShouldBe("M31");
        drugi.IsDirty.ShouldBeFalse();
    }

    /// <summary>
    /// Razmak na kraju makroa nevidljiv je u polju, a u G-kodu bi izašao kao dio naredbe — pa se reže
    /// pri spremanju, a ne pri emisiji.
    /// </summary>
    [Fact]
    public void Spremi_ObrezujeRazmake()
    {
        var repository = new FakeRepository();
        var editor = new MachineProfileEditorViewModel(Legacy(), repository);

        editor.ProbeMacro = "  M31 ";
        editor.SaveCommand.Execute(null);

        repository.GetAll()[0].ProbeMacro.ShouldBe("M31");
    }

    /// <summary>Prazan makro je legitiman — znači stroj bez touch-offa i mora se moći spremiti.</summary>
    [Fact]
    public void PraznoJeDopustenaVrijednost()
    {
        var repository = new FakeRepository();
        var editor = new MachineProfileEditorViewModel(Legacy() with { ProbeMacro = "M31" }, repository);

        editor.ProbeMacro = "";
        editor.SaveCommand.Execute(null);

        repository.GetAll()[0].ProbeMacro.ShouldBeEmpty();
    }

    // ---- Stanje gumba --------------------------------------------------------------------------------

    [Fact]
    public void BezIzmjene_SpremiJeOnemogucen()
        => new MachineProfileEditorViewModel(Legacy(), new FakeRepository())
            .SaveCommand.CanExecute(null).ShouldBeFalse();

    [Fact]
    public void NakonIzmjene_SpremiJeOmogucen()
    {
        var editor = new MachineProfileEditorViewModel(Legacy(), new FakeRepository());

        editor.ProbeMacro = "M31";

        editor.IsDirty.ShouldBeTrue();
        editor.SaveCommand.CanExecute(null).ShouldBeTrue();
    }

    /// <summary>Nakon spremanja nema više neespremljenih izmjena — inače bi gumb ostao aktivan bez razloga.</summary>
    [Fact]
    public void NakonSpremanja_NemaViseIzmjena()
    {
        var repository = new FakeRepository();
        var editor = new MachineProfileEditorViewModel(Legacy(), repository);

        editor.ProbeMacro = "M31";
        editor.SaveCommand.Execute(null);

        editor.IsDirty.ShouldBeFalse();
        editor.SaveCommand.CanExecute(null).ShouldBeFalse();
        repository.SaveCount.ShouldBe(1);
    }

    /// <summary>Ostala polja ostaju netaknuta — ovaj korak mijenja točno jedno svojstvo.</summary>
    [Fact]
    public void Spremi_NeDiraOstalaPolja()
    {
        var repository = new FakeRepository();
        var original = Legacy();
        var editor = new MachineProfileEditorViewModel(original, repository);

        editor.ProbeMacro = "M31";
        editor.SaveCommand.Execute(null);

        repository.GetAll()[0].ShouldBe(original with { ProbeMacro = "M31" });
    }

    // ---- Granica: projekt se NE dira -----------------------------------------------------------------

    /// <summary>
    /// NAJVAŽNIJI TEST INKREMENTA. Uređivanje biblioteke ne smije dotaknuti snimak stroja u projektu.
    ///
    /// <para>Snimak je autoritet za taj projekt (ADR-031/033) i postoji zato da isti posao sutra reže
    /// isto kao danas. Tiho osvježavanje srušilo bi tu odluku, i to na mjestu gdje se mijenja ono što
    /// ide na stol. Razlika koja time nastane prijavljuje se korisniku u kasnijem koraku.</para>
    /// </summary>
    [Fact]
    public void Spremanje_NeMijenjaSnimakUProjektu()
    {
        var repository = new FakeRepository();
        var stroj = Legacy();
        var dio = new Part
        {
            Name = "Pozicija 1",
            Source = PartSource.FromDxf(Guid.NewGuid()),
            Machine = stroj,
        };

        var editor = new MachineProfileEditorViewModel(stroj, repository);
        editor.ProbeMacro = "M31";
        editor.SaveCommand.Execute(null);

        dio.Machine.ShouldNotBeNull();
        dio.Machine!.ProbeMacro.ShouldBeEmpty();                 // projekt je ostao kakav je bio
        repository.GetAll()[0].ProbeMacro.ShouldBe("M31");       // biblioteka je nova
    }
}
