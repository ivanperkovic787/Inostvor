using System.Globalization;
using System.Security.Cryptography;
using Inostvor.Cad.Dxf;
using netDxf;
using netDxf.Entities;
using netDxf.Tables;
using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.Cad.Tests;

/// <summary>
/// Dokaz vjernosti postojeceg <see cref="CadDxfWriter"/>-a (bez izmjene produkcijskog koda): geometrija po SVOJSTVIMA tipa
/// (tolerancija 1e-6 mm), sve izlazne verzije, stvarni crtezi bez SPLINE-a, odbijanje SPLINE-a, nemodelirani entiteti
/// (provjerava se SADRZAJ izlazne datoteke), zastita izvora i postojeceg odredista, ponasanje atributa (boja/tip/debljina).
/// </summary>
public sealed class CadDxfRoundTripFidelityTests : IDisposable
{
    private const double Tol = 1e-6;

    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-fid-" + Guid.NewGuid().ToString("N"));

    public CadDxfRoundTripFidelityTests(ITestOutputHelper output)
    {
        _out = output;
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string P(string name) => Path.Combine(_dir, name);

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

        throw new InvalidOperationException("Korijen repozitorija (Inostvor.sln) nije pronadjen.");
    }

    private static string F(double v) => v.ToString("G9", CultureInfo.InvariantCulture);

    private static CadDocument Synthetic()
    {
        var doc = new CadDocument();
        doc.AddLayer(new CadLayer("GEO", 3));
        doc.AddLayer(new CadLayer("SKRIVEN", 5, Visible: false));
        doc.AddLayer(new CadLayer("LOCK", 1, Locked: true));
        doc.AddLayer(new CadLayer("ZAMRZNUT", 2, Frozen: true));
        doc.Add(new CadLine(0, "GEO", new CadPoint(0, 0), new CadPoint(100.123456789012, 50.987654321098)));
        doc.Add(new CadArc(0, "GEO", new CadPoint(50.1, 25.2), 12.345678901234, 15.5, 200.25));
        doc.Add(new CadArc(0, "GEO", new CadPoint(-5, 5), 8, 300, 40)); // luk preko 0°
        doc.Add(new CadCircle(0, "LOCK", new CadPoint(-10.5, 7.25), 3.141592653589));
        doc.Add(new CadPolyline(0, "GEO",
            [new CadVertex(0, 0, 0), new CadVertex(40, 0, 0.41421356237309503), new CadVertex(40, 20, 0), new CadVertex(0, 20, -0.25)], true));
        doc.Add(new CadPolyline(0, "SKRIVEN", [new CadVertex(100, 100, 0.1), new CadVertex(120.5, 100.25, 0)], false));
        var rot30 = 30.0 * Math.PI / 180.0;
        doc.Add(new CadEllipse(0, "GEO", new CadPoint(10, 5), new CadPoint(30 * Math.Cos(rot30), 30 * Math.Sin(rot30)), 0.4, 0, 2 * Math.PI));
        doc.Add(new CadEllipse(0, "GEO", new CadPoint(-40, 12), new CadPoint(25, 0), 0.6, 20 * Math.PI / 180.0, 250 * Math.PI / 180.0));
        doc.Add(new CadEllipse(0, "GEO", new CadPoint(60, -30), new CadPoint(0, 18), 0.5, 5.5, 7.5)); // raspon preko 2π granice
        doc.Add(new CadEllipse(0, "ZAMRZNUT", new CadPoint(0, 80), new CadPoint(40, 10), 0.1, 0.3, 1.2)); // vrlo spljostena
        doc.Add(new CadEllipse(0, "GEO", new CadPoint(90, 90), new CadPoint(10, 0), 1.0, 0, Math.PI)); // omjer 1 (kruzni luk kao elipsa)
        return doc;
    }

    private static CadSpline OneSpline() => new(
        0, "0", 1, [0, 0, 1, 1], [new CadPoint(0, 0), new CadPoint(10, 0)], null, false,
        [new CadPoint(0, 0), new CadPoint(10, 0)], 0.001);

    private CadComparison RoundTrip(CadDocument source, CadDxfVersion version, string name)
    {
        var path = P(name);
        var w = CadDxfWriter.Write(source, path, acknowledgeUnsupported: true, version: version);
        w.Success.ShouldBeTrue(w.Error);
        var r = CadDxfReader.Read(path);
        r.Success.ShouldBeTrue(r.Error);
        r.Document!.HasUnsupported.ShouldBeFalse("izlazna datoteka ne smije sadrzavati nemodelirane entitete");
        r.Document.Warnings.ShouldBeEmpty();
        return CadDocumentComparer.Compare(source, r.Document, Tol);
    }

    // ---- sinteticki: svi modelirani tipovi, sve verzije ----------------------------------------------------------

    [Theory]
    [InlineData(CadDxfVersion.R2000)]
    [InlineData(CadDxfVersion.R2004)]
    [InlineData(CadDxfVersion.R2007)]
    [InlineData(CadDxfVersion.R2010)]
    [InlineData(CadDxfVersion.R2013)]
    [InlineData(CadDxfVersion.R2018)]
    public void Sinteticki_SviTipovi_GeometrijaISlojevi_UzToleranciju(CadDxfVersion version)
    {
        var result = RoundTrip(Synthetic(), version, "s.dxf");

        _out.WriteLine($"{version}: usporedeno {result.EntitiesCompared} entiteta, najvece odstupanje {F(result.MaxDeviationMm)} mm");
        result.Equivalent.ShouldBeTrue(result.Describe());
        result.EntitiesCompared.ShouldBe(11);
    }

    // ---- stvarni crtezi ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("ByVendor", "sub_93x51.dxf")]
    [InlineData("ByVendor", "hajduk_210x210_plasma.dxf")]
    [InlineData("ByVendor", "grunf_boljenesto_700x850.dxf")]
    [InlineData("ByVendor", "LUBANJA_sub_200x190.dxf")]
    [InlineData("LargeFiles", "grid_2000_circles.dxf")]
    public void StvarniCrtez_ModeliraniEntitetiSePrenoseVjerno_IliJeSplineIzricitoOdbijen(string category, string file)
    {
        var source = TestData(category, file);
        var hashBefore = SHA256.HashData(File.ReadAllBytes(source));
        var read = CadDxfReader.Read(source);
        read.Success.ShouldBeTrue(read.Error);
        var doc = read.Document!;
        var dest = P("izvoz.dxf");

        var splines = doc.Entities.OfType<CadSpline>().Count(s => !CadSplineFit.IsWritable(s));
        if (splines > 0)
        {
            var refused = CadDxfWriter.Write(doc, dest, acknowledgeUnsupported: true);
            refused.Success.ShouldBeFalse();
            refused.Error.ShouldNotBeNull().ShouldContain("SPLINE");
            File.Exists(dest).ShouldBeFalse();
            _out.WriteLine($"{file}: SPLINE x {splines} -> izvoz izricito odbijen, datoteka nije nastala");
        }
        else if (doc.Entities.OfType<CadSpline>().Any())
        {
            // Svi splineovi su čisti kubični: zapisuju se; kod ponovnog čitanja broj entiteta i splineova mora ostati isti.
            var w = CadDxfWriter.Write(doc, dest, acknowledgeUnsupported: true);
            w.Success.ShouldBeTrue(w.Error);
            var back = CadDxfReader.Read(dest);
            back.Success.ShouldBeTrue(back.Error);
            back.Document!.Entities.OfType<CadSpline>().Count().ShouldBe(doc.Entities.OfType<CadSpline>().Count());
            back.Document.Entities.Count.ShouldBe(doc.Entities.Count);
        }
        else
        {
            var w = CadDxfWriter.Write(doc, dest, acknowledgeUnsupported: true);
            w.Success.ShouldBeTrue(w.Error);
            if (doc.HasUnsupported)
            {
                w.Warnings.Count.ShouldBe(doc.UnsupportedSummary().Count, "svaki nepodrzani tip mora biti prijavljen");
            }

            var back = CadDxfReader.Read(dest);
            back.Success.ShouldBeTrue(back.Error);
            back.Document!.HasUnsupported.ShouldBeFalse();
            var cmp = CadDocumentComparer.Compare(doc, back.Document, Tol);
            _out.WriteLine($"{file}: entiteta {doc.Entities.Count}, usporedeno {cmp.EntitiesCompared}, najvece odstupanje {F(cmp.MaxDeviationMm)} mm, " +
                           $"nepodrzano u izvoru {doc.Unsupported.Count} ({string.Join(", ", doc.UnsupportedSummary().Select(s => $"{s.TypeName}x{s.Count}"))})");
            cmp.Equivalent.ShouldBeTrue(cmp.Describe());
        }

        SHA256.HashData(File.ReadAllBytes(source)).ShouldBe(hashBefore, "izvor mora ostati bitovno isti");
    }

    [Theory]
    [InlineData("LargeFiles", "grid_2000_circles.dxf")]
    [InlineData("ByVendor", "LUBANJA_sub_200x190.dxf")]
    public void StvarniCrtez_BezSplinea_SveVerzije(string category, string file)
    {
        var doc = CadDxfReader.Read(TestData(category, file)).Document!;
        doc.Entities.OfType<CadSpline>().ShouldBeEmpty("test zahtijeva crtez bez SPLINE-a");

        foreach (var version in Enum.GetValues<CadDxfVersion>())
        {
            var cmp = RoundTrip(doc, version, "v.dxf");
            _out.WriteLine($"{file} {version}: {cmp.EntitiesCompared} entiteta, najvece odstupanje {F(cmp.MaxDeviationMm)} mm");
            cmp.Equivalent.ShouldBeTrue(version + ": " + cmp.Describe());
            cmp.EntitiesCompared.ShouldBe(doc.Entities.Count);
        }
    }

    // ---- SPLINE: izricito odbijanje -----------------------------------------------------------------------------

    [Fact]
    public void Spline_IzvozJeOdbijen_BezDatoteke_IBezPrivremenih_UzIBezPotvrde()
    {
        var doc = new CadDocument();
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 1)));
        doc.Add(OneSpline());

        foreach (var ack in new[] { false, true })
        {
            var w = CadDxfWriter.Write(doc, P("sp.dxf"), acknowledgeUnsupported: ack);
            w.Success.ShouldBeFalse();
            w.Error.ShouldNotBeNull().ShouldContain("SPLINE");
        }

        File.Exists(P("sp.dxf")).ShouldBeFalse();
        Directory.GetFiles(_dir).ShouldBeEmpty("nema ni privremenih datoteka");
        doc.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void Spline_OdbijanjeNeDiraPostojeceOdredisteNiIzvor()
    {
        var dest = P("postojece.dxf");
        File.WriteAllText(dest, "stari sadrzaj");
        var before = SHA256.HashData(File.ReadAllBytes(dest));
        var doc = new CadDocument();
        doc.Add(OneSpline());

        CadDxfWriter.Write(doc, dest, acknowledgeUnsupported: true).Success.ShouldBeFalse();

        SHA256.HashData(File.ReadAllBytes(dest)).ShouldBe(before);
        Directory.GetFiles(_dir).Length.ShouldBe(1);
    }

    // ---- nemodelirani entiteti: stvarni sadrzaj izlaza ------------------------------------------------------------

    [Fact]
    public void Nemodelirani_BezPotvrde_NemaIzvoza_SPotvrdom_IzlazNeSadrziTekstNiSolid_AUpozorenjaIh_Imenuju()
    {
        var src = new DxfDocument();
        src.Entities.Add(new Line(new Vector2(0, 0), new Vector2(10, 0)));
        src.Entities.Add(new Text("abc", new Vector2(5, 5), 2));
        // POINT je sada modeliran (naredba POINT); kao drugi nemodelirani entitet služi SOLID.
        src.Entities.Add(new Solid(new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1)));
        src.Save(P("ulaz.dxf"));

        var doc = CadDxfReader.Read(P("ulaz.dxf")).Document!;
        doc.Entities.Count.ShouldBe(1);
        doc.HasUnsupported.ShouldBeTrue();

        var denied = CadDxfWriter.Write(doc, P("izlaz.dxf"));
        denied.Success.ShouldBeFalse();
        File.Exists(P("izlaz.dxf")).ShouldBeFalse();
        var dirtyBefore = doc.IsDirty; // citac gradi dokument kroz Add(), pa nije nuzno "cist"

        var ok = CadDxfWriter.Write(doc, P("izlaz.dxf"), acknowledgeUnsupported: true);
        ok.Success.ShouldBeTrue(ok.Error);
        ok.Warnings.ShouldContain(w => w.Contains("TEXT", StringComparison.Ordinal));
        ok.Warnings.ShouldContain(w => w.Contains("SOLID", StringComparison.Ordinal));

        // SADRZAJ izlazne datoteke (netDxf ucitavanje), ne poruka: samo LINE.
        var written = DxfDocument.Load(P("izlaz.dxf"));
        written.Entities.Lines.Count().ShouldBe(1);
        written.Entities.Texts.Count().ShouldBe(0);
        written.Entities.Solids.Count().ShouldBe(0);
    }

    // ---- zastita izvora i odredista ------------------------------------------------------------------------------

    [Fact]
    public void Izvoz_UNovuDatoteku_NeMijenjaIzvor()
    {
        CadDxfWriter.Write(Synthetic(), P("izvor.dxf")).Success.ShouldBeTrue();
        var before = SHA256.HashData(File.ReadAllBytes(P("izvor.dxf")));
        var doc = CadDxfReader.Read(P("izvor.dxf")).Document!;

        CadDxfWriter.Write(doc, P("kopija.dxf")).Success.ShouldBeTrue();

        SHA256.HashData(File.ReadAllBytes(P("izvor.dxf"))).ShouldBe(before);
    }

    [Fact]
    public void Neuspjeh_ZapisaNadPostojecimOdredistem_OstavljaNjegovSadrzajIBezPrivremenih()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // zakljucana datoteka blokira zamjenu samo na Windowsima
        }

        var dest = P("odrediste.dxf");
        File.WriteAllText(dest, "stari sadrzaj odredista");
        var before = SHA256.HashData(File.ReadAllBytes(dest));
        var doc = Synthetic();

        CadWriteResult w;
        using (new FileStream(dest, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            w = CadDxfWriter.Write(doc, dest);
        }

        w.Success.ShouldBeFalse();
        w.Error.ShouldNotBeNullOrEmpty();
        SHA256.HashData(File.ReadAllBytes(dest)).ShouldBe(before);
        Directory.GetFiles(_dir).Length.ShouldBe(1, "privremena datoteka mora biti obrisana");
        doc.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void Neuspjeh_ZapisaUNepostojecuMapu_NeStvaraNista_IJavljaGresku()
    {
        var w = CadDxfWriter.Write(Synthetic(), Path.Combine(_dir, "nema", "mape", "x.dxf"));

        w.Success.ShouldBeFalse();
        w.Error.ShouldNotBeNullOrEmpty();
        Directory.GetFileSystemEntries(_dir).ShouldBeEmpty();
    }

    [Fact]
    public void TipLinije_IzBiblioteke_PrezivljavaZapisICitanje()
    {
        var doc = new CadDocument(P("lt_izvor.dxf"));
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)) { Linetype = "Hidden" });
        doc.Add(new CadLine(0, "0", new CadPoint(0, 5), new CadPoint(10, 5)) { Linetype = "Phantom" });

        var written = CadDxfWriter.Write(doc, P("lt.dxf"));
        written.Success.ShouldBeTrue(written.Error);

        var back = CadDxfReader.Read(P("lt.dxf")).Document!;
        back.Entities.Select(e => e.Linetype).ShouldBe(["Hidden", "Phantom"]);
    }

    // ---- atributi: boja / tip linije / debljina (samo dokumentiranje) ---------------------------------------------

    [Fact]
    public void Atributi_Entiteta_Dokumentiranje_BezTvrdnjeOCuvanju()
    {
        var src = new DxfDocument();
        var line = new Line(new Vector2(0, 0), new Vector2(10, 0))
        {
            Color = AciColor.Red,
            Linetype = Linetype.Dashed,
            Lineweight = Lineweight.W50,
        };
        src.Entities.Add(line);
        src.Save(P("atr_ulaz.dxf"));

        var doc = CadDxfReader.Read(P("atr_ulaz.dxf")).Document!;
        _out.WriteLine($"citac: entiteta {doc.Entities.Count}, upozorenja {doc.Warnings.Count}, nepodrzano {doc.Unsupported.Count}");
        foreach (var warn in doc.Warnings)
        {
            _out.WriteLine("  upozorenje citaca: " + warn);
        }

        // Boja (ACI), podržani tip linije i debljina entiteta sada se čuvaju u modelu: nema gubitka i izvoz ne traži potvrdu.
        doc.HasAttributeLoss.ShouldBeFalse();
        var entity = doc.Entities.Single();
        entity.Color.ShouldBe(1);
        entity.Linetype.ShouldBe("Dashed");
        entity.Lineweight.ShouldBe(50);

        var w = CadDxfWriter.Write(doc, P("atr_izlaz.dxf"));
        w.Success.ShouldBeTrue(w.Error);
        _out.WriteLine($"zapis: upozorenja {w.Warnings.Count}");
        foreach (var warn2 in w.Warnings)
        {
            _out.WriteLine("  upozorenje zapisa: " + warn2);
        }

        var back = DxfDocument.Load(P("atr_izlaz.dxf")).Entities.Lines.Single();
        _out.WriteLine($"ULAZ : boja {line.Color}, tip linije {line.Linetype.Name}, debljina {line.Lineweight}");
        _out.WriteLine($"IZLAZ: boja {back.Color}, tip linije {back.Linetype.Name}, debljina {back.Lineweight}");
        back.Color.Equals(line.Color).ShouldBeTrue();
        back.Linetype.Name.ShouldBe(line.Linetype.Name);
        back.Lineweight.ShouldBe(line.Lineweight);

        // Geometrija mora ostati tocna bez obzira na atribute.
        var back2 = CadDxfReader.Read(P("atr_izlaz.dxf")).Document!;
        CadDocumentComparer.Compare(doc, back2, Tol).Equivalent.ShouldBeTrue();
    }
}
