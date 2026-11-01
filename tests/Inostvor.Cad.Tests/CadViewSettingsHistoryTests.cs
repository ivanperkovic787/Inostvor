using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Promjena postavki crtanja je korak Undo/Redo-a koji ne mijenja sadržaj ni oznaku „izmijenjeno“.</summary>
public sealed class CadViewSettingsHistoryTests
{
    private static readonly CadViewSettings Off = new(true, true, false, false, false, CadSnapKinds.Endpoint);

    private static readonly CadViewSettings Ortho = Off with { Ortho = true };

    private static CadLine Line() => new(0, "0", new CadPoint(0, 0), new CadPoint(10, 0));

    [Fact]
    public void Postavka_JeKorakPovijesti_UndoRedoVracajuVrijednosti_BezPrljanja()
    {
        var doc = new CadDocument();

        doc.RecordViewSettings(Off, Ortho, "Ortho uključen");

        doc.CanUndo.ShouldBeTrue();
        doc.UndoDescription.ShouldBe("Ortho uključen");
        doc.IsDirty.ShouldBeFalse();

        doc.Undo();
        doc.RestoredViewSettings.ShouldBe(Off);
        doc.IsDirty.ShouldBeFalse();

        doc.Redo();
        doc.RestoredViewSettings.ShouldBe(Ortho);
        doc.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void BezPromjene_NemaKoraka()
    {
        var doc = new CadDocument();

        doc.RecordViewSettings(Off, Off, "nista");

        doc.CanUndo.ShouldBeFalse();
    }

    [Fact]
    public void UndoEntiteta_NeVracaPostavke()
    {
        var doc = new CadDocument();
        doc.ApplyEdit([], [Line()], [], "crtanje");
        doc.RecordViewSettings(Off, Ortho, "Ortho uključen");

        doc.Undo(); // postavka
        doc.Undo(); // crtanje

        doc.RestoredViewSettings.ShouldBeNull();
        doc.Entities.Count.ShouldBe(0);
    }

    [Fact]
    public void PostavkaNakonIzmjene_CrtezOstajeIzmijenjen_UndoPostavkeGaNeCisti()
    {
        var doc = new CadDocument();
        doc.ApplyEdit([], [Line()], [], "crtanje");
        doc.IsDirty.ShouldBeTrue();

        doc.RecordViewSettings(Off, Ortho, "Ortho uključen");
        doc.IsDirty.ShouldBeTrue();

        doc.Undo();
        doc.IsDirty.ShouldBeTrue();
        doc.Entities.Count.ShouldBe(1);
    }

    [Fact]
    public void RedoOstajeValjanNakonPostavke()
    {
        var doc = new CadDocument();
        doc.ApplyEdit([], [Line()], [], "crtanje");
        doc.Undo();

        doc.RecordViewSettings(Off, Ortho, "Ortho uključen");
        doc.CanRedo.ShouldBeTrue();

        doc.Redo();
        doc.Entities.Count.ShouldBe(1);
    }
}
