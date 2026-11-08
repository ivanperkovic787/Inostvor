using System.Security.Cryptography;
using System.Text;
using Inostvor.Cad.Dxf;
using netDxf;
using netDxf.Entities;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

public sealed class CadDxfTests : IDisposable
{
    private const double Eps = 1e-9; // netDxf pise 15 znacajnih znamenki (spike R-4)

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-" + Guid.NewGuid().ToString("N"));

    public CadDxfTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        Directory.Delete(_dir, recursive: true);
    }

    private string P(string name) => Path.Combine(_dir, name);

    private static CadDocument Synthetic()
    {
        var doc = new CadDocument();
        doc.AddLayer(new CadLayer("GEO", 3));
        doc.AddLayer(new CadLayer("SKRIVEN", 5, Visible: false));
        doc.AddLayer(new CadLayer("LOCK", 1, Locked: true));
        doc.Add(new CadLine(0, "GEO", new CadPoint(0, 0), new CadPoint(100.123456789012345, 50.987654321098765)));
        doc.Add(new CadArc(0, "GEO", new CadPoint(50.1, 25.2), 12.345678901234567, 15.5, 200.25));
        doc.Add(new CadCircle(0, "LOCK", new CadPoint(-10.5, 7.25), 3.141592653589793));
        doc.Add(new CadPolyline(0, "GEO",
            [new CadVertex(0, 0, 0), new CadVertex(40, 0, 0.41421356237309503), new CadVertex(40, 20, 0), new CadVertex(0, 20, -0.25)], true));
        doc.Add(new CadPolyline(0, "SKRIVEN", [new CadVertex(100, 100, 0.1), new CadVertex(120.5, 100.25, 0)], false));
        return doc;
    }

    [Fact]
    public void RoundTrip_ZadanoR2004_GeometrijaISlojeviUzToleranciju()
    {
        var doc = Synthetic();
        var path = P("out.dxf");
        var w = CadDxfWriter.Write(doc, path);
        w.Success.ShouldBeTrue(w.Error);
        File.ReadAllText(path).ShouldContain("AC1018"); // R2004

        var r = CadDxfReader.Read(path);
        r.Success.ShouldBeTrue(r.Error);
        var back = r.Document!;
        back.Entities.Count.ShouldBe(5);
        back.HasUnsupported.ShouldBeFalse();
        back.Warnings.ShouldBeEmpty();

        var line = back.Entities.OfType<CadLine>().Single();
        line.End.X.ShouldBe(100.123456789012345, Eps);
        line.End.Y.ShouldBe(50.987654321098765, Eps);
        var arc = back.Entities.OfType<CadArc>().Single();
        arc.Radius.ShouldBe(12.345678901234567, Eps);
        arc.StartAngle.ShouldBe(15.5, Eps);
        arc.EndAngle.ShouldBe(200.25, Eps);
        back.Entities.OfType<CadCircle>().Single().Layer.ShouldBe("LOCK");
        var closed = back.Entities.OfType<CadPolyline>().Single(p => p.Closed);
        closed.Vertices.Count.ShouldBe(4);
        closed.Vertices[1].Bulge.ShouldBe(0.41421356237309503, Eps);
        closed.Vertices[3].Bulge.ShouldBe(-0.25, Eps);

        back.FindLayer("SKRIVEN")!.Visible.ShouldBeFalse();
        back.FindLayer("LOCK")!.Locked.ShouldBeTrue();
        back.FindLayer("GEO")!.ColorIndex.ShouldBe(3);
    }

    [Theory]
    [InlineData(CadDxfVersion.R2000)]
    [InlineData(CadDxfVersion.R2007)]
    [InlineData(CadDxfVersion.R2010)]
    [InlineData(CadDxfVersion.R2013)]
    [InlineData(CadDxfVersion.R2018)]
    public void RoundTrip_SveDopustenjeVerzije(CadDxfVersion version)
    {
        var path = P("v.dxf");
        CadDxfWriter.Write(Synthetic(), path, version: version).Success.ShouldBeTrue();
        var r = CadDxfReader.Read(path);
        r.Success.ShouldBeTrue(r.Error);
        r.Document!.Entities.Count.ShouldBe(5);
        r.Document.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public void Citanje_NeMijenjaIzvornuDatoteku()
    {
        var path = P("izvor.dxf");
        CadDxfWriter.Write(Synthetic(), path).Success.ShouldBeTrue();
        var before = SHA256.HashData(File.ReadAllBytes(path));
        CadDxfReader.Read(path).Success.ShouldBeTrue();
        SHA256.HashData(File.ReadAllBytes(path)).ShouldBe(before);
    }

    [Fact]
    public void Izvoz_UIzvor_JeOdbijen_IIzvorOstajeBitovnoIsti()
    {
        var path = P("izvor.dxf");
        CadDxfWriter.Write(Synthetic(), path).Success.ShouldBeTrue();
        var before = SHA256.HashData(File.ReadAllBytes(path));

        var doc = CadDxfReader.Read(path).Document!;
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 1))); // izmjena
        var w = CadDxfWriter.Write(doc, path, acknowledgeUnsupported: true);
        w.Success.ShouldBeFalse();
        w.Error.ShouldNotBeNullOrEmpty();
        SHA256.HashData(File.ReadAllBytes(path)).ShouldBe(before);
        doc.IsDirty.ShouldBeTrue(); // izvoz nije uspio -> i dalje izmijenjeno
    }

    [Fact]
    public void Nepodrzani_Tekst_Evidentiran_IIzvozZahtijevaPotvrdu()
    {
        var src = new DxfDocument();
        src.Entities.Add(new Line(new Vector2(0, 0), new Vector2(10, 0)));
        src.Entities.Add(new Solid(new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1)));
        src.Save(P("elipsa.dxf"));

        var doc = CadDxfReader.Read(P("elipsa.dxf")).Document!;
        doc.Entities.Count.ShouldBe(1); // samo LINE (SOLID nije modeliran; TEXT jest)
        doc.Warnings.ShouldBeEmpty();
        var summary = doc.UnsupportedSummary();
        summary.Count.ShouldBe(1);
        summary[0].ShouldBe(new UnsupportedTypeCount("SOLID", 1));

        var denied = CadDxfWriter.Write(doc, P("novi.dxf"));
        denied.Success.ShouldBeFalse();
        denied.Warnings.ShouldContain(w => w.Contains("SOLID × 1", StringComparison.Ordinal));
        File.Exists(P("novi.dxf")).ShouldBeFalse();

        var ok = CadDxfWriter.Write(doc, P("novi.dxf"), acknowledgeUnsupported: true);
        ok.Success.ShouldBeTrue(ok.Error);
        ok.Warnings.Count.ShouldBe(1);
        File.Exists(P("novi.dxf")).ShouldBeTrue();
        File.Exists(P("novi.dxf.tmp")).ShouldBeFalse();
    }

    [Fact]
    public void Region_KojiNetDxfNeCita_EvidentiranJeSirovimSkeniranjem()
    {
        var src = new DxfDocument();
        src.Entities.Add(new Line(new Vector2(0, 0), new Vector2(10, 0)));
        src.Save(P("region.dxf"));

        var text = File.ReadAllText(P("region.dxf"), Encoding.Latin1);
        var eol = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var entities = text.IndexOf("2" + eol + "ENTITIES" + eol, StringComparison.Ordinal); // pocetak sekcije, ne bilo koje pojavljivanje rijeci
        entities.ShouldBeGreaterThan(0);
        var endsec = text.IndexOf("ENDSEC", entities, StringComparison.Ordinal);
        var endOfCodeLine = text.LastIndexOf('\n', endsec - 1); // kraj retka koda 0 ispred ENDSEC
        var insertAt = text.LastIndexOf('\n', endOfCodeLine - 1) + 1; // pocetak retka koda 0
        var region = string.Join(eol, "0", "REGION", "5", "7FFFE", "100", "AcDbEntity", "8", "0", "100", "AcDbModelerGeometry", "70", "1", string.Empty);
        File.WriteAllText(P("region.dxf"), text.Insert(insertAt, region), Encoding.Latin1);

        var r = CadDxfReader.Read(P("region.dxf"));
        r.Success.ShouldBeTrue(r.Error);
        r.Document!.Entities.Count.ShouldBe(1);
        r.Document.Unsupported.ShouldContain(u => u.TypeName == "REGION" && u.Handle == "7FFFE");
        r.Document.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public void Skener_PodentitetiSePrebrojavajuSRoditeljem_IPaperSpaceJeOznacen()
    {
        string[] lines =
        [
            "  0", "SECTION", "  2", "ENTITIES",
            "  0", "POLYLINE", "  5", "A1", "  8", "L1", " 70", "8",
            "  0", "VERTEX", "  8", "L1",
            "  0", "VERTEX", "  8", "L1",
            "  0", "SEQEND",
            "  0", "LINE", "  5", "A2", "  8", "L2", " 67", "1",
            "  0", "ENDSEC",
        ];
        var raw = DxfEntityScanner.ScanLines(lines);
        raw.Count.ShouldBe(2);
        raw[0].Type.ShouldBe("POLYLINE");
        raw[0].Flags.ShouldBe(8);
        raw[1].PaperSpace.ShouldBeTrue();
        raw[1].Layer.ShouldBe("L2");
    }

    [Fact]
    public void BinarniDxf_JeOdbijen_IRelativnaDatotekaKojaNePostoji_JeGreska()
    {
        File.WriteAllBytes(P("bin.dxf"), Encoding.ASCII.GetBytes("AutoCAD Binary DXF\r\n\u001a\0"));
        CadDxfReader.Read(P("bin.dxf")).Success.ShouldBeFalse();
        var missing = CadDxfReader.Read(P("nema.dxf"));
        missing.Success.ShouldBeFalse();
        missing.Error.ShouldNotBeNullOrEmpty();
    }
}
