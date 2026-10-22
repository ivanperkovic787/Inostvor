using System.Globalization;
using System.Text.Json;
using Inostvor.Core.Model.Import;
using Inostvor.Import.NetDxf;
using Inostvor.Kernel;
using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.Import.Common.Tests;

/// <summary>
/// R3 P-C (docs/design/R3-DWG-PLAN.md §12.16, §12.16b): produkcijski DXF uvoz periodičnih SPLINE-ova.
/// S1: uvezen iz IZVORNOG zapisa, vrhovi na krivulji iz sirovih podataka (koja je neovisno potvrđena: P-B B2).
/// U0–U5 (sintetski, <c>Synthetic/R3</c>): odbija se samo konkretno nejednoznačno/neispravno; valjani neperiodični
/// spline nikad nije pogođen tuđim odbijanjem i daje ISTI izlaz kao kad je sam (U0).
/// </summary>
public sealed class R3PeriodicDxfImportTests
{
    private const string Unpaired = "Periodični SPLINE bez jednoznačnog para — preskočen.";
    private const string Invalid = "Periodični SPLINE: izvorni podaci nečitljivi ili neispravni (";
    private readonly ITestOutputHelper _output;

    public R3PeriodicDxfImportTests(ITestOutputHelper output) => _output = output;

    private static string Root => Acis.AcisRegionReaderTests.RepoRoot();

    private static ImportResult ImportSynthetic(string name)
        => new NetDxfImporter().Import(Path.Combine(Root, "tests", "Inostvor.Import.Common.Tests", "Synthetic", "R3", name + ".dxf"));

    private static string Signature(ImportedEntity e)
        => string.Join(";", e.Segments.Select(s => string.Create(CultureInfo.InvariantCulture,
            $"{s.StartPoint.X:R},{s.StartPoint.Y:R}>{s.EndPoint.X:R},{s.EndPoint.Y:R}")));

    private static string OpenReference()
    {
        var u0 = ImportSynthetic("U0_open_only");
        u0.Success.ShouldBeTrue();
        u0.Warnings.ShouldNotContain(w => w.Code == ImportWarningCodes.DegenerateEntity);
        return Signature(u0.Entities.ShouldHaveSingleItem());
    }

    private void Log(string name, ImportResult r)
        => _output.WriteLine(name + ": entiteta " + r.Entities.Count.ToString(CultureInfo.InvariantCulture) + "; "
            + string.Join(" | ", r.Warnings.Select(w => w.Code + " " + w.Handle + " " + w.Message)));

    // ------------------------------------------------------------------ S1

    [Fact]
    public void S1_UvezenIzIzvornogZapisa_VrhoviNaKrivuljiSirovihPodataka()
    {
        var result = new NetDxfImporter().Import(Path.Combine(Root, "tests", "TestData", "ByVendor", "dwg dopuna", "S1_Closed.dxf"));
        Log("S1", result);
        result.Success.ShouldBeTrue();
        result.Warnings.ShouldNotContain(w => w.Code == ImportWarningCodes.DegenerateEntity);
        var entity = result.Entities.ShouldHaveSingleItem();
        entity.SourceType.ShouldBe("SPLINE");

        using var refs = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "tests", "TestData", "References", "R3", "periodic-refs.json")));
        var s = refs.RootElement.GetProperty("samples").GetProperty("S1_Closed");
        var raw = s.GetProperty("raw");
        var diagonal = s.GetProperty("bbox").GetProperty("diagonal").GetDouble();
        NurbsCurve.TryCreate(
            raw.GetProperty("degree").GetInt32(),
            raw.GetProperty("knots").EnumerateArray().Select(x => x.GetDouble()).ToArray(),
            raw.GetProperty("controlPoints").EnumerateArray().Select(p => new CadPoint3(p[0].GetDouble(), p[1].GetDouble(), p[2].GetDouble())).ToArray(),
            [],
            out var curve, out var problem).ShouldBeTrue(problem);

        // B1 (§16.20, namjerna promjena B): parametri pravila po rasponima umjesto uniformnih u_j.
        var parameters = CadConversion.SplineParameters(curve!, isClosed: true);
        var segs = entity.Segments;
        segs.Count.ShouldBe(parameters.Count);
        segs[^1].EndPoint.DistanceTo(segs[0].StartPoint).ShouldBeLessThanOrEqualTo(Tolerance.Geometric);
        var worst = 0.0;
        for (var j = 0; j < parameters.Count; j++)
        {
            var c = curve!.Evaluate(parameters[j]);
            worst = Math.Max(worst, Math.Sqrt(Math.Pow(segs[j].StartPoint.X - c.X, 2) + Math.Pow(segs[j].StartPoint.Y - c.Y, 2)));
        }

        _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"S1: segmenata {segs.Count}, vrh–krivulja {worst:0.###E+0} (prag {1e-9 * diagonal:0.###E+0})"));
        worst.ShouldBeLessThanOrEqualTo(1e-9 * diagonal);
    }

    // ------------------------------------------------------------------ U1–U5

    [Fact]
    public void U1_PeriodicniIOtvoreni_ObaUvezeni()
    {
        var reference = OpenReference();
        var r = ImportSynthetic("U1_periodic_and_open");
        Log("U1", r);
        r.Success.ShouldBeTrue();
        r.Warnings.ShouldNotContain(w => w.Code == ImportWarningCodes.DegenerateEntity);
        r.Entities.Count.ShouldBe(2);
        Signature(r.Entities.Single(e => e.Handle == "1CB")).ShouldBe(reference);
        r.Entities.ShouldContain(e => e.Handle == "1BE");
    }

    [Fact]
    public void U2_PeriodicniBezHandlea_Odbijen_DrugiSplineUvezenNepromijenjen()
    {
        var reference = OpenReference();
        var r = ImportSynthetic("U2_periodic_no_handle_and_open");
        Log("U2", r);
        r.Success.ShouldBeTrue();
        Signature(r.Entities.ShouldHaveSingleItem()).ShouldBe(reference);
        r.Warnings.Count(w => w.Code == ImportWarningCodes.DegenerateEntity && w.Message == Unpaired).ShouldBe(1);
        r.Warnings.Count(w => w.Code == ImportWarningCodes.DegenerateEntity && w.Message.StartsWith(Invalid, StringComparison.Ordinal)
            && w.Message.Contains("moguć par nepovezanog periodičnog zapisa", StringComparison.Ordinal)).ShouldBe(1);
    }

    [Fact]
    public void U3_IstiStupanjISloj_PovezaniSplineNijePogoden()
    {
        var reference = OpenReference();
        var r = ImportSynthetic("U3_periodic_no_handle_and_open_same_layer_degree");
        Log("U3", r);
        r.Success.ShouldBeTrue();
        var entity = r.Entities.ShouldHaveSingleItem();
        entity.Handle.ShouldBe("1CC");
        Signature(entity).ShouldBe(reference);
        r.Warnings.Count(w => w.Code == ImportWarningCodes.DegenerateEntity && w.Message == Unpaired).ShouldBe(1);
        // Povezani spline nije odbijen zbog nepovezanog periodičnog zapisa (standardni SPLINE_TESSELLATED je dopušten).
        r.Warnings.ShouldNotContain(w => w.Handle == "1CC" && w.Code == ImportWarningCodes.DegenerateEntity);
    }

    [Fact]
    public void U4_NeispravanPeriodicni_Odbijen_DrugiSplineUvezenNepromijenjen()
    {
        var reference = OpenReference();
        var r = ImportSynthetic("U4_periodic_not_closed_and_open");
        Log("U4", r);
        r.Success.ShouldBeTrue();
        Signature(r.Entities.ShouldHaveSingleItem()).ShouldBe(reference);
        var w = r.Warnings.Single(x => x.Code == ImportWarningCodes.DegenerateEntity);
        w.Handle.ShouldBe("1BE");
        w.Message.ShouldBe(Invalid + "periodičan bez oznake zatvoren (neprovjereno)) — preskočen.");
    }

    /// <summary>
    /// U5 (vlasnik 2026-10-16): netDxf ne učitava datoteku s dvostrukim handleom — cijela datoteka se odbija PRIJE bilo kakve
    /// geometrije. Test to DOKAZUJE na najnižoj granici (netDxf Load) i na uvozu (Success = false, nijedan entitet), a
    /// prepoznavanje dvostrukog handlea (P5) dokazuje na razini čitača iz iste datoteke. Ako netDxf ili importer ikad
    /// vrate djelomičan rezultat, test pada.
    /// </summary>
    [Fact]
    public void U5_DvostrukiHandle_CijelaDatotekaOdbijenaBezGeometrije_CitacPrepoznajeDuplikat()
    {
        var path = Path.Combine(Root, "tests", "Inostvor.Import.Common.Tests", "Synthetic", "R3", "U5_duplicate_handle_and_open.dxf");

        // Najniža granica: netDxf ne daje dokument (iznimka ili null).
        global::netDxf.DxfDocument? doc = null;
        var ex = Record.Exception(() => doc = global::netDxf.DxfDocument.Load(path));
        _output.WriteLine("U5 netDxf: " + (ex is null ? (doc is null ? "null" : "UČITAN") : ex.GetType().Name + ": " + ex.Message));
        (ex is not null || doc is null).ShouldBeTrue("netDxf mora odbiti cijelu datoteku");

        // Uvoz: kontrolirani neuspjeh, bez ijednog entiteta i bez upozorenja o geometriji.
        var r = ImportSynthetic("U5_duplicate_handle_and_open");
        Log("U5", r);
        r.Success.ShouldBeFalse();
        r.Entities.ShouldBeEmpty();
        r.Error.ShouldNotBeNullOrWhiteSpace();

        // Čitač: dvostruki handle prepoznat (P5), obje kopije periodične — ni jedna se ne može jednoznačno povezati.
        var index = DxfPeriodicSplineReader.Read(path);
        index.IsAvailable.ShouldBeTrue();
        var copies = index.ByHandle["1BE"];
        copies.Count.ShouldBe(2);
        copies.ShouldAllBe(c => c.Periodic);
    }
}
