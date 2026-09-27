using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Machine Profile Editor v1 — polja dodana uz postojeći <c>ProbeMacro</c> iz E1b-0:
/// <c>Name</c>, <c>PostProcessorId</c>, <c>SafeZ</c>, <c>TouchOff</c>.
///
/// <para>Postojeći <c>MachineProfileEditorTests</c> (E1b-0) se NE dira — ovdje stoji samo ono što je
/// prošireni opseg donio.</para>
/// </summary>
public sealed class MachineProfileEditorFieldsTests
{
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

    /// <summary>Zatečeni profil iz starije verzije — Ivanov <c>UC300ETH Plasma</c>: bez makroa, TouchOff neodređen.</summary>
    private static MachineProfile Legacy() => new()
    {
        Name = "UC300ETH Plasma",
        PostProcessorId = "inostvor.post.mach3",
        Process = CutProcess.Plasma,
        SafeZ = 30.0,
    };

    /// <summary>
    /// Ponuda birača više nisu goli Id nizovi nego <see cref="PostProcessorOption"/> parovi — sučelje je
    /// dotad prikazivalo `inostvor.post.mach3`. Ovdje se naziv izvodi iz Id-a jer test ne ovisi o
    /// katalogu; u aplikaciji dolazi iz <c>IPostProcessorPlugin.DisplayName</c>.
    /// </summary>
    private static MachineProfileEditorViewModel Editor(
        MachineProfile profile, IMachineProfileRepository repository, params string[] posts)
        => new(profile, repository,
            posts.Length > 0 ? [.. posts.Select(p => new PostProcessorOption(p, p))] : null);

    // ---- Početno stanje ------------------------------------------------------------------------------

    [Fact]
    public void PreuzimaSvaPolja()
    {
        var editor = Editor(Legacy() with { TouchOff = TouchOffMode.Macro, ProbeMacro = "M31" }, new FakeRepository());

        editor.Name.ShouldBe("UC300ETH Plasma");
        editor.PostProcessorId.ShouldBe("inostvor.post.mach3");
        editor.SafeZ.ShouldBe(30.0);
        editor.TouchOff.ShouldBe(TouchOffMode.Macro);
        editor.ProbeMacro.ShouldBe("M31");
        editor.IsDirty.ShouldBeFalse();
    }

    /// <summary>
    /// Sve tri vrijednosti moraju biti ponuđene, i svaka s oznakom — goli <c>NotSet</c> operateru ne
    /// govori ništa, a razlika „nije postavljeno" ÷ „nema touch-off" je cijela svrha polja (E1b-2).
    /// </summary>
    [Fact]
    public void NudiSveTriVrijednostiTouchOffa_SOznakama()
    {
        var ponuda = Editor(Legacy(), new FakeRepository()).TouchOffModes;

        ponuda.Select(o => o.Value)
            .ShouldBe([TouchOffMode.NotSet, TouchOffMode.None, TouchOffMode.Macro]);
        ponuda.ShouldAllBe(o => !string.IsNullOrWhiteSpace(o.Label));
    }

    /// <summary>
    /// Trenutni post mora biti na popisu i kad ga katalog ne poznaje — inače bi ComboBox ostao bez
    /// odabira i TwoWay bi upisao prazno, čime bi profil tiho izgubio postprocesor.
    /// </summary>
    [Fact]
    public void NepoznatPost_IpakOstajeUPonudi()
    {
        var editor = Editor(Legacy(), new FakeRepository(), "inostvor.post.ec300");

        editor.AvailablePostProcessors.Select(p => p.Id).ShouldContain("inostvor.post.mach3");
        editor.AvailablePostProcessors.Select(p => p.Id).ShouldContain("inostvor.post.ec300");
    }

    [Fact]
    public void BezPonude_PopisJeTrenutniPost()
        => Editor(Legacy(), new FakeRepository()).AvailablePostProcessors
            .Select(p => p.Id).ShouldBe(["inostvor.post.mach3"]);

    /// <summary>
    /// Birač mora nuditi NAZIV platforme, a spremati Id. Prije ovoga je u sučelju doslovno pisalo
    /// `inostvor.post.mach3`.
    /// </summary>
    [Fact]
    public void PonudaNosiNazivIId()
    {
        var editor = new MachineProfileEditorViewModel(
            Legacy(), new FakeRepository(),
            [new PostProcessorOption("inostvor.post.uccnc", "UCCNC Plasma")]);

        var uccnc = editor.AvailablePostProcessors.Single(p => p.Id == "inostvor.post.uccnc");
        uccnc.DisplayName.ShouldBe("UCCNC Plasma");
    }

    // ---- Spremanje -----------------------------------------------------------------------------------

    /// <summary>JEZGRA INKREMENTA: rupa koju E1b-2 nije mogao zatvoriti — sada se TouchOff može postaviti.</summary>
    [Fact]
    public void TouchOffSeMozeSpremiti()
    {
        var repository = new FakeRepository();
        var editor = Editor(Legacy(), repository);

        editor.TouchOff = TouchOffMode.Macro;
        editor.ProbeMacro = "M31";
        editor.IsDirty.ShouldBeTrue();

        editor.SaveCommand.Execute(null);

        var spremljen = repository.GetAll()[0];
        spremljen.TouchOff.ShouldBe(TouchOffMode.Macro);
        spremljen.ProbeMacro.ShouldBe("M31");
        editor.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void NazivSafeZIPostSeSpremaju()
    {
        var repository = new FakeRepository();
        var editor = Editor(Legacy(), repository, "inostvor.post.mach3", "inostvor.post.ec300");

        editor.Name = "  UC300ETH / UCCNC Plasma  ";
        editor.SafeZ = 12.5;
        editor.PostProcessorId = "inostvor.post.ec300";

        editor.SaveCommand.Execute(null);

        var spremljen = repository.GetAll()[0];
        spremljen.Name.ShouldBe("UC300ETH / UCCNC Plasma");   // Trim
        spremljen.SafeZ.ShouldBe(12.5);
        spremljen.PostProcessorId.ShouldBe("inostvor.post.ec300");
    }

    /// <summary>
    /// ADR-046 §5.4: prag re-referenciranja je uređiv i sprema se. Ovo je jedini put kojim korisnik može
    /// doći do ponašanja koje R-1/R-2 opisuju — prije ovoga je polje postojalo, ali ga nitko nije mogao
    /// postaviti.
    /// </summary>
    [Fact]
    public void PragReference_SeSpremaSaProfilom()
    {
        var repository = new FakeRepository();
        var editor = Editor(Legacy(), repository);

        editor.ReferenceDistanceMm.ShouldBe(0.0);   // zatečeno stanje
        editor.ReferenceDistanceMm = 250.0;
        editor.IsDirty.ShouldBeTrue();

        editor.SaveCommand.Execute(null);

        repository.GetAll()[0].ReferenceDistanceMm.ShouldBe(250.0);
        editor.IsDirty.ShouldBeFalse();
    }

    /// <summary>Negativan prag i NaN nemaju značenje; unos se odbija kao i kod SafeZ-a.</summary>
    [Theory]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    public void NevaljanPragReference_NeMozeSeSpremiti(double prag)
    {
        var editor = Editor(Legacy(), new FakeRepository());

        editor.ReferenceDistanceMm = prag;

        editor.SaveCommand.CanExecute(null).ShouldBeFalse();
    }

    /// <summary>
    /// ODLUKA, ne previd: <c>Macro</c> bez makroa SE SMIJE spremiti. Nepotpunu konfiguraciju prijavljuje
    /// <c>TouchOffContributor</c> kodom <c>TOUCH_OFF_MACRO_MISSING</c>; editor nije validator.
    /// </summary>
    [Fact]
    public void MacroBezMakroa_SeSmijeSpremiti()
    {
        var repository = new FakeRepository();
        var editor = Editor(Legacy(), repository);

        editor.TouchOff = TouchOffMode.Macro;

        editor.SaveCommand.CanExecute(null).ShouldBeTrue();
        editor.SaveCommand.Execute(null);

        repository.GetAll()[0].TouchOff.ShouldBe(TouchOffMode.Macro);
        repository.GetAll()[0].ProbeMacro.ShouldBe("");
    }

    /// <summary>Klasifikacija dijela veže se na Id (ADR-006) — uređivanje ga ne smije promijeniti.</summary>
    [Fact]
    public void SpremanjeCuvaId()
    {
        var repository = new FakeRepository();
        var original = Legacy();
        var editor = Editor(original, repository);

        editor.Name = "Drugo ime";
        editor.SaveCommand.Execute(null);

        repository.GetAll()[0].Id.ShouldBe(original.Id);
    }

    // ---- Odbijanje neupotrebljivog unosa -------------------------------------------------------------

    /// <summary>
    /// <c>Name</c> i <c>PostProcessorId</c> su u modelu <c>required</c>; <c>SafeZ = NaN</c> (prazan
    /// NumberBox) srušio bi serijalizaciju, a negativan Z znači zaranjanje u lim. Nije novi validator
    /// nego odbijanje unosa koji model ionako ne dopušta.
    /// </summary>
    [Theory]
    [InlineData("", "inostvor.post.mach3", 10.0)]
    [InlineData("   ", "inostvor.post.mach3", 10.0)]
    [InlineData("Stroj", "", 10.0)]
    [InlineData("Stroj", "inostvor.post.mach3", double.NaN)]
    [InlineData("Stroj", "inostvor.post.mach3", -1.0)]
    public void NeupotrebljivUnos_NeMozeSeSpremiti(string name, string post, double safeZ)
    {
        var editor = Editor(Legacy(), new FakeRepository());

        editor.Name = name;
        editor.PostProcessorId = post;
        editor.SafeZ = safeZ;

        editor.SaveCommand.CanExecute(null).ShouldBeFalse();
    }

    // ---- Regresija: WinUI null-out birača -------------------------------------------------------------

    /// <summary>
    /// REGRESIJA, nađena padom aplikacije pri preimenovanju stroja.
    ///
    /// <para>Birač je bio vezan izravno na <c>TouchOff</c> preko <c>SelectedValue</c> (tip <c>object</c>).
    /// Spremanje okine <c>Changed</c> → Explorer se obnovi → nastane NOVI editor → novi ComboBox, koji
    /// pri izgradnji nakratko drži odabir na <c>null</c>. Generirani <c>x:Bind</c> tada izvede
    /// <c>(TouchOffMode)null</c> i baci <c>NullReferenceException</c>.</para>
    ///
    /// <para>Guard je isti kao u <c>PartItemViewModel.MachineId</c>, gdje ovaj razred kvara već jednom
    /// uhvaćen. Test stoji na VM razini jer je ondje ugovor: <c>null</c> iz birača NIJE korisnikov izbor
    /// i ne smije promijeniti model.</para>
    /// </summary>
    [Fact]
    public void NullIzBiracaTouchOffa_NeMijenjaModel()
    {
        var editor = Editor(Legacy() with { TouchOff = TouchOffMode.Macro }, new FakeRepository());

        editor.SelectedTouchOff = null;

        editor.TouchOff.ShouldBe(TouchOffMode.Macro);
        editor.IsDirty.ShouldBeFalse();
    }

    /// <summary>
    /// Isti null-out na biraču postprocesora ne bi bacio iznimku (niz je referentni tip), nego bi TIHO
    /// izbrisao dijalekt — profil bi ostao bez posta, što je gore od pada jer se ne primijeti.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void NullIzBiracaPosta_NeBriseDijalekt(string? value)
    {
        var editor = Editor(Legacy(), new FakeRepository());

        editor.SelectedPostProcessorId = value;

        editor.PostProcessorId.ShouldBe("inostvor.post.mach3");
    }

    /// <summary>Guard ne smije blokirati stvaran odabir.</summary>
    [Fact]
    public void StvaranOdabirUBiracima_Prolazi()
    {
        var editor = Editor(Legacy(), new FakeRepository(), "inostvor.post.mach3", "inostvor.post.ec300");

        editor.SelectedTouchOff = editor.TouchOffModes.First(o => o.Value == TouchOffMode.None);
        editor.SelectedPostProcessorId = "inostvor.post.ec300";

        editor.TouchOff.ShouldBe(TouchOffMode.None);
        editor.PostProcessorId.ShouldBe("inostvor.post.ec300");
        editor.IsDirty.ShouldBeTrue();
    }

    // ---- Odnos prema projektu ------------------------------------------------------------------------

    /// <summary>
    /// Zaključava vezu s E1b-3/E1b-4: promjena G-code-relevantnog polja čini snimak u projektu
    /// zastarjelim, a promjena SAMO <c>TouchOff</c>-a NE — jer <c>TouchOff</c> nije u
    /// <c>MachineProduction.AreEquivalent</c> (E1b-2). To je protuintuitivno i lako se pročita kao
    /// propust, pa stoji ovdje uz editor koji je jedini način da se to polje promijeni.
    /// </summary>
    [Fact]
    public void SamoTouchOff_NeCiniProjektZastarjelim()
    {
        var repository = new FakeRepository();
        var snimak = Legacy();
        var editor = Editor(snimak, repository);

        editor.TouchOff = TouchOffMode.Macro;
        editor.SaveCommand.Execute(null);

        MachineApplication.Resolve(snimak, repository.GetAll())
            .ShouldBe(MachineProfileState.Current);
    }

    [Fact]
    public void PromjenaSafeZ_CiniProjektZastarjelim()
    {
        var repository = new FakeRepository();
        var snimak = Legacy();
        var editor = Editor(snimak, repository);

        editor.SafeZ = 12.5;
        editor.SaveCommand.Execute(null);

        MachineApplication.Resolve(snimak, repository.GetAll())
            .ShouldBe(MachineProfileState.Stale);
    }
}
