using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>
/// Identitet stanja (<see cref="CadDocument.StateId"/>) i cistoca (<see cref="CadDocument.IsDirty"/>) uz Undo/Redo:
/// čist je samo stanje čiji je identitet jednak identitetu spremljenog stanja; neevidentirane mutacije brišu povijest.
/// </summary>
public sealed class CadStateIdentityTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-stateid-" + Guid.NewGuid().ToString("N"));

    public CadStateIdentityTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static CadLine Line(double y = 0) => new(0, "0", new CadPoint(0, y), new CadPoint(10, y));

    /// <summary>Dokument s n dužina, označen spremljenim (kao nakon otvaranja).</summary>
    private static CadDocument Saved(int n)
    {
        var doc = new CadDocument();
        for (var i = 0; i < n; i++)
        {
            doc.Add(Line(i));
        }

        doc.MarkSaved(doc.Revision);
        return doc;
    }

    private static int[] Ids(CadDocument doc) => [.. doc.Entities.Select(e => e.Id)];

    [Fact]
    public void BezUndoa_StateId_JednakReviziji()
    {
        var doc = Saved(3);
        doc.StateId.ShouldBe(doc.Revision);

        doc.RemoveRange([doc.Entities[0].Id], "x");
        doc.StateId.ShouldBe(doc.Revision);

        doc.Add(Line(9));
        doc.StateId.ShouldBe(doc.Revision);
    }

    [Fact]
    public void Brisanje_Undo_VracaCisto_Redo_Prljav()
    {
        var doc = Saved(3);
        var id = doc.Entities[1].Id;

        doc.RemoveRange([id], "x");
        doc.IsDirty.ShouldBeTrue();

        doc.Undo();
        doc.IsDirty.ShouldBeFalse();
        doc.Revision.ShouldBe(5);
        doc.SavedRevision.ShouldBe(3);

        doc.Redo();
        doc.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void SpremanjeNakonBrisanja_Undo_Prljav_Redo_Cist()
    {
        var doc = Saved(3);
        doc.RemoveRange([doc.Entities[1].Id], "x");
        doc.MarkSaved(doc.Revision);
        doc.IsDirty.ShouldBeFalse();

        doc.Undo();
        doc.IsDirty.ShouldBeTrue();

        doc.Redo();
        doc.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void UndoPaSpremiPaRedo_CistoSamoUSpremljenomStanju()
    {
        var doc = Saved(3);
        doc.RemoveRange([doc.Entities[1].Id], "x");
        doc.MarkSaved(doc.Revision);
        doc.Undo();
        doc.IsDirty.ShouldBeTrue();

        doc.MarkSaved(doc.Revision);
        doc.IsDirty.ShouldBeFalse();

        doc.Redo();
        doc.IsDirty.ShouldBeTrue();

        doc.Undo();
        doc.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void NovaIzmjenaNakonUndoa_NikadNijeCistaPremaSpremljenom()
    {
        var doc = Saved(3);
        doc.RemoveRange([doc.Entities[1].Id], "x");
        doc.Undo();
        doc.IsDirty.ShouldBeFalse();

        doc.Add(Line(50));

        doc.IsDirty.ShouldBeTrue();
        doc.StateId.ShouldBe(doc.Revision);
        doc.StateId.ShouldNotBe(doc.SavedRevision);
        doc.CanUndo.ShouldBeFalse();
        doc.CanRedo.ShouldBeFalse();
    }

    [Fact]
    public void NovaEvidentiranaRadnjaNakonUndoa_OdsijecaRedo_IOstajePrljava()
    {
        var doc = Saved(3);
        doc.RemoveRange([doc.Entities[0].Id], "a");
        doc.MarkSaved(doc.Revision);
        doc.Undo();

        doc.RemoveRange([doc.Entities[2].Id], "b");

        doc.CanRedo.ShouldBeFalse();
        doc.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void ZastarjeloSpremanje_ZapisanoStanjeJeStanjeNaPocetkuSpremanja()
    {
        var doc = Saved(3);
        doc.RemoveRange([doc.Entities[1].Id], "x");
        var revisionAtStart = doc.Revision;

        doc.Undo();
        doc.MarkSaved(revisionAtStart);

        doc.IsDirty.ShouldBeTrue();

        doc.Redo();
        doc.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void Add_BrisePovijest()
    {
        var doc = Saved(3);
        doc.RemoveRange([doc.Entities[0].Id], "x");
        doc.Undo();
        doc.RemoveRange([doc.Entities[0].Id], "y");
        doc.Undo();
        doc.CanRedo.ShouldBeTrue();

        doc.Add(Line(7));

        doc.CanUndo.ShouldBeFalse();
        doc.CanRedo.ShouldBeFalse();
    }

    [Fact]
    public void AddLayer_NoviSloj_BrisePovijest()
    {
        var doc = Saved(2);
        doc.RemoveRange([doc.Entities[0].Id], "x");

        doc.AddLayer(new CadLayer("GEO", 3));

        doc.CanUndo.ShouldBeFalse();
        doc.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void AddLayer_PostojeciSloj_NeBrisePovijest()
    {
        var doc = Saved(2);
        doc.RemoveRange([doc.Entities[0].Id], "x");
        var revision = doc.Revision;

        doc.AddLayer(new CadLayer("0", 7));

        doc.Revision.ShouldBe(revision);
        doc.CanUndo.ShouldBeTrue();
    }

    [Fact]
    public void UpdateLayer_BrisePovijest()
    {
        var doc = Saved(2);
        doc.RemoveRange([doc.Entities[0].Id], "x");

        doc.UpdateLayer(new CadLayer("0", 5));

        doc.CanUndo.ShouldBeFalse();
        doc.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void RemoveInt_UklanjaIBrisePovijest()
    {
        var doc = Saved(3);
        doc.RemoveRange([doc.Entities[0].Id], "x");

        doc.Remove(doc.Entities[0].Id).ShouldBeTrue();

        doc.CanUndo.ShouldBeFalse();
        doc.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void RemoveInt_Nepostojeci_NeBrisePovijestNiReviziju()
    {
        var doc = Saved(3);
        doc.RemoveRange([doc.Entities[0].Id], "x");
        var revision = doc.Revision;

        doc.Remove(9999).ShouldBeFalse();

        doc.Revision.ShouldBe(revision);
        doc.CanUndo.ShouldBeTrue();
    }

    [Fact]
    public void NakonNeevidentiraneMutacije_StariIdentitetSeNeVraca()
    {
        var doc = Saved(3);
        doc.RemoveRange([doc.Entities[0].Id], "x");
        doc.Undo();
        doc.IsDirty.ShouldBeFalse();
        var savedState = doc.StateId;

        doc.Add(Line(5));
        doc.Remove(doc.Entities[^1].Id).ShouldBeTrue();

        // Sadrzaj je jednak spremljenom, ali put je neevidentiran: sigurna strana je prljavo.
        doc.StateId.ShouldNotBe(savedState);
        doc.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void Ucitavanje_DxfCitacem_DajeCistDokumentBezPovijesti()
    {
        var src = new CadDocument();
        src.Add(Line(0));
        src.Add(Line(5));
        var path = Path.Combine(_dir, "u.dxf");
        CadDxfWriter.Write(src, path).Success.ShouldBeTrue();

        var doc = CadDxfReader.Read(path).Document!;

        doc.IsDirty.ShouldBeFalse();
        doc.StateId.ShouldBe(doc.Revision);
        doc.StateId.ShouldBe(doc.SavedRevision);
        doc.CanUndo.ShouldBeFalse();
        doc.CanRedo.ShouldBeFalse();
    }

    [Fact]
    public void Ucitavanje_SvakiPozivDajeNovuInstancuBezPovijesti()
    {
        var src = new CadDocument();
        src.Add(Line(0));
        src.Add(Line(5));
        var path = Path.Combine(_dir, "u2.dxf");
        CadDxfWriter.Write(src, path).Success.ShouldBeTrue();

        var a = new DxfCadDocumentLoader().Load(path).Document!;
        a.RemoveRange([a.Entities[0].Id], "x");
        var b = new DxfCadDocumentLoader().Load(path).Document!;

        b.ShouldNotBeSameAs(a);
        b.CanUndo.ShouldBeFalse();
        b.IsDirty.ShouldBeFalse();
        Ids(b).Length.ShouldBe(2);
    }

    [Fact]
    public void Prelijevanje_NeevidentiranaMutacijaBacaIPovijestOstaje()
    {
        var doc = Saved(3);
        doc.RemoveRange([doc.Entities[0].Id], "x");
        typeof(CadDocument).GetField("_revision", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(doc, long.MaxValue);

        Should.Throw<OverflowException>(() => doc.Add(Line(1)));

        doc.CanUndo.ShouldBeTrue();
    }
}
