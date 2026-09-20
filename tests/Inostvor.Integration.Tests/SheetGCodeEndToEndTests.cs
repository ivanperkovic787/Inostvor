using System.Globalization;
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
/// N4 end-to-end: <c>NestedSheet.Placements → Compose → postprocesor → TEKST G-koda</c>.
///
/// Razlika prema <c>CutOrderReachesSheetProgramTests</c>: ondje se provjerava da redoslijed stigne do
/// <c>SheetProgram.Operations</c>. Ovdje se ide DO KRAJA — do znakova koje stroj čita. Između te dvije točke
/// stoji cijeli emitter, i on je jedini koji stvarno određuje što će se rezati prvo.
/// </summary>
public sealed class SheetGCodeEndToEndTests
{
    private static readonly Guid PartId = Guid.NewGuid();

    /// <summary>Jedna sekvenca, jedan potez — dovoljno da se u G-kodu vidi gdje komad počinje.</summary>
    private static ToolpathProgram OneCut()
    {
        const double feed = 3000.0;
        var tech = TechnologySettings.Default with { FeedRate = feed, RapidRate = 6000.0, PierceTime = 0.6 };

        var seq = new CutSequence(1, new Point2(0, 0),
        [
            new CutMove(new LineSeg(new Point2(0, 0), new Point2(50, 0)), MoveKind.Cut, feed),
        ]);

        return new ToolpathProgram(
            [seq],
            [new RapidMove(new Point2(0, 0), new Point2(0, 0))],
            tech,
            new ToolpathStatistics(50.0, 0.0, 1.0, 0.0, 0.6, 1));
    }

    private static PartResult Result()
        => new()
        {
            PartId = PartId,
            Validation = new ValidationReport([]),
            Contours = [],
            Review = [],
            HasToolpath = true,
            Toolpaths = [new PartToolpath { Program = OneCut() }],
        };

    private static Placement At(Guid sheetId, double x)
        => new()
        {
            PartId = PartId,
            SheetId = sheetId,
            Position = new Point2(x, 0),
            BoundingBox = new Aabb(x, 0, x + 50, 10),
        };

    private static string Generate(params Placement[] placements)
    {
        var sheetId = placements[0].SheetId;
        var layout = new NestingLayout
        {
            Sheets =
            [
                new NestedSheet
                {
                    Id = sheetId,
                    SheetStockId = Guid.NewGuid(),
                    MachineId = Guid.NewGuid(),
                    Placements = placements,
                },
            ],
        };

        var program = new SheetProgramComposer(new ToolpathTransformService())
            .Compose(layout, [Result()])
            .ShouldHaveSingleItem();

        var plugin = new Mach3PostPlugin();
        return plugin.Create(plugin.DefaultDialect, BuiltInMachineProfiles.Mach3Plasma)
            .Generate(program).GCode;
    }

    /// <summary>
    /// Gdje se u tekstu prvi put pojavljuje X zadanog komada. Vrijednosti u testovima su namjerno takve da
    /// nijedna nije prefiks druge (111 / 222), inače bi "X100" pogodilo i "X1000".
    /// </summary>
    private static int IndexOfX(string gcode, double x)
    {
        var needle = "X" + x.ToString("0.###", CultureInfo.InvariantCulture);
        var index = gcode.IndexOf(needle, StringComparison.Ordinal);
        index.ShouldBeGreaterThanOrEqualTo(0, "G-kod ne sadrzi " + needle);
        return index;
    }

    /// <summary>
    /// JEZGRA N4: dva komada, jedan program, redoslijed u TEKSTU je redoslijed u <c>Placements</c>.
    /// Pozicije su namjerno takve da „prirodni" poredak po X bude suprotan od zadanog.
    /// </summary>
    [Fact]
    public void DvaPlacementa_RedoslijedVidljivUGKodu()
    {
        var sheetId = Guid.NewGuid();
        var desno = At(sheetId, 222);
        var lijevo = At(sheetId, 111);

        var gcode = Generate(desno, lijevo);

        IndexOfX(gcode, 222).ShouldBeLessThan(IndexOfX(gcode, 111));
    }

    /// <summary>Obrnut redoslijed u rasporedu → obrnut redoslijed u tekstu. Ništa drugo se ne mijenja.</summary>
    [Fact]
    public void ObrnutiPlacementi_ObrcuRedoslijedUGKodu()
    {
        var sheetId = Guid.NewGuid();
        var desno = At(sheetId, 222);
        var lijevo = At(sheetId, 111);

        var gcode = Generate(lijevo, desno);

        IndexOfX(gcode, 111).ShouldBeLessThan(IndexOfX(gcode, 222));
    }

    /// <summary>
    /// Lim je JEDAN program: jedno zaglavlje, jedan završetak, sve operacije unutra. Da se emitiraju dva
    /// programa spojena jedan za drugim, stroj bi usred lima dobio novi start.
    /// </summary>
    [Fact]
    public void Lim_JedanProgram_ZaSveKomade()
    {
        var sheetId = Guid.NewGuid();
        var gcode = Generate(At(sheetId, 111), At(sheetId, 222));

        // Globalna numeracija sekvenci potvrđuje da je riječ o jednom programu od dvije sekvence.
        gcode.ShouldContain("Sekvenca 1/2");
        gcode.ShouldContain("Sekvenca 2/2");

        // Jedno zaglavlje i jedan M30: da su emitirana dva programa jedan za drugim, oboje bi bilo dvaput.
        (gcode.Split("( Inostvor").Length - 1).ShouldBe(1);
        (gcode.Split("M30").Length - 1).ShouldBe(1);
    }

    /// <summary>
    /// ODLUKA N4: lim se emitira bez operaterske pauze. Ako netko uvede sheet-level M0 bez odluke, ovo pada.
    /// </summary>
    [Fact]
    public void Lim_NemaOperaterskuPauzu()
    {
        var sheetId = Guid.NewGuid();
        var gcode = Generate(At(sheetId, 111), At(sheetId, 222));

        // Marker pauze je komentar koji ADR-027 emitira uz nju — pouzdaniji od traženja "M0" u tekstu punom
        // M-kodova (M03, M05, M30).
        gcode.ShouldNotContain("PAUZA");
    }

    /// <summary>Bajt-determinizam kroz CIJELI lanac, ne samo kroz post.</summary>
    [Fact]
    public void CijeliLanac_JeDeterministican()
    {
        var sheetId = Guid.NewGuid();
        var a = At(sheetId, 111);
        var b = At(sheetId, 222);

        var reference = Generate(a, b);
        for (var i = 0; i < 3; i++)
        {
            Generate(a, b).ShouldBe(reference);
        }
    }
}
