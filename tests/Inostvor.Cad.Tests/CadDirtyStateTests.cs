using System.Reflection;
using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>
/// Dirty stanje CAD dokumenta kao brojač revizija: <c>IsDirty == (Revision != SavedRevision)</c>. Testovi provjeravaju i SAMU reviziju
/// (učinkovite radnje je povećavaju, neučinkovite ne), ne samo konačni IsDirty.
/// </summary>
public sealed class CadDirtyStateTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-dirty-" + Guid.NewGuid().ToString("N"));

    public CadDirtyStateTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string P(string name) => Path.Combine(_dir, name);

    private static CadLine Line(double y = 0) => new(0, "0", new CadPoint(0, y), new CadPoint(10, y));

    private static CadSpline Spline() => new(
        0, "0", 1, [0, 0, 1, 1], [new CadPoint(0, 0), new CadPoint(10, 0)], null, false,
        [new CadPoint(0, 0), new CadPoint(10, 0)], 0.001);

    private static void Force(CadDocument doc, string field, long value)
        => typeof(CadDocument).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(doc, value);

    // ---- 1. revizija: ucinkovite vs neucinkovite radnje ------------------------------------------------------------

    [Fact]
    public void NoviPrazanDokument_JeCist_RevizijaNula()
    {
        var doc = new CadDocument();

        doc.Revision.ShouldBe(0);
        doc.SavedRevision.ShouldBe(0);
        doc.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void UcinkovitaRadnja_PovecavaReviziju_ZaTocnoJedan()
    {
        var doc = new CadDocument();

        var e = doc.Add(Line());
        doc.Revision.ShouldBe(1);
        doc.IsDirty.ShouldBeTrue();

        doc.AddLayer(new CadLayer("GEO", 3));
        doc.Revision.ShouldBe(2);

        doc.UpdateLayer(new CadLayer("GEO", 5));
        doc.Revision.ShouldBe(3);

        doc.Remove(e.Id).ShouldBeTrue();
        doc.Revision.ShouldBe(4);
    }

    [Fact]
    public void NeucinkovitaRadnja_NeMijenjaReviziju()
    {
        var doc = new CadDocument();
        var e = doc.Add(Line());
        doc.AddLayer(new CadLayer("GEO", 3));
        var rev = doc.Revision;

        doc.Remove(e.Id + 100).ShouldBeFalse();                   // nepostojeci entitet
        doc.AddLayer(new CadLayer("geo", 9)).ColorIndex.ShouldBe(3);         // postojeci sloj (bez obzira na velika/mala slova) -> vraca postojeci
        Should.Throw<InvalidOperationException>(() => doc.Add(new CadLine(0, "NEMA", new CadPoint(0, 0), new CadPoint(1, 1))));
        Should.Throw<InvalidOperationException>(() => doc.UpdateLayer(new CadLayer("NEMA", 1)));

        doc.Revision.ShouldBe(rev);
        doc.Entities.Count.ShouldBe(1);
    }

    [Fact]
    public void Evidencija_NepodrzanihUpozorenjaIGubitkaAtributa_NeMijenjaReviziju()
    {
        var doc = new CadDocument();
        doc.Add(Line());
        doc.MarkSaved(doc.Revision);
        var rev = doc.Revision;

        doc.RegisterUnsupported(new UnsupportedEntity("REGION", "0", "A", "x"));
        doc.AddWarning("upozorenje");
        doc.RegisterEntityAttributeLoss(["boja"]);
        doc.RegisterLayerAttributeLoss("tip linije sloja");

        doc.Revision.ShouldBe(rev);
        doc.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void DodajPaUkloni_OstajeIzmijenjeno_RevizijaDva()
    {
        var doc = new CadDocument();
        doc.MarkSaved(doc.Revision);

        var e = doc.Add(Line());
        doc.Remove(e.Id);

        doc.Entities.Count.ShouldBe(0);
        doc.Revision.ShouldBe(2);
        doc.IsDirty.ShouldBeTrue("dirty = promijenjeno od spremanja, ne usporedba sadrzaja");
    }

    // ---- 2. citac: ucitano je cisto ---------------------------------------------------------------------------------

    [Fact]
    public void UcitaniDokument_JeCist_APrvaIzmjenaGaPrlja()
    {
        var src = new CadDocument();
        src.Add(Line(0));
        src.Add(Line(5));
        CadDxfWriter.Write(src, P("ulaz.dxf")).Success.ShouldBeTrue();

        var read = CadDxfReader.Read(P("ulaz.dxf"));
        read.Success.ShouldBeTrue(read.Error);
        var doc = read.Document!;

        doc.Entities.Count.ShouldBe(2);
        doc.Revision.ShouldBeGreaterThan(0);
        doc.SavedRevision.ShouldBe(doc.Revision);
        doc.IsDirty.ShouldBeFalse();

        doc.Add(Line(9));
        doc.IsDirty.ShouldBeTrue();
    }

    // ---- 3. uspjesan zapis ------------------------------------------------------------------------------------------

    [Fact]
    public void UspjesanZapis_CistiDirty_IMarkiraTocnoSnimljenuReviziju()
    {
        var doc = new CadDocument();
        doc.Add(Line());
        var rev = doc.Revision;
        doc.IsDirty.ShouldBeTrue();

        CadDxfWriter.Write(doc, P("izlaz.dxf")).Success.ShouldBeTrue();

        doc.IsDirty.ShouldBeFalse();
        doc.SavedRevision.ShouldBe(rev);
        doc.Revision.ShouldBe(rev, "zapis ne mijenja model");
    }

    [Fact]
    public void ZapisCistogDokumenta_OstavljaGaCistim_BezPromjeneRevizije()
    {
        var doc = new CadDocument();
        doc.Add(Line());
        doc.MarkSaved(doc.Revision);
        var rev = doc.Revision;

        CadDxfWriter.Write(doc, P("izlaz.dxf")).Success.ShouldBeTrue();

        doc.IsDirty.ShouldBeFalse();
        doc.Revision.ShouldBe(rev);
        doc.SavedRevision.ShouldBe(rev);
    }

    // ---- 4. neuspjeh ne mijenja stanje spremljenosti -----------------------------------------------------------------

    private static void AssertFailureLeavesStateUnchanged(Func<CadDocument> build, Func<CadDocument, CadWriteResult> write)
    {
        foreach (var startDirty in new[] { true, false })
        {
            var doc = build();
            if (startDirty)
            {
                if (!doc.IsDirty)
                {
                    doc.Add(Line()); // dokument iz citaca je po dizajnu cist: za scenarij "dirty" ga treba izmijeniti
                }
            }
            else
            {
                doc.MarkSaved(doc.Revision);
            }

            doc.IsDirty.ShouldBe(startDirty, "preduvjet scenarija");

            var rev = doc.Revision;
            var saved = doc.SavedRevision;

            var result = write(doc);

            result.Success.ShouldBeFalse();
            doc.Revision.ShouldBe(rev);
            doc.SavedRevision.ShouldBe(saved);
            doc.IsDirty.ShouldBe(startDirty);
        }
    }

    [Fact]
    public void Neuspjeh_SplineOdbijen_NeMijenjaStanje()
        => AssertFailureLeavesStateUnchanged(
            () =>
            {
                var d = new CadDocument();
                d.Add(Spline());
                return d;
            },
            d => CadDxfWriter.Write(d, P("sp.dxf"), acknowledgeUnsupported: true));

    [Fact]
    public void Neuspjeh_BezIzricitePotvrde_NeMijenjaStanje()
        => AssertFailureLeavesStateUnchanged(
            () =>
            {
                var d = new CadDocument();
                d.Add(Line());
                d.RegisterEntityAttributeLoss(["boja"]);
                return d;
            },
            d => CadDxfWriter.Write(d, P("ack.dxf")));

    [Fact]
    public void Neuspjeh_OdredisteJeIzvor_NeMijenjaStanje()
    {
        var src = new CadDocument();
        src.Add(Line());
        CadDxfWriter.Write(src, P("izvor.dxf")).Success.ShouldBeTrue();

        AssertFailureLeavesStateUnchanged(
            () => CadDxfReader.Read(P("izvor.dxf")).Document!,
            d => CadDxfWriter.Write(d, P("izvor.dxf")));
    }

    [Fact]
    public void Neuspjeh_NepostojecaMapa_NeMijenjaStanje()
        => AssertFailureLeavesStateUnchanged(
            () =>
            {
                var d = new CadDocument();
                d.Add(Line());
                return d;
            },
            d => CadDxfWriter.Write(d, Path.Combine(_dir, "nema", "mape", "x.dxf")));

    [Fact]
    public void Neuspjeh_ZakljucanoOdredisteNaWindowsima_NeMijenjaStanje()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // zakljucana datoteka blokira zamjenu samo na Windowsima
        }

        var dest = P("zakljucano.dxf");
        File.WriteAllText(dest, "stari sadrzaj");
        using var held = new FileStream(dest, FileMode.Open, FileAccess.Read, FileShare.None);

        AssertFailureLeavesStateUnchanged(
            () =>
            {
                var d = new CadDocument();
                d.Add(Line());
                return d;
            },
            d => CadDxfWriter.Write(d, dest));
    }

    // ---- 5. MarkSaved: zastarjela i nemoguca revizija ----------------------------------------------------------------

    [Fact]
    public void MarkSaved_ZastarjelaRevizija_NeCistiDokumentIzmijenjenUMeduvremenu()
    {
        var doc = new CadDocument();
        doc.Add(Line(0));
        var snapshot = doc.Revision;   // kao pisac prije zapisa
        doc.Add(Line(1));              // izmjena TIJEKOM zapisa

        doc.MarkSaved(snapshot);

        doc.SavedRevision.ShouldBe(snapshot);
        doc.IsDirty.ShouldBeTrue();

        doc.MarkSaved(doc.Revision);
        doc.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void MarkSaved_ReviziaVecaOdTrenutne_OdbijaSe_INegativna_Takoder()
    {
        var doc = new CadDocument();
        doc.Add(Line());

        Should.Throw<ArgumentOutOfRangeException>(() => doc.MarkSaved(doc.Revision + 1));
        Should.Throw<ArgumentOutOfRangeException>(() => doc.MarkSaved(-1));
        doc.SavedRevision.ShouldBe(0);
        doc.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void MarkSaved_ManjaOdVecSpremljene_NeVracaSpremljenoUnatrag()
    {
        var doc = new CadDocument();
        doc.Add(Line(0));
        doc.Add(Line(1));
        doc.MarkSaved(doc.Revision);
        var saved = doc.SavedRevision;

        doc.MarkSaved(1);

        doc.SavedRevision.ShouldBe(saved);
        doc.IsDirty.ShouldBeFalse();
    }

    // ---- 6. prelijevanje ---------------------------------------------------------------------------------------------

    [Fact]
    public void RevizijaNaMaksimumu_IzmjenaBacaOverflow_BezTihePromjeneModela()
    {
        var doc = new CadDocument();
        var e = doc.Add(Line());
        doc.AddLayer(new CadLayer("GEO", 3));
        Force(doc, "_revision", long.MaxValue);
        Force(doc, "_savedRevision", long.MaxValue);

        Should.Throw<OverflowException>(() => doc.Add(Line(1)));
        Should.Throw<OverflowException>(() => doc.Remove(e.Id));
        Should.Throw<OverflowException>(() => doc.AddLayer(new CadLayer("NOVI", 1)));
        Should.Throw<OverflowException>(() => doc.UpdateLayer(new CadLayer("GEO", 9)));

        doc.Revision.ShouldBe(long.MaxValue);
        doc.IsDirty.ShouldBeFalse("nista nije promijenjeno, pa ni dirty");
        doc.Entities.Count.ShouldBe(1);
        doc.FindLayer("NOVI").ShouldBeNull();
        doc.FindLayer("GEO")!.ColorIndex.ShouldBe(3);
    }
}
