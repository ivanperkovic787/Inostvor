using System.Globalization;
using System.Text;
using Inostvor.Core.Model.Import;
using Inostvor.Import.Common.Acis;
using Inostvor.Import.NetDxf;
using Inostvor.Kernel.Primitives;
using netDxf;
using Shouldly;
using Xunit;

namespace Inostvor.Import.Common.Tests.Acis;

/// <summary>
/// RG korak C-a (docs/design/RG-REGION-PLAN.md §4, §6): adapter izravno čita REGION / 3DSOLID / BODY iz ENTITIES i
/// BLOCKS i prilaže ih dokumentu kao neutralni <see cref="CadSolids"/>. Pretvorba ih u C-a NE koristi — izlaz uvoza
/// mora biti nepromijenjen. Upozorenja (RG-8, RG-11, RG-12) su u koraku D.
/// </summary>
public sealed class RgScannerTests
{
    private const string Lubanja = "LUBANJA_sub_200x190.dxf";

    /// <summary>Handleovi REGION-a redom pojavljivanja u ENTITIES (izmjereno u koraku A, RG-3b).</summary>
    private const string LubanjaHandles = "28A2 28A3 28A4 343A 343B 343C 343D 343E 343F 3440 3441 3442 3443 3444";

    // ---- stvarni uzorak ----

    [Fact]
    public void RGC_Lubanja_CetrnaestRegionaBezGubitkaIDupliciranja()
    {
        var path = ByVendor(Lubanja);
        var solids = DxfSolidScanner.Scan(path, DxfDocument.Load(path));

        solids.ScanError.ShouldBeNull();
        string.Join(' ', solids.Regions.Select(r => r.Handle)).ShouldBe(LubanjaHandles);
        solids.Regions.Select(r => r.Handle).Distinct().Count().ShouldBe(14);
        solids.Regions.ShouldAllBe(r => r.LayerName == "0" && r.LayerFound && !r.LayerFrozen && r.LayerVisible && !r.PaperSpace);
        solids.Entities.ShouldBeEmpty();
        solids.BlockSolids.ShouldBeEmpty();

        // SAT retci jednaki neovisnom testnom čitanju (kodovi 1 + caret), redak po redak.
        var reference = AcisRegionReaderTests.LubanjaRegions();
        reference.Count.ShouldBe(14);
        for (var i = 0; i < 14; i++)
        {
            solids.Regions[i].SatLines.Count.ShouldBe(reference[i].Count, solids.Regions[i].Handle);
            string.Join('\n', solids.Regions[i].SatLines).ShouldBe(string.Join('\n', reference[i]), solids.Regions[i].Handle);
        }

        // Svih 14 prolazi izravni čitač iz Import.Common/Acis.
        var curves = 0;
        foreach (var region in solids.Regions)
        {
            var result = AcisRegionReader.Read(region.SatLines);
            result.IsAccepted.ShouldBeTrue(region.Handle + ": " + result.RejectDetail);
            curves += result.Loops.Single().Curves.Count;
        }

        curves.ShouldBe(1566);
    }

    /// <summary>
    /// STVARNI izlaz uvoza (upozorenja, entiteti, segmenti s točnim bitovima). Importer = pretvorba S priloženim
    /// tijelima. RG-D (izmjena B, namjerna): u C-a je izlaz s tijelima bio jednak izlazu bez njih; od D se razlikuje
    /// TOČNO za datoteku s REGION-ima, i to samo dodatkom (izlaz bez tijela je prefiks: isti netDxf entiteti istim redom).
    /// Datoteka bez tijela ostaje bajt-identična.
    /// </summary>
    [Theory]
    [InlineData(Lubanja, true)]
    [InlineData("sub_93x51.dxf", false)]
    public void RGC_IzlazUvoza_ImporterKoristiTijela(string file, bool hasRegions)
    {
        var path = ByVendor(file);
        var doc = DxfDocument.Load(path);
        var cad = NetDxfCadReader.Read(doc);

        var withoutResult = CadConversion.Convert(cad, ImportSettings.Default);
        var withResult = CadConversion.Convert(cad with { Solids = DxfSolidScanner.Scan(path, doc) }, ImportSettings.Default);
        var importer = Canonical(new NetDxfImporter().Import(path));

        importer.ShouldBe(Canonical(withResult));
        if (!hasRegions)
        {
            Canonical(withResult).ShouldBe(Canonical(withoutResult));
            return;
        }

        var n = withoutResult.Entities.Count;
        withResult.Entities.Count.ShouldBe(n + 14, "14 petlji REGION-a dodano na kraj");
        for (var i = 0; i < n; i++)
        {
            EntityText(withResult.Entities[i]).ShouldBe(EntityText(withoutResult.Entities[i]), "netDxf entitet " + i.ToString(CultureInfo.InvariantCulture));
        }

        withResult.Entities.Skip(n).ShouldAllBe(e => e.SourceType == "REGION");
    }

    // ---- sintetski DXF: ENTITIES, BLOCKS, slojevi, paper space ----

    private static readonly (string Code, string Value)[] SyntheticPairs =
    [
            ("0", "SECTION"), ("2", "BLOCKS"),
            ("0", "BLOCK"), ("5", "20"), ("8", "0"), ("2", "BLK"), ("70", "0"),
            ("0", "REGION"), ("5", "R9"), ("8", "LB"), ("1", "x"),
            ("0", "3DSOLID"), ("5", "S9"), ("8", "0"),
            ("0", "ENDBLK"), ("5", "21"),
            ("0", "BLOCK"), ("2", "*Model_Space"),
            ("0", "ENDBLK"),
            ("0", "BLOCK"), ("2", "B2"),
            ("0", "BODY"), ("5", "Y9"),
            ("0", "ENDBLK"),
            ("0", "ENDSEC"),
            ("0", "SECTION"), ("2", "ENTITIES"),
            ("0", "LINE"), ("5", "10"), ("8", "X"),
            ("0", "REGION"), ("5", "A1"), ("8", "L1"), ("100", "AcDbModelerGeometry"), ("70", "1"),
            ("1", "abc^ def"), ("3", "ghi"), ("1", "  x^Jy  "),
            ("0", "REGION"), ("5", "A2"), ("67", "1"), ("1", "zz"),
            ("0", "3DSOLID"), ("5", "S1"), ("8", "L2"),
            ("0", "BODY"), ("5", "B1"), ("8", "L1"),
            ("0", "ENDSEC"),
            ("0", "EOF"),
    ];

    private static readonly (string Code, string Value)[] Code3Pairs =
        [("0", "SECTION"), ("2", "ENTITIES"), ("0", "REGION"), ("5", "Q1"), ("3", "samo3"), ("0", "ENDSEC")];

    private static readonly string[] GarbageOne = ["x"];
    private static readonly string[] NoLines = [];
    private static readonly string[] RegionOutsideSection = ["0", "REGION", "1"];

    [Fact]
    public void RGC_Sintetski_EntitiesIBlocks()
    {
        var solids = DxfSolidScanner.ScanLines(Dxf(SyntheticPairs), Layers);

        solids.ScanError.ShouldBeNull();
        string.Join(" / ", solids.Regions.Select(Describe)).ShouldBe(
            "A1|L1|frozen=True|visible=True|paper=False|abc^defghi~  x\\ny   / A2|0|frozen=False|visible=True|paper=True|zz");
        string.Join(" / ", solids.Entities.Select(e => string.Create(CultureInfo.InvariantCulture,
            $"{e.TypeName}|{e.Handle}|{e.LayerName}|frozen={e.LayerFrozen}|visible={e.LayerVisible}|paper={e.PaperSpace}")))
            .ShouldBe("3DSOLID|S1|L2|frozen=False|visible=False|paper=False / BODY|B1|L1|frozen=True|visible=True|paper=False");
        string.Join(" / ", solids.BlockSolids.Select(b => b.BlockName + "|" + b.TypeName + "|" + b.Handle + "|" + b.LayerName))
            .ShouldBe("BLK|REGION|R9|LB / BLK|3DSOLID|S9|0 / B2|BODY|Y9|0");
    }

    [Fact]
    public void RGC_Sintetski_Kod3BezKoda1_IGarbage_BezIznimke()
    {
        DxfSolidScanner.ScanLines(Dxf(Code3Pairs), Layers).Regions.Single().SatLines.ShouldHaveSingleItem().ShouldBe("samo3");

        DxfSolidScanner.ScanLines(GarbageOne, Layers).Regions.ShouldBeEmpty();
        DxfSolidScanner.ScanLines(NoLines, Layers).Regions.ShouldBeEmpty();
        DxfSolidScanner.ScanLines(RegionOutsideSection, Layers).Regions.ShouldBeEmpty("REGION izvan sekcije se ne čita");
    }

    [Fact]
    public void RGC_Caret_SamoDxfEscape()
    {
        DxfSolidScanner.UnescapeCaret("a^ b").ShouldBe("a^b");
        DxfSolidScanner.UnescapeCaret("x^Jy").ShouldBe("x\ny");
        DxfSolidScanner.UnescapeCaret("kraj^").ShouldBe("kraj^");
        DxfSolidScanner.UnescapeCaret("^a").ShouldBe("^a");
    }

    [Fact]
    public void RGC_BinarniINepostojeci_ScanErrorBezIznimke()
    {
        var binary = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rg-c-binarni-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture) + ".dxf");
        File.WriteAllBytes(binary, Encoding.ASCII.GetBytes("AutoCAD Binary DXF\r\n\u001a\0"));
        try
        {
            var solids = DxfSolidScanner.Scan(binary, new DxfDocument());
            solids.ScanError.ShouldNotBeNull();
            solids.Regions.ShouldBeEmpty();
        }
        finally
        {
            File.Delete(binary);
        }

        var missing = DxfSolidScanner.Scan(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rg-c-nema-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture) + ".dxf"), new DxfDocument());
        missing.ScanError.ShouldNotBeNull();
        missing.Regions.ShouldBeEmpty();
    }

    // ---- pomoćno ----

    private static (bool Found, bool Frozen, bool Visible) Layers(string name) => name switch
    {
        "L1" => (true, true, true),
        "L2" => (true, false, false),
        "0" => (true, false, true),
        _ => (false, false, true),
    };

    private static string Describe(CadRegion r)
        => string.Create(CultureInfo.InvariantCulture,
            $"{r.Handle}|{r.LayerName}|frozen={r.LayerFrozen}|visible={r.LayerVisible}|paper={r.PaperSpace}|")
            + string.Join("~", r.SatLines).Replace("\n", "\\n", StringComparison.Ordinal);

    private static List<string> Dxf(IEnumerable<(string Code, string Value)> pairs)
    {
        var lines = new List<string>();
        foreach (var (code, value) in pairs)
        {
            lines.Add("  " + code);
            lines.Add(value);
        }

        return lines;
    }

    private static string ByVendor(string file)
        => System.IO.Path.Combine(AcisRegionReaderTests.RepoRoot(), "tests", "TestData", "ByVendor", file);

    /// <summary>Puni izlaz uvoza kao tekst: status, jedinice, slojevi, upozorenja, entiteti i segmenti (format R).</summary>
    private static string Canonical(ImportResult r)
    {
        var sb = new StringBuilder();
        sb.Append(r.Success ? "OK" : "FAIL").Append('|').Append(r.Error).Append('|').Append(r.SourceUnits).Append('|').Append(N(r.UnitScaleToMm)).Append('\n');
        foreach (var layer in r.Layers)
        {
            sb.Append("layer|").Append(layer).Append('\n');
        }

        foreach (var w in r.Warnings)
        {
            sb.Append("warning|").Append(w.Code).Append('|').Append(w.Handle).Append('|').Append(w.Message).Append('\n');
        }

        foreach (var e in r.Entities)
        {
            sb.Append(EntityText(e));
        }

        return sb.ToString();
    }

    private static string EntityText(ImportedEntity e)
    {
        var sb = new StringBuilder();
        sb.Append("entity|").Append(e.SourceType).Append('|').Append(e.Layer).Append('|').Append(e.Handle).Append('\n');
        foreach (var s in e.Segments)
        {
            sb.Append(s switch
            {
                LineSeg l => "L " + N(l.StartPoint.X) + " " + N(l.StartPoint.Y) + " " + N(l.EndPoint.X) + " " + N(l.EndPoint.Y),
                ArcSeg a => "A " + N(a.Center.X) + " " + N(a.Center.Y) + " " + N(a.Radius) + " " + N(a.StartAngle) + " " + N(a.SweepAngle),
                _ => "? " + s.GetType().Name,
            }).Append('\n');
        }

        return sb.ToString();
    }

    private static string N(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
