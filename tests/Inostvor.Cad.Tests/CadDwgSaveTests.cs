using System.Text;
using ACadSharp.Entities;
using ACadSharp.IO;
using Inostvor.Cad.Dwg;
using Shouldly;
using Xunit;
using Acs = ACadSharp;

namespace Inostvor.Cad.Tests;

/// <summary>
/// DWG Save As v1 (AC1018): AUTOMATSKI se dokazuje samo samosuglasnost (ACadSharp piše i čita). Vjernost prema AutoCAD-u 2021
/// provjerava se RUČNO (vidi izvještaj); ovi testovi ne tvrde ništa o AutoCAD-u.
/// </summary>
public sealed class CadDwgSaveTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-dwg-" + Guid.NewGuid().ToString("N"));
    private readonly DwgCadDocumentSaver _saver = new();

    public CadDwgSaveTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string P(string name) => Path.Combine(_dir, name);

    private static CadDocument Rich()
    {
        var doc = new CadDocument();
        doc.SetSourceUnits(CadDrawingUnits.Millimeters);
        doc.AddLayer(new CadLayer("GEO", 3, LineweightHundredths: 50));
        doc.AddLayer(new CadLayer("OSNA", 1, Linetype: "Center"));
        doc.AddLayer(new CadLayer("SKRIVEN", 5, Visible: false));
        doc.AddLayer(new CadLayer("LOCK", 2, Locked: true, Frozen: true, Plot: false));
        doc.Add(new CadLine(0, "GEO", new CadPoint(0, 0), new CadPoint(100.123456789, 50.987654321)) { Color = 6, Lineweight = 70, LinetypeScale = 2.5 });
        doc.Add(new CadArc(0, "GEO", new CadPoint(50.1, 25.2), 12.345678901, 15.5, 200.25));
        doc.Add(new CadArc(0, "GEO", new CadPoint(-5, 5), 8, 300, 40));
        doc.Add(new CadCircle(0, "LOCK", new CadPoint(-10.5, 7.25), 3.141592653));
        doc.Add(new CadPointMark(0, "GEO", new CadPoint(3, 4)));
        doc.Add(new CadPolyline(
            0, "GEO", [new CadVertex(0, 0, 0, 1, 2), new CadVertex(40, 0, 0.41421356237, 2, 3), new CadVertex(40, 20, 0, 3, 0.5), new CadVertex(0, 20, -0.25, 0.5, 1)], true));
        doc.Add(new CadPolyline(0, "SKRIVEN", [new CadVertex(100, 100, 0.1), new CadVertex(120.5, 100.25, 0)], false));
        var rot = 37.0 * Math.PI / 180.0;
        doc.Add(new CadEllipse(0, "GEO", new CadPoint(10, 5), new CadPoint(40 * Math.Cos(rot), 40 * Math.Sin(rot)), 0.5, 0, 2 * Math.PI));
        doc.Add(new CadEllipse(0, "GEO", new CadPoint(-40, 12), new CadPoint(25, 0), 0.6, 20 * Math.PI / 180.0, 250 * Math.PI / 180.0));
        doc.Add(new CadEllipse(0, "GEO", new CadPoint(60, -30), new CadPoint(0, 18), 0.5, 5.5, 7.5));
        var cp = new[] { new CadPoint(0, 0), new CadPoint(10, 20), new CadPoint(20, -10), new CadPoint(30, 0) };
        doc.Add(new CadSpline(0, "GEO", 3, [0, 0, 0, 0, 1, 1, 1, 1], cp, null, false, cp, 0.01));
        doc.Add(new CadLine(0, "OSNA", new CadPoint(0, 0), new CadPoint(200, 0)));
        doc.Add(new CadLine(0, "GEO", new CadPoint(0, 5), new CadPoint(200, 5)) { Linetype = "Hidden" });
        return doc;
    }

    private static Acs.CadDocument Read(string path) => DwgReader.Read(path, null);

    private CadSaveResult Export(CadDocument doc, string name, bool ack = false)
        => _saver.Save(doc, P(name), new CadSaveRequest(CadSaveMode.ExportCopy, ack));

    [Fact]
    public void Zapis_JeAc1018_IProcitaSeNaziv()
    {
        var r = Export(Rich(), "a.dwg");

        r.Success.ShouldBeTrue(r.Error);
        Encoding.ASCII.GetString(File.ReadAllBytes(P("a.dwg")), 0, 6).ShouldBe("AC1018");
        r.Sha256.ShouldNotBeNull();
    }

    [Fact]
    public void RoundTrip_SviTipovi_PotpisiSePodudaraju()
    {
        var doc = Rich();
        Export(doc, "b.dwg").Success.ShouldBeTrue();

        var back = Read(P("b.dwg"));

        DwgSignature.Actual(back).ShouldBe(DwgSignature.Expected(doc));
        DwgSignature.CompareTables(doc, back).ShouldBeEmpty();
        back.Entities.Count.ShouldBe(doc.Entities.Count);
    }

    [Fact]
    public void CenterIHidden_SuStvarneDefinicije_NeDegradiraju()
    {
        var doc = Rich();
        Export(doc, "lt.dwg").Success.ShouldBeTrue();
        var back = Read(P("lt.dwg"));

        var center = back.LineTypes["CENTER"];
        center.Segments.Select(s => s.Length).ShouldBe([32.0, -6.0, 6.0, -6.0]);
        var hidden = back.LineTypes["HIDDEN"];
        hidden.Segments.Select(s => s.Length).ShouldBe([9.0, -4.0]);

        back.Layers["OSNA"].LineType.Name.ShouldBe("CENTER");
        back.Entities.OfType<Line>().Single(l => l.EndPoint.Y == 5).LineType.Name.ShouldBe("HIDDEN");
    }

    [Fact]
    public void LukIElipsa_Kutovi_UIzvornimVrijednostima()
    {
        var doc = Rich();
        Export(doc, "ang.dwg").Success.ShouldBeTrue();
        var back = Read(P("ang.dwg"));

        var arc = back.Entities.OfType<Arc>().Single(a => Math.Abs(a.Radius - 8) < 1e-9);
        arc.StartAngle.ShouldBe(300 * Math.PI / 180.0, 1e-9);
        arc.EndAngle.ShouldBe(40 * Math.PI / 180.0, 1e-9);

        var ell = back.Entities.OfType<Ellipse>().Single(e => Math.Abs(e.Center.Y + 30) < 1e-9);
        ell.StartParameter.ShouldBe(5.5, 1e-9);
        ell.EndParameter.ShouldBe(7.5, 1e-9);
        ell.RadiusRatio.ShouldBe(0.5, 1e-9);
    }

    [Fact]
    public void ZatvorenaPolilinija_BulgeIPromjenjiveSirine()
    {
        var doc = Rich();
        Export(doc, "pl.dwg").Success.ShouldBeTrue();
        var back = Read(P("pl.dwg"));

        var pl = back.Entities.OfType<LwPolyline>().Single(p => p.Vertices.Count == 4);
        pl.IsClosed.ShouldBeTrue();
        pl.Vertices[1].Bulge.ShouldBe(0.41421356237, 1e-9);
        pl.Vertices[3].Bulge.ShouldBe(-0.25, 1e-9);
        pl.Vertices.Select(v => (v.StartWidth, v.EndWidth)).ShouldBe([(1.0, 2.0), (2.0, 3.0), (3.0, 0.5), (0.5, 1.0)]);
    }

    [Fact]
    public void Jedinice_SlojeviISvojstva_Prenose()
    {
        var doc = Rich();
        Export(doc, "u.dwg").Success.ShouldBeTrue();
        var back = Read(P("u.dwg"));

        back.Header.InsUnits.ShouldBe(Acs.Types.Units.UnitsType.Millimeters);
        back.Layers["SKRIVEN"].IsOn.ShouldBeFalse();
        back.Layers["LOCK"].Flags.HasFlag(Acs.Tables.LayerFlags.Locked).ShouldBeTrue();
        back.Layers["LOCK"].Flags.HasFlag(Acs.Tables.LayerFlags.Frozen).ShouldBeTrue();
        back.Layers["LOCK"].PlotFlag.ShouldBeFalse();
        var line = back.Entities.OfType<Line>().Single(l => l.Color.Index == 6);
        line.LineWeight.ShouldBe((Acs.LineWeightType)70);
        line.LineTypeScale.ShouldBe(2.5, 1e-9);
    }

    [Fact]
    public void Kote_ZapisujuSeKaoPraveKote()
    {
        var doc = new CadDocument();
        doc.Add(new CadDimension(0, "0", CadDimKind.Aligned, CadDimStyle.Default, new CadPoint(0, 0), new CadPoint(30, 40), new CadPoint(10, 40), default));
        doc.Add(new CadDimension(0, "0", CadDimKind.Linear, CadDimStyle.Default, new CadPoint(0, 0), new CadPoint(30, 0), new CadPoint(0, -10), default));
        doc.Add(new CadDimension(0, "0", CadDimKind.Radius, CadDimStyle.Default, new CadPoint(50, 50), new CadPoint(58, 50), default, default));
        doc.Add(new CadDimension(0, "0", CadDimKind.Diameter, CadDimStyle.Default, new CadPoint(80, 50), new CadPoint(88, 50), default, default));
        doc.Add(new CadDimension(0, "0", CadDimKind.Angular, CadDimStyle.Default, new CadPoint(0, 0), new CadPoint(20, 0), new CadPoint(0, 20), new CadPoint(14, 14)));

        var assessment = _saver.Assess(doc, P("k.dwg"));
        assessment.Allowed.ShouldBeTrue();
        assessment.RequiresAcknowledgement.ShouldBeFalse();

        Export(doc, "k.dwg").Success.ShouldBeTrue();

        var back = Acs.IO.DwgReader.Read(P("k.dwg"));
        back.Entities.OfType<Acs.Entities.Dimension>().Count().ShouldBe(5);
        back.Entities.OfType<Acs.Entities.DimensionLinear>().Count().ShouldBe(1);
    }

    [Fact]
    public void Blok_s_kotama_i_vodilicama_zapisuje_se_u_DWG()
    {
        var members = new CadEntity[]
        {
            new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(30, 0)),
            new CadDimension(0, "0", CadDimKind.Linear, CadDimStyle.Default, new CadPoint(0, 0), new CadPoint(30, 0), new CadPoint(0, -10), default),
            new CadConstructionLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 0), true),
            new CadConstructionLine(0, "0", new CadPoint(0, 0), new CadPoint(0, 1), false),
        };
        var doc = new CadDocument();
        doc.Add(new CadInsert(0, "0", new CadBlockDefinition("PLOCA", new CadPoint(0, 0), members), new CadPoint(5, 5)));

        var assessment = _saver.Assess(doc, P("bk.dwg"));
        assessment.Allowed.ShouldBeTrue();
        assessment.RequiresAcknowledgement.ShouldBeFalse();

        Export(doc, "bk.dwg").Success.ShouldBeTrue();

        var back = Read(P("bk.dwg"));
        var record = back.BlockRecords["PLOCA"];
        record.Entities.OfType<Line>().Count().ShouldBe(1);
        record.Entities.OfType<Dimension>().Count().ShouldBe(1);
        record.Entities.OfType<Ray>().Count().ShouldBe(1);
        record.Entities.OfType<XLine>().Count().ShouldBe(1);
    }

    [Fact]
    public void NezapisivSpline_SeOdbija()
    {
        var doc = new CadDocument();
        doc.Add(new CadSpline(0, "0", 1, [0, 0, 1, 1], [new CadPoint(0, 0), new CadPoint(10, 0)], null, false, [new CadPoint(0, 0), new CadPoint(10, 0)], 0.001));

        _saver.Assess(doc, P("s.dwg")).Allowed.ShouldBeFalse();
        var r = Export(doc, "s.dwg", ack: true);

        r.Success.ShouldBeFalse();
        File.Exists(P("s.dwg")).ShouldBeFalse();
    }

    [Fact]
    public void NepodrzaniObjekti_TrazePotvrdu()
    {
        var doc = new CadDocument();
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 1)));
        doc.RegisterUnsupported(new UnsupportedEntity("HATCH", "0", null, "test"));

        var assessment = _saver.Assess(doc, P("n.dwg"));
        assessment.Allowed.ShouldBeTrue();
        assessment.RequiresAcknowledgement.ShouldBeTrue();

        var refused = Export(doc, "n.dwg");
        refused.Success.ShouldBeFalse();
        File.Exists(P("n.dwg")).ShouldBeFalse();

        Export(doc, "n.dwg", ack: true).Success.ShouldBeTrue();
    }

    [Fact]
    public void NeuspjesanZapis_NePrepisujePostojeceOdredisteNiOstavljaPrivremene()
    {
        var existing = P("e.dwg");
        File.WriteAllText(existing, "STARI SADRZAJ");
        var doc = new CadDocument();
        doc.Add(new CadSpline(0, "0", 1, [0, 0, 1, 1], [new CadPoint(0, 0), new CadPoint(10, 0)], null, false, [new CadPoint(0, 0), new CadPoint(10, 0)], 0.001));

        Export(doc, "e.dwg", ack: true).Success.ShouldBeFalse();

        File.ReadAllText(existing).ShouldBe("STARI SADRZAJ");
        Directory.GetFiles(_dir).Length.ShouldBe(1);
    }

    [Fact]
    public void UspjesanZapis_ZamjenjujeOdredisteAtomarno_BezPrivremenih()
    {
        var existing = P("z.dwg");
        File.WriteAllText(existing, "STARI SADRZAJ");

        Export(Rich(), "z.dwg").Success.ShouldBeTrue();

        Encoding.ASCII.GetString(File.ReadAllBytes(existing), 0, 6).ShouldBe("AC1018");
        Directory.GetFiles(_dir).Length.ShouldBe(1);
    }

    [Fact]
    public void Izvoz_NeMijenjaIzvorniCrtez()
    {
        var doc = Rich();
        var revision = doc.Revision;
        var count = doc.Entities.Count;
        var layers = doc.Layers.Count;

        Export(doc, "i.dwg").Success.ShouldBeTrue();

        doc.Revision.ShouldBe(revision);
        doc.Entities.Count.ShouldBe(count);
        doc.Layers.Count.ShouldBe(layers);
        doc.FilePath.ShouldBeNull();
    }

    [Fact]
    public void SaveAs_VezeDokumentUzDwg_IOznacavaSpremljenim()
    {
        var doc = Rich();

        var r = _saver.Save(doc, P("v.dwg"), new CadSaveRequest(CadSaveMode.SaveAs));

        r.Success.ShouldBeTrue(r.Error);
        doc.FilePath.ShouldBe(Path.GetFullPath(P("v.dwg")));
        doc.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void Odredisnica_IzvornaDatoteka_SeNePrepisuje()
    {
        File.WriteAllText(P("izvor.dwg"), "IZVOR");
        var doc = new CadDocument(P("izvor.dwg"));
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 1)));

        var r = _saver.Save(doc, P("izvor.dwg"), new CadSaveRequest(CadSaveMode.SaveAs));

        r.Success.ShouldBeFalse();
        File.ReadAllText(P("izvor.dwg")).ShouldBe("IZVOR");
    }

    [Fact]
    public void KriviEkstenzija_SeOdbija()
    {
        var r = _saver.Save(Rich(), P("x.dxf"), new CadSaveRequest(CadSaveMode.ExportCopy));

        r.Success.ShouldBeFalse();
        File.Exists(P("x.dxf")).ShouldBeFalse();
    }

    [Fact]
    public void Spremanje_DWG_ne_dodaje_napomenu_o_Foreign_DWG()
    {
        var r = Export(Rich(), "f.dwg");

        r.Success.ShouldBeTrue();
        (r.PostSaveNotice ?? string.Empty).ShouldNotContain("Foreign DWG");
    }

    [Fact]
    public void Mapper_NemapiranoSeNeIzostavljaTiho()
    {
        var doc = new CadDocument();
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 1)) { Linetype = "NEPOZNATI_TIP" });

        DwgDocumentMapper.Map(doc).Unmapped.ShouldNotBeEmpty();
        Export(doc, "m.dwg").Success.ShouldBeFalse();
        File.Exists(P("m.dwg")).ShouldBeFalse();
    }

    [Fact]
    public void Provjera_OtkrivaIzostavljenEntitet()
    {
        var doc = Rich();
        var smaller = Rich();
        smaller.RemoveRange([smaller.Entities[0].Id], "test");
        var back = DwgDocumentMapper.Map(smaller).Document;

        DwgSignature.Actual(back).ShouldNotBe(DwgSignature.Expected(doc));
    }

    [Fact]
    public void Usmjeravanje_PoEkstenziji()
    {
        var dxf = new RecordingSaver();
        var dwg = new RecordingSaver();
        var router = new ExtensionRoutingCadDocumentSaver(dxf, new Dictionary<string, ICadDocumentSaver> { [".dwg"] = dwg });
        var doc = new CadDocument();

        router.SaveExtensions.ShouldBe([".dwg", ".dxf"]); // DWG je zadani format u dijalogu Spremi kao
        router.Assess(doc, @"C:\a\b.DWG");
        router.Assess(doc, @"C:\a\b.dxf");
        router.Assess(doc, @"C:\a\b");

        dwg.Calls.ShouldBe(1);
        dxf.Calls.ShouldBe(2);
    }

    private sealed class RecordingSaver : ICadDocumentSaver
    {
        public int Calls { get; private set; }

        public CadExportAssessment Assess(CadDocument document, string destinationPath)
        {
            Calls++;
            return new CadExportAssessment(true, false, null, []);
        }

        public CadBoundFileState CheckBoundFile(CadDocument document) => CadBoundFileState.NotBound;

        public CadSaveResult Save(CadDocument document, string destinationPath, CadSaveRequest request)
            => new(true, null, [], null);
    }
}
