using System.Globalization;
using System.Text;
using System.Text.Json;
using ACadSharp;
using ACadSharp.Entities;
using Inostvor.Core.Model.Import;
using Inostvor.Import.Common;

using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.Import.AcadSharp.Tests;

/// <summary>
/// R3-C nad STVARNIM DWG-ovima kroz produkcijski adapter (plan §13.5): T-C3 (S1/S2/S3 prema neovisnim referencama),
/// T-C4 (sirovi nizovi = <c>periodic-dwg-raw.json</c>, bajt-jednako), T-C5 (samo fit točke), T-C6 (oštećene kopije),
/// T-C7 (izvornici se ne mijenjaju), R3-D11 (verzije) i R3-D12 (notifikacija Error → Fail bez djelomičnog rezultata).
/// Reference se SAMO čitaju; razlika = STOP, nikad prepisivanje.
/// </summary>
public sealed class R3cDwgFileTests
{
    private const double PointTolerance = 1e-9;        // · dijagonala (kao P-B B1–B4)
    private const double TangentAngleTolerance = 1e-7; // rad (kao P-B B4)
    private const double WeightEffect = 1e-3;          // · dijagonala (kao P-B B5)

    private readonly ITestOutputHelper _output;

    public R3cDwgFileTests(ITestOutputHelper output) => _output = output;

    public static TheoryData<string> Periodic => new() { "S1_Closed", "S2_rational", "S3_periodic_deg2" };

    // ------------------------------------------------------------------ T-C4

    [Theory]
    [MemberData(nameof(Periodic))]
    public void TC4_SiroviNizoviIzDwga_JednakiFiksturi(string name)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(TestFiles.ReferencesR3("periodic-dwg-raw.json")));
        var s = json.RootElement.GetProperty("samples").GetProperty(name);
        var path = TestFiles.Dopuna(s.GetProperty("dwg").GetString()!);
        TestFiles.Sha256(path).ShouldBe(s.GetProperty("dwgSha256").GetString());

        var (doc, errors) = TestFiles.ReadOnly(path, AcadSharpImporter.Read);
        errors.ShouldBeEmpty();
        doc.Header.Version.ToString().ShouldBe(s.GetProperty("acadVersion").GetString());

        var handle = s.GetProperty("handle").GetString()!;
        var knots = Doubles(s.GetProperty("knots"));
        var points = s.GetProperty("controlPoints").EnumerateArray().Select(p => Doubles(p)).ToArray();
        var weights = Doubles(s.GetProperty("weights"));

        // ACadSharp sam (bez adaptera) — zaštita od tihe promjene paketa.
        var raw = doc.Entities.OfType<Spline>().Single(x => x.Handle.ToString("X", CultureInfo.InvariantCulture) == handle);
        raw.Flags.ToString().ShouldBe(s.GetProperty("flags").GetString());
        raw.Degree.ShouldBe(s.GetProperty("degree").GetInt32());
        raw.Knots.ToArray().ShouldBe(knots);
        raw.ControlPoints.Select(p => new[] { p.X, p.Y, p.Z }).SelectMany(p => p).ToArray().ShouldBe(points.SelectMany(p => p).ToArray());
        raw.Weights.ToArray().ShouldBe(weights);

        // Adapter kopira bez obrade.
        var spline = AcadSharpCadReader.Read(doc).Entities.OfType<CadSpline>().Single(x => x.Handle == handle);
        spline.Form.ShouldBe(CadSplineForm.PeriodicOnePeriod);
        spline.Closure.ShouldBe(CadClosure.Closed);
        spline.ClosureSource.ShouldBe(CadClosureSource.SourceFlag);
        spline.Degree.ShouldBe(raw.Degree);
        spline.Knots.ToArray().ShouldBe(knots);
        spline.ControlPoints.SelectMany(p => new[] { p.X, p.Y, p.Z }).ToArray().ShouldBe(points.SelectMany(p => p).ToArray());
        spline.Weights.ToArray().ShouldBe(weights);
    }

    // ------------------------------------------------------------------ T-C3

    [Theory]
    [MemberData(nameof(Periodic))]
    public void TC3_StvarniDwgPut_VrhoviSavTangenteTezinePremaNeovisnojReferenci(string name)
    {
        var r = Reference.Load(name);
        var path = TestFiles.Dopuna(name + ".dwg");
        var scale = r.Insunits switch
        {
            4 => 1.0,
            1 => 25.4,
            _ => throw new InvalidOperationException("Neočekivane jedinice uzorka: " + r.Insunits.ToString(CultureInfo.InvariantCulture)),
        };

        // (a) Cijeli uvoz: jedna zatvorena kontura, vrhovi na krivulji (DXF sirovi podaci, sidreni P-B B2).
        var result = TestFiles.ReadOnly(path, p => new AcadSharpImporter().Import(p));
        result.Success.ShouldBeTrue(result.Error);
        result.Warnings.ShouldAllBe(w => w.Code == ImportWarningCodes.SplineTessellated);
        var entity = result.Entities.ShouldHaveSingleItem();
        entity.SourceType.ShouldBe("SPLINE");
        NurbsCurve.TryCreate(r.RawDegree, r.RawKnots, r.RawPoints, r.RawWeights, out var standard, out var problem).ShouldBeTrue(problem);
        // B1 (§16.20, namjerna promjena B): vrhovi su u parametrima pravila po rasponima, izračunatim nad podacima koje
        // pretvorba stvarno koristi (DWG periodični zapis, mjerilo jedinica); evaluiraju se na DXF krivulji (ista
        // parametrizacija). Broj tetiva DXF i DWG zapisa smije se razlikovati (racionalni S2: druga kontrolna mreža).
        var (dwgDoc, _) = TestFiles.ReadOnly(path, AcadSharpImporter.Read);
        var dwgSpline = AcadSharpCadReader.Read(dwgDoc).Entities.OfType<CadSpline>().Single();
        NurbsCurve.TryCreatePeriodic(dwgSpline.Degree, dwgSpline.Knots, dwgSpline.ControlPoints, dwgSpline.Weights, out var dwgCurve, out problem)
            .ShouldBeTrue(problem);
        var parameters = CadConversion.SplineParameters(dwgCurve!, isClosed: true, scale);
        var segs = entity.Segments;
        segs.Count.ShouldBe(parameters.Count);
        // ACadSharp.Entities također ima tip Tolerance (CS0104) — puno ime.
        segs[^1].EndPoint.DistanceTo(segs[0].StartPoint).ShouldBeLessThanOrEqualTo(Inostvor.Kernel.Tolerance.Geometric);
        var worstVertex = 0.0;
        for (var j = 0; j < segs.Count; j++)
        {
            var c = standard!.Evaluate(parameters[j]);
            worstVertex = Math.Max(worstVertex, Math.Sqrt(Sq(segs[j].StartPoint.X - (c.X * scale)) + Sq(segs[j].StartPoint.Y - (c.Y * scale))));
        }

        // (b) Krivulja iz podataka koje je adapter predao (stvarni DWG put) prema neovisnim točkama, šav i tangente.
        var (doc, _) = TestFiles.ReadOnly(path, AcadSharpImporter.Read);
        var spline = AcadSharpCadReader.Read(doc).Entities.OfType<CadSpline>().Single();
        NurbsCurve.TryCreatePeriodic(spline.Degree, spline.Knots, spline.ControlPoints, spline.Weights, out var curve, out problem).ShouldBeTrue(problem);
        var worstRef = r.Points.Max(p => Distance(curve!.Evaluate(p.U), p.Point));
        var seam = Distance(curve!.Evaluate(curve.Start), curve.Evaluate(curve.End));
        var h = 1e-6 * (curve.End - curve.Start);
        var t0 = Sub(Scale(curve.Evaluate(curve.Start), -3), Sub(curve.Evaluate(curve.Start + (2 * h)), Scale(curve.Evaluate(curve.Start + h), 4)));
        var t1 = Sub(Sub(Scale(curve.Evaluate(curve.End), 3), Scale(curve.Evaluate(curve.End - h), 4)), Scale(curve.Evaluate(curve.End - (2 * h)), -1));
        var a0 = Angle(t0, r.StartTangent);
        var a1 = Angle(t1, r.EndTangent);

        _output.WriteLine(Inv($"{name}: segmenata {segs.Count}; vrh–krivulja {worstVertex:0.###E+0}; krivulja–referenca {worstRef:0.###E+0}; šav {seam:0.###E+0}; tangente {a0:0.###E+0} / {a1:0.###E+0} rad"));
        worstVertex.ShouldBeLessThanOrEqualTo(PointTolerance * r.Diagonal * scale);
        worstRef.ShouldBeLessThanOrEqualTo(PointTolerance * r.Diagonal);
        seam.ShouldBeLessThanOrEqualTo(PointTolerance * r.Diagonal);
        a0.ShouldBeLessThanOrEqualTo(TangentAngleTolerance);
        a1.ShouldBeLessThanOrEqualTo(TangentAngleTolerance);

        // (c) S2: težine iz stvarnog DWG puta sudjeluju (bez njih krivulja odstupa — P-B B5 b).
        if (name == "S2_rational")
        {
            spline.Weights.Count.ShouldBe(spline.ControlPoints.Count);
            spline.Weights.ShouldContain(w => w != 1.0);
            NurbsCurve.TryCreatePeriodic(spline.Degree, spline.Knots, spline.ControlPoints, [], out var unweighted, out _).ShouldBeTrue();
            r.Points.Max(p => Distance(unweighted!.Evaluate(p.U), p.Point)).ShouldBeGreaterThan(WeightEffect * r.Diagonal);
        }
    }

    // ------------------------------------------------------------------ T-C5 (stvarni uzorak)

    [Fact]
    public void TC5_SamoFitTocke_StvarniDwg_NepodrzanSRazlogom()
    {
        var result = TestFiles.ReadOnly(TestFiles.Dopuna("S1_Coincident_open.dwg"), p => new AcadSharpImporter().Import(p));
        result.Success.ShouldBeTrue(result.Error);
        result.Entities.ShouldBeEmpty();
        result.Warnings.ShouldHaveSingleItem().Message.ShouldBe("Entitet tipa 'Spline' nije podržan (SPLINE samo s fit točkama) i preskočen je.");
        result.Warnings[0].Code.ShouldBe(ImportWarningCodes.UnsupportedEntity);
    }

    // ------------------------------------------------------------------ R3-D11 / T-C7

    [Fact]
    public void D11_PodrzaneVerzije_TocnoAC1014DoAC1032()
        => AcadSharpImporter.SupportedVersions.Order().ToArray().ShouldBe(ExpectedVersions);

    private static readonly ACadVersion[] ExpectedVersions =
        [ACadVersion.AC1014, ACadVersion.AC1015, ACadVersion.AC1018, ACadVersion.AC1021, ACadVersion.AC1024, ACadVersion.AC1027, ACadVersion.AC1032];

    /// <summary>
    /// Svi DWG-ovi u gitu (sve verzije AC1014–AC1032) uvoze se bez greške čitača; izvornici nepromijenjeni (T-C7).
    /// Geometrija prema DXF paru: T-C2 u integracijskim testovima.
    /// </summary>
    [Fact]
    public void D11_SviDwgUGitu_UvozBezGreske_IzvorniciNepromijenjeni()
    {
        var root = Path.Combine(TestFiles.RepoRoot, "tests", "TestData", "ByVendor");
        var files = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(f => string.Equals(Path.GetExtension(f), ".dwg", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
            .ToList();
        files.Count.ShouldBe(52); // R3-D15: +9 (ellipse_rot37_wrap, ellipse_in_block, ellipse_ratio1) i +3 (polyline3D) × DWG 2000/2013/2018

        var failed = new List<string>();
        foreach (var file in files)
        {
            var result = TestFiles.ReadOnly(file, p => new AcadSharpImporter().Import(p));
            _output.WriteLine(Inv($"{Path.GetFileName(file)}: {(result.Success ? "OK" : "FAIL " + result.Error)}; entiteta {result.Entities.Count}; upozorenja {result.Warnings.Count}"));
            if (!result.Success)
            {
                failed.Add(Path.GetFileName(file) + ": " + result.Error);
            }
        }

        failed.ShouldBeEmpty();
    }

    public static TheoryData<string> OldVersions => new() { "AC1012", "AC1009", "AC1006", "AC9999" };

    /// <summary>R3-D11: verzija izvan opsega (zaglavlje prepisano u KOPIJI) → Fail bez entiteta; ništa se ne pretpostavlja.</summary>
    [Theory]
    [MemberData(nameof(OldVersions))]
    public void D11_VerzijaIzvanOpsega_FailBezEntiteta(string version)
    {
        var bytes = File.ReadAllBytes(TestFiles.Dopuna("insert_scale2_rot90.dwg"));
        Encoding.ASCII.GetBytes(version).CopyTo(bytes, 0);
        var result = WithCopy(bytes, p => new AcadSharpImporter().Import(p));
        _output.WriteLine(version + ": " + result.Error);
        result.Success.ShouldBeFalse();
        result.Entities.ShouldBeEmpty();
        result.Error.ShouldNotBeNullOrWhiteSpace();
    }

    // ------------------------------------------------------------------ R3-D12

    /// <summary>
    /// R3-D12: kopija s 64 invertirana bajta u sredini (R3-A: ACadSharp javlja 1 notifikaciju Error i VRAĆA dokument s
    /// entitetima). Test dokazuje oboje: djelomičan rezultat postoji na razini ACadSharpa, a uvoz ga ODBIJA.
    /// </summary>
    [Fact]
    public void D12_NotifikacijaError_DjelomicanRezultatNijeUspjeh()
    {
        var bytes = Flip64(File.ReadAllBytes(TestFiles.Dopuna("LUBANJA_sub_200x190_no_regions.dwg")));

        var (doc, errors) = WithCopy(bytes, AcadSharpImporter.Read);
        _output.WriteLine(Inv($"ACadSharp: entiteta {doc.Entities.Count}, Error {errors.Count}: {string.Join(" | ", errors)}"));
        errors.ShouldNotBeEmpty();
        doc.Entities.ShouldNotBeEmpty();

        var result = WithCopy(bytes, p => new AcadSharpImporter().Import(p));
        _output.WriteLine("Uvoz: " + result.Error);
        result.Success.ShouldBeFalse();
        result.Entities.ShouldBeEmpty();
        result.Warnings.ShouldBeEmpty();
        result.Error!.ShouldContain("grešaka čitača");
    }

    // ------------------------------------------------------------------ T-C6

    public static TheoryData<string, string> Corrupted
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var file in new[] { "LUBANJA_sub_200x190_no_regions.dwg", "N2_mjesovito_2018.dwg", "S1_Closed.dwg", "insert_mirrored.dwg", "units_inches_line4in_2018.dwg" })
            {
                foreach (var variant in new[] { "odrezan-pola", "odrezan-256B", "ostecen-64B-sredina" })
                {
                    data.Add(file, variant);
                }
            }

            return data;
        }
    }

    /// <summary>
    /// T-C6: oštećena KOPIJA → <c>Fail</c> bez entiteta, ili uspjeh s ISTIM brojem entiteta kao izvornik (tiho oštećenje
    /// se bilježi u izlazu testa, §9.6). Uspjeh s drukčijim brojem entiteta = djelomičan rezultat = pad.
    /// </summary>
    [Theory]
    [MemberData(nameof(Corrupted))]
    public void TC6_OstecenaKopija_FailIliPotpunRezultat(string file, string variant)
    {
        var path = TestFiles.Dopuna(file);
        var original = TestFiles.ReadOnly(path, p => new AcadSharpImporter().Import(p));
        original.Success.ShouldBeTrue(original.Error);

        var bytes = File.ReadAllBytes(path);
        var damaged = variant switch
        {
            "odrezan-pola" => bytes[..(bytes.Length / 2)],
            "odrezan-256B" => bytes[..Math.Min(256, bytes.Length)],
            _ => Flip64(bytes),
        };

        var result = WithCopy(damaged, p => new AcadSharpImporter().Import(p));
        if (!result.Success)
        {
            _output.WriteLine(file + " " + variant + ": Fail — " + result.Error);
            result.Entities.ShouldBeEmpty();
            return;
        }

        var identical = Signature(result) == Signature(original);
        _output.WriteLine(Inv($"{file} {variant}: USPJEH, entiteta {result.Entities.Count} (izvornik {original.Entities.Count}); geometrija {(identical ? "identična" : "RAZLIČITA — tiho oštećenje")}"));
        result.Entities.Count.ShouldBe(original.Entities.Count);
    }

    // ------------------------------------------------------------------ pomoćno

    private static byte[] Flip64(byte[] source)
    {
        var flipped = (byte[])source.Clone();
        for (var i = source.Length / 2; i < Math.Min(source.Length, (source.Length / 2) + 64); i++)
        {
            flipped[i] ^= 0xFF;
        }

        return flipped;
    }

    /// <summary>Radnja nad privremenom KOPIJOM (izvornik se nikad ne dira); privremena mapa se briše.</summary>
    private static T WithCopy<T>(byte[] data, Func<string, T> action)
    {
        var dir = Path.Combine(Path.GetTempPath(), "inostvor-r3c-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var copy = Path.Combine(dir, "kopija.dwg");
            File.WriteAllBytes(copy, data);
            return action(copy);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static string Signature(ImportResult r)
        => string.Join("|", r.Entities.Select(e => e.SourceType + ":" + string.Join(";", e.Segments.Select(s => string.Create(
            CultureInfo.InvariantCulture, $"{s.StartPoint.X:R},{s.StartPoint.Y:R}>{s.EndPoint.X:R},{s.EndPoint.Y:R}")))));

    private static double[] Doubles(JsonElement e) => e.EnumerateArray().Select(x => x.GetDouble()).ToArray();

    private static double Sq(double v) => v * v;

    private static double Distance(CadPoint3 a, CadPoint3 b) => Math.Sqrt(Sq(a.X - b.X) + Sq(a.Y - b.Y) + Sq(a.Z - b.Z));

    private static CadPoint3 Scale(CadPoint3 a, double f) => new(a.X * f, a.Y * f, a.Z * f);

    private static CadPoint3 Sub(CadPoint3 a, CadPoint3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    private static double Angle(CadPoint3 a, double[] b)
    {
        var la = Math.Sqrt(Sq(a.X) + Sq(a.Y) + Sq(a.Z));
        var lb = Math.Sqrt(Sq(b[0]) + Sq(b[1]) + Sq(b[2]));
        var cross = Math.Sqrt(Sq((a.Y * b[2]) - (a.Z * b[1])) + Sq((a.Z * b[0]) - (a.X * b[2])) + Sq((a.X * b[1]) - (a.Y * b[0])));
        var dot = (a.X * b[0]) + (a.Y * b[1]) + (a.Z * b[2]);
        return Math.Atan2(cross / (la * lb), dot / (la * lb));
    }

    private static string Inv(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Neovisna referenca iz <c>periodic-refs.json</c> (ezdxf nad sirovim DXF-om; P-B0).</summary>
    private sealed record Reference(
        int Insunits, double Diagonal, IReadOnlyList<(double U, CadPoint3 Point)> Points, double[] StartTangent, double[] EndTangent,
        int RawDegree, double[] RawKnots, CadPoint3[] RawPoints, double[] RawWeights)
    {
        public static Reference Load(string name)
        {
            using var json = JsonDocument.Parse(File.ReadAllText(TestFiles.ReferencesR3("periodic-refs.json")));
            var s = json.RootElement.GetProperty("samples").GetProperty(name);
            var us = Doubles(s.GetProperty("u"));
            var pts = s.GetProperty("points").EnumerateArray().Select(Point).ToArray();
            var points = us.Select((u, i) => (u, pts[i]))
                .Concat(s.GetProperty("knotPoints").EnumerateArray().Select(k => (k.GetProperty("u").GetDouble(), Point(k.GetProperty("point")))))
                .ToList();
            var raw = s.GetProperty("raw");
            return new Reference(
                s.GetProperty("insunits").GetInt32(),
                s.GetProperty("bbox").GetProperty("diagonal").GetDouble(),
                points,
                Doubles(s.GetProperty("start").GetProperty("unitTangent")),
                Doubles(s.GetProperty("end").GetProperty("unitTangent")),
                raw.GetProperty("degree").GetInt32(),
                Doubles(raw.GetProperty("knots")),
                raw.GetProperty("controlPoints").EnumerateArray().Select(Point).ToArray(),
                Doubles(raw.GetProperty("weights")));
        }

        private static CadPoint3 Point(JsonElement e)
        {
            var v = Doubles(e);
            return new CadPoint3(v[0], v[1], v.Length > 2 ? v[2] : 0);
        }
    }
}
