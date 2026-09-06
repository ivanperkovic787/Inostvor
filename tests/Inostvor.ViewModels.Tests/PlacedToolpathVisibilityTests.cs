using System;
using System.Collections.Generic;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Inostvor.Sdk.Post;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Nalaz 7.1 (ručni prolaz 2026-09-03), M1: <c>PlacedToolpath</c> je smio nacrtati putanju koja više ne vrijedi.
///
/// Korijen: imali smo DVA pojma „putanja postoji". <c>HasToolpath</c> (proizvodno stanje) je ispravno padao, ali
/// je <c>PlacedToolpath</c> imao fallback koji komponira putanju iz <c>_result</c> kad god dio JOŠ NOSI snimku
/// tehnologije — a promjena debljine snimku ne uklanja, samo je čini nekompatibilnom. Zato je crtež, legenda i
/// simulacija (sve tri čitaju <c>PlacedToolpath</c>) pokazivalo rez koji se više ne smije koristiti.
///
/// Zaključana semantika: <b>crta se samo putanja koja odgovara trenutnom dijelu i njegovoj trenutnoj
/// tehnologiji</b> — kompatibilnost + svježina. <c>HasToolpath</c> se NE dira; to je zaseban, proizvodni pojam.
///
/// „Ne stane na lim" (G4) NIJE razlog za skrivanje — takvu putanju korisnik baš treba vidjeti.
/// </summary>
public sealed class PlacedToolpathVisibilityTests
{
    private static readonly MachineProfile Machine = new() { Name = "Parkside", PostProcessorId = "mach3" };

    private static TechnologyEntry Profile() => new()
    {
        Id = Guid.NewGuid(),
        Name = "Čelik 2 mm",
        Material = "S235JR",
        ThicknessMm = 2.0,
        Status = ProfileStatus.Tested,
        Version = 1,
        Settings = TechnologySettings.Default,
    };

    private static Part NewPart() => new()
    {
        Name = "P01",
        Source = PartSource.FromShape("x", new Dictionary<string, double>()),
        Material = "S235JR",
        ThicknessMm = 2.0,
        Machine = Machine,
    };

    private static Contour Square(int id)
    {
        var poly = new Polyline2(
        [
            new LineSeg(new Point2(0, 0), new Point2(10, 0)),
            new LineSeg(new Point2(10, 0), new Point2(10, 10)),
            new LineSeg(new Point2(10, 10), new Point2(0, 10)),
            new LineSeg(new Point2(0, 10), new Point2(0, 0)),
        ]);
        return new Contour(id, poly, "0", ContourKind.Outer, false);
    }

    private static ToolpathProgram Program(TechnologySettings tech)
    {
        var seq = new CutSequence(0, new Point2(0, 0),
            [new CutMove(new LineSeg(new Point2(0, 0), new Point2(10, 0)), MoveKind.Cut, tech.FeedRate)]);
        return new ToolpathProgram([seq], [new RapidMove(new Point2(0, 0), new Point2(0, 0))], tech,
            new ToolpathStatistics(0, 0, 0, 0, 0, 0));
    }

    /// <summary>Job pipeline daje rez čim dio nosi tehnologiju — upravo to je hranilo pogrešni fallback.</summary>
    private static IPartProcessor FakeProcessor()
    {
        var processor = Substitute.For<IPartProcessor>();
        processor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>()).Returns(ci =>
        {
            var p = ci.Arg<Part>();
            var withTech = p.Technology is not null;
            return new PartResult
            {
                PartId = p.Id,
                Validation = new ValidationReport([]),
                Contours = [Square(0)],
                Review = [],
                Toolpaths = withTech ? [new PartToolpath { Program = Program(p.Technology!) }] : [],
                HasToolpath = withTech,
            };
        });
        return processor;
    }

    private static SinglePartViewModel Vm(Part part, TechnologyEntry profile) => new(
        part,
        dxfSources: [],
        FakeProcessor(),
        new PartFingerprintService(),
        new SheetProgramComposer(new ToolpathTransformService()),
        () => [profile],
        Substitute.For<IPostProcessorCatalog>(),
        Substitute.For<IFileSaveService>(),
        jobName: "Job");

    // ---- 1. Kompatibilna + svježa → CRTA SE ----

    [Fact]
    public void KompatibilnaISvjeza_SeCrta()
    {
        var profile = Profile();
        var vm = Vm(NewPart(), profile);
        vm.ApplyProfileCommand.Execute(null);
        vm.CreateToolpathCommand.Execute(null);

        vm.PlacedToolpath.ShouldNotBeNull();
        vm.PlacedToolpathState.ShouldBe(PlacedToolpathState.Ready);
        vm.ToolpathStatusText.ShouldBe("Putanja spremna");
    }

    // ---- 2. Nekompatibilna → NE CRTA SE (jezgra nalaza 7.1) ----

    /// <summary>
    /// Scenarij iz prolaza: dio je dobio tehnologiju na 2 mm, zatim mu je debljina promijenjena na 8 mm.
    /// Job i dalje proizvodi rez (snimka je na dijelu), ali on je izračunat s parametrima za 2 mm.
    /// PRIJE popravka: <c>PlacedToolpath</c> je vraćao tu putanju i sve tri potrošača su je pokazivala.
    /// </summary>
    [Fact]
    public void Nekompatibilna_SeNeCrta()
    {
        var profile = Profile();
        var applied = TechnologyApplication.Apply(NewPart(), profile, DateTime.UtcNow); // proveniencija: 2 mm
        var changed = applied with { ThicknessMm = 8.0 };                                // klasifikacija: 8 mm

        var vm = Vm(changed, profile);

        TechnologyCompatibility.IsCompatible(changed).ShouldBeFalse(); // preduvjet scenarija
        vm.PlacedToolpath.ShouldBeNull();
        vm.PlacedToolpathState.ShouldBe(PlacedToolpathState.Incompatible);
        vm.ToolpathStatusText.ShouldContain("tehnologija");
    }

    /// <summary>Regresijska brava na sam fallback: dio NOSI rez iz Joba, ali ga se ipak ne smije nacrtati.</summary>
    [Fact]
    public void Nekompatibilna_IakoJobImaRez_SeNeCrta()
    {
        var profile = Profile();
        var applied = TechnologyApplication.Apply(NewPart(), profile, DateTime.UtcNow);
        var changed = applied with { ThicknessMm = 8.0 };

        var vm = Vm(changed, profile);

        vm.PartContours.ShouldNotBeEmpty(); // geometrija se i dalje crta — samo putanja nestaje
        vm.PlacedToolpath.ShouldBeNull();
    }

    // ---- 3. Zastarjela (dio promijenjen nakon izračuna) → NE CRTA SE ----

    [Fact]
    public void Zastarjela_NakonRotacije_SeNeCrta()
    {
        var profile = Profile();
        var vm = Vm(NewPart(), profile);
        vm.ApplyProfileCommand.Execute(null);
        vm.CreateToolpathCommand.Execute(null);
        vm.PlacedToolpath.ShouldNotBeNull(); // preduvjet

        vm.RotateLeftCommand.Execute(null); // geometrija na limu se promijenila, putanja je od prije

        vm.PlacedToolpath.ShouldBeNull();
        vm.PlacedToolpathState.ShouldBe(PlacedToolpathState.Stale);
    }

    /// <summary>
    /// Ivanova nijansa: <c>HasToolpath</c> je PROIZVODNO stanje i ovaj gate ga NE dira. Razlikovanje mora
    /// ostati moguće — „izračun postoji" i „smije se prikazati" nisu ista tvrdnja.
    /// </summary>
    [Fact]
    public void Zastarjela_NeDiraProizvodnoStanje()
    {
        var profile = Profile();
        var vm = Vm(NewPart(), profile);
        vm.ApplyProfileCommand.Execute(null);
        vm.CreateToolpathCommand.Execute(null);

        vm.RotateLeftCommand.Execute(null);

        vm.HasToolpath.ShouldBeTrue();     // proizvodno stanje netaknuto
        vm.PlacedToolpath.ShouldBeNull();  // prikaz je gejtan zasebno
        vm.ReadyForGCode.ShouldBeFalse();  // G5 pada kao i prije — bez promjene semantike
    }

    /// <summary>Ponovni izračun nakon rotacije vraća prikaz — gate je stanje, ne jednosmjerna brava.</summary>
    [Fact]
    public void NakonPonovnogIzracuna_SeOpetCrta()
    {
        var profile = Profile();
        var vm = Vm(NewPart(), profile);
        vm.ApplyProfileCommand.Execute(null);
        vm.CreateToolpathCommand.Execute(null);
        vm.RotateLeftCommand.Execute(null);

        vm.CreateToolpathCommand.Execute(null);

        vm.PlacedToolpath.ShouldNotBeNull();
        vm.PlacedToolpathState.ShouldBe(PlacedToolpathState.Ready);
    }

    // ---- 4. Ne stane na lim (G4) → CRTA SE ----

    /// <summary>
    /// Odluka: „ne stane na lim" je DIJAGNOSTIČKI rezultat — putanja je ispravna, samo ne stane. Skrivanje bi
    /// oduzelo korisniku upravo onu sliku koja mu treba da vidi koliko fali.
    /// </summary>
    [Fact]
    public void NeStaneNaLim_SeIpakCrta()
    {
        var profile = Profile();
        var vm = Vm(NewPart(), profile);
        vm.ApplyProfileCommand.Execute(null);
        vm.CreateToolpathCommand.Execute(null);

        vm.SetSheet(new SheetStock { Material = "S235JR", ThicknessMm = 2.0, Width = 5.0, Height = 5.0 });

        vm.ReadyForGCode.ShouldBeFalse();   // G4 pada
        vm.PlacedToolpath.ShouldNotBeNull(); // ali putanja OSTAJE vidljiva
        vm.PlacedToolpathState.ShouldBe(PlacedToolpathState.Ready);
    }

    // ---- 5. Nema tehnologije → nema putanje ----

    [Fact]
    public void BezTehnologije_NemaPutanje()
    {
        var vm = Vm(NewPart(), Profile());

        vm.PlacedToolpath.ShouldBeNull();
        vm.PlacedToolpathState.ShouldBe(PlacedToolpathState.None);
        vm.ToolpathStatusText.ShouldBe("Nema putanje");
    }

    /// <summary>7.2 je već bio konzistentan — ovo je brava da takav i ostane.</summary>
    [Fact]
    public void UklanjanjeTehnologije_GasiPrikaz()
    {
        var profile = Profile();
        var vm = Vm(NewPart(), profile);
        vm.ApplyProfileCommand.Execute(null);
        vm.CreateToolpathCommand.Execute(null);
        vm.PlacedToolpath.ShouldNotBeNull();

        vm.RemoveTechnologyCommand.Execute(null);

        vm.PlacedToolpath.ShouldBeNull();
        vm.PlacedToolpathState.ShouldBe(PlacedToolpathState.None);
    }

    // ---- M3: razlog uz blokiranu kontrolu (nalaz 7.2) ----

    /// <summary>
    /// Slijepa ulica iz prolaza: nakon uklanjanja tehnologije na 8 mm „Primijeni profil" je zasivljen jer za tu
    /// klasifikaciju nema nijedne tehnologije — a nigdje ne piše zašto. Isti obrazac kao <c>SaveBlockedReason</c>.
    /// </summary>
    [Fact]
    public void NemaTehnologijeZaKlasifikaciju_ObrazlozenaBlokada()
    {
        var profile = Profile(); // 2 mm
        var part = NewPart() with { ThicknessMm = 8.0 };

        var vm = Vm(part, profile);

        vm.ApplyProfileCommand.CanExecute(null).ShouldBeFalse();
        vm.ApplyProfileBlockedReason.ShouldContain("8");
        vm.ApplyProfileBlockedReason.ShouldContain("S235JR");
    }

    [Fact]
    public void PostojiTehnologija_NemaRazlogaBlokade()
    {
        var vm = Vm(NewPart(), Profile());

        vm.ApplyProfileCommand.CanExecute(null).ShouldBeTrue();
        vm.ApplyProfileBlockedReason.ShouldBeEmpty();
    }
}
