using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>
/// Izmjene tablice slojeva i stilova kotiranja s opisom ulaze u povijest (Undo/Redo) zajedno s entitetima koje povlače; bez opisa
/// (čitač datoteke) ostaju neevidentirane i brišu povijest. Kota nosi vlastitu kopiju stila, pa se jedna kota može razlikovati od stila.
/// </summary>
public sealed class CadTableHistoryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-tablehist-" + Guid.NewGuid().ToString("N"));

    public CadTableHistoryTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        Directory.Delete(_dir, recursive: true);
    }

    private static CadLine Line(string layer = "0") => new(0, layer, new CadPoint(0, 0), new CadPoint(10, 0));

    private static CadDimension Dim(CadDimStyle style)
        => new(0, "0", CadDimKind.Linear, style, new CadPoint(0, 0), new CadPoint(100, 0), new CadPoint(50, 10), default);

    [Fact]
    public void AddLayer_SOpisom_UndoUklanjaSloj_RedoGaVraca()
    {
        var doc = new CadDocument();

        doc.AddLayer(new CadLayer("RAD"), "Novi sloj: RAD");

        doc.CanUndo.ShouldBeTrue();
        doc.UndoDescription.ShouldBe("Novi sloj: RAD");
        doc.IsDirty.ShouldBeTrue();

        doc.Undo();
        doc.FindLayer("RAD").ShouldBeNull();
        doc.CanRedo.ShouldBeTrue();
        doc.IsDirty.ShouldBeFalse();

        doc.Redo();
        doc.FindLayer("RAD").ShouldNotBeNull();
        doc.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void AddLayer_BezOpisa_BrisePovijest()
    {
        var doc = new CadDocument();
        doc.ApplyEdit([], [Line()], [], "crtanje");
        doc.CanUndo.ShouldBeTrue();

        doc.AddLayer(new CadLayer("CITAC"));

        doc.CanUndo.ShouldBeFalse();
    }

    [Fact]
    public void RenameLayer_SOpisom_UndoVracaNazivSlojaIEntiteta()
    {
        var doc = new CadDocument();
        doc.AddLayer(new CadLayer("STARI"));
        doc.Add(Line("STARI"));

        doc.RenameLayer("STARI", "NOVI", "Preimenovanje sloja: STARI").ShouldBeNull();
        doc.Entities.Single().Layer.ShouldBe("NOVI");

        doc.Undo();
        doc.FindLayer("STARI").ShouldNotBeNull();
        doc.FindLayer("NOVI").ShouldBeNull();
        doc.Entities.Single().Layer.ShouldBe("STARI");

        doc.Redo();
        doc.FindLayer("NOVI").ShouldNotBeNull();
        doc.Entities.Single().Layer.ShouldBe("NOVI");
    }

    [Fact]
    public void UpdateLayer_SOpisom_UndoVracaStaruBoju()
    {
        var doc = new CadDocument();
        doc.AddLayer(new CadLayer("RAD", 3));

        doc.UpdateLayer(new CadLayer("RAD", 5), "Sloj: RAD");
        doc.FindLayer("RAD")!.ColorIndex.ShouldBe(5);

        doc.Undo();
        doc.FindLayer("RAD")!.ColorIndex.ShouldBe(3);
        doc.Redo();
        doc.FindLayer("RAD")!.ColorIndex.ShouldBe(5);
    }

    [Fact]
    public void RemoveLayer_SOpisom_UndoVracaSloj()
    {
        var doc = new CadDocument();
        doc.AddLayer(new CadLayer("PRAZAN"));

        doc.RemoveLayer("PRAZAN", "Brisanje sloja: PRAZAN").ShouldBeNull();
        doc.FindLayer("PRAZAN").ShouldBeNull();

        doc.Undo();
        doc.FindLayer("PRAZAN").ShouldNotBeNull();
    }

    [Fact]
    public void Povijest_MijesaEntiteteISlojeve_UndoRedoPoRedu()
    {
        var doc = new CadDocument();
        doc.ApplyEdit([], [Line()], [], "crtanje");
        doc.AddLayer(new CadLayer("RAD"), "Novi sloj: RAD");
        doc.ApplyEdit([], [Line("RAD")], [], "crtanje 2");

        doc.Undo();
        doc.Entities.Count.ShouldBe(1);
        doc.FindLayer("RAD").ShouldNotBeNull();

        doc.Undo();
        doc.FindLayer("RAD").ShouldBeNull();
        doc.Entities.Count.ShouldBe(1);

        doc.Undo();
        doc.Entities.Count.ShouldBe(0);

        doc.Redo();
        doc.Redo();
        doc.FindLayer("RAD").ShouldNotBeNull();
        doc.Redo();
        doc.Entities.Count.ShouldBe(2);
        doc.Entities[1].Layer.ShouldBe("RAD");
    }

    [Fact]
    public void UpdateDimStyle_BezOsvjezavanjaKota_KoteZadrzavajuSvojeVrijednosti_UndoVracaStil()
    {
        var doc = new CadDocument();
        doc.Add(Dim(CadDimStyle.Default));

        var changed = CadDimStyle.Default with { OverallScale = 2 };
        doc.UpdateDimStyle(changed, "DIMSCALE = 2", refreshDimensions: false).ShouldBeNull();

        doc.FindDimStyle(CadDimStyle.DefaultName)!.OverallScale.ShouldBe(2);
        doc.Entities.OfType<CadDimension>().Single().Style.OverallScale.ShouldBe(1);

        doc.Undo();
        doc.FindDimStyle(CadDimStyle.DefaultName)!.OverallScale.ShouldBe(1);
        doc.Redo();
        doc.FindDimStyle(CadDimStyle.DefaultName)!.OverallScale.ShouldBe(2);
    }

    [Fact]
    public void UpdateDimStyle_SOsvjezavanjem_MijenjaKote_UndoIhVraca()
    {
        var doc = new CadDocument();
        doc.Add(Dim(CadDimStyle.Default));

        doc.UpdateDimStyle(CadDimStyle.Default with { TextHeight = 9 }, "Stil kotiranja: ISO-25").ShouldBeNull();
        doc.Entities.OfType<CadDimension>().Single().Style.TextHeight.ShouldBe(9);

        doc.Undo();
        doc.Entities.OfType<CadDimension>().Single().Style.TextHeight.ShouldBe(CadDimStyle.Default.TextHeight);
        doc.FindDimStyle(CadDimStyle.DefaultName)!.TextHeight.ShouldBe(CadDimStyle.Default.TextHeight);
    }

    [Fact]
    public void AddDimStyle_SOpisom_UndoUklanjaStil()
    {
        var doc = new CadDocument();

        doc.AddDimStyle(new CadDimStyle("MALI") { TextHeight = 1.5 }, "Novi stil kotiranja: MALI");
        doc.FindDimStyle("MALI").ShouldNotBeNull();

        doc.Undo();
        doc.FindDimStyle("MALI").ShouldBeNull();
        doc.Redo();
        doc.FindDimStyle("MALI").ShouldNotBeNull();
    }

    [Fact]
    public void Dxf_VrijednostiKotePoKoti_PreziveSpremanje()
    {
        var doc = new CadDocument();
        var own = CadDimStyle.Default with { OverallScale = 2, LinearScale = 0.5, TextHeight = 7, Prefix = "~", Decimals = 4 };
        doc.Add(Dim(CadDimStyle.Default));
        doc.Add(Dim(own));

        var path = Path.Combine(_dir, "po-koti.dxf");
        CadDxfWriter.Write(doc, path).Success.ShouldBeTrue();
        var read = CadDxfReader.Read(path);
        read.Success.ShouldBeTrue(read.Error);

        var dims = read.Document!.Entities.OfType<CadDimension>().ToList();
        dims.Count.ShouldBe(2);
        dims.Count(d => d.Style.OverallScale == 1 && d.Style.TextHeight == CadDimStyle.Default.TextHeight).ShouldBe(1);
        var custom = dims.Single(d => d.Style.OverallScale == 2);
        custom.Style.LinearScale.ShouldBe(0.5, 1e-9);
        custom.Style.TextHeight.ShouldBe(7, 1e-9);
        custom.Style.Prefix.ShouldBe("~");
        custom.Style.Decimals.ShouldBe(4);
    }
}
