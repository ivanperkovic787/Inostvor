using System.Collections.ObjectModel;
using System.Security.Cryptography;
using Inostvor.Cad.Dxf;
using netDxf;
using netDxf.Entities;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Učvršćivanje izreza 1: nepromjenjivost modela, sigurnost privremene datoteke, odbacivanje nemodeliranih slučajeva.</summary>
public sealed class CadHardeningTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-h-" + Guid.NewGuid().ToString("N"));

    public CadHardeningTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        Directory.Delete(_dir, recursive: true);
    }

    private string P(string name) => Path.Combine(_dir, name);

    private sealed record FakeEntity(int Id, string Layer) : CadEntity(Id, Layer)
    {
        public override string TypeName => "FAKE";

        public override CadBounds Bounds => new(0, 0, 0, 0);

        public override double DistanceTo(CadPoint point) => double.PositiveInfinity;
    }

    // ---- nepromjenjivost ----

    [Fact]
    public void Polilinija_KopiraVrhove_IzmjenaIzvorneListeNeMijenjaEntitet()
    {
        var source = new List<CadVertex> { new(0, 0, 0), new(10, 0, 0) };
        var p = new CadPolyline(1, "0", source, false);
        source.Add(new CadVertex(99, 99, 0));
        source[0] = new CadVertex(-5, -5, 0);
        p.Vertices.Count.ShouldBe(2);
        p.Vertices[0].ShouldBe(new CadVertex(0, 0, 0));
        (p.Vertices is List<CadVertex>).ShouldBeFalse();
        Should.Throw<NotSupportedException>(() => ((IList<CadVertex>)p.Vertices).Add(new CadVertex(1, 1, 0)));
    }

    [Fact]
    public void With_NaPoliliniji_ZadrzavaVrhove()
    {
        var p = new CadPolyline(1, "0", [new CadVertex(0, 0, 0), new CadVertex(1, 1, 0)], true);
        var q = p with { Id = 7 };
        q.Id.ShouldBe(7);
        q.Vertices.Count.ShouldBe(2);
        q.Closed.ShouldBeTrue();
    }

    [Fact]
    public void Dokument_KolekcijeSeNeMoguPretvoritiUPromjenjive()
    {
        var doc = new CadDocument();
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 1)));
        (doc.Entities is List<CadEntity>).ShouldBeFalse();
        (doc.Layers is List<CadLayer>).ShouldBeFalse();
        (doc.Unsupported is List<UnsupportedEntity>).ShouldBeFalse();
        (doc.Warnings is List<string>).ShouldBeFalse();
        doc.Entities.ShouldBeAssignableTo<ReadOnlyCollection<CadEntity>>();
    }

    [Fact]
    public void Odabir_IdsSeNeMozePretvoritiUHashSet()
    {
        var sel = new CadSelection();
        sel.Add(3);
        (sel.Ids is HashSet<int>).ShouldBeFalse();
        sel.Ids.Count.ShouldBe(1);
    }

    // ---- privremena datoteka ----

    [Fact]
    public void Izvoz_PostojecaPrivremenaDatoteka_NijeDirnuta_INeOstajeNovaPrivremena()
    {
        var doc = new CadDocument();
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 1)));
        var dest = P("crtez.dxf");
        var stale = P(".crtez.dxf.stara.tmp");
        File.WriteAllText(stale, "tuda datoteka");
        File.WriteAllText(P("crtez.dxf.tmp"), "stari format imena");

        CadDxfWriter.Write(doc, dest).Success.ShouldBeTrue();

        File.ReadAllText(stale).ShouldBe("tuda datoteka");
        File.ReadAllText(P("crtez.dxf.tmp")).ShouldBe("stari format imena");
        Directory.GetFiles(_dir, "*.tmp").Length.ShouldBe(2); // samo dvije koje je test sam napravio
        File.Exists(dest).ShouldBeTrue();
    }

    [Fact]
    public void Izvoz_NeuspjehIspodPostojecegOdredista_ZadrzavaStariCrtezBajt_poBajt()
    {
        var dest = P("postojeci.dxf");
        var ok = new CadDocument();
        ok.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(5, 5)));
        CadDxfWriter.Write(ok, dest).Success.ShouldBeTrue();
        var before = SHA256.HashData(File.ReadAllBytes(dest));

        var bad = new CadDocument();
        bad.Add(new FakeEntity(0, "0")); // pisac ga ne zna zapisati -> izvoz pada tijekom gradnje
        var r = CadDxfWriter.Write(bad, dest);

        r.Success.ShouldBeFalse();
        r.Error.ShouldNotBeNullOrEmpty();
        SHA256.HashData(File.ReadAllBytes(dest)).ShouldBe(before);
        Directory.GetFiles(_dir).Length.ShouldBe(1); // nema ostataka privremene datoteke
        bad.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void Izvoz_ZamjenjujePostojecuDatotekuKojaNijeIzvor()
    {
        var dest = P("staro.dxf");
        File.WriteAllText(dest, "nije dxf");
        var doc = new CadDocument();
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(2, 2)));
        CadDxfWriter.Write(doc, dest).Success.ShouldBeTrue();
        CadDxfReader.Read(dest).Document!.Entities.Count.ShouldBe(1);
    }

    // ---- OCS / Z / stari POLYLINE ----

    [Fact]
    public void Citanje_NormalaNijePlusZ_ZNijeNula_EvidentiranoJeKaoNepodrzano()
    {
        var src = new DxfDocument();
        src.Entities.Add(new Line(new Vector2(0, 0), new Vector2(10, 0))); // valjan
        src.Entities.Add(new Line(new Vector3(0, 1, 0), new Vector3(10, 1, 0)) { Normal = new Vector3(0, 0, -1) });
        src.Entities.Add(new Line(new Vector3(0, 2, 5), new Vector3(10, 2, 5)));
        src.Entities.Add(new Circle(new Vector3(0, 0, 5), 3));
        src.Save(P("ocs.dxf"));

        var r = CadDxfReader.Read(P("ocs.dxf"));
        r.Success.ShouldBeTrue(r.Error);
        var doc = r.Document!;
        doc.Entities.Count.ShouldBe(1);
        doc.Warnings.ShouldBeEmpty();
        var summary = doc.UnsupportedSummary();
        summary.ShouldContain(new UnsupportedTypeCount("LINE", 2));
        summary.ShouldContain(new UnsupportedTypeCount("CIRCLE", 1));
        doc.Unsupported.ShouldContain(u => u.Reason.Contains("OCS", StringComparison.Ordinal));
        doc.Unsupported.ShouldContain(u => u.Reason.Contains('Z'));
    }

    [Theory]
    [InlineData("LINE", 0, true)]
    [InlineData("LWPOLYLINE", 0, true)]
    [InlineData("POLYLINE", 0, true)]   // stari 2D POLYLINE (netDxf ga čita kao Polyline2D; spike R-4)
    [InlineData("POLYLINE", 1, true)]   // zatvoren
    [InlineData("POLYLINE", 2, false)]  // curve-fit
    [InlineData("POLYLINE", 4, false)]  // spline-fit
    [InlineData("POLYLINE", 8, false)]  // 3D polilinija
    [InlineData("POLYLINE", 16, false)] // 3D mreža
    [InlineData("POLYLINE", 64, false)] // polyface
    [InlineData("SPLINE", 0, true)]     // izrez 6a: SPLINE je modeliran (periodicki se odbija u TryModelSpline, ne ovdje)
    [InlineData("REGION", 0, false)]
    public void IsModelledRaw_ProsudbaTipaIOznaka(string type, int flags, bool expected)
    {
        CadDxfReader.IsModelledRaw(new RawDxfEntity(type, null, "0", false, flags)).ShouldBe(expected);
    }

    [Fact]
    public void Skener_Polyline_ZastavicaIzKoda70_SamoZaPolyline()
    {
        string[] lines =
        [
            "  0", "SECTION", "  2", "ENTITIES",
            "  0", "POLYLINE", "  8", "A", " 70", "1",
            "  0", "VERTEX", "  8", "A", " 70", "32",
            "  0", "SEQEND",
            "  0", "POLYLINE", "  8", "B", " 70", "64",
            "  0", "SEQEND",
            "  0", "ENDSEC",
        ];
        var raw = DxfEntityScanner.ScanLines(lines);
        raw.Count.ShouldBe(2);
        raw[0].Flags.ShouldBe(1);   // 32 iz VERTEX-a se ne smije upisati roditelju
        raw[1].Flags.ShouldBe(64);
    }
}
