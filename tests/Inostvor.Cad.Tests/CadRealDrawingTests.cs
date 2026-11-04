using System.Diagnostics;
using System.Security.Cryptography;
using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.Cad.Tests;

/// <summary>
/// Stvarni crteži iz tests/TestData (izrez 1, slabost 1). Mjeri trajanje čitanja i pisanja i ispisuje ga u izlaz testa
/// (pokretanje s <c>--logger "console;verbosity=detailed"</c>). Nema pragova trajanja: nalaz se bilježi, ne gate-a.
/// </summary>
public sealed class CadRealDrawingTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-r-" + Guid.NewGuid().ToString("N"));

    public CadRealDrawingTests(ITestOutputHelper output)
    {
        _out = output;
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        Directory.Delete(_dir, recursive: true);
    }

    private static string TestData(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Inostvor.sln")))
            {
                return Path.Combine(dir.FullName, "tests", "TestData", Path.Combine(parts));
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Korijen repozitorija (Inostvor.sln) nije pronađen iznad " + AppContext.BaseDirectory);
    }

    [Fact]
    public void Lubanja_14Regiona_Evidentirani_IzvorNetaknut_IzvozTrazi_Potvrdu()
    {
        var path = TestData("ByVendor", "LUBANJA_sub_200x190.dxf");
        var before = SHA256.HashData(File.ReadAllBytes(path));

        var sw = Stopwatch.StartNew();
        var r = CadDxfReader.Read(path);
        var readMs = sw.ElapsedMilliseconds;
        r.Success.ShouldBeTrue(r.Error);
        var doc = r.Document!;

        var summary = doc.UnsupportedSummary();
        _out.WriteLine($"LUBANJA čitanje {readMs} ms; entiteta {doc.Entities.Count}; nepodržano: " +
                       string.Join(", ", summary.Select(s => $"{s.TypeName}×{s.Count}")) +
                       $"; upozorenja: {doc.Warnings.Count}");
        foreach (var w in doc.Warnings)
        {
            _out.WriteLine("  upozorenje: " + w);
        }

        summary.ShouldContain(new UnsupportedTypeCount("REGION", 14)); // spike R-4: 14 -> 0 kroz netDxf
        doc.Entities.Count.ShouldBeGreaterThan(0);

        var dest = Path.Combine(_dir, "lubanja_izvoz.dxf");
        CadDxfWriter.Write(doc, dest).Success.ShouldBeFalse(); // bez potvrde nema izvoza
        File.Exists(dest).ShouldBeFalse();

        sw.Restart();
        var w2 = CadDxfWriter.Write(doc, dest, acknowledgeUnsupported: true);
        _out.WriteLine($"LUBANJA pisanje {sw.ElapsedMilliseconds} ms");
        w2.Success.ShouldBeTrue(w2.Error);
        w2.Warnings.ShouldContain(x => x.Contains("REGION × 14", StringComparison.Ordinal));

        var back = CadDxfReader.Read(dest).Document!;
        back.Entities.Count.ShouldBe(doc.Entities.Count);
        back.UnsupportedSummary().ShouldNotContain(s => s.TypeName == "REGION"); // izvoz ih stvarno nema
        SHA256.HashData(File.ReadAllBytes(path)).ShouldBe(before);

        CadDxfWriter.Write(doc, path, acknowledgeUnsupported: true).Success.ShouldBeFalse(); // izvor se ne prepisuje
        SHA256.HashData(File.ReadAllBytes(path)).ShouldBe(before);
    }

    [Theory]
    [InlineData("LargeFiles", "grid_2000_circles.dxf")]
    [InlineData("ByVendor", "grunf_boljenesto_700x850.dxf")]
    public void Mjerenje_CitanjeIPisanje_BezPragova(string category, string file)
    {
        var path = TestData(category, file);
        var size = new FileInfo(path).Length;

        var sw = Stopwatch.StartNew();
        var r = CadDxfReader.Read(path);
        var readMs = sw.ElapsedMilliseconds;
        r.Success.ShouldBeTrue(r.Error);
        var doc = r.Document!;

        sw.Restart();
        var dest = Path.Combine(_dir, "izvoz.dxf");
        var w = CadDxfWriter.Write(doc, dest, acknowledgeUnsupported: true);
        var writeMs = sw.ElapsedMilliseconds;
        if (doc.Entities.OfType<CadSpline>().Any(s => !CadSplineFit.IsWritable(s)))
        {
            // Izrez 6a: crtez sa SPLINE-om se ne izvozi (izricito odbijanje, ne tihi izostavljaj/pretvorba).
            w.Success.ShouldBeFalse();
            w.Error.ShouldNotBeNull().ShouldContain("SPLINE");
            File.Exists(dest).ShouldBeFalse();
            _out.WriteLine($"{file}: {size} B; čitanje {readMs} ms; SPLINE × {doc.Entities.OfType<CadSpline>().Count()}; izvoz izričito odbijen: {w.Error}");
            return;
        }

        w.Success.ShouldBeTrue(w.Error);

        _out.WriteLine($"{file}: {size} B; čitanje {readMs} ms; pisanje {writeMs} ms; entiteta {doc.Entities.Count}; " +
                       $"nepodržano {doc.Unsupported.Count} ({string.Join(", ", doc.UnsupportedSummary().Select(s => $"{s.TypeName}×{s.Count}"))}); " +
                       $"upozorenja {doc.Warnings.Count}");
        foreach (var x in doc.Warnings)
        {
            _out.WriteLine("  upozorenje: " + x);
        }

        doc.Entities.Count.ShouldBeGreaterThan(0);
        CadDxfReader.Read(dest).Document!.Entities.Count.ShouldBe(doc.Entities.Count);
    }
}
