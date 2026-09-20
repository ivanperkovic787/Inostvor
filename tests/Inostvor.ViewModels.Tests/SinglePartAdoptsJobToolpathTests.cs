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
/// Nalaz 7.1 → odluka C1 (ADR-016 precizirana): Job i Single Part NE drže dva odvojena cachea putanja. Oba čitaju
/// isti <see cref="PartResult"/> iz istog <c>CachingPartProcessor</c>-a; razlika je samo u tome što Single Part
/// treba PLASIRANU verziju (<c>Compose</c> — čista placement transformacija, bez CAM-a).
///
/// Zato je bio apsurd: Job je pisao „Spremno za rez" i crtao putanju, dok je Single Part za isti dio u istom
/// trenutku tvrdio „Nema putanje" — samo zato što <c>_toolpathCreated</c> nije bio postavljen u toj instanci VM-a.
/// Ta zastavica znači „kliknuto u OVOJ instanci", a instanca se rekreira na svaki reprocess.
///
/// <c>_toolpathCreated</c> time prestaje biti izvor istine o postojanju putanje.
///
/// Granica preuzimanja (redoslijed zaključan s korisnikom): isti Part · ima tehnologiju · kompatibilna
/// klasifikacija · rezultat nosi rez · layout spreman. Svježina se ne provjerava nego OSTVARUJE.
/// </summary>
public sealed class SinglePartAdoptsJobToolpathTests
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

    /// <summary>Isti procesor koji hrani Job canvas — dijeljeni Layer 1, ne zaseban Single Part izračun.</summary>
    private static IPartProcessor SharedProcessor()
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

    private static SinglePartViewModel Vm(
        Part part,
        TechnologyEntry profile,
        IPartProcessor processor,
        Action<PartToolpathEntry>? storeToolpath = null) => new(
        part,
        dxfSources: [],
        processor,
        new PartFingerprintService(),
        new SheetProgramComposer(new ToolpathTransformService()),
        () => [profile],
        Substitute.For<IPostProcessorCatalog>(),
        Substitute.For<IFileSaveService>(),
        jobName: "Job",
        storeToolpath: storeToolpath);

    /// <summary>Dio kakav Job preda Single Partu: tehnologija primijenjena, rez već izračunat.</summary>
    private static Part PartWithTechnology(TechnologyEntry profile)
        => TechnologyApplication.Apply(NewPart(), profile, DateTime.UtcNow);

    // ---- Jezgra C1 ----

    [Fact]
    public void UlazakSKompatibilnimRezultatom_PreuzimaPutanju()
    {
        var profile = Profile();

        var vm = Vm(PartWithTechnology(profile), profile, SharedProcessor());

        vm.PlacedToolpath.ShouldNotBeNull();
        vm.PlacedToolpathState.ShouldBe(PlacedToolpathState.Ready);
        vm.HasToolpath.ShouldBeTrue();
        vm.ReadyForGCode.ShouldBeTrue();
    }

    /// <summary>Bez ovoga Job i Single Part i dalje govore različito o istom dijelu u istom trenutku.</summary>
    [Fact]
    public void PrikazIStatus_SeSlazu()
    {
        var profile = Profile();

        var vm = Vm(PartWithTechnology(profile), profile, SharedProcessor());

        vm.ToolpathStatusText.ShouldBe("Putanja spremna");
        // Statistika dolazi iz preuzetog programa, ne iz praznog stanja.
        //
        // N4b: broj probijanja se sada BROJI iz sekvenci, a ne čita iz deklarirane `ToolpathStatistics`. Ovaj
        // fixture nosi jednu sekvencu uz statistiku koja tvrdi nulu — pa je do N4b test mjerio tu deklaraciju,
        // a sada mjeri stvarnost. U aplikaciji razlike nema: `ToolpathGenerator` uvijek upiše broj sekvenci.
        vm.PierceCount.ShouldBe(1);
        vm.EstimatedTime.ShouldNotBeEmpty(); // popunjena → panel prikazuje sažetak umjesto „Kreiraj putanju"
    }

    // ---- Granice preuzimanja ----

    [Fact]
    public void NekompatibilnaKlasifikacija_NePreuzima()
    {
        var profile = Profile();
        var changed = PartWithTechnology(profile) with { ThicknessMm = 8.0 };

        var vm = Vm(changed, profile, SharedProcessor());

        vm.HasToolpath.ShouldBeFalse();
        vm.PlacedToolpath.ShouldBeNull();
        vm.PlacedToolpathState.ShouldBe(PlacedToolpathState.Incompatible);
        vm.ReadyForGCode.ShouldBeFalse();
    }

    [Fact]
    public void BezTehnologije_NePreuzima()
    {
        var vm = Vm(NewPart(), Profile(), SharedProcessor());

        vm.HasToolpath.ShouldBeFalse();
        vm.PlacedToolpath.ShouldBeNull();
        vm.PlacedToolpathState.ShouldBe(PlacedToolpathState.None);
    }

    /// <summary>Rezultat bez reza (npr. tehnologija primijenjena, ali generator nije proizveo putanju).</summary>
    [Fact]
    public void RezultatBezReza_NePreuzima()
    {
        var profile = Profile();
        var processor = Substitute.For<IPartProcessor>();
        processor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>()).Returns(ci =>
            new PartResult
            {
                PartId = ci.Arg<Part>().Id,
                Validation = new ValidationReport([]),
                Contours = [Square(0)],
                Review = [],
                Toolpaths = [],
                HasToolpath = false,
            });

        var vm = Vm(PartWithTechnology(profile), profile, processor);

        vm.HasToolpath.ShouldBeFalse();
        vm.PlacedToolpath.ShouldBeNull();
    }

    /// <summary>Rezultat tuđeg dijela nikad se ne smije plasirati na ovaj dio.</summary>
    [Fact]
    public void RezultatDrugogDijela_NePreuzima()
    {
        var profile = Profile();
        var processor = Substitute.For<IPartProcessor>();
        processor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>()).Returns(ci =>
            new PartResult
            {
                PartId = Guid.NewGuid(), // NIJE _part.Id
                Validation = new ValidationReport([]),
                Contours = [Square(0)],
                Review = [],
                Toolpaths = [new PartToolpath { Program = Program(TechnologySettings.Default) }],
                HasToolpath = true,
            });

        var vm = Vm(PartWithTechnology(profile), profile, processor);

        vm.HasToolpath.ShouldBeFalse();
        vm.PlacedToolpath.ShouldBeNull();
    }

    // ---- Cijena: preuzimanje ne smije pokrenuti CAM ponovno ----

    /// <summary>
    /// <c>Compose</c> je placement transformacija; skupi generator je već odradio svoje u Layer 1. Ako se broj
    /// poziva <c>Process</c> ikad poveća, preuzimanje je prestalo biti besplatno.
    /// </summary>
    [Fact]
    public void Preuzimanje_NePokreceCamPonovno()
    {
        var profile = Profile();
        var processor = SharedProcessor();

        var vm = Vm(PartWithTechnology(profile), profile, processor);

        vm.PlacedToolpath.ShouldNotBeNull(); // preuzeto
        processor.Received(1).Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>());
    }

    // ---- Odluka (1): preuzimanje je stanje u memoriji ----

    /// <summary>
    /// ZAKLJUČAVA odluku: Layer-2 cache je artefakt koji korisnik SVJESNO stvara. Punjenje pri samom ulasku u
    /// Single Part označilo bi projekt promijenjenim bez ijedne korisničke izmjene. Ako netko za pola godine
    /// pomisli „zašto ovo ne spremamo?" — odgovor je ovaj test.
    /// </summary>
    [Fact]
    public void Preuzimanje_NePuniLayer2Cache()
    {
        var profile = Profile();
        var stored = 0;

        var vm = Vm(PartWithTechnology(profile), profile, SharedProcessor(), storeToolpath: _ => stored++);

        vm.PlacedToolpath.ShouldNotBeNull(); // preuzeto
        stored.ShouldBe(0);                  // ali NIŠTA nije zapisano
    }

    /// <summary>Suprotna strana iste odluke: eksplicitan „Kreiraj putanju" ZAISTA sprema.</summary>
    [Fact]
    public void EksplicitnoKreiranje_PuniLayer2Cache()
    {
        var profile = Profile();
        var stored = 0;
        var vm = Vm(PartWithTechnology(profile), profile, SharedProcessor(), storeToolpath: _ => stored++);

        vm.CreateToolpathCommand.Execute(null);

        stored.ShouldBe(1);
    }
}
