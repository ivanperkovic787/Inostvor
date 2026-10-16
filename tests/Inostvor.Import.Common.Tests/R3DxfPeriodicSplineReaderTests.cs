using System.Text.Json;
using Inostvor.Import.NetDxf;
using Shouldly;
using Xunit;

namespace Inostvor.Import.Common.Tests;

/// <summary>
/// R3 P-C (docs/design/R3-DWG-PLAN.md §12.16 V-DXF, §12.16a): usko čitanje SPLINE zapisa. Sintetski reci za svaku
/// provjeru V-DXF 2–7 (dvostruki handle = V-DXF 1 / P5) + stvarni uzorci S1, S2, S3 prema sirovim podacima iz
/// neovisne reference (<c>periodic-refs.json</c>, provjereno prema DXF tekstu).
/// </summary>
public sealed class R3DxfPeriodicSplineReaderTests
{
    private static readonly string[] SampleNames = ["S1_Closed", "S2_rational", "S3_periodic_deg2"];
    private static readonly string[] Tail = ["0", "ENDSEC", "0", "EOF"];

    // Ispravan periodični zatvoreni spline stupnja 2: 4 točke, 7 čvorova (n + p + 1).
    private static List<(string Code, string Value)> ValidPeriodic(string handle = "A1") =>
    [
        ("5", handle), ("8", "0"), ("70", "3"), ("71", "2"), ("72", "7"), ("73", "4"), ("74", "0"),
        ("40", "0"), ("40", "0"), ("40", "0"), ("40", "1"), ("40", "2"), ("40", "2"), ("40", "2"),
        ("10", "0"), ("20", "0"), ("30", "0"),
        ("10", "10"), ("20", "0"), ("30", "0"),
        ("10", "10"), ("20", "10"), ("30", "0"),
        ("10", "0"), ("20", "0"), ("30", "0"),
    ];

    private static List<string> Dxf(string section, params List<(string Code, string Value)>[] splines)
    {
        var lines = new List<string> { "0", "SECTION", "2", section };
        foreach (var s in splines)
        {
            lines.Add("0");
            lines.Add("SPLINE");
            foreach (var (c, v) in s)
            {
                lines.Add(c);
                lines.Add(v);
            }
        }

        lines.AddRange(Tail);
        return lines;
    }

    private static List<(string Code, string Value)> Set(List<(string Code, string Value)> s, string code, string value)
        => s.Select(p => p.Code == code ? (p.Code, value) : p).ToList();

    private static RawSplineRecord Single(List<string> lines)
    {
        var index = DxfPeriodicSplineReader.ReadLines(lines);
        index.IsAvailable.ShouldBeTrue();
        return index.Records.ShouldHaveSingleItem();
    }

    [Fact]
    public void Ispravan_Periodicni_Procitan()
    {
        var r = Single(Dxf("ENTITIES", ValidPeriodic()));
        r.Periodic.ShouldBeTrue();
        r.Problem.ShouldBeNull();
        r.Handle.ShouldBe("A1");
        r.Degree.ShouldBe(2);
        r.Knots.Length.ShouldBe(7);
        r.Points.Length.ShouldBe(4);
        r.Weights.ShouldBeEmpty();
    }

    [Fact]
    public void Neperiodicni_SamoIndeks_BezPodataka()
    {
        var r = Single(Dxf("ENTITIES", Set(ValidPeriodic(), "70", "8")));
        r.Periodic.ShouldBeFalse();
        r.Problem.ShouldBeNull();
        r.Knots.ShouldBeEmpty();
        r.Points.ShouldBeEmpty();
    }

    [Fact]
    public void UBlokovima_Procitan_IzvanEntitiesIBlocks_Ignoriran()
    {
        Single(Dxf("BLOCKS", ValidPeriodic())).Periodic.ShouldBeTrue();
        DxfPeriodicSplineReader.ReadLines(Dxf("OBJECTS", ValidPeriodic())).Records.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("V2-bez-zatvoren", "70", "2", "periodičan bez oznake zatvoren (neprovjereno)")]
    [InlineData("V3-stupanj-0", "71", "0", "stupanj (71) izvan 1 … 10")]
    [InlineData("V3-stupanj-11", "71", "11", "stupanj (71) izvan 1 … 10")]
    [InlineData("V4-broj-cvorova", "72", "8", "broj čvorova (72) ne odgovara kodovima 40")]
    [InlineData("V5-broj-tocaka", "73", "5", "broj kontrolnih točaka (73) ne odgovara kodovima 10/20/30")]
    [InlineData("V7-necitljivo", "40", "abc", "nečitljiva ili nekonačna vrijednost")]
    public void NeispravanZapis_RazlogOdbijanja(string label, string code, string value, string expected)
    {
        var spline = ValidPeriodic();
        var at = spline.FindIndex(p => p.Code == code);
        spline[at] = (code, value);
        Single(Dxf("ENTITIES", spline)).Problem.ShouldBe(expected, label);
    }

    [Fact]
    public void V5_NeuredenaTrojka_Odbijena()
    {
        var spline = ValidPeriodic();
        var at = spline.FindIndex(p => p.Code == "20");
        (spline[at], spline[at + 1]) = (spline[at + 1], spline[at]); // 10, 30, 20
        Single(Dxf("ENTITIES", spline)).Problem.ShouldBe("nepotpuna ili neuređena trojka 10/20/30");
    }

    [Fact]
    public void V6_KriviBrojTezina_Odbijen()
    {
        var spline = ValidPeriodic();
        spline.Add(("41", "1"));
        spline.Add(("41", "1"));
        Single(Dxf("ENTITIES", spline)).Problem.ShouldBe("broj težina (41) nije 0 ni broj kontrolnih točaka");
    }

    [Fact]
    public void V7_NekonacnaVrijednost_Odbijena()
        => Single(Dxf("ENTITIES", Set(ValidPeriodic(), "10", "NaN"))).Problem.ShouldBe("nečitljiva ili nekonačna vrijednost");

    [Fact]
    public void DvostrukiHandle_Indeksiran()
    {
        var index = DxfPeriodicSplineReader.ReadLines(Dxf("ENTITIES", ValidPeriodic("B2"), ValidPeriodic("b2")));
        index.ByHandle["B2"].Count.ShouldBe(2);
    }

    [Fact]
    public void BinarniDxf_Nedostupno()
    {
        var path = Path.Combine(Path.GetTempPath(), "inostvor_r3pc_" + Guid.NewGuid().ToString("N") + ".dxf");
        File.WriteAllText(path, "AutoCAD Binary DXF\r\n\u001a\0");
        try
        {
            var index = DxfPeriodicSplineReader.Read(path);
            index.IsAvailable.ShouldBeFalse();
            index.FailureReason.ShouldNotBeNull().ShouldContain("binarni");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void StvarniUzorci_IstiSiroviPodaciKaoNeovisnaReferenca()
    {
        var root = Acis.AcisRegionReaderTests.RepoRoot();
        using var refs = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "tests", "TestData", "References", "R3", "periodic-refs.json")));
        foreach (var name in SampleNames)
        {
            var index = DxfPeriodicSplineReader.Read(Path.Combine(root, "tests", "TestData", "ByVendor", "dwg dopuna", name + ".dxf"));
            var r = index.Records.ShouldHaveSingleItem(name);
            r.Periodic.ShouldBeTrue(name);
            r.Problem.ShouldBeNull(name);
            var raw = refs.RootElement.GetProperty("samples").GetProperty(name).GetProperty("raw");
            r.Handle!.ToUpperInvariant().ShouldBe(raw.GetProperty("handle").GetString()!.ToUpperInvariant(), name);
            r.Degree.ShouldBe(raw.GetProperty("degree").GetInt32(), name);
            r.Knots.ShouldBe(raw.GetProperty("knots").EnumerateArray().Select(x => x.GetDouble()).ToArray(), name);
            r.Weights.ShouldBe(raw.GetProperty("weights").EnumerateArray().Select(x => x.GetDouble()).ToArray(), name);
            r.Points.Select(p => new[] { p.X, p.Y, p.Z }).SelectMany(x => x).ToArray()
                .ShouldBe(raw.GetProperty("controlPoints").EnumerateArray().SelectMany(p => p.EnumerateArray().Select(x => x.GetDouble())).ToArray(), name);
        }
    }
}
