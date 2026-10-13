using System.Globalization;
using Inostvor.Core.Model.Geometry;
using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.Integration.Tests.RG;

/// <summary>
/// RG korak A (docs/design/RG-REGION-PLAN.md §7, §9): SAMO testovi i mjerenje, bez promjene produkcijskog koda.
/// <list type="bullet">
/// <item>RG-1 / RG-2 — neovisna testna referenca SAT formata (u koraku B s njom se uspoređuje produkcijski parser);</item>
/// <item>RG-3 — proročanstvo: kontura po kontura, uparivanje 1:1, Hausdorff po paru, artefakt izdvojen;</item>
/// <item>RG-3b — svaka petlja SAT-a → točno jedna nizvodna kontura ContourBuildera, svi segmenti pripadaju rubovima te petlje;</item>
/// <item>RG-4 — u proročanstvu je prsten rupa u masci (ciljno stanje; u koraku D isto mora vrijediti za LUBANJA_sub uz RG).</item>
/// </list>
/// Brojevi kontura se ne zadaju: izmjereni su u <c>rg-korak-a-mjerenje.txt</c> (izlazna mapa testova).
/// </summary>
public sealed class RgStepATests
{
    private readonly ITestOutputHelper _output;

    public RgStepATests(ITestOutputHelper output) => _output = output;

    // ---- RG-1 ----

    [Fact]
    public void RG1_Dekodiranje_StvarniRetciDajuSat400()
    {
        var regions = RgSatReference.ReadRegions(IntegrationChain.ByVendor(RgMeasurement.SubFile));
        regions.Count.ShouldBe(14, "inventura: 14 REGION-a u ENTITIES");
        foreach (var region in regions)
        {
            var lines = region.DecodedLines();
            lines[0].StartsWith("400 ", StringComparison.Ordinal).ShouldBeTrue(region.Handle + ": " + lines[0]);
            lines[1].Contains("ACIS 4.0.2 NT", StringComparison.Ordinal).ShouldBeTrue(region.Handle + ": " + lines[1]);
        }
    }

    [Fact]
    public void RG1_CaretIZamjena_SintetskiSlucajevi()
    {
        RgSatReference.UnescapeCaret("a^ b").ShouldBe("a^b");
        RgSatReference.UnescapeCaret("x^Jy").ShouldBe("x\ny");
        Should.Throw<FormatException>(() => RgSatReference.UnescapeCaret("kraj^"));
        RgSatReference.Decrypt("koo nii n o").ShouldBe("400 166 1 0");
        RgSatReference.Decrypt(RgSatReference.Decrypt("body $-1 #")).ShouldBe("body $-1 #");
    }

    // ---- RG-2 ----

    [Fact]
    public void RG2_Inventura_SatTopologijaIKrivulje()
    {
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var failures = new List<string>();
        int edgesReversed = 0, coedgesReversed = 0, walked = 0, normalPlus = 0, normalMinus = 0;
        foreach (var region in RgSatReference.ReadRegions(IntegrationChain.ByVendor(RgMeasurement.SubFile)))
        {
            var sat = RgSatBody.Parse(region.DecodedLines());
            var (body, lump, shell, face, loop, surface) = sat.Chain();
            Require(failures, region.Handle, "transformacija $-1", body[4] == "$-1");
            Require(failures, region.Handle, "jedan lump", lump[2] == "$-1");
            Require(failures, region.Handle, "jedan shell", shell[2] == "$-1");
            Require(failures, region.Handle, "jedna ploha", face[2] == "$-1");
            Require(failures, region.Handle, "jedna petlja", loop[2] == "$-1");
            Require(failures, region.Handle, "plane-surface", surface[0] == "plane-surface");

            foreach (var r in sat.Records)
            {
                counts[r[0]] = counts.GetValueOrDefault(r[0]) + 1;
                switch (r[0])
                {
                    case "edge" when r[6] == "reversed":
                        edgesReversed++;
                        break;
                    case "coedge" when r[6] == "reversed":
                        coedgesReversed++;
                        break;
                    case "ellipse-curve":
                        Require(failures, region.Handle, "omjer elipse 1", Math.Abs(RgSatBody.Num(r[11]) - 1.0) < 1e-9);
                        break;
                    case "intcurve-curve":
                        Require(failures, region.Handle, "intcurve exactcur nubs open", r[4] == "exactcur" && r[5] == "nubs" && r[7] == "open");
                        break;
                    case "point":
                        Require(failures, region.Handle, "z = 0", RgSatBody.Num(r[4]) == 0.0);
                        break;
                }
            }

            var nz = RgSatBody.Num(surface[7]);
            if (nz == 1.0)
            {
                normalPlus++;
            }
            else if (nz == -1.0)
            {
                normalMinus++;
            }
            else
            {
                failures.Add(region.Handle + ": normala nije ±Z");
            }

            var edges = sat.ReadLoop(region.Handle, region.Layer, 1.0).Edges;
            walked += edges.Count;
            for (var i = 0; i < edges.Count; i++)
            {
                Require(failures, region.Handle, "ulančano", edges[i].EndVertex == edges[(i + 1) % edges.Count].StartVertex);
                Require(failures, region.Handle, "rub nije pun krug", edges[i].StartVertex != edges[i].EndVertex);
            }
        }

        var summary = string.Join(", ", counts.Select(kv => kv.Key + "=" + kv.Value.ToString(CultureInfo.InvariantCulture)));
        _output.WriteLine(summary);
        failures.ShouldBeEmpty(string.Join("\n", failures.Distinct()));
        summary.ShouldBe(
            "body=14, coedge=1566, edge=1566, ellipse-curve=25, face=14, intcurve-curve=24, loop=14, lump=14, plane-surface=14, point=1566, shell=14, straight-curve=1517, vertex=1566",
            "inventura RG §1");
        walked.ShouldBe(1566);
        edgesReversed.ShouldBe(0);
        coedgesReversed.ShouldBe(105);
        normalMinus.ShouldBe(10);
        normalPlus.ShouldBe(4);
    }

    // ---- RG-3 ----

    [Fact]
    public void RG3_Prorocanstvo_KonturaPoKonturaIArtefakt()
    {
        var m = Measured();
        m.ArtifactFailures.ShouldBeEmpty(string.Join("\n", m.ArtifactFailures));
        m.ArtifactContour.ShouldNotBeNull();
        m.PairFailures.ShouldBeEmpty(string.Join("\n", m.PairFailures));
        m.Pairs.Count.ShouldBe(m.CurrentContours.Count - 1, "svaka trenutna kontura osim artefakta ima par");
        m.OracleContours.Count(c => c.Kind == ContourKind.Open).ShouldBe(0, "proročanstvo bez otvorenih kontura");
    }

    // ---- RG-3b ----

    [Fact]
    public void RG3b_Sljedivost_SvakaPetljaTocnoJednaKontura()
    {
        var m = Measured();
        m.Loops.Count.ShouldBe(14);
        m.TraceFailures.ShouldBeEmpty(string.Join("\n", m.TraceFailures));
        m.Traces.Count(t => t.Ok).ShouldBe(m.Loops.Count);
        m.Traces.Select(t => t.Contour!.Id).Distinct().Count().ShouldBe(m.Loops.Count, "različite petlje → različite konture");
        m.OracleContours.Count.ShouldBe(m.Pairs.Count + m.Loops.Count, "proročanstvo = uparene + petlje REGION-a, ništa više");
    }

    // ---- RG-4 ----

    [Fact]
    public void RG4_Prsten_UProrocanstvuRupaUMasci()
    {
        var m = Measured();
        m.RingFailures.ShouldBeEmpty(string.Join("\n", m.RingFailures));
    }

    private RgMeasurement Measured()
    {
        var m = RgMeasurement.Value;
        _output.WriteLine("Izvještaj: " + RgMeasurement.ReportPath);
        _output.WriteLine(m.Report);
        return m;
    }

    private static void Require(List<string> failures, string handle, string what, bool ok)
    {
        if (!ok)
        {
            failures.Add(handle + ": " + what);
        }
    }
}
