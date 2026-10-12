using System;
using System.Collections.Generic;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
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
/// F0 (ADR-047 §5.4; vlasnik 2026-10-12): G7 potvrda odstupanja na DXF dijelu prestaje vrijediti kad se promijeni
/// identitet importera (paket ili pravila) — operater mora ponovno pregledati; nema migracije potvrde. Dio iz kataloga
/// oblika zadržava potvrdu (otisak mu se ne mijenja).
/// </summary>
public sealed class F0DeviationAcknowledgementTests
{
    private static readonly ImportIdentity A = new("DXF", "netDxf", 1, "3.0.1");
    private static readonly ImportIdentity NewPackage = new("DXF", "netDxf", 1, "3.0.2");
    private static readonly ImportIdentity NewRules = new("DXF", "netDxf", 2, "3.0.1");

    private static readonly ProjectDxfSource Source = new(Guid.NewGuid(), "a.dxf", "C:/x/a.dxf", "abc");
    private static readonly MachineProfile Machine = new() { Name = "Parkside", PostProcessorId = "mach3" };

    private static readonly TechnologyEntry Profile = new()
    {
        Id = Guid.NewGuid(),
        Name = "Čelik",
        Material = "S235JR",
        ThicknessMm = 5.0,
        Settings = TechnologySettings.Default,
    };

    private static Part Configured(PartSource source) => TechnologyApplication.Apply(new Part
    {
        Name = "P01",
        Source = source,
        Material = "S235JR",
        ThicknessMm = 5.0,
        Machine = Machine,
    }, Profile, DateTime.UtcNow);

    private static Contour Square()
    {
        var poly = new Polyline2(
        [
            new LineSeg(new Point2(0, 0), new Point2(10, 0)),
            new LineSeg(new Point2(10, 0), new Point2(10, 10)),
            new LineSeg(new Point2(10, 10), new Point2(0, 10)),
            new LineSeg(new Point2(0, 10), new Point2(0, 0)),
        ]);
        return new Contour(0, poly, "0", ContourKind.Outer, false);
    }

    /// <summary>Procesor koji uvijek javi odstupanje (rupa uža od kerfa) — G7 traži potvrdu.</summary>
    private static IPartProcessor ProcessorWithDeviation()
    {
        var processor = Substitute.For<IPartProcessor>();
        processor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>()).Returns(ci =>
        {
            var p = ci.Arg<Part>();
            var seq = new CutSequence(0, new Point2(0, 0),
                [new CutMove(new LineSeg(new Point2(0, 0), new Point2(10, 0)), MoveKind.Cut, p.Technology!.FeedRate)]);
            var program = new ToolpathProgram([seq], [new RapidMove(new Point2(0, 0), new Point2(0, 0))], p.Technology!,
                new ToolpathStatistics(0, 0, 0, 0, 0, 0));
            return new PartResult
            {
                PartId = p.Id,
                Validation = new ValidationReport([]),
                Contours = [Square()],
                Review = [new ManufacturingFinding(ValidationSeverity.Warning, FindingClassification.KerfRemovesContour,
                    "Rupa #5 uža je od kerfa", 5, null, [])],
                Toolpaths = [new PartToolpath { Program = program }],
                HasToolpath = true,
            };
        });
        return processor;
    }

    private static SinglePartViewModel Vm(Part part, ImportIdentity identity) => new(
        part, dxfSources: [Source], ProcessorWithDeviation(), TestFingerprints.Create(identity),
        new SheetProgramComposer(new ToolpathTransformService()),
        () => [Profile], Substitute.For<IPostProcessorCatalog>(), Substitute.For<IFileSaveService>(),
        jobName: "Job");

    private static Part AcknowledgedUnder(Part part, ImportIdentity identity)
        => part with { DeviationAcknowledgedFingerprint = TestFingerprints.Create(identity).Compute(part, [Source]).Value };

    [Fact] // kontrola: isti identitet → potvrda vrijedi
    public void IstiIdentitet_PotvrdaVrijedi()
    {
        var vm = Vm(AcknowledgedUnder(Configured(PartSource.FromDxf(Source.Id)), A), A);

        vm.HasAcknowledgedDeviation.ShouldBeTrue();
        vm.ReadyForGCode.ShouldBeTrue();
    }

    [Fact] // novi paket uz ISTI RulesVersion → potvrda prestaje vrijediti, izvoz blokiran
    public void NoviPaket_DxfPotvrdaNeVrijedi()
    {
        var vm = Vm(AcknowledgedUnder(Configured(PartSource.FromDxf(Source.Id)), A), NewPackage);

        vm.HasAcknowledgedDeviation.ShouldBeFalse();
        vm.NeedsDeviationAcknowledgement.ShouldBeTrue();
        vm.ReadyForGCode.ShouldBeFalse();
    }

    [Fact]
    public void NovaPravila_DxfPotvrdaNeVrijedi()
    {
        var vm = Vm(AcknowledgedUnder(Configured(PartSource.FromDxf(Source.Id)), A), NewRules);

        vm.NeedsDeviationAcknowledgement.ShouldBeTrue();
        vm.ReadyForGCode.ShouldBeFalse();
    }

    [Fact] // oblik: otisak ne ovisi o importeru → potvrda ostaje
    public void Oblik_PotvrdaOstajeNakonPromjeneIdentiteta()
    {
        var shape = Configured(PartSource.FromShape("x", new Dictionary<string, double>()));
        var vm = Vm(AcknowledgedUnder(shape, A), NewPackage);

        vm.HasAcknowledgedDeviation.ShouldBeTrue();
        vm.ReadyForGCode.ShouldBeTrue();
    }

    [Fact] // ponovna potvrda nakon promjene vrijedi samo za novi otisak
    public void PonovnaPotvrda_NakonPromjene_VrijediZaNoviOtisak()
    {
        string? persisted = null;
        var part = AcknowledgedUnder(Configured(PartSource.FromDxf(Source.Id)), A);
        var vm = new SinglePartViewModel(
            part, dxfSources: [Source], ProcessorWithDeviation(), TestFingerprints.Create(NewPackage),
            new SheetProgramComposer(new ToolpathTransformService()),
            () => [Profile], Substitute.For<IPostProcessorCatalog>(), Substitute.For<IFileSaveService>(),
            jobName: "Job", persistAcknowledgement: fp => persisted = fp);

        vm.AcknowledgeDeviationCommand.Execute(null);

        vm.ReadyForGCode.ShouldBeTrue();
        persisted.ShouldBe(TestFingerprints.Create(NewPackage).Compute(part, [Source]).Value);
        persisted.ShouldNotBe(part.DeviationAcknowledgedFingerprint);
    }
}
