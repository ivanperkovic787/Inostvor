using Inostvor.Core.Model.Import;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Import.Common.Tests;

/// <summary>
/// R1: zajednička pretvorba nad SINTETSKIM neutralnim primitivima (bez DXF datoteka i bez netDxf-a). Pokriva grane
/// koje R0 zlatna baza možda ne dotiče. Očekivani kodovi i poruke su doslovno oni iz NetDxfImporter-a prije R1.
/// </summary>
public sealed class CadConversionTests
{
    private static readonly CadPoint3 Up = new(0, 0, 1);

    private static CadLine Line(double x1, double y1, double x2, double y2, string? layer = "0", double z = 0,
        CadPoint3? normal = null, bool frozen = false, bool visible = true, string handle = "L")
        => new(handle, layer, frozen, visible, normal ?? Up, "Line", new CadPoint3(x1, y1, z), new CadPoint3(x2, y2, 0));

    private static CadCircle Circle(double r, double z = 0, string handle = "C")
        => new(handle, "0", false, true, Up, "Circle", new CadPoint3(0, 0, z), r);

    private static CadInsert Insert(Func<CadBlock> block, string? layer = "0", string handle = "I")
        => new(handle, layer, false, true, Up, "Insert", new Lazy<CadBlock>(block), new CadPoint3(0, 0, 0), 1, 1, 0);

    private static ImportResult Convert(IReadOnlyList<CadEntity> entities, ImportSettings? settings = null,
        CadUnits units = CadUnits.Millimeters, string unitsName = "Millimeters")
        => CadConversion.Convert(new CadDocument(units, unitsName, entities), settings ?? ImportSettings.Default);

    // Usporedba kao tekst (CA1861: bez konstantnih nizova kao argumenata).
    private static string Codes(ImportResult r) => string.Join(",", r.Warnings.Select(w => w.Code));

    // ---- INSERT: ciklus i dubina ----

    [Fact]
    public void Insert_CiklicniBlok_UpozorenjeIGranaPreskocena()
    {
        CadBlock? a = null;
        a = new CadBlock("A", new CadPoint3(0, 0, 0), [Line(0, 0, 1, 0), Insert(() => a!, handle: "I2")]);

        var r = Convert([Insert(() => a!)]);

        r.Entities.ShouldHaveSingleItem().SourceType.ShouldBe("INSERT/LINE");
        var w = r.Warnings.ShouldHaveSingleItem();
        w.Code.ShouldBe(ImportWarningCodes.CyclicBlock);
        w.Message.ShouldBe("Ciklična referenca bloka 'A' — grana preskočena.");
        w.Handle.ShouldBe("I2");
    }

    [Fact]
    public void Insert_PrekoracenaDubina_UpozorenjeIGranaPreskocena()
    {
        var c = new CadBlock("C", new CadPoint3(0, 0, 0), [Line(0, 0, 1, 0)]);
        var b = new CadBlock("B", new CadPoint3(0, 0, 0), [Insert(() => c, handle: "IC")]);
        var a = new CadBlock("A", new CadPoint3(0, 0, 0), [Insert(() => b, handle: "IB")]);

        var r = Convert([Insert(() => a)], ImportSettings.Default with { MaxInsertDepth = 2 });

        r.Entities.ShouldBeEmpty();
        var w = r.Warnings.ShouldHaveSingleItem();
        w.Code.ShouldBe(ImportWarningCodes.InsertDepthExceeded);
        w.Message.ShouldBe("INSERT dubina veća od 2 — grana preskočena.");
        w.Handle.ShouldBe("IC");
    }

    [Fact]
    public void Insert_BlokSeRazrjesavaTekNakonProvjereSloja()
    {
        var resolved = false;
        var hidden = new CadInsert("I", "SKRIVEN", false, false, Up, "Insert",
            new Lazy<CadBlock>(() => { resolved = true; return new CadBlock("A", default, []); }),
            default, 1, 1, 0);

        Convert([hidden]);

        resolved.ShouldBeFalse();
    }

    // ---- upozorenja: granica i redoslijed ----

    [Fact]
    public void Upozorenja_GranicaJednomPrijavljena()
    {
        var r = Convert([.. Enumerable.Range(0, 5).Select(i => Line(i, 0, i, 0))], ImportSettings.Default with { MaxWarnings = 3 });

        Codes(r).ShouldBe(
            $"{ImportWarningCodes.DegenerateEntity},{ImportWarningCodes.DegenerateEntity},{ImportWarningCodes.DegenerateEntity},{ImportWarningCodes.WarningLimitReached}");
        r.Warnings[3].Message.ShouldBe("Dosegnuta granica od 3 upozorenja — daljnja se ne bilježe.");
    }

    [Fact]
    public void Upozorenja_Line_PlanarnostPrijeDegeneracije()
        => Codes(Convert([Line(1, 1, 1, 1, z: 5)])).ShouldBe($"{ImportWarningCodes.NonPlanarFlattened},{ImportWarningCodes.DegenerateEntity}");

    [Fact]
    public void Upozorenja_Circle_DegeneracijaPrijePlanarnosti()
        => Codes(Convert([Circle(0, z: 5)])).ShouldBe($"{ImportWarningCodes.DegenerateEntity},{ImportWarningCodes.NonPlanarFlattened}");

    // ---- slojevi ----

    [Fact]
    public void Sloj_Null_JeNulaIBezProvjereSkrivenosti()
    {
        var r = Convert([Line(0, 0, 1, 0, layer: null, frozen: true, visible: false)]);

        r.Warnings.ShouldBeEmpty();
        r.Entities.ShouldHaveSingleItem().Layer.ShouldBe("0");
    }

    [Fact]
    public void Sloj_SkrivenIliZamrznut_Preskocen()
    {
        var r = Convert([Line(0, 0, 1, 0, layer: "S", visible: false), Line(0, 0, 1, 0, layer: "Z", frozen: true, handle: "L2")]);

        r.Entities.ShouldBeEmpty();
        Codes(r).ShouldBe($"{ImportWarningCodes.HiddenLayerSkipped},{ImportWarningCodes.HiddenLayerSkipped}");
        r.Warnings[0].Message.ShouldBe("Entitet na zamrznutom/skrivenom layeru 'S' preskočen.");
    }

    [Fact]
    public void Sloj_NulaUBlokuNasljedujeSlojInserta_OstaliZadrzavaju()
    {
        var block = new CadBlock("B", default, [Line(0, 0, 1, 0, layer: "0"), Line(0, 0, 2, 0, layer: "X", handle: "L2")]);

        var r = Convert([Insert(() => block, layer: "REZ")]);

        string.Join(",", r.Entities.Select(e => e.Layer)).ShouldBe("REZ,X");
    }

    [Fact]
    public void Sloj_OznakeSePreskacuBezUpozorenja_GeometrijaOstaje()
    {
        var r = Convert([Line(0, 0, 1, 0, layer: "INOSTVOR_GRESKE_GAP"), Line(0, 0, 1, 0, layer: "INOSTVOR_GEOMETRIJA", handle: "L2")]);

        r.Warnings.ShouldBeEmpty();
        r.Entities.ShouldHaveSingleItem().Layer.ShouldBe("INOSTVOR_GEOMETRIJA");
    }

    // ---- OCS ----

    [Fact]
    public void Ocs_MinusZ_ZrcaliPoX()
    {
        var seg = Convert([Line(1, 2, 3, 2, normal: new CadPoint3(0, 0, -1))]).Entities.ShouldHaveSingleItem().Segments.ShouldHaveSingleItem();

        var line = seg.ShouldBeOfType<LineSeg>();
        line.StartPoint.ShouldBe(new Point2(-1, 2));
        line.EndPoint.ShouldBe(new Point2(-3, 2));
    }

    [Fact]
    public void Ocs_ProizvoljnaNormala_Preskocena()
    {
        var r = Convert([Line(0, 0, 1, 0, normal: new CadPoint3(1, 0, 0))]);

        r.Entities.ShouldBeEmpty();
        var w = r.Warnings.ShouldHaveSingleItem();
        w.Code.ShouldBe(ImportWarningCodes.UnsupportedNormal);
        w.Message.ShouldBe("Entitet s proizvoljnom 3D normalom (1, 0, 0) preskočen — plazma radi u XY ravnini.");
    }

    // ---- jedinice i nepodržani tip ----

    [Fact]
    public void Jedinice_Inci_Mjerilo254()
    {
        var r = Convert([Line(0, 0, 1, 0)], units: CadUnits.Inches, unitsName: "Inches");

        r.SourceUnits.ShouldBe("Inches");
        r.UnitScaleToMm.ShouldBe(25.4);
        r.Entities.ShouldHaveSingleItem().Segments.ShouldHaveSingleItem().EndPoint.ShouldBe(new Point2(25.4, 0));
    }

    [Fact]
    public void Jedinice_Nepoznate_NazivIzParseraUPorukuISourceUnits()
    {
        var r = Convert([], units: CadUnits.Other, unitsName: "Decimeters");

        r.SourceUnits.ShouldBe("Decimeters");
        r.UnitScaleToMm.ShouldBe(1.0);
        r.Warnings.ShouldHaveSingleItem().Message.ShouldBe("Jedinice 'Decimeters' nisu podržane — pretpostavljeni milimetri.");
    }

    [Fact]
    public void NepodrzaniTip_NazivTipaIzParsera()
    {
        var r = Convert([new CadUnsupported("H", "0", false, true, Up, "MText")]);

        var w = r.Warnings.ShouldHaveSingleItem();
        w.Code.ShouldBe(ImportWarningCodes.UnsupportedEntity);
        w.Message.ShouldBe("Entitet tipa 'MText' nije podržan i preskočen je.");
        w.Handle.ShouldBe("H");
    }
}
