using System.Globalization;
using System.Text.RegularExpressions;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Inostvor.Post;
using Inostvor.Post.Plugins;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// N4c od kraja do kraja: strategija → <c>Placements</c> → <c>SheetProgram</c> → putanja lima → G-kod.
///
/// Poanta nije da strategija dobro računa (to pokrivaju Core testovi), nego da njezin ishod PROPUTUJE cijeli
/// niz bez ijednog usputnog sortiranja. Svaka od ove četiri razine mogla bi „popraviti" red po svome; test
/// fiksira da nijedna to ne radi.
/// </summary>
public sealed class SheetCutOrderStrategyEndToEndTests
{
    private const double Feed = 3000.0;
    private const double Rounding = 0.0006;   // Mach3 piše 3 decimale

    private static readonly Regex RapidXy = new(
        @"^G0+\s+X(?<x>-?[\d.]+)\s+Y(?<y>-?[\d.]+)\s*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Guid PartId = Guid.NewGuid();
    private static readonly Guid SheetId = Guid.NewGuid();

    /// <summary>Jedna kontura po komadu: probod lokalno u (10,10), kraj reza u (60,10).</summary>
    private static PartResult Part()
    {
        var pierce = new Point2(10, 10);
        var program = new ToolpathProgram(
            [
                new CutSequence(1, pierce,
                    [new CutMove(new LineSeg(pierce, new Point2(60, 10)), MoveKind.Cut, Feed)])
                {
                    PierceTime = 0.6,
                },
            ],
            [new RapidMove(new Point2(0, 0), pierce)],
            TechnologySettings.Default with { FeedRate = Feed, RapidRate = 6000.0, PierceTime = 0.6 },
            new ToolpathStatistics(50, 14.1, 1, 0.14, 0.6, 1));

        return new PartResult
        {
            PartId = PartId,
            Validation = new ValidationReport([]),
            Contours = [],
            Review = [],
            HasToolpath = true,
            Toolpaths = [new PartToolpath { Program = program }],
        };
    }

    private static Placement At(double x, double y) => new()
    {
        PartId = PartId,
        SheetId = SheetId,
        Position = new Point2(x, y),
        BoundingBox = new Aabb(x, y, x + 100, y + 100),
    };

    /// <summary>
    /// Mreža 2×2, zadana REDOM PO REDOVIMA: A(0,0) B(110,0) C(0,110) D(110,110).
    /// Cik-cak od toga mora napraviti A B D C — drugi red obrnut.
    /// </summary>
    private static IReadOnlyList<Placement> Grid()
        => [At(0, 0), At(110, 0), At(0, 110), At(110, 110)];

    private static SheetCutOrderInput InputFor(IReadOnlyList<Placement> placements)
        => new()
        {
            Placements = placements,
            Bounds = placements.ToDictionary(p => p.Id, p => p.BoundingBox),
        };

    private static SheetProgram Compose(IReadOnlyList<Placement> placements)
        => new SheetProgramComposer(new ToolpathTransformService())
            .Compose(
                new NestingLayout
                {
                    Sheets =
                    [
                        new NestedSheet
                        {
                            Id = SheetId,
                            SheetStockId = Guid.NewGuid(),
                            MachineId = Guid.NewGuid(),
                            Placements = placements,
                            CutOrderStrategyId = ZigZagSheetCutOrderStrategy.StrategyId,
                        },
                    ],
                },
                [Part()])
            .ShouldHaveSingleItem();

    private static List<Point2> RapidTargetsFromGCode(SheetProgram sheet)
    {
        var plugin = new Mach3PostPlugin();
        var gcode = plugin.Create(plugin.DefaultDialect, BuiltInMachineProfiles.Mach3Plasma).Generate(sheet).GCode;

        var targets = new List<Point2>();
        foreach (var line in gcode.Split('\n'))
        {
            var m = RapidXy.Match(line.Trim());
            if (m.Success)
            {
                targets.Add(new Point2(
                    double.Parse(m.Groups["x"].Value, CultureInfo.InvariantCulture),
                    double.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture)));
            }
        }

        return targets;
    }

    [Fact]
    public void CikCak_StizeDoSheetProgramOperacija()
    {
        var grid = Grid();
        var ordered = new ZigZagSheetCutOrderStrategy().Order(InputFor(grid));

        ordered.ShouldBe([grid[0], grid[1], grid[3], grid[2]]);

        Compose(ordered).Operations
            .Cast<PlacementOperation>()
            .Select(o => o.PlacementId)
            .ShouldBe([grid[0].Id, grid[1].Id, grid[3].Id, grid[2].Id]);
    }

    /// <summary>Lanac brzih hodova nastaje IZ redoslijeda operacija — ne iz položaja komada na limu.</summary>
    [Fact]
    public void CikCak_StizeDoLancaBrzihHodova()
    {
        var ordered = new ZigZagSheetCutOrderStrategy().Order(InputFor(Grid()));

        var path = SheetToolpathBuilder.Flatten(Compose(ordered)).ShouldNotBeNull();

        // Probodi = pozicija komada + lokalni (10,10), redom A → B → D → C.
        path.Rapids.Select(r => r.To).ShouldBe(
            [new Point2(10, 10), new Point2(120, 10), new Point2(120, 120), new Point2(10, 120)]);

        path.Rapids[0].From.ShouldBe(new Point2(0, 0));                 // start iz nul-točke lima
        path.Rapids[1].From.ShouldBe(new Point2(60, 10));               // pa s KRAJA prethodnog reza
    }

    [Fact]
    public void CikCak_StizeDoGKoda()
    {
        var ordered = new ZigZagSheetCutOrderStrategy().Order(InputFor(Grid()));
        var sheet = Compose(ordered);

        var targets = RapidTargetsFromGCode(sheet);

        targets.Count.ShouldBe(4);
        targets[2].X.ShouldBe(120.0, Rounding);     // treći rezani je GORNJI DESNI (cik-cak), ne donji lijevi
        targets[2].Y.ShouldBe(120.0, Rounding);
        targets[3].X.ShouldBe(10.0, Rounding);
        targets[3].Y.ShouldBe(120.0, Rounding);
    }

    /// <summary>
    /// Što redoslijed SMIJE promijeniti: prazan hod. Što NE SMIJE: sam rez.
    ///
    /// Namjerno se NE tvrdi da je cik-cak kraći. Na ovom fixteru je čak i duži: svaki komad se reže slijeva
    /// nadesno, pa baklja svaki put završi na desnoj strani i „povratni" red mora natrag preko cijele širine.
    /// Cik-cak se isplati kad su probod i kraj reza blizu (komadi s više kontura), što je stvar geometrije, a
    /// ne strategije. Tvrdnja o uštedi zato pripada mjerenju na stvarnom limu, ne ovom testu.
    /// </summary>
    [Fact]
    public void Preslagivanje_MijenjaSamoPrazanHod()
    {
        var grid = Grid();

        var rowByRow = SheetToolpathBuilder.Flatten(Compose(grid)).ShouldNotBeNull();
        var zigZag = SheetToolpathBuilder
            .Flatten(Compose(new ZigZagSheetCutOrderStrategy().Order(InputFor(grid))))
            .ShouldNotBeNull();

        zigZag.Statistics.RapidLength.ShouldNotBe(rowByRow.Statistics.RapidLength);

        zigZag.Statistics.CutLength.ShouldBe(rowByRow.Statistics.CutLength, 1e-9);
        zigZag.Statistics.CutTimeSeconds.ShouldBe(rowByRow.Statistics.CutTimeSeconds, 1e-9);
        zigZag.Statistics.PierceCount.ShouldBe(rowByRow.Statistics.PierceCount);
        zigZag.Statistics.PierceTimeSeconds.ShouldBe(rowByRow.Statistics.PierceTimeSeconds, 1e-9);
    }

    /// <summary>
    /// `manual` je identitet: mora vratiti DOSLOVNO isti niz. Da išta dira, „primijeni ručni redoslijed" bio
    /// bi naredba koja tiho mijenja ono što tvrdi da čuva.
    /// </summary>
    [Fact]
    public void Manual_NePremjestaNista()
    {
        var grid = Grid();

        new ManualSheetCutOrderStrategy().Order(InputFor(grid)).ShouldBe(grid);
    }
}
