using Inostvor.Core.Model.Geometry;
using Inostvor.Geometry.Contours;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;
using static Inostvor.Geometry.Tests.TestGeometry;

namespace Inostvor.Geometry.Tests;

public sealed class ContourBuilderTests
{
    private static readonly ContourBuilder Builder = new();
    private static readonly ContourBuildSettings Default = ContourBuildSettings.Default;

    [Fact]
    public void Kvadrat_EgzaktniSpojevi_JednaZatvorenaKontura_BezJoinova()
    {
        var result = Builder.Build([Entity("0", SquareLines(0, 0, 10))], Default);

        var c = result.Contours.ShouldHaveSingleItem();
        c.Kind.ShouldBe(ContourKind.Unclassified);
        c.IsClosed.ShouldBeTrue();
        c.ClosedByTolerance.ShouldBeFalse();
        c.SegmentCount.ShouldBe(4);
        result.Joins.ShouldBeEmpty();
    }

    [Fact]
    public void Kvadrat_IzmjesaniIObrnutiSegmenti_IstaZatvorenaKontura()
    {
        var s = SquareLines(0, 0, 10);
        // Namjerno izmiješano i dva segmenta obrnuta — builder mora sam orijentirati.
        var shuffled = new ISegment[] { s[2].Reversed(), s[0], s[3], s[1].Reversed() };

        var result = Builder.Build([Entity("0", shuffled)], Default);

        var c = result.Contours.ShouldHaveSingleItem();
        c.IsClosed.ShouldBeTrue();
        c.SegmentCount.ShouldBe(4);
        result.Joins.ShouldBeEmpty();

        // Lanac je stvarno povezan: kraj svakog segmenta = početak sljedećeg.
        for (var i = 1; i < c.Polyline.Count; i++)
        {
            c.Polyline[i - 1].EndPoint.AlmostEquals(c.Polyline[i].StartPoint).ShouldBeTrue();
        }
    }

    [Fact]
    public void MaliRazmak_UnutarTolerancije_SpojenIEvidentiran()
    {
        // Kao small_gap_002.dxf: razmak 0.02 mm između L0 i L1 (tolerancija 0.05).
        var result = Builder.Build(
        [
            Entity("0",
                L(0, 0, 100, 0),
                L(100, 0.02, 100, 50),
                L(100, 50, 0, 50),
                L(0, 50, 0, 0)),
        ], Default);

        var c = result.Contours.ShouldHaveSingleItem();
        c.IsClosed.ShouldBeTrue();

        var join = result.Joins.ShouldHaveSingleItem();
        join.GapSize.ShouldBe(0.02, 1e-9);
        join.IsClosingJoin.ShouldBeFalse();
        join.Location.AlmostEquals(new Point2(100, 0.01), 1e-9).ShouldBeTrue();
        join.ContourId.ShouldBe(c.Id);
    }

    [Fact]
    public void VelikiRazmak_IznadCloseGapTolerance_OstajeOtvorenaKontura()
    {
        // ADR-026: razmak 1.5 mm > CloseGapTolerance (1.0) — lanac se NE zatvara (ni healingom).
        // (Napomena: 0.5 mm bi se sada HEALao — vidi Healing_* testove.)
        var result = Builder.Build(
        [
            Entity("0",
                L(0, 0, 100, 0),
                L(100, 1.5, 100, 50),
                L(100, 50, 0, 50),
                L(0, 50, 0, 0)),
        ], Default);

        var c = result.Contours.ShouldHaveSingleItem();
        c.Kind.ShouldBe(ContourKind.Open);
        c.SegmentCount.ShouldBe(4); // ostali spojevi su egzaktni pa je lanac jedan
        result.Joins.ShouldBeEmpty();
    }

    [Fact]
    public void ZatvaranjeTolerancijom_ClosedByTolerance_IClosingJoin()
    {
        // Šav konture ima razmak 0.03 mm (početak prvog i kraj zadnjeg segmenta).
        var result = Builder.Build(
        [
            Entity("0",
                L(0.03, 0, 100, 0),
                L(100, 0, 100, 50),
                L(100, 50, 0, 50),
                L(0, 50, 0, 0)),
        ], Default);

        var c = result.Contours.ShouldHaveSingleItem();
        c.IsClosed.ShouldBeTrue();
        c.ClosedByTolerance.ShouldBeTrue();

        var join = result.Joins.ShouldHaveSingleItem();
        join.IsClosingJoin.ShouldBeTrue();
        join.GapSize.ShouldBe(0.03, 1e-9);
    }

    [Fact]
    public void DvaOdvojenaKvadrata_DvijeKonture_StabilniIdjevi()
    {
        var result = Builder.Build(
        [
            Entity("0", SquareLines(0, 0, 10)),
            Entity("0", SquareLines(100, 100, 20)),
        ], Default);

        result.Contours.Count.ShouldBe(2);
        result.Contours[0].Id.ShouldBe(0);
        result.Contours[1].Id.ShouldBe(1);
        result.Contours.All(c => c.IsClosed).ShouldBeTrue();
    }

    [Fact]
    public void PuniKrug_JedanSegment_Zatvoren()
    {
        var result = Builder.Build([Entity("0", FullCircle(50, 50, 10))], Default);

        var c = result.Contours.ShouldHaveSingleItem();
        c.IsClosed.ShouldBeTrue();
        c.ClosedByTolerance.ShouldBeFalse();
        c.SegmentCount.ShouldBe(1);
    }

    [Fact]
    public void SamaLinija_NeZatvaraSeNaSebe()
    {
        // Linija kraća od tolerancije spajanja (0.04 mm) — krajevi su si "blizu",
        // ali linija NIKAD nije zatvorena kontura.
        var result = Builder.Build([Entity("0", L(0, 0, 0.04, 0))], Default);

        result.Contours.ShouldHaveSingleItem().Kind.ShouldBe(ContourKind.Open);
    }

    [Fact]
    public void Layeri_SeNeMijesaju()
    {
        // Krajevi se poklapaju, ali su segmenti na različitim layerima.
        var result = Builder.Build(
        [
            Entity("A", L(0, 0, 10, 0)),
            Entity("B", L(10, 0, 10, 10)),
        ], Default);

        result.Contours.Count.ShouldBe(2);
        result.Contours.All(c => c.Kind == ContourKind.Open).ShouldBeTrue();
        result.Contours[0].Layer.ShouldBe("A");
        result.Contours[1].Layer.ShouldBe("B");
    }

    [Fact]
    public void SirenjeUnatrag_SeedUSrediniLanca()
    {
        // Seed (prvi u ulazu) je SREDNJI segment — lanac se mora proširiti u oba smjera.
        var result = Builder.Build(
        [
            Entity("0",
                L(5, 0, 10, 0),   // seed (sredina)
                L(0, 0, 5, 0),    // prije seeda
                L(10, 0, 10, 5)), // poslije seeda
        ], Default);

        var c = result.Contours.ShouldHaveSingleItem();
        c.SegmentCount.ShouldBe(3);
        c.Polyline.StartPoint.AlmostEquals(new Point2(0, 0)).ShouldBeTrue();
        c.Polyline.EndPoint.AlmostEquals(new Point2(10, 5)).ShouldBeTrue();
    }

    [Fact]
    public void MjesovitiSlot_LinijeILukovi_Zatvoren()
    {
        var result = Builder.Build(
        [
            Entity("0",
                L(0, 0, 60, 0),
                ArcSeg.FromStartEndCenter(new Point2(60, 0), new Point2(60, 20), new Point2(60, 10), isCcw: true),
                L(60, 20, 0, 20),
                ArcSeg.FromStartEndCenter(new Point2(0, 20), new Point2(0, 0), new Point2(0, 10), isCcw: true)),
        ], Default);

        var c = result.Contours.ShouldHaveSingleItem();
        c.IsClosed.ShouldBeTrue();
        c.SegmentCount.ShouldBe(4);
    }

    [Fact]
    public void Determinizam_PetUzastopnihPokretanja_IdenticanRezultat()
    {
        var entities = new[]
        {
            Entity("0", SquareLines(0, 0, 10)),
            Entity("0", L(30, 0, 40, 0), L(40, 0.02, 40, 10), L(40, 10, 30, 10)),
            Entity("HOLES", FullCircle(5, 5, 2)),
        };

        var reference = Builder.Build(entities, Default);
        for (var run = 0; run < 5; run++)
        {
            var result = Builder.Build(entities, Default);

            result.Contours.Count.ShouldBe(reference.Contours.Count);
            for (var i = 0; i < result.Contours.Count; i++)
            {
                result.Contours[i].Id.ShouldBe(reference.Contours[i].Id);
                result.Contours[i].Kind.ShouldBe(reference.Contours[i].Kind);
                result.Contours[i].Layer.ShouldBe(reference.Contours[i].Layer);
                result.Contours[i].SegmentCount.ShouldBe(reference.Contours[i].SegmentCount);
                result.Contours[i].Polyline.StartPoint.ShouldBe(reference.Contours[i].Polyline.StartPoint);
            }

            result.Joins.Count.ShouldBe(reference.Joins.Count);
            for (var i = 0; i < result.Joins.Count; i++)
            {
                result.Joins[i].ShouldBe(reference.Joins[i]);
            }
        }
    }

    // ===== ADR-026: healing (auto-zatvaranje skoro-zatvorene konture premošćivanjem) =====

    [Fact]
    public void Healing_ZatvaraObrisSMalimGapom_JednimMostom()
    {
        // Vanjski obris s rupicom 0.647 mm (kao grunf #0) — CloseGapTolerance 1.0 ga premosti.
        var result = Builder.Build(
        [
            Entity("0",
                L(0, 0, 100, 0),
                L(100, 0, 100, 100),
                L(100, 100, 0, 100),
                L(0, 100, 0, 0.647)),
        ], Default);

        var c = result.Contours.ShouldHaveSingleItem();
        c.IsClosed.ShouldBeTrue();
        c.Kind.ShouldBe(ContourKind.Unclassified); // zatvorena → klasifikator je kasnije proglasi Outer
        c.ClosedByTolerance.ShouldBeTrue();
        c.SegmentCount.ShouldBe(5); // 4 izvorna + 1 sintetički most

        var join = result.Joins.ShouldHaveSingleItem();
        join.IsClosingJoin.ShouldBeTrue();
        join.GapSize.ShouldBe(0.647, 1e-9);
    }

    [Fact]
    public void Healing_GapIznadPraga_OstajeOtvorena()
    {
        // Gap 5.7 mm > CloseGapTolerance (1.0) — ostaje otvoreno (nije silueta koju treba zatvoriti).
        var result = Builder.Build(
        [
            Entity("0",
                L(0, 0, 100, 0),
                L(100, 0, 100, 100),
                L(100, 100, 0, 100),
                L(0, 100, 0, 5.7)),
        ], Default);

        var c = result.Contours.ShouldHaveSingleItem();
        c.Kind.ShouldBe(ContourKind.Open);
        c.SegmentCount.ShouldBe(4); // bez mosta
    }

    [Fact]
    public void Healing_NeSpajaDvijeOdvojeneKonture()
    {
        // Kraj lanca A (50,40) i početak lanca B (50.6,40) su 0.6 mm razdvojeni (unutar
        // CloseGapTolerance, iznad JoinTolerance). Healing radi SAMO na krajeve ISTOG lanca →
        // ostaju DVIJE konture, bez mosta među njima.
        var result = Builder.Build(
        [
            Entity("0", L(0, 0, 50, 0), L(50, 0, 50, 40)),         // lanac A: (0,0)→(50,40)
            Entity("0", L(50.6, 40, 100, 40), L(100, 40, 100, 0)), // lanac B: (50.6,40)→(100,0)
        ], Default);

        result.Contours.Count.ShouldBe(2);
        result.Contours.All(c => c.Kind == ContourKind.Open).ShouldBeTrue();
        result.Joins.ShouldBeEmpty(); // nijedan most / spoj
    }

    [Fact]
    public void Healing_NeMijenjaGeometrijuOsimDodanogSegmenta()
    {
        // Isti ulaz, dvije postavke: bez healinga (CloseGapTolerance 0) i s njim (default 1.0).
        var entities = new[]
        {
            Entity("0",
                L(0, 0, 100, 0),
                L(100, 0, 100, 100),
                L(100, 100, 0, 100),
                L(0, 100, 0, 0.647)),
        };
        var open = Builder.Build(entities, new ContourBuildSettings { CloseGapTolerance = 0.0 })
            .Contours.ShouldHaveSingleItem();
        var healed = Builder.Build(entities, Default).Contours.ShouldHaveSingleItem();

        open.Kind.ShouldBe(ContourKind.Open);
        healed.IsClosed.ShouldBeTrue();
        healed.SegmentCount.ShouldBe(open.SegmentCount + 1); // TOČNO jedan segment dodan

        // Svih N izvornih segmenata nepromijenjeno (isti start/end), istim redoslijedom.
        for (var i = 0; i < open.SegmentCount; i++)
        {
            healed.Polyline[i].StartPoint.AlmostEquals(open.Polyline[i].StartPoint, 1e-9).ShouldBeTrue();
            healed.Polyline[i].EndPoint.AlmostEquals(open.Polyline[i].EndPoint, 1e-9).ShouldBeTrue();
        }

        // Dodani segment je LineSeg(kraj → početak), duljine = gap.
        var bridge = healed.Polyline[healed.SegmentCount - 1];
        bridge.ShouldBeOfType<LineSeg>();
        bridge.StartPoint.AlmostEquals(open.Polyline.EndPoint, 1e-9).ShouldBeTrue();
        bridge.EndPoint.AlmostEquals(open.Polyline.StartPoint, 1e-9).ShouldBeTrue();
        bridge.Length.ShouldBe(0.647, 1e-9);
    }

    [Fact]
    public void Healing_SliverZastita_MaliLanacOstajeOtvoren()
    {
        // Gap 0.6 mm (< CloseGapTolerance), ALI lanac je sitan: bboxDiagonal ≈ 1.28 mm < 3×0.6 = 1.8 mm.
        // Sliver zaštita blokira zatvaranje → ostaje otvoreno (bez degenerirane majušne petlje).
        var result = Builder.Build(
        [
            Entity("0",
                L(0, 0, 1, 0),
                L(1, 0, 0.5, 0.8),
                L(0.5, 0.8, 0, 0.6)),
        ], Default);

        result.Contours.ShouldHaveSingleItem().Kind.ShouldBe(ContourKind.Open);
    }

    [Theory]
    [InlineData(0.0007, 2)] // 0.7 µm artefakt → odbačen
    [InlineData(0.009, 2)]  // tik ispod praga 0.01 → odbačen
    [InlineData(0.011, 3)]  // tik iznad praga → ostaje (granica: < prag odbacuje, >= zadržava)
    [InlineData(0.1, 3)]    // normalan segment → ostaje
    public void SubTolerancijskiSegment_OdbacenIzKonture_NaPraguOstaje(double tinyLen, int expectedCount)
    {
        // Realni segment + sitni (vertikalni, duljina = točno tinyLen) + realni segment.
        var result = Builder.Build(
        [
            Entity("0",
                L(0, 0, 10, 0),
                L(10, 0, 10, tinyLen),
                L(10, tinyLen, 20, tinyLen)),
        ], Default);

        var c = result.Contours.ShouldHaveSingleItem();
        c.SegmentCount.ShouldBe(expectedCount);

        // Nakon čišćenja NIJEDAN segment nije ispod praga (deterministički minimum ulazne geometrije).
        for (var i = 0; i < c.Polyline.Count; i++)
        {
            c.Polyline[i].Length.ShouldBeGreaterThanOrEqualTo(Default.MinimumSegmentLength);
        }
    }

    [Fact]
    public void SubTolerancijskiSegment_Odbacen_NeStvaraLazniJoin()
    {
        // Odbacivanje sitnog segmenta NIJE spajanje — ne smije se pojaviti ContourJoin (AUTO_JOINED_GAP).
        var result = Builder.Build(
        [
            Entity("0",
                L(0, 0, 10, 0),
                L(10, 0, 10, 0.0007),
                L(10, 0.0007, 20, 0.0007)),
        ], Default);

        result.Contours.ShouldHaveSingleItem().SegmentCount.ShouldBe(2);
        result.Joins.ShouldBeEmpty();
    }

    [Fact]
    public void Kvadrat_SaSitnimSegmentom_OstajeZatvorenIKlasificiranKaoOuter()
    {
        // Kvadrat kojem je donji brid podijeljen sitnim (0.0007 mm) segmentom kod (10,0).
        var result = Builder.Build(
        [
            Entity("0",
                L(0, 0, 9.9993, 0),
                L(9.9993, 0, 10, 0),   // sitni artefakt (0.0007 mm)
                L(10, 0, 10, 10),
                L(10, 10, 0, 10),
                L(0, 10, 0, 0)),
        ], Default);

        var c = result.Contours.ShouldHaveSingleItem();
        c.SegmentCount.ShouldBe(4);      // sitni odbačen → 4 realna brida
        c.IsClosed.ShouldBeTrue();
        result.Joins.ShouldBeEmpty();

        // Klasifikacija se NE mijenja: jedan zatvoreni obris → Outer.
        var classified = new ContourClassifier().Classify(result.Contours);
        classified.ShouldHaveSingleItem().Kind.ShouldBe(ContourKind.Outer);
    }
}
