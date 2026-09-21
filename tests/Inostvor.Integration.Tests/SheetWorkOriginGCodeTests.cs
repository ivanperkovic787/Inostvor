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
/// C: nul-točka lima od kraja do kraja — jedino mjesto gdje koordinate lima postaju koordinate stroja.
///
/// <para>Ovdje se zaključavaju tri stvari koje se ne smiju razići:</para>
/// <list type="number">
///   <item>pomak se doista vidi u <c>X</c>/<c>Y</c>;</item>
///   <item><c>I</c>/<c>J</c> i <c>Z</c> ostaju NETAKNUTI — prvi su relativni, drugi nisu u ravnini lima;</item>
///   <item>nula u ishodištu daje BAJT-IDENTIČAN program kao prije C — regresijska brana.</item>
/// </list>
/// </summary>
public sealed class SheetWorkOriginGCodeTests
{
    private const double Feed = 3000.0;
    private const double Rounding = 0.0006;   // Mach3 piše 3 decimale

    private static readonly Regex AnyXy = new(
        @"^G0*[0123]\s+X(?<x>-?[\d.]+)\s+Y(?<y>-?[\d.]+)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex IjPair = new(
        @"I(?<i>-?[\d.]+)\s+J(?<j>-?[\d.]+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ZLine = new(
        @"^G0*\d+\s+Z(?<z>-?[\d.]+)\s*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Guid PartId = Guid.NewGuid();
    private static readonly Guid SheetId = Guid.NewGuid();

    /// <summary>Dio s LUKOM — bez njega se `I`/`J` ne bi ni pojavili u programu, pa ni provjerili.</summary>
    private static PartResult Part()
    {
        var pierce = new Point2(10, 10);
        var arcEnd = new Point2(60, 10);

        var program = new ToolpathProgram(
            [
                new CutSequence(1, pierce,
                [
                    new CutMove(new LineSeg(pierce, new Point2(35, 10)), MoveKind.Cut, Feed),

                    // Polukrug od (35,10) do (60,10) preko vrha; centar (47.5,10) → I = 12.5, J = 0.
                    new CutMove(
                        ArcSeg.FromStartEndCenter(new Point2(35, 10), arcEnd, new Point2(47.5, 10), isCcw: false),
                        MoveKind.Cut, Feed),
                ])
                {
                    PierceTime = 0.6,
                },
            ],
            [new RapidMove(new Point2(0, 0), pierce)],
            TechnologySettings.Default with { FeedRate = Feed, RapidRate = 6000.0, PierceTime = 0.6 },
            new ToolpathStatistics(64, 14.1, 1.3, 0.14, 0.6, 1));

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

    private static string GCode(Point2 workOrigin)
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
                            WorkOrigin = workOrigin,
                            Placements =
                            [
                                new Placement
                                {
                                    PartId = PartId,
                                    SheetId = SheetId,
                                    Position = new Point2(200, 150),
                                },
                            ],
                        },
                    ],
                },
                [Part()])
            .ShouldHaveSingleItem();

        var plugin = new Mach3PostPlugin();
        return plugin.Create(plugin.DefaultDialect, BuiltInMachineProfiles.Mach3Plasma).Generate(sheet).GCode;
    }

    private static List<Point2> XyPairs(string gcode)
    {
        var points = new List<Point2>();
        foreach (var line in gcode.Split('\n'))
        {
            var m = AnyXy.Match(line.Trim());
            if (m.Success)
            {
                points.Add(new Point2(
                    double.Parse(m.Groups["x"].Value, CultureInfo.InvariantCulture),
                    double.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture)));
            }
        }

        return points;
    }

    private static List<string> Matches(string gcode, Regex pattern)
    {
        var found = new List<string>();
        foreach (var line in gcode.Split('\n'))
        {
            var m = pattern.Match(line.Trim());
            if (m.Success)
            {
                found.Add(m.Value);
            }
        }

        return found;
    }

    // ---- Regresijska brana ---------------------------------------------------------------------------

    /// <summary>
    /// NULA U ISHODIŠTU = PROGRAM KAKAV JE I BIO. Ovo je najvažniji test cijelog C: ako ikad pukne, znači da
    /// je pomak procurio u put kojim ga nema.
    /// </summary>
    [Fact]
    public void NulaUIshodistu_ProgramJeBajtIdentican()
    {
        // Referenca je lim BEZ ikakvog WorkOrigina (default) — dakle točno ono što je izlazilo prije C.
        var bezNule = GCode(Point2.Origin);
        var sIzricitomNulom = GCode(new Point2(0, 0));

        sIzricitomNulom.ShouldBe(bezNule);
    }

    // ---- Pomak ---------------------------------------------------------------------------------------

    [Fact]
    public void NulaPomicaXiY_ZaTocnoTolikoKolikoJeZadana()
    {
        var origin = new Point2(100, 50);

        var prije = XyPairs(GCode(Point2.Origin));
        var poslije = XyPairs(GCode(origin));

        poslije.Count.ShouldBe(prije.Count);
        for (var i = 0; i < prije.Count; i++)
        {
            poslije[i].X.ShouldBe(prije[i].X - origin.X, Rounding);
            poslije[i].Y.ShouldBe(prije[i].Y - origin.Y, Rounding);
        }
    }

    /// <summary>Nula desno/iznad komada tjera koordinate u minus — legitimno i ne smije se odrezati.</summary>
    [Fact]
    public void NulaIzaKomada_DajeNegativneKoordinate()
    {
        var xy = XyPairs(GCode(new Point2(1000, 1000)));

        xy.ShouldAllBe(p => p.X < 0 && p.Y < 0);
    }

    // ---- Što se NE smije promijeniti -----------------------------------------------------------------

    /// <summary>
    /// `I`/`J` su RELATIVNI vektori (centar − početak luka). Translacija ih po definiciji ne dira — i da ih
    /// dira, luk bi se deformirao. Ovo je tvrdnja koju je najlakše slučajno pokvariti.
    /// </summary>
    [Fact]
    public void IJ_OstajuNetaknuti()
    {
        var prije = Matches(GCode(Point2.Origin), IjPair);
        var poslije = Matches(GCode(new Point2(100, 50)), IjPair);

        prije.ShouldNotBeEmpty();                 // fixture doista ima luk
        poslije.ShouldBe(prije);
    }

    [Fact]
    public void Z_OstajeNetaknut()
    {
        var prije = Matches(GCode(Point2.Origin), ZLine);
        var poslije = Matches(GCode(new Point2(100, 50)), ZLine);

        prije.ShouldNotBeEmpty();
        poslije.ShouldBe(prije);
    }

    /// <summary>Broj redaka i struktura programa ostaju isti — mijenjaju se samo brojke.</summary>
    [Fact]
    public void StrukturaProgramaOstajeIsta()
    {
        var prije = GCode(Point2.Origin).Split('\n').Length;
        var poslije = GCode(new Point2(100, 50)).Split('\n').Length;

        poslije.ShouldBe(prije);
    }

    // ---- Granica prema Single Partu ------------------------------------------------------------------

    /// <summary>
    /// `Generate(ToolpathProgram)` je Single Part put. Ondje nula VEĆ živi u geometriji (`Part.OriginOffset`),
    /// pa emisija ne smije dodati drugi pomak — inače bi se računao dvaput.
    ///
    /// Provjera ide kroz ISTU instancu posta, i to NAKON emisije lima s pomaknutom nulom: da stanje procuri,
    /// ovdje bi ispalo pomaknuto.
    /// </summary>
    [Fact]
    public void SinglePartPut_NeDobivaPomak()
    {
        var plugin = new Mach3PostPlugin();
        var post = plugin.Create(plugin.DefaultDialect, BuiltInMachineProfiles.Mach3Plasma);
        var program = Part().Toolpaths[0].Program;

        var referenca = XyPairs(post.Generate(program).GCode);

        // Emitiraj lim s pomaknutom nulom kroz ISTU instancu…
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
                            WorkOrigin = new Point2(100, 50),
                            Placements =
                            [
                                new Placement { PartId = PartId, SheetId = SheetId, Position = new Point2(200, 150) },
                            ],
                        },
                    ],
                },
                [Part()])
            .ShouldHaveSingleItem();
        post.Generate(sheet);

        // …pa opet dio. Mora biti identično prvom pokušaju.
        XyPairs(post.Generate(program).GCode).ShouldBe(referenca);
    }
}
