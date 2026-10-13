using Inostvor.Core.Model.Import;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Import.Common.Tests.Acis;

/// <summary>
/// RG korak D (docs/design/RG-REGION-PLAN.md §3, §5): pravila za ACIS tijela u <see cref="CadConversion"/> nad
/// sintetskim dokumentom. RG-8 (3DSOLID/BODY), RG-11 (paper space, skriven sloj bez čitanja SAT-a), RG-12 / RG-D10
/// (tijela u bloku jednom po izvornom entitetu), sve ili ništa po REGION-u, sloj koji nije nađen (vlasnik 1a).
/// </summary>
public sealed class RgConversionTests
{
    private static readonly CadPoint3 Up = new(0, 0, 1);

    private static readonly string[] Garbage = ["@@@", "a", "b", "c"];

    [Fact]
    public void RGD_Region_JednaPetljaNaKrajuUlancanaZatvorena()
    {
        var result = Convert([Line("L1")], Solids([Region("R1", Square())]));

        result.Entities.Count.ShouldBe(2);
        result.Entities[0].SourceType.ShouldBe("LINE");
        var region = result.Entities[1];
        region.SourceType.ShouldBe("REGION");
        region.Handle.ShouldBe("R1");
        region.Layer.ShouldBe("0");
        AssertClosedChain(region.Segments);
        region.Segments.Count.ShouldBe(4);
        Text(result.Warnings).ShouldBe("REGION_IMPORTED||Uvezeno 1 REGION-a (1 petlji); odbijeno 0.");
    }

    [Fact]
    public void RGD_Jedinice_MatricaPrimijenjenaNaRegion()
    {
        var result = Convert([], Solids([Region("R1", Square())]), CadUnits.Centimeters, "Centimeters");

        var bounds = result.Entities.Single().Segments.Select(s => s.Bounds).Aggregate(Aabb.Union);
        bounds.MaxX.ShouldBe(100.0, 1e-9);
        bounds.MaxY.ShouldBe(100.0, 1e-9);
    }

    [Fact]
    public void RGD_SveIliNista_NeispravanRegionNeZaustavljaOstale()
    {
        var twoLoops = new SatBuilder().AddLoop(SquareEdges(20, 0, 0)).AddLoop(SquareEdges(5, 5, 5), reversedCoedges: true).Encode();
        var result = Convert([Line("L1")], Solids([Region("R1", Square()), Region("R2", twoLoops), Region("R3", HalfDisk())]));

        string.Join(" ", result.Entities.Select(e => e.SourceType + ":" + e.Handle)).ShouldBe("LINE:L1 REGION:R1 REGION:R3");
        result.Entities.Where(e => e.Handle == "R2").ShouldBeEmpty("odbijeni REGION nema nijedan segment");
        var rejected = result.Warnings.Single(w => w.Code == ImportWarningCodes.RegionUnsupported);
        rejected.Handle.ShouldBe("R2");
        rejected.Message.ShouldStartWith("REGION R2 (sloj 0) nije uvezen [VISE_PETLJI]: ");
        result.Warnings.Single(w => w.Code == ImportWarningCodes.RegionImported).Message.ShouldBe("Uvezeno 2 REGION-a (2 petlji); odbijeno 1.");
    }

    [Fact]
    public void RGD_RG11_PaperSpace_BezUvozaIBezUpozorenja()
    {
        var result = Convert([], Solids([Region("P1", Square(), paper: true)]));

        result.Entities.ShouldBeEmpty();
        result.Warnings.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void RGD_RG11_SkrivenSloj_PreskocenBezCitanjaSat(bool frozen, bool visible)
    {
        // SAT je smeće: da se čita, bio bi REGION_UNSUPPORTED. Očekuje se SAMO HIDDEN_LAYER_SKIPPED.
        var result = Convert([], Solids([Region("H1", [.. Garbage], layer: "SKRIVEN", frozen: frozen, visible: visible)]));

        result.Entities.ShouldBeEmpty();
        Text(result.Warnings).ShouldBe("HIDDEN_LAYER_SKIPPED|H1|Entitet na zamrznutom/skrivenom layeru 'SKRIVEN' preskočen.");
    }

    [Fact]
    public void RGD_RG8_3dSolidIBody_UEntities()
    {
        var result = Convert([], Solids(entities:
        [
            new CadSolidEntity("3DSOLID", "S1", "0", false, true, false),
            new CadSolidEntity("BODY", "B1", "0", false, true, false),
            new CadSolidEntity("3DSOLID", "S2", "0", false, true, true),
            new CadSolidEntity("BODY", "B2", "ZAM", true, true, false),
        ]));

        result.Entities.ShouldBeEmpty();
        Text(result.Warnings).ShouldBe(
            "UNSUPPORTED_ENTITY|S1|Entitet tipa '3DSOLID' nije podržan i preskočen je.\n"
            + "UNSUPPORTED_ENTITY|B1|Entitet tipa 'BODY' nije podržan i preskočen je.\n"
            + "HIDDEN_LAYER_SKIPPED|B2|Entitet na zamrznutom/skrivenom layeru 'ZAM' preskočen.");
    }

    /// <summary>RG-12 / RG-D10: blok umetnut 3× (i jednom ugniježđeno) → jedno upozorenje po izvornom tijelu; neumetnut blok → nijedno.</summary>
    [Fact]
    public void RGD_RG12_BlokViseInserta_JednoUpozorenjePoIzvornomEntitetu()
    {
        var blk = new CadBlock("BLK", new CadPoint3(0, 0, 0), [Line("BL")]);
        var outer = new CadBlock("OUTER", new CadPoint3(0, 0, 0), [Insert("IN", blk)]);
        var result = Convert(
            [Insert("I1", blk), Insert("I2", blk), Insert("I3", blk), Insert("I4", outer)],
            Solids(blocks:
            [
                new CadBlockSolid("BLK", "REGION", "R9", "0"),
                new CadBlockSolid("BLK", "3DSOLID", "S9", "0"),
                new CadBlockSolid("BLK", "BODY", "Y9", "0"),
                new CadBlockSolid("NEUMETNUT", "REGION", "Q1", "0"),
            ]));

        result.Entities.Count.ShouldBe(4, "linija bloka uvezena za svaki INSERT");
        Text(result.Warnings).ShouldBe(
            "REGION_UNSUPPORTED|R9|REGION R9 u bloku BLK nije uvezen [U_BLOKU]\n"
            + "UNSUPPORTED_ENTITY|S9|Entitet tipa '3DSOLID' nije podržan i preskočen je (u bloku BLK).\n"
            + "UNSUPPORTED_ENTITY|Y9|Entitet tipa 'BODY' nije podržan i preskočen je (u bloku BLK).");
    }

    [Fact]
    public void RGD_SlojNijeNaden_UvezenUzInformativniZapisUSazetku()
    {
        var result = Convert([], Solids([Region("N1", Square(), layer: "NEPOZNAT", found: false)]));

        result.Entities.Single().Layer.ShouldBe("NEPOZNAT");
        Text(result.Warnings).ShouldBe(
            "REGION_IMPORTED||Uvezeno 1 REGION-a (1 petlji); odbijeno 0. Sloj nije nađen u tablici slojeva za 1 REGION-a — tretirani kao vidljivi i nezamrznuti.");
    }

    [Fact]
    public void RGD_Spline_UpozorenjeTeselacijePoRubu()
    {
        var sat = new SatBuilder().AddLoop(
        [
            (0, 0, SatCurve.Spline(3, "2 0 3 1 3", [(0, 0), (3, 5), (7, 5), (10, 0)])),
            (10, 0, SatCurve.Line),
        ]).Encode();
        var result = Convert([], Solids([Region("S1", sat)]));

        var entity = result.Entities.Single();
        entity.Segments.Count.ShouldBeGreaterThan(2);
        AssertClosedChain(entity.Segments);
        result.Warnings.Count(w => w.Code == ImportWarningCodes.SplineTessellated && w.Handle == "S1").ShouldBe(1);
    }

    [Fact]
    public void RGD_BezTijela_IzlazKaoPrije()
    {
        var withNull = Convert([Line("L1")], null);
        var withEmpty = Convert([Line("L1")], Solids());

        Text(withNull.Warnings).ShouldBe(Text(withEmpty.Warnings));
        withEmpty.Entities.Count.ShouldBe(1);
        withEmpty.Warnings.ShouldBeEmpty();
    }

    // ---- pomoćno ----

    private static ImportResult Convert(IReadOnlyList<CadEntity> entities, CadSolids? solids, CadUnits units = CadUnits.Millimeters, string unitsName = "Millimeters")
        => CadConversion.Convert(new CadDocument(units, unitsName, entities, solids), ImportSettings.Default);

    private static CadSolids Solids(
        IReadOnlyList<CadRegion>? regions = null, IReadOnlyList<CadSolidEntity>? entities = null, IReadOnlyList<CadBlockSolid>? blocks = null)
        => new(regions ?? [], entities ?? [], blocks ?? [], null);

    private static CadRegion Region(
        string handle, List<string> sat, string layer = "0", bool frozen = false, bool visible = true, bool paper = false, bool found = true)
        => new(handle, layer, frozen, visible, paper, sat, found);

    private static CadLine Line(string handle)
        => new(handle, "0", false, true, Up, "Line", new CadPoint3(0, 0, 0), new CadPoint3(5, 0, 0));

    private static CadInsert Insert(string handle, CadBlock block)
        => new(handle, "0", false, true, Up, "Insert", new Lazy<CadBlock>(() => block), new CadPoint3(0, 0, 0), 1, 1, 0);

    private static List<string> Square() => new SatBuilder().AddLoop(SquareEdges(10, 0, 0)).Encode();

    private static List<(double X, double Y, SatCurve Curve)> SquareEdges(double size, double ox, double oy)
        =>
        [
            (ox, oy, SatCurve.Line),
            (ox + size, oy, SatCurve.Line),
            (ox + size, oy + size, SatCurve.Line),
            (ox, oy + size, SatCurve.Line),
        ];

    private static List<string> HalfDisk()
        => new SatBuilder().AddLoop([(10, 0, SatCurve.Arc(0, 0, 1.0)), (-10, 0, SatCurve.Line)]).Encode();

    private static void AssertClosedChain(IReadOnlyList<ISegment> segments)
    {
        for (var i = 0; i < segments.Count; i++)
        {
            segments[i].EndPoint.DistanceTo(segments[(i + 1) % segments.Count].StartPoint).ShouldBeLessThan(1e-6);
        }
    }

    private static string Text(IEnumerable<ImportWarning> warnings)
        => string.Join("\n", warnings.Select(w => w.Code + "|" + w.Handle + "|" + w.Message));
}
