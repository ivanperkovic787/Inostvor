using System.Globalization;
using System.Text.RegularExpressions;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Geometry.Contours;
using Inostvor.Kernel.Primitives;
using Inostvor.Post;
using Inostvor.Post.Plugins;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// A2.1 od kraja do kraja: rotacija komada stiže do G-koda.
///
/// Rotacija nije prikaz — ona mijenja transformirane sekvence, pa i tekst programa. Ovaj test to zatvara: kad
/// se komad zavrti, koordinate u <c>G00</c>/<c>G01</c> moraju se promijeniti, a duljina reza ostati ista
/// (rotacija je izometrija).
/// </summary>
public sealed class PlacementOrientationGCodeTests
{
    private const double Feed = 3000.0;
    private const double Rounding = 0.0006;   // Mach3 piše 3 decimale

    private static readonly Regex RapidXy = new(
        @"^G0+\s+X(?<x>-?[\d.]+)\s+Y(?<y>-?[\d.]+)\s*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Guid PartId = Guid.NewGuid();
    private static readonly Guid SheetId = Guid.NewGuid();

    /// <summary>Geometrija DALEKO od ishodišta dijela — ista zamka kao u Core testovima.</summary>
    private static IReadOnlyList<Contour> FarRectangle()
    {
        var entities = new[]
        {
            new ImportedEntity(
            [
                new LineSeg(new Point2(500, 300), new Point2(700, 300)),
                new LineSeg(new Point2(700, 300), new Point2(700, 400)),
                new LineSeg(new Point2(700, 400), new Point2(500, 400)),
                new LineSeg(new Point2(500, 400), new Point2(500, 300)),
            ], "0", "TEST", null),
        };

        return new ContourClassifier().Classify(
            new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours);
    }

    private static PartResult Part()
    {
        var pierce = new Point2(510, 310);
        var program = new ToolpathProgram(
            [
                new CutSequence(1, pierce,
                    [new CutMove(new LineSeg(pierce, new Point2(690, 310)), MoveKind.Cut, Feed)])
                {
                    PierceTime = 0.6,
                },
            ],
            [new RapidMove(new Point2(0, 0), pierce)],
            TechnologySettings.Default with { FeedRate = Feed, RapidRate = 6000.0, PierceTime = 0.6 },
            new ToolpathStatistics(180, 600, 3.6, 6.0, 0.6, 1));

        return new PartResult
        {
            PartId = PartId,
            Validation = new ValidationReport([]),
            Contours = FarRectangle(),
            Review = [],
            HasToolpath = true,
            Toolpaths = [new PartToolpath { Program = program }],
        };
    }

    private static string GCode(Placement placement)
    {
        var sheet = new SheetProgramComposer(new ToolpathTransformService())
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
                            Placements = [placement],
                        },
                    ],
                },
                [Part()])
            .ShouldHaveSingleItem();

        var plugin = new Mach3PostPlugin();
        return plugin.Create(plugin.DefaultDialect, BuiltInMachineProfiles.Mach3Plasma).Generate(sheet).GCode;
    }

    private static Point2 FirstRapid(string gcode)
    {
        foreach (var line in gcode.Split('\n'))
        {
            var m = RapidXy.Match(line.Trim());
            if (m.Success)
            {
                return new Point2(
                    double.Parse(m.Groups["x"].Value, CultureInfo.InvariantCulture),
                    double.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture));
            }
        }

        throw new InvalidOperationException("G-kod nema nijedan brzi hod.");
    }

    private static Placement Base() => new()
    {
        PartId = PartId,
        SheetId = SheetId,
        Position = new Point2(100, 50),
    };

    [Fact]
    public void Rotacija_MijenjaKoordinateUGKodu()
    {
        var contours = FarRectangle();
        var original = Base();
        var rotated = PlacementOrientation.Rotate(original, contours, 90);

        var prije = FirstRapid(GCode(original));
        var poslije = FirstRapid(GCode(rotated));

        poslije.DistanceTo(prije).ShouldBeGreaterThan(1.0);
    }

    /// <summary>
    /// Rotacija je IZOMETRIJA: duljina reza i broj probijanja ostaju isti, mijenja se samo gdje rez leži.
    /// Da se ijedan od ta dva broja promijenio, transformacija bi deformirala geometriju.
    /// </summary>
    [Fact]
    public void Rotacija_NeMijenjaDuljinuReza()
    {
        var contours = FarRectangle();
        var original = Base();
        var rotated = PlacementOrientation.Rotate(original, contours, 90);

        var prije = Sheet(original).Statistics;
        var poslije = Sheet(rotated).Statistics;

        poslije.CutLength.ShouldBe(prije.CutLength, 1e-9);
        poslije.PierceCount.ShouldBe(prije.PierceCount);
    }

    /// <summary>Četiri puta 90° vraća G-kod na isti tekst — puni krug je identiteta.</summary>
    [Fact]
    public void CetiriRotacije_VracajuIstiGKod()
    {
        var contours = FarRectangle();
        var original = Base();

        var current = original;
        for (var i = 0; i < 4; i++)
        {
            current = PlacementOrientation.Rotate(current, contours, 90);
        }

        var prije = FirstRapid(GCode(original));
        var poslije = FirstRapid(GCode(current));

        poslije.X.ShouldBe(prije.X, Rounding);
        poslije.Y.ShouldBe(prije.Y, Rounding);
    }

    private static SheetProgram Sheet(Placement placement)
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
                            Placements = [placement],
                        },
                    ],
                },
                [Part()])
            .ShouldHaveSingleItem();
}
