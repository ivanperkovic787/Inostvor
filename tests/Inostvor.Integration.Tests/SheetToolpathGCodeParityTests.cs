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
/// N4b: putanja koju operater VIDI i putanja koju stroj DOBIVA moraju biti ista.
///
/// Post ne čita <c>Rapids</c> — brze pomake izvodi iz <c>PiercePoint</c> svake sekvence. To su dakle dva puta
/// do iste stvari, pa bi se prvom izmjenom mogli razići, a nitko ne bi primijetio. Ovaj test to zatvara:
/// odredišta rapida u spljoštenoj putanji moraju redom odgovarati <c>G00 X Y</c> naredbama u tekstu.
///
/// Post se NE mijenja zbog testa — parser živi ovdje i namjerno je minimalan.
/// </summary>
public sealed class SheetToolpathGCodeParityTests
{
    private const double Feed = 3000.0;

    /// <summary>Mach3 dijalekt piše 3 decimale, pa usporedba ide s tolerancijom pola zadnje znamenke.</summary>
    private const double Rounding = 0.0006;

    private static readonly Regex RapidXy = new(
        @"^G0+\s+X(?<x>-?[\d.]+)\s+Y(?<y>-?[\d.]+)\s*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static CutSequence Seq(int id, Point2 pierce, Point2 end)
        => new(id, pierce,
        [
            new CutMove(new LineSeg(pierce, new Point2(pierce.X + 2, pierce.Y)), MoveKind.LeadIn, Feed),
            new CutMove(new LineSeg(new Point2(pierce.X + 2, pierce.Y), end), MoveKind.Cut, Feed),
            new CutMove(new LineSeg(end, new Point2(end.X + 3, end.Y)), MoveKind.LeadOut, Feed),
        ])
        {
            PierceTime = 0.6,
        };

    /// <summary>Dio s dvije konture; na lim ide dvaput, na različite pozicije.</summary>
    private static (SheetProgram Sheet, ToolpathProgram Path) Build()
    {
        var partId = Guid.NewGuid();
        var sheetId = Guid.NewGuid();

        var program = new ToolpathProgram(
            [Seq(1, new Point2(10, 10), new Point2(60, 10)), Seq(2, new Point2(10, 40), new Point2(60, 40))],
            // Lokalni rapidi iz ishodišta DIJELA — na limu su besmisleni; lanac se gradi iznova.
            [new RapidMove(new Point2(0, 0), new Point2(10, 10)), new RapidMove(new Point2(63, 10), new Point2(10, 40))],
            TechnologySettings.Default with { FeedRate = Feed, RapidRate = 6000.0, PierceTime = 0.6 },
            new ToolpathStatistics(100, 63, 2, 0.6, 1.2, 2));

        var part = new PartResult
        {
            PartId = partId,
            Validation = new ValidationReport([]),
            Contours = [],
            Review = [],
            HasToolpath = true,
            Toolpaths = [new PartToolpath { Program = program }],
        };

        Placement At(double x, double y) => new()
        {
            PartId = partId,
            SheetId = sheetId,
            Position = new Point2(x, y),
            BoundingBox = new Aabb(x, y, x + 70, y + 50),
        };

        var layout = new NestingLayout
        {
            Sheets =
            [
                new NestedSheet
                {
                    Id = sheetId,
                    SheetStockId = Guid.NewGuid(),
                    MachineId = Guid.NewGuid(),
                    Placements = [At(100, 100), At(400, 250)],
                },
            ],
        };

        var sheet = new SheetProgramComposer(new ToolpathTransformService())
            .Compose(layout, [part])
            .ShouldHaveSingleItem();

        return (sheet, SheetToolpathBuilder.Flatten(sheet).ShouldNotBeNull());
    }

    // CA1859: konkretan tip — metoda je privatna i pozivatelji su u istoj datoteci.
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
    public void OdredistaRapida_OdgovarajuGKodu()
    {
        var (sheet, path) = Build();

        var fromGCode = RapidTargetsFromGCode(sheet);

        fromGCode.Count.ShouldBe(path.Rapids.Count);
        for (var i = 0; i < fromGCode.Count; i++)
        {
            fromGCode[i].X.ShouldBe(path.Rapids[i].To.X, Rounding);
            fromGCode[i].Y.ShouldBe(path.Rapids[i].To.Y, Rounding);
        }
    }

    [Fact]
    public void BrojRapida_JednakBrojuSekvenci()
    {
        var (sheet, path) = Build();

        path.Rapids.Count.ShouldBe(path.Sequences.Count);
        path.Sequences.Count.ShouldBe(4);                        // 2 komada × 2 konture
        RapidTargetsFromGCode(sheet).Count.ShouldBe(4);
    }

    /// <summary>
    /// Prvi rapid je jedini asimetričan: njegov <c>From</c> = (0,0) lima postoji samo u modelu, jer je stroj
    /// ondje prije starta programa. Odredište mora biti isto.
    /// </summary>
    [Fact]
    public void PrviRapid_IzNulTockeLima_NaIstiProbodKaoGKod()
    {
        var (sheet, path) = Build();

        path.Rapids[0].From.ShouldBe(new Point2(0, 0));
        path.Rapids[0].To.ShouldBe(new Point2(110, 110));        // placement (100,100) + probod (10,10)
        RapidTargetsFromGCode(sheet)[0].X.ShouldBe(110.0, Rounding);
    }

    /// <summary>Statistika koju post ispisuje u zaglavlje mora biti statistika stvarne putanje.</summary>
    [Fact]
    public void ZaglavljeGKoda_NosiStatistikuStvarnePutanje()
    {
        var (sheet, path) = Build();

        sheet.Statistics.RapidLength.ShouldBe(path.Statistics.RapidLength, 1e-9);
        sheet.Statistics.TotalTimeSeconds.ShouldBe(path.Statistics.TotalTimeSeconds, 1e-9);

        // I stvarno je izračunata iz lanca, ne zbrojena po operacijama (2 × 63 = 126 bi bio stari broj).
        sheet.Statistics.RapidLength.ShouldNotBe(126.0);
    }
}
