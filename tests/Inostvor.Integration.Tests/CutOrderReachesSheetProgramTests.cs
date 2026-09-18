using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// N3 ↔ N4: redoslijed koji operater odredi mora stići do programa lima.
///
/// `NestedSheet.Placements` je autoritet redoslijeda rezanja; `SheetProgramComposer` ga samo prenosi. Ovaj
/// test to fiksira — da nitko kasnije ne uvede sortiranje „jer tako izgleda urednije" i time tiho poništi
/// korisnikovu odluku. Inventar N3 pokazao je da takav test dosad nije postojao.
/// </summary>
public sealed class CutOrderReachesSheetProgramTests
{
    [Fact]
    public void SheetProgramComposer_CuvaPoredakPlacementa()
    {
        var partId = Guid.NewGuid();
        var sheetId = Guid.NewGuid();

        Placement At(double x) => new()
        {
            PartId = partId,
            SheetId = sheetId,
            Position = new Point2(x, 0),
            BoundingBox = new Aabb(x, 0, x + 10, 10),
        };

        // Poredak NAMJERNO nije po X: da se vidi da se prenosi zadani redoslijed, a ne neki izvedeni.
        var a = At(300);
        var b = At(100);
        var c = At(200);

        var layout = new NestingLayout
        {
            Sheets = [new NestedSheet { Id = sheetId, SheetStockId = Guid.NewGuid(), Placements = [a, b, c] }],
        };

        var part = new PartResult
        {
            PartId = partId,
            Validation = new ValidationReport([]),
            Contours = [],
            Review = [],
            Toolpaths =
            [
                new PartToolpath
                {
                    Program = new ToolpathProgram(
                        [], [], TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 0)),
                },
            ],
        };

        var programs = new SheetProgramComposer(new ToolpathTransformService()).Compose(layout, [part]);

        programs.ShouldHaveSingleItem().Operations
            .Cast<PlacementOperation>()
            .Select(o => o.PlacementId)
            .ShouldBe(new[] { a.Id, b.Id, c.Id });
    }
}
