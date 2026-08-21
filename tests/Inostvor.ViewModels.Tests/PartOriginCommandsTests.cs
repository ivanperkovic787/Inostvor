using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Geometry.Contours;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// ADR-021 (Increment 2): komande za nul-točku pišu <see cref="Part.OriginOffset"/> natrag u
/// definiciju (onEdit → reobrada). „Kut"/„Centar" računaju referencu iz TRENUTNOG okvira i
/// zbrajaju je na postojeći offset (OriginOffset_new = OriginOffset_cur + R); „Reset" vraća
/// (0,0). Bez izračunate geometrije komande su onemogućene.
/// </summary>
public sealed class PartOriginCommandsTests
{
    private static IReadOnlyList<Contour> Square(double min, double max)
    {
        var entities = new[]
        {
            new ImportedEntity(
            [
                new LineSeg(new Point2(min, min), new Point2(max, min)),
                new LineSeg(new Point2(max, min), new Point2(max, max)),
                new LineSeg(new Point2(max, max), new Point2(min, max)),
                new LineSeg(new Point2(min, max), new Point2(min, min)),
            ], "0", "TEST", null),
        };

        return new ContourClassifier().Classify(
            new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours);
    }

    private static PartResult ResultWith(Guid id, IReadOnlyList<Contour> contours) => new()
    {
        PartId = id,
        Validation = new ValidationReport([]),
        Contours = contours,
        Review = [],
        Toolpaths = [],
    };

    private static PartItemViewModel WithGeometry(double min, double max)
    {
        var part = new Part { Name = "P", Source = PartSource.FromDxf(Guid.NewGuid()) };
        var vm = new PartItemViewModel(part, new PartStageResolver());
        vm.SetResult(ResultWith(part.Id, Square(min, max)));
        return vm;
    }

    [Fact]
    public void Kut_PostavljaOffsetNaDonjiLijeviKutOkvira()
    {
        var vm = WithGeometry(10.0, 110.0);

        vm.SetOriginToCornerCommand.Execute(null);

        vm.Part.OriginOffset.ShouldBe(new Point2(10.0, 10.0));
    }

    [Fact]
    public void Centar_PostavljaOffsetNaSredisteOkvira()
    {
        var vm = WithGeometry(10.0, 110.0);

        vm.SetOriginToCenterCommand.Execute(null);

        vm.Part.OriginOffset.ShouldBe(new Point2(60.0, 60.0));
    }

    [Fact]
    public void Reset_VracaOffsetNaNulu()
    {
        var vm = WithGeometry(10.0, 110.0);
        vm.SetOriginToCornerCommand.Execute(null);
        vm.Part.OriginOffset.ShouldNotBe(Point2.Origin);

        vm.ResetOriginCommand.Execute(null);

        vm.Part.OriginOffset.ShouldBe(Point2.Origin);
    }

    [Fact]
    public void Kut_JeAditivan_NaPostojeciOffset()
    {
        // ADR-021: R je u TRENUTNOM (već pomaknutom) prostoru → novi offset = stari + R.
        var vm = WithGeometry(10.0, 110.0);
        vm.SetOriginToCornerCommand.Execute(null); // offset = (10,10)

        // Reobrada: geometrija je sad pomaknuta (kut u 0,0); ponovni „Kut" ne smije ništa pomaknuti.
        vm.SetResult(ResultWith(vm.Part.Id, Square(0.0, 100.0)));
        vm.SetOriginToCornerCommand.Execute(null);

        vm.Part.OriginOffset.ShouldBe(new Point2(10.0, 10.0));
    }

    [Fact]
    public void BezGeometrije_KomandeOnemogucene()
    {
        var part = new Part { Name = "P", Source = PartSource.FromDxf(Guid.NewGuid()) };
        var vm = new PartItemViewModel(part, new PartStageResolver());

        vm.HasGeometry.ShouldBeFalse();
        vm.SetOriginToCornerCommand.CanExecute(null).ShouldBeFalse();
        vm.SetOriginToCenterCommand.CanExecute(null).ShouldBeFalse();
    }
}
