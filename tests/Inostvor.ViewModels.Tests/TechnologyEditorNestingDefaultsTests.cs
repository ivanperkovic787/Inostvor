using Inostvor.Core.Model.Library;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// N6.0 (D2): editor tehnologije izlaže zadanu marginu i razmak za nove limove. Prazno polje (<c>NaN</c>) = nije
/// zadano = <c>null</c> u zapisu; negativno ili beskonačno blokira Spremi kroz <c>TechnologyEntryValidator</c>.
/// </summary>
public sealed class TechnologyEditorNestingDefaultsTests
{
    private static readonly TechnologyEntry Osnova = new() { Name = "Čelik 5 mm", Material = "Čelik", ThicknessMm = 5.0 };

    [Fact]
    public void NijeZadano_OstajeNullUZapisu()
    {
        var editor = new TechnologyEditorViewModel(Osnova);

        double.IsNaN(editor.EdgeMarginMm).ShouldBeTrue();
        double.IsNaN(editor.PartSpacingMm).ShouldBeTrue();
        editor.ToEntry().EdgeMarginMm.ShouldBeNull();
        editor.ToEntry().PartSpacingMm.ShouldBeNull();
        editor.IsValid.ShouldBeTrue();
    }

    [Fact]
    public void ZadaneVrijednosti_PrezivljavajuUredivanje()
    {
        var editor = new TechnologyEditorViewModel(Osnova with { EdgeMarginMm = 12.0, PartSpacingMm = 4.0 });

        editor.EdgeMarginMm.ShouldBe(12.0);
        editor.PartSpacingMm = 6.5;

        var zapis = editor.ToEntry();
        zapis.EdgeMarginMm.ShouldBe(12.0);
        zapis.PartSpacingMm.ShouldBe(6.5);
        zapis.Settings.ShouldBe(Osnova.Settings, "nova polja NE ulaze u TechnologySettings (otisak dijela)");
    }

    [Fact]
    public void BrisanjeVrijednosti_VracaNull()
    {
        var editor = new TechnologyEditorViewModel(Osnova with { EdgeMarginMm = 12.0 });

        editor.EdgeMarginMm = double.NaN;   // prazan NumberBox

        editor.ToEntry().EdgeMarginMm.ShouldBeNull();
        editor.IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData(-1.0)]
    [InlineData(double.PositiveInfinity)]
    public void NeispravnaVrijednost_BlokiraSpremanje(double vrijednost)
    {
        var editor = new TechnologyEditorViewModel(Osnova) { PartSpacingMm = vrijednost };

        editor.IsValid.ShouldBeFalse();
        editor.ValidationMessage.ShouldContain("Razmak komada");
    }
}
