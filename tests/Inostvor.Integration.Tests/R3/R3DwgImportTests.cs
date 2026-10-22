using System.Globalization;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Geometry.Contours;
using Inostvor.Import.AcadSharp;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.Integration.Tests.R3;

/// <summary>
/// R3-C T-C2 (plan §13.5, odluka R3-D11): DWG ↔ DXF parovi istog crteža kroz PRODUKCIJSKE uvoznike (ACadSharp adapter
/// i netDxf) i istu gradnju kontura. Kriterij po paru: isti broj kontura; po konturi ista vrsta, isti smjer, isti broj
/// lukova, Hausdorff ≤ 0,01 mm, površina i duljina relativno ≤ 1e-6. Prazno ili neuspjelo nije prolaz.
/// Izuzetak je IZRIČIT: SPLINE samo s fit točkama — DWG ga javlja s razlogom, a iz DXF referenta se izuzima; svaki drugi
/// razlog nepodržanosti ruši test. R3-D15: ELLIPSE više NIJE izuzetak — DWG elipse uspoređuju se s DXF elipsama istim
/// kriterijem (kompatibilnost s DXF-om na postojećem uzorkovanju Common v5; apsolutna tolerancija 0,01 mm prema
/// analitičkoj elipsi NIJE dokazana — poznato ograničenje, plan §16.17). T-C3b: S1/S2/S3 DWG = DXF segment po segment.
/// </summary>
public sealed class R3DwgImportTests
{
    private const double HausdorffLimit = 0.01;  // mm (ADR-047 §6)
    private const double RelativeLimit = 1e-6;
    private const string FitOnlyReason = "(SPLINE samo s fit točkama)";

    private readonly ITestOutputHelper _output;

    public R3DwgImportTests(ITestOutputHelper output) => _output = output;

    public static TheoryData<string, string, string> Pairs
    {
        get
        {
            var data = new TheoryData<string, string, string>();
            const string D = "dwg dopuna";
            const string E = "examples dwg dxf";
            foreach (var name in new[]
                     {
                         "blocks_3_levels", "ellipse_arc", "ellipse_full", "insert_layer0_inherit", "insert_mirrored",
                         "insert_nonuniform_scale", "insert_scale2_rot90", "units_inches_line4in", "N1_bez_reza", "N2_mjesovito",
                         "LUBANJA_sub_200x190_no_regions", "S1_Closed", "S1_Coincident_open", "S2_rational", "S3_periodic_deg2",
                         "S6_cm", "S6_m",
                     })
            {
                data.Add(D, name + ".dwg", name + ".dxf");
            }

            foreach (var name in new[] { "insert_mirrored", "insert_scale2_rot90", "units_inches_line4in", "N1_bez_reza", "N2_mjesovito" })
            {
                data.Add(D, name + "_2018.dwg", name + ".dxf");
            }

            // R3-D15 (D15-g): zakrenuta elipsa s lukom preko nule, elipsa u bloku (rotacija 30°, zrcaljenje), omjer osi 1 —
            // DWG 2000 (AC1015), 2013 (AC1027) i 2018 (AC1032) prema DXF-u 2018.
            foreach (var name in new[] { "ellipse_rot37_wrap", "ellipse_in_block", "ellipse_ratio1" })
            {
                foreach (var year in new[] { "2000", "2013", "2018" })
                {
                    data.Add(D, name + "_" + year + ".dwg", name + "_2018.dxf");
                }
            }

            foreach (var name in new[] { "4-2", "8-2", "GROBNICA_15" })
            {
                data.Add(E, name + ".dwg", name + ".dxf");
            }

            foreach (var name in new[]
                     {
                         "DXFPAR10", "DXFPAR11", "DXFPART1", "DXFPART2", "DXFPART3", "DXFPART4", "DXFPART5", "DXFPART6",
                         "DXFPART7", "DXFPART8", "DXFPART9", "DXFPUNC0", "DXFPUNC1",
                     })
            {
                data.Add(E, name + ".DWG", name + ".dxf");
            }

            data.Add(string.Empty, "fi55.dwg", "fi55.dxf");
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void TC2_DwgIDxfIstogCrteza_IsteKonture(string folder, string dwgName, string dxfName)
    {
        var dwgPath = Path.Combine(IntegrationChain.ByVendor(folder), dwgName);
        var dxfPath = Path.Combine(IntegrationChain.ByVendor(folder), dxfName);
        var shaBefore = Sha(dwgPath);

        var dwg = new AcadSharpImporter().Import(dwgPath);
        var dxf = IntegrationChain.ImportFile(dxfPath);
        Sha(dwgPath).ShouldBe(shaBefore, "T-C7: izvorni DWG promijenjen");
        dwg.Success.ShouldBeTrue(dwg.Error);
        dxf.Success.ShouldBeTrue(dxf.Error);

        // Izričiti izuzetak: svaka nepodržanost S RAZLOGOM mora biti odobrena (samo fit-only SPLINE).
        var reasoned = dwg.Warnings.Where(w => w.Code == ImportWarningCodes.UnsupportedEntity && w.Message.Contains(" nije podržan (", StringComparison.Ordinal)).ToList();
        reasoned.Where(w => !w.Message.Contains(FitOnlyReason, StringComparison.Ordinal))
            .Select(w => w.Handle + ": " + w.Message).ShouldBeEmpty("neočekivana nepodržanost u DWG-u");

        // R3-D15: isti broj elipsa (po izvornom entitetu) u DWG-u i DXF-u; nijedna DWG elipsa nije odbijena.
        var dxfEllipses = dxf.Entities.Count(e => e.SourceType.Contains("ELLIPSE", StringComparison.Ordinal));
        dwg.Entities.Count(e => e.SourceType.Contains("ELLIPSE", StringComparison.Ordinal)).ShouldBe(dxfEllipses, "ELLIPSE: DWG = DXF");
        dwg.Warnings.Where(w => w.Code == ImportWarningCodes.DegenerateEntity && w.Message.StartsWith("ELLIPSE", StringComparison.Ordinal))
            .Select(w => w.Handle + ": " + w.Message).ShouldBeEmpty("DWG elipsa odbijena");
        var fitOnly = reasoned.Where(w => w.Message.Contains(FitOnlyReason, StringComparison.Ordinal)).Select(w => w.Handle).ToHashSet(StringComparer.Ordinal);
        foreach (var handle in fitOnly)
        {
            dxf.Entities.ShouldContain(e => e.Handle == handle && e.SourceType == "SPLINE", "fit-only SPLINE " + handle + " mora postojati u DXF-u");
        }

        var reference = dxf.Entities
            .Where(e => !(e.Handle is not null && fitOnly.Contains(e.Handle)))
            .ToList();

        var a = Contours(reference);
        var b = Contours(dwg.Entities);
        _output.WriteLine(Inv($"{dwgName}: DXF entiteta {dxf.Entities.Count} (referenca {reference.Count}), DWG {dwg.Entities.Count}; kontura DXF {a.Count}, DWG {b.Count}; elipsa {dxfEllipses}, izuzeto fit {fitOnly.Count}"));
        b.Count.ShouldBe(a.Count);
        if (reference.Count > 0)
        {
            a.Count.ShouldBeGreaterThan(0, "prazno nije prolaz");
        }

        var unmatched = b.ToList();
        var worst = 0.0;
        foreach (var ca in a)
        {
            var match = unmatched.Where(c => c.Kind == ca.Kind && c.IsClosed == ca.IsClosed)
                .OrderBy(c => c.Bounds.Center.DistanceTo(ca.Bounds.Center))
                .FirstOrDefault();
            match.ShouldNotBeNull(Inv($"nema DWG para za DXF konturu {ca.Id} ({ca.Kind})"));
            var cb = match!;
            unmatched.Remove(cb);

            var h = Math.Max(OneSided(ca.Polyline, cb.Polyline), OneSided(cb.Polyline, ca.Polyline));
            worst = Math.Max(worst, h);
            h.ShouldBeLessThanOrEqualTo(HausdorffLimit, Inv($"kontura {ca.Id}: Hausdorff {h}"));
            Arcs(cb.Polyline).ShouldBe(Arcs(ca.Polyline), "broj lukova");
            Relative(cb.Length, ca.Length).ShouldBeLessThanOrEqualTo(RelativeLimit, "duljina");
            if (ca.IsClosed)
            {
                var sa = ContourClassifier.SignedArea(ca.Polyline);
                var sb = ContourClassifier.SignedArea(cb.Polyline);
                Math.Sign(sb).ShouldBe(Math.Sign(sa), "smjer");
                Relative(Math.Abs(sb), Math.Abs(sa)).ShouldBeLessThanOrEqualTo(RelativeLimit, "površina");
            }
        }

        _output.WriteLine(Inv($"{dwgName}: najveći Hausdorff {worst:0.###E+0} mm"));
    }

    /// <summary>R14 DXFPART0: DXF referent je R12 (netDxf ga ne čita) — DWG se uvozi, usporedba nije moguća (C0.2: NEPOTVRĐENO).</summary>
    [Fact]
    public void TC2_DXFPART0_DwgUvezen_ReferentNecitljiv()
    {
        var folder = IntegrationChain.ByVendor("examples dwg dxf");
        var dwg = new AcadSharpImporter().Import(Path.Combine(folder, "DXFPART0.DWG"));
        dwg.Success.ShouldBeTrue(dwg.Error);
        dwg.Entities.ShouldNotBeEmpty();
        IntegrationChain.ImportFile(Path.Combine(folder, "DXFPART0.dxf")).Success.ShouldBeFalse();
    }

    public static TheoryData<string> Periodic => new() { "S1_Closed", "S2_rational", "S3_periodic_deg2" };

    /// <summary>
    /// T-C3b: periodični SPLINE iz DWG-a (jedan period, R3-C) = isti iz DXF-a (P-C), segment po segment ≤ 1e-9 · dijagonala
    /// (S1, S3); S2 racionalni: Hausdorff polilinija ≤ 0,01 mm (B1, §16.20).
    /// </summary>
    [Theory]
    [MemberData(nameof(Periodic))]
    public void TC3b_PeriodicniDwgIDxf_IstiSegmenti(string name)
    {
        var folder = IntegrationChain.ByVendor("dwg dopuna");
        var dwg = new AcadSharpImporter().Import(Path.Combine(folder, name + ".dwg"));
        var dxf = IntegrationChain.ImportFile(Path.Combine(folder, name + ".dxf"));
        dwg.Success.ShouldBeTrue(dwg.Error);
        dxf.Success.ShouldBeTrue(dxf.Error);
        var sa = dxf.Entities.ShouldHaveSingleItem().Segments;
        var sb = dwg.Entities.ShouldHaveSingleItem().Segments;
        if (name == "S2_rational")
        {
            // B1 (§16.20, namjerna promjena B): racionalna ograda M_j ovisi o kontrolnoj mreži (DXF clampani zapis i DWG
            // periodični zapis su različite mreže iste krivulje), pa se broj tetiva razlikuje (Python zrcalo: 313 / 318).
            // Obje polilinije su unutar ε = 0,005 mm od iste krivulje → međusobno ≤ 0,01 mm.
            var pa = Contours(dxf.Entities).ShouldHaveSingleItem().Polyline;
            var pb = Contours(dwg.Entities).ShouldHaveSingleItem().Polyline;
            var h = Math.Max(OneSided(pa, pb), OneSided(pb, pa));
            _output.WriteLine(Inv($"{name}: segmenata DXF {sa.Count}, DWG {sb.Count}, Hausdorff {h:0.###E+0} mm"));
            h.ShouldBeLessThanOrEqualTo(HausdorffLimit);
            return;
        }

        sb.Count.ShouldBe(sa.Count);

        var box = Aabb.FromPoints(sa.Select(s => s.StartPoint));
        var limit = 1e-9 * Math.Sqrt((box.Width * box.Width) + (box.Height * box.Height));
        var worst = sa.Select((s, i) => Math.Max(s.StartPoint.DistanceTo(sb[i].StartPoint), s.EndPoint.DistanceTo(sb[i].EndPoint))).Max();
        _output.WriteLine(Inv($"{name}: segmenata {sa.Count}, max |DWG − DXF| {worst:0.###E+0} (prag {limit:0.###E+0})"));
        worst.ShouldBeLessThanOrEqualTo(limit);
    }

    // ------------------------------------------------------------------ pomoćno

    private static IReadOnlyList<Contour> Contours(IReadOnlyList<ImportedEntity> entities)
    {
        var built = new ContourBuilder().Build(entities, ContourBuildSettings.Default);
        return new ContourClassifier().Classify(built.Contours);
    }

    private static int Arcs(Polyline2 polyline) => polyline.Count(s => s is ArcSeg);

    private static double Relative(double value, double reference)
        => reference == 0 ? Math.Abs(value) : Math.Abs(value - reference) / Math.Abs(reference);

    /// <summary>Usmjerena udaljenost: najveća udaljenost točaka sa <paramref name="from"/> (5 po segmentu) do <paramref name="to"/>.</summary>
    private static double OneSided(Polyline2 from, Polyline2 to)
    {
        var worst = 0.0;
        foreach (var segment in from)
        {
            for (var k = 0; k <= 4; k++)
            {
                var p = segment.PointAt(k / 4.0);
                var best = double.MaxValue;
                foreach (var other in to)
                {
                    var box = other.Bounds;
                    var dx = Math.Max(0, Math.Max(box.MinX - p.X, p.X - box.MaxX));
                    var dy = Math.Max(0, Math.Max(box.MinY - p.Y, p.Y - box.MaxY));
                    if ((dx * dx) + (dy * dy) >= best * best)
                    {
                        continue;
                    }

                    best = Math.Min(best, other.ClosestPoint(p).DistanceTo(p));
                }

                worst = Math.Max(worst, best);
            }
        }

        return worst;
    }

    private static string Sha(string path) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));

    private static string Inv(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}
