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
/// Gubitak atributa (boja, tip linije, debljina, ...): evidencija pri citanju, upozorenja pri citanju i izvozu, izricita potvrda
/// samo kad je gubitak stvaran. Eksplicitna vrijednost jednaka ucinkovitoj vrijednosti sloja NIJE gubitak.
/// </summary>
public sealed class CadAttributeLossTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-attr-" + Guid.NewGuid().ToString("N"));

    public CadAttributeLossTests(ITestOutputHelper output)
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

    private static Line L(double y) => new(new Vector2(0, y), new Vector2(10, y));

    private CadDocument ReadBack(DxfDocument src, string name = "a.dxf")
    {
        src.Save(P(name));
        var r = CadDxfReader.Read(P(name));
        r.Success.ShouldBeTrue(r.Error);
        return r.Document!;
    }

    private static int CountOf(CadDocument d, CadAttributeLossScope scope, string attribute)
        => d.AttributeLoss.Where(i => i.Scope == scope && i.Attribute == attribute).Select(i => i.Count).SingleOrDefault();

    // ---- bez razloga nema upozorenja ---------------------------------------------------------------------------

    [Fact]
    public void BezAtributa_NemaEvidencijeNiUpozorenja_IzvozNeTraziPotvrdu()
    {
        var src = new DxfDocument();
        src.Entities.Add(L(0));
        var doc = ReadBack(src);

        doc.HasAttributeLoss.ShouldBeFalse();
        doc.EntitiesWithAttributeLoss.ShouldBe(0);
        CadAttributeLossText.Describe(doc).ShouldBeEmpty();
        var a = CadExportPolicy.Assess(doc, P("out.dxf"));
        a.RequiresAcknowledgement.ShouldBeFalse();
        a.Warnings.ShouldBeEmpty();
        CadDxfWriter.Write(doc, P("out.dxf")).Success.ShouldBeTrue();
    }

    [Fact]
    public void EksplicitnoJednakoSloju_NijeGubitakNaEntitetu()
    {
        var layer = new Layer("A") { Color = AciColor.Red, Linetype = Linetype.Dashed, Lineweight = Lineweight.W50 };
        var line = L(0);
        line.Layer = layer;
        line.Color = AciColor.Red;
        line.Linetype = Linetype.Dashed;
        line.Lineweight = Lineweight.W50;
        var src = new DxfDocument();
        src.Entities.Add(line);

        var doc = ReadBack(src);

        doc.EntitiesWithAttributeLoss.ShouldBe(0);
        doc.AttributeLoss.Where(i => i.Scope == CadAttributeLossScope.Entity).ShouldBeEmpty();
        // tip linije i debljina sloja sada se čuvaju u CadLayer -> nema gubitka na razini sloja
        CountOf(doc, CadAttributeLossScope.Layer, "tip linije sloja").ShouldBe(0);
        CountOf(doc, CadAttributeLossScope.Layer, "debljina sloja").ShouldBe(0);
    }

    // ---- stvarni gubitak: svaka vrsta, tocni brojevi ------------------------------------------------------------

    [Fact]
    public void SvakaVrsta_ZasebnoDajeTocanBrojINaziv()
    {
        var c = L(0);
        c.Color = AciColor.Red;
        var t = L(1);
        t.Linetype = Linetype.Dashed;
        var w = L(2);
        w.Lineweight = Lineweight.W50;
        var s = L(3);
        s.LinetypeScale = 2.0;
        var h = L(4);
        h.IsVisible = false;
        var plain = L(5);
        var src = new DxfDocument();
        foreach (var e in new[] { c, t, w, s, h, plain })
        {
            src.Entities.Add(e);
        }

        var doc = ReadBack(src);

        // Boja (ACI), podržani tip linije, debljina i mjerilo tipa linije sada se ČUVAJU u modelu — nisu gubitak.
        CountOf(doc, CadAttributeLossScope.Entity, "boja").ShouldBe(0);
        CountOf(doc, CadAttributeLossScope.Entity, "tip linije").ShouldBe(0);
        CountOf(doc, CadAttributeLossScope.Entity, "debljina").ShouldBe(0);
        CountOf(doc, CadAttributeLossScope.Entity, "mjerilo tipa linije").ShouldBe(0);
        CountOf(doc, CadAttributeLossScope.Entity, "nevidljiv entitet").ShouldBe(1);
        doc.EntitiesWithAttributeLoss.ShouldBe(1);
        doc.Entities.Count.ShouldBe(6);
        doc.Entities[0].Color.ShouldBe(1);
        doc.Entities[1].Linetype.ShouldBe("Dashed");
        doc.Entities[2].Lineweight.ShouldBe(50);
        doc.Entities[3].LinetypeScale.ShouldBe(2.0, 1e-9);
        doc.Entities[5].Color.ShouldBe(CadEntity.ByLayerColor);
        var text = CadAttributeLossText.Describe(doc).ShouldHaveSingleItem();
        text.ShouldContain("nevidljiv entitet × 1");
        text.ShouldContain("zahvaćeno entiteta: 1 od 6");
    }

    [Fact]
    public void JedanEntitetSViseAtributa_BrojiSeKaoJedanZahvacenEntitet()
    {
        var line = L(0);
        line.Color = AciColor.ByBlock;
        line.Linetype = Linetype.ByBlock;
        line.Lineweight = Lineweight.ByBlock;
        var src = new DxfDocument();
        src.Entities.Add(line);

        var doc = ReadBack(src);

        doc.EntitiesWithAttributeLoss.ShouldBe(1);
        doc.AttributeLoss.Count.ShouldBe(3);
        doc.AttributeLoss.ShouldAllBe(i => i.Count == 1 && i.Scope == CadAttributeLossScope.Entity);
    }

    // ---- nakon uklanjanja entiteta: brojke vrijede za stanje pri otvaranju, bez omjera "X od N" -----------------------

    /// <summary>Dokument s gubitkom atributa (jedan entitet "boja") i <paramref name="removed"/> uklonjenih entiteta.</summary>
    private static CadDocument LossDocWithRemovals(int removed)
    {
        var doc = new CadDocument();
        var ids = new List<int>();
        for (var i = 0; i < removed + 1; i++)
        {
            ids.Add(doc.Add(new CadLine(0, "0", new CadPoint(0, i), new CadPoint(10, i))).Id);
        }

        doc.RegisterEntityAttributeLoss(["boja"]);
        doc.MarkSaved(doc.Revision);
        foreach (var id in ids.Take(removed))
        {
            doc.Remove(id).ShouldBeTrue();
        }

        return doc;
    }

    [Theory]
    [InlineData(1, "je uklonjen 1 entitet")]
    [InlineData(2, "su uklonjena 2 entiteta")]
    [InlineData(4, "su uklonjena 4 entiteta")]
    [InlineData(5, "je uklonjeno 5 entiteta")]
    [InlineData(11, "je uklonjeno 11 entiteta")]
    [InlineData(12, "je uklonjeno 12 entiteta")]
    [InlineData(14, "je uklonjeno 14 entiteta")]
    [InlineData(21, "je uklonjen 21 entitet")]
    [InlineData(22, "su uklonjena 22 entiteta")]
    [InlineData(25, "je uklonjeno 25 entiteta")]
    [InlineData(111, "je uklonjeno 111 entiteta")]
    public void NakonUklanjanja_TekstImaGramatickiIspravanBroj_BezOmjeraXOdN(int removed, string phrase)
    {
        var doc = LossDocWithRemovals(removed);

        var text = CadAttributeLossText.Describe(doc).ShouldHaveSingleItem();

        text.ShouldBe(
            "Atributi entiteta koji se ne prenose u izvoz: boja × 1. " +
            $"Brojke vrijede za crtež pri otvaranju; od tada {phrase}, pa stvarni broj može biti manji.");
        text.ShouldNotContain(" od 1)");
        text.ShouldNotContain("zahvaćeno entiteta");
    }

    [Fact]
    public void BezUklanjanja_TekstOstajePotpunoNepromijenjen()
    {
        var doc = new CadDocument();
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)));
        doc.Add(new CadLine(0, "0", new CadPoint(0, 1), new CadPoint(10, 1)));
        doc.RegisterEntityAttributeLoss(["boja"]);

        CadAttributeLossText.Describe(doc).ShouldBe(
            ["Atributi entiteta koji se NE prenose u izvoz: boja × 1 (zahvaćeno entiteta: 1 od 2)."]);
    }

    [Fact]
    public void NakonUklanjanja_RedakSlojevaOstajeIsti()
    {
        var doc = LossDocWithRemovals(2);
        doc.RegisterLayerAttributeLoss("tip linije sloja");

        var lines = CadAttributeLossText.Describe(doc);

        lines.Count.ShouldBe(2);
        lines[1].ShouldBe("Svojstva slojeva koja se NE prenose u izvoz: tip linije sloja × 1.");
    }

    [Fact]
    public void NakonUklanjanja_ProcjenaIzvozaNosiIstiTekst_PotvrdaOstajeObavezna()
    {
        var doc = LossDocWithRemovals(3);

        var assessment = CadExportPolicy.Assess(doc, P("izlaz.dxf"));

        assessment.Allowed.ShouldBeTrue();
        assessment.RequiresAcknowledgement.ShouldBeTrue();
        assessment.Warnings.ShouldHaveSingleItem().ShouldContain("od tada su uklonjena 3 entiteta");
        assessment.Warnings[0].ShouldNotContain("zahvaćeno entiteta");
    }

    [Fact]
    public void ByBlockIDvadesetCetveroBitnaBoja_PrijavljujuSeKaoNeutvrdivi_BezSvodenjaNaVrijednost()
    {
        var byBlock = L(0);
        byBlock.Color = AciColor.ByBlock;
        var trueColor = L(1);
        trueColor.Color = new AciColor(10, 200, 30);
        var src = new DxfDocument();
        src.Entities.Add(byBlock);
        src.Entities.Add(trueColor);

        var doc = ReadBack(src);

        CountOf(doc, CadAttributeLossScope.Entity, "boja (ByBlock)").ShouldBe(1);
        CountOf(doc, CadAttributeLossScope.Entity, "boja (24-bitna)").ShouldBe(1);
        CountOf(doc, CadAttributeLossScope.Entity, "boja").ShouldBe(0);
    }

    // ---- slojevi ----------------------------------------------------------------------------------------------

    [Fact]
    public void Sloj_NePisi_VecSeNePrijavljujeJerSeCuva()
    {
        var src = new DxfDocument();
        var defpoints = new Layer("Defpoints") { Plot = false };
        var noPlot = new Layer("NIJE_ZA_ISPIS") { Plot = false };
        var a = L(0);
        a.Layer = defpoints;
        var b = L(1);
        b.Layer = noPlot;
        src.Entities.Add(a);
        src.Entities.Add(b);

        var doc = ReadBack(src);

        CountOf(doc, CadAttributeLossScope.Layer, "sloj „ne ispisuj“").ShouldBe(0); // Plot se sada čuva
        doc.EntitiesWithAttributeLoss.ShouldBe(0);
    }

    // ---- izvoz: Assess i Write dosljedni, potvrda samo kad je gubitak ------------------------------------------

    [Fact]
    public void Izvoz_BezPotvrdeJeOdbijen_SPotvrdomProlazi_AssessIWriteDajuIstaUpozorenja()
    {
        var line = L(0);
        line.Color = AciColor.ByBlock;
        line.Linetype = Linetype.ByBlock;
        line.Lineweight = Lineweight.ByBlock;
        var src = new DxfDocument();
        src.Entities.Add(line);
        var doc = ReadBack(src);

        var assess = CadExportPolicy.Assess(doc, P("izlaz.dxf"));
        assess.Allowed.ShouldBeTrue();
        assess.RequiresAcknowledgement.ShouldBeTrue();
        assess.Warnings.ShouldContain(w => w.Contains("boja (ByBlock) × 1", StringComparison.Ordinal));
        assess.Warnings.ShouldContain(w => w.Contains("tip linije (ByBlock) × 1", StringComparison.Ordinal));
        assess.Warnings.ShouldContain(w => w.Contains("debljina (ByBlock) × 1", StringComparison.Ordinal));

        var denied = CadDxfWriter.Write(doc, P("izlaz.dxf"));
        denied.Success.ShouldBeFalse();
        denied.Error.ShouldNotBeNull().ShouldContain("atribute");
        denied.Warnings.ShouldBe(assess.Warnings);
        File.Exists(P("izlaz.dxf")).ShouldBeFalse();

        var ok = CadDxfWriter.Write(doc, P("izlaz.dxf"), acknowledgeUnsupported: true);
        ok.Success.ShouldBeTrue(ok.Error);
        ok.Warnings.ShouldBe(assess.Warnings);
        File.Exists(P("izlaz.dxf")).ShouldBeTrue();
    }

    [Fact]
    public void Nepodrzani_IAtributi_ZajednoImajuObaUpozorenja_PorukaOdbijanjaOstajeZaNepodrzane()
    {
        var line = L(0);
        line.Color = AciColor.ByBlock;
        var src = new DxfDocument();
        src.Entities.Add(line);
        src.Entities.Add(new Solid(new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1)));
        var doc = ReadBack(src);

        var denied = CadDxfWriter.Write(doc, P("izlaz.dxf"));

        denied.Success.ShouldBeFalse();
        denied.Error.ShouldNotBeNull().ShouldContain("ne modelira");
        denied.Warnings.ShouldContain(w => w.Contains("SOLID × 1", StringComparison.Ordinal));
        denied.Warnings.ShouldContain(w => w.Contains("boja (ByBlock) × 1", StringComparison.Ordinal));
    }

    [Fact]
    public void Spline_OdbijanjeIzvozaOstajePrvo_PrijeProvjerePotvrde()
    {
        var doc = new CadDocument();
        doc.Add(new CadSpline(0, "0", 1, [0, 0, 1, 1], [new CadPoint(0, 0), new CadPoint(10, 0)], null, false,
            [new CadPoint(0, 0), new CadPoint(10, 0)], 0.001));
        doc.RegisterEntityAttributeLoss(["boja"]);

        var w = CadDxfWriter.Write(doc, P("sp.dxf"), acknowledgeUnsupported: true);

        w.Success.ShouldBeFalse();
        w.Error.ShouldNotBeNull().ShouldContain("SPLINE");
    }

    // ---- stvarni crtezi ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData("ByVendor", "sub_93x51.dxf")]
    [InlineData("ByVendor", "hajduk_210x210_plasma.dxf")]
    [InlineData("ByVendor", "LUBANJA_sub_200x190.dxf")]
    [InlineData("LargeFiles", "grid_2000_circles.dxf")]
    public void StvarniCrtezBezAtributa_NemaLaznogUpozorenja(string category, string file)
    {
        var path = TestData(category, file);
        var before = SHA256.HashData(File.ReadAllBytes(path));
        var r = CadDxfReader.Read(path);
        r.Success.ShouldBeTrue(r.Error);

        _out.WriteLine($"{file}: gubitak atributa: " + string.Join("; ", CadAttributeLossText.Describe(r.Document!)));
        r.Document!.HasAttributeLoss.ShouldBeFalse(string.Join("; ", CadAttributeLossText.Describe(r.Document)));
        SHA256.HashData(File.ReadAllBytes(path)).ShouldBe(before);
    }

    [Fact]
    public void StvarniCrtez_Grunf_BojeEntitetaSeCuvajuUModelu()
    {
        var r = CadDxfReader.Read(TestData("ByVendor", "grunf_boljenesto_700x850.dxf"));
        r.Success.ShouldBeTrue(r.Error);
        foreach (var line in CadAttributeLossText.Describe(r.Document!))
        {
            _out.WriteLine(line);
        }

        // Eksplicitna boja entiteta (ACI) više nije gubitak: čuva se u modelu i zapisuje natrag.
        CountOf(r.Document!, CadAttributeLossScope.Entity, "boja").ShouldBe(0);
        r.Document!.Entities.Any(e => e.Color is >= 1 and <= 255).ShouldBeTrue();
    }

    [Fact]
    public void StvarniCrtez_100x100_TipLinijeSlojaSeCuvaPaGubitkaNema()
    {
        var r = CadDxfReader.Read(TestData("ByVendor", "100x100_20xHF.dxf"));
        r.Success.ShouldBeTrue(r.Error);
        foreach (var line in CadAttributeLossText.Describe(r.Document!))
        {
            _out.WriteLine(line);
        }

        CountOf(r.Document!, CadAttributeLossScope.Layer, "tip linije sloja").ShouldBe(0);
    }
}
