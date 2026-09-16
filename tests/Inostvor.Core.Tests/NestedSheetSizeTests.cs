using Inostvor.Core.Model.Project;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// N2c, odluka A1: jedno mjesto koje zna ODAKLE dolaze dimenzije lima. Dva slučaja, bez skrivenog fallbacka:
/// lim iz zalihe → uvijek <see cref="SheetStock"/>; virtualni radni okvir (bez zalihe) → vlastita polja.
///
/// Treći ishod je namjerno <c>null</c>, a ne stara kopija: lim čija je zaliha obrisana NEMA valjanu dimenziju
/// i to se mora vidjeti. Kopija koja se persistira je izvedeni podatak koji zastari — isti uzrok kao bug sa
/// zastarjelim `BoundingBox`-om u N2b-2.
/// </summary>
public sealed class NestedSheetSizeTests
{
    [Fact]
    public void LimIzZalihe_UzimaDimenzijeIzZalihe_NeIzVlastitihPolja()
    {
        var stock = new SheetStock { Material = "Čelik", ThicknessMm = 5.0, Width = 2000, Height = 1000 };

        // Namjerno upisane (zastarjele) vrijednosti — ne smiju se uzeti u obzir.
        var sheet = new NestedSheet { SheetStockId = stock.Id, Width = 111, Height = 222 };

        var size = NestedSheetSize.Resolve(sheet, [stock]);

        size!.Value.Width.ShouldBe(2000.0);
        size.Value.Height.ShouldBe(1000.0);
    }

    [Fact]
    public void LimBezZalihe_NemaDimenzije()
    {
        var sheet = new NestedSheet { SheetStockId = Guid.NewGuid(), Width = 111, Height = 222 };

        NestedSheetSize.Resolve(sheet, []).ShouldBeNull();
    }

    [Fact]
    public void VirtualniOkvir_ZadrzavaVlastiteDimenzije()
    {
        var sheet = new NestedSheet { SheetStockId = Guid.Empty, Width = 120, Height = 70 };

        var size = NestedSheetSize.Resolve(sheet, []);

        size!.Value.Width.ShouldBe(120.0);
        size.Value.Height.ShouldBe(70.0);
    }
}
