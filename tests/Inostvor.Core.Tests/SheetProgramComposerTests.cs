using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// Komponiranje SheetPrograma (ADR-012 korak 2): za svaki placement → transformirani toolpath
/// kao operacija; statistika je AGREGAT; neovisno o redoslijedu dijelova (lookup po PartId).
/// </summary>
public sealed class SheetProgramComposerTests
{
    private sealed class IdentityTransform : IToolpathTransformService
    {
        public ToolpathProgram Transform(ToolpathProgram program, Placement placement) => program;
    }

    /// <summary>
    /// N4b: dio se opisuje STVARNIM sekvencama, ne deklariranom statistikom.
    ///
    /// Prije je fixture gradio program s praznim <c>Sequences</c> i ručno upisanim <c>ToolpathStatistics</c>, pa
    /// je test mjerio zbrajanje deklariranih brojki. Otkad statistika lima dolazi iz stvarnog lanca po limu
    /// (<c>SheetToolpathBuilder</c>), takav bi fixture tvrdio 300 mm reza nad programom koji ne reže ništa.
    /// Brojke u testovima ostaju iste — samo sada doista proizlaze iz geometrije.
    /// </summary>
    private static PartResult Result(Guid partId, params (double PierceX, double EndX)[] cuts)
        => new()
        {
            PartId = partId,
            Validation = new ValidationReport([]),
            Toolpaths =
            [
                new PartToolpath
                {
                    Program = new ToolpathProgram(
                        [.. cuts.Select((c, i) => Cut(i + 1, c.PierceX, c.EndX))],
                        [.. cuts.Select(c => new RapidMove(new Point2(0, 0), new Point2(c.PierceX, 0)))],
                        TechnologySettings.Default,
                        new ToolpathStatistics(0, 0, 0, 0, 0, cuts.Length)),
                },
            ],
        };

    private static CutSequence Cut(int id, double pierceX, double endX)
    {
        var pierce = new Point2(pierceX, 0);
        return new CutSequence(id, pierce,
            [new CutMove(new LineSeg(pierce, new Point2(endX, 0)), MoveKind.Cut, 3000.0)]);
    }

    private static (NestingLayout Layout, Placement A, Placement B) LayoutOf(Guid partA, Guid partB)
    {
        var sheetId = Guid.NewGuid();
        var a = new Placement { PartId = partA, SheetId = sheetId };
        var b = new Placement { PartId = partB, SheetId = sheetId };
        var sheet = new NestedSheet
        {
            Id = sheetId, SheetStockId = Guid.NewGuid(), Width = 1000.0, Height = 1000.0, Placements = [a, b],
        };
        return (new NestingLayout { Sheets = [sheet] }, a, b);
    }

    [Fact]
    public void Compose_DvaPlacementa_JedanSheetProgram_AgregiranaStatistika()
    {
        var partA = Guid.NewGuid();
        var partB = Guid.NewGuid();
        var (layout, a, b) = LayoutOf(partA, partB);
        var parts = new[]
        {
            Result(partA, (0.0, 100.0)),                      // 1 rez od 100 mm
            Result(partB, (200.0, 300.0), (400.0, 500.0)),    // 2 reza po 100 mm
        };

        var sp = new SheetProgramComposer(new IdentityTransform()).Compose(layout, parts).ShouldHaveSingleItem();

        sp.SheetId.ShouldBe(layout.Sheets[0].Id);
        sp.Placements.Count.ShouldBe(2);
        sp.Operations.Count.ShouldBe(2);
        sp.Statistics.CutLength.ShouldBe(300.0);      // 100 + 2 × 100
        sp.Statistics.PierceCount.ShouldBe(3);         // 1 + 2
        sp.Statistics.OperationCount.ShouldBe(2);

        // N4b: brzi hod je STVARNI lanac po limu — (0,0)→0, pa 100→200, pa 300→400 = 200 mm. Zbrajanje
        // lokalnih rapida dijelova dalo bi nešto drugo, jer oni kreću iz ishodišta svakog dijela.
        sp.Statistics.RapidLength.ShouldBe(200.0, 1e-9);

        var ops = sp.Operations.Cast<PlacementOperation>().ToList();
        ops[0].PlacementId.ShouldBe(a.Id);
        ops[1].PlacementId.ShouldBe(b.Id);
    }

    [Fact]
    public void Compose_NeovisnoORedoslijeduDijelova()
    {
        var partA = Guid.NewGuid();
        var partB = Guid.NewGuid();
        var (layout, a, b) = LayoutOf(partA, partB);
        var composer = new SheetProgramComposer(new IdentityTransform());

        PartResult A() => Result(partA, (0.0, 100.0));
        PartResult B() => Result(partB, (200.0, 300.0), (400.0, 500.0));

        var r1 = composer.Compose(layout, [A(), B()]);
        var r2 = composer.Compose(layout, [B(), A()]); // obrnut redoslijed ULAZA, ne placementa

        var ops1 = r1[0].Operations.Cast<PlacementOperation>().Select(o => o.PlacementId).ToList();
        var ops2 = r2[0].Operations.Cast<PlacementOperation>().Select(o => o.PlacementId).ToList();
        ops1.ShouldBe(ops2);                                       // redoslijed po placementu (a, b)
        ops1[0].ShouldBe(a.Id);
        ops1[1].ShouldBe(b.Id);
        r1[0].Statistics.CutLength.ShouldBe(r2[0].Statistics.CutLength);
    }

    [Fact]
    public void Compose_CuvaPathRuleTag_KrozStvarniTransform()
    {
        // ADR-040 #9: kompozicija nestinga koristi STVARNI ToolpathTransformService — aditivni PathRuleTag
        // ne smije nestati (isti seam kao Single Part; regresija uz ToolpathTransformService bugfix).
        var partId = Guid.NewGuid();
        var sheetId = Guid.NewGuid();
        var placement = new Placement
        {
            PartId = partId, SheetId = sheetId,
            Position = new Point2(120.0, 60.0), RotationDegrees = 90.0,
        };
        var sheet = new NestedSheet { Id = sheetId, SheetStockId = Guid.NewGuid(), Width = 1000.0, Height = 1000.0, Placements = [placement] };
        var layout = new NestingLayout { Sheets = [sheet] };

        var tag = new PathRuleTag(PathRuleKind.SmallCircle, 20.0, 0.6, "Fini");
        var move = new CutMove(new LineSeg(new Point2(0, 0), new Point2(10, 0)), MoveKind.Cut, 600.0) { Rule = tag };
        var tagged = new ToolpathProgram(
            [new CutSequence(1, new Point2(0, 0), [move])], [],
            TechnologySettings.Default, new ToolpathStatistics(10, 0, 1, 0, 0, 1));
        var part = new PartResult
        {
            PartId = partId, Validation = new ValidationReport([]),
            Toolpaths = [new PartToolpath { Program = tagged }],
        };

        var sp = new SheetProgramComposer(new ToolpathTransformService()).Compose(layout, [part]).ShouldHaveSingleItem();

        var opMove = sp.Operations.ShouldHaveSingleItem().Toolpath.Sequences.ShouldHaveSingleItem().Moves.ShouldHaveSingleItem();
        opMove.Rule.ShouldBe(tag);   // tag preživio kompoziciju + rotaciju/translaciju
    }

    private static Contour Square(int id, ContourKind kind, double x0, double y0, double x1, double y1)
    {
        var p = new[] { new Point2(x0, y0), new Point2(x1, y0), new Point2(x1, y1), new Point2(x0, y1) };
        ISegment[] segments = [.. p.Select((pt, i) => new LineSeg(pt, p[(i + 1) % 4]))];
        return new Contour(id, new Polyline2(segments, 0.01), "0", kind, closedByTolerance: false);
    }

    [Fact]
    public void Compose_KomadURupiDrugogKomada_RezeSePrijeDomacina()
    {
        // Okvir 100×100 s rupom 20..80 i mali komad 40..60 unutar te rupe. Domaćin je u rasporedu PRVI
        // (veliki komadi idu prvi), ali se mora rezati ZADNJI: inače njegov unutarnji rez odvoji otpadni lim s
        // gostom, koji tada padne.
        var frameId = Guid.NewGuid();
        var guestId = Guid.NewGuid();
        var sheetId = Guid.NewGuid();
        var frame = new Placement { PartId = frameId, SheetId = sheetId };
        var guest = new Placement { PartId = guestId, SheetId = sheetId };
        var sheet = new NestedSheet
        {
            Id = sheetId, SheetStockId = Guid.NewGuid(), Width = 1000.0, Height = 1000.0, Placements = [frame, guest],
        };
        var layout = new NestingLayout { Sheets = [sheet] };

        var frameResult = Result(frameId, (0.0, 100.0)) with
        {
            Contours = [Square(1, ContourKind.Outer, 0, 0, 100, 100), Square(2, ContourKind.Hole, 20, 20, 80, 80)],
        };
        var guestResult = Result(guestId, (0.0, 100.0)) with
        {
            Contours = [Square(1, ContourKind.Outer, 40, 40, 60, 60)],
        };

        var sp = new SheetProgramComposer(new IdentityTransform()).Compose(layout, [frameResult, guestResult]).ShouldHaveSingleItem();

        sp.Operations.Cast<PlacementOperation>().Select(o => o.PlacementId).ToList()
            .ShouldBe([guest.Id, frame.Id]);
        sp.Placements.Select(p => p.Id).ToList().ShouldBe([guest.Id, frame.Id]);
    }

    [Fact]
    public void Compose_KomadVanRupe_RedoslijedSeNeMijenja()
    {
        var frameId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        var sheetId = Guid.NewGuid();
        var frame = new Placement { PartId = frameId, SheetId = sheetId };
        var other = new Placement { PartId = otherId, SheetId = sheetId };
        var sheet = new NestedSheet
        {
            Id = sheetId, SheetStockId = Guid.NewGuid(), Width = 1000.0, Height = 1000.0, Placements = [frame, other],
        };

        var frameResult = Result(frameId, (0.0, 100.0)) with
        {
            Contours = [Square(1, ContourKind.Outer, 0, 0, 100, 100), Square(2, ContourKind.Hole, 20, 20, 80, 80)],
        };
        var otherResult = Result(otherId, (0.0, 100.0)) with
        {
            Contours = [Square(1, ContourKind.Outer, 200, 200, 220, 220)],   // izvan okvira
        };

        var sp = new SheetProgramComposer(new IdentityTransform())
            .Compose(new NestingLayout { Sheets = [sheet] }, [frameResult, otherResult]).ShouldHaveSingleItem();

        sp.Placements.Select(p => p.Id).ToList().ShouldBe([frame.Id, other.Id]);
    }

    [Fact]
    public void Compose_PlacementBezRezultata_Baca()
    {
        var sheetId = Guid.NewGuid();
        var placement = new Placement { PartId = Guid.NewGuid(), SheetId = sheetId };
        var sheet = new NestedSheet { Id = sheetId, SheetStockId = Guid.NewGuid(), Width = 100.0, Height = 100.0, Placements = [placement] };
        var layout = new NestingLayout { Sheets = [sheet] };

        Should.Throw<InvalidOperationException>(() => new SheetProgramComposer(new IdentityTransform()).Compose(layout, []));
    }
}
