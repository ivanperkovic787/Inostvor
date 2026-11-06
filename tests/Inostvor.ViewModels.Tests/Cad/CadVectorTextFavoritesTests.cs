using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>Favoriti/Stencil fontovi u kartici Vector Text: oznaka, filtar popisa i obavijest za spremanje.</summary>
public sealed class CadVectorTextFavoritesTests
{
    private static CadVectorTextSettings Make()
    {
        var s = new CadVectorTextSettings();
        s.Families = ["Arial", "Impact", "Stencil", "Verdana"];
        s.Family = "Impact";
        return s;
    }

    [Fact]
    public void Oznacavanje_trenutnog_fonta_dodaje_ga_u_favorite_i_javlja_promjenu()
    {
        var s = Make();
        var calls = 0;
        s.FavoritesChanged += (_, _) => calls++;

        s.IsFavorite = true;

        s.IsFavorite.ShouldBeTrue();
        s.Favorites.ShouldBe(["Impact"]);
        calls.ShouldBe(1);

        s.IsFavorite = false;
        s.Favorites.ShouldBeEmpty();
        calls.ShouldBe(2);
    }

    [Fact]
    public void Samo_favoriti_filtrira_popis_ali_zadrzava_trenutni_font()
    {
        var s = Make();
        s.SetFavorites(["Stencil", "Verdana"]);

        s.FavoritesOnly = true;

        s.VisibleFamilies.ShouldBe(["Impact", "Stencil", "Verdana"]);

        s.FavoritesOnly = false;
        s.VisibleFamilies.Count.ShouldBe(4);
    }

    [Fact]
    public void Ucitavanje_favorita_ne_javlja_promjenu_za_spremanje_i_ne_razlikuje_velika_slova()
    {
        var s = Make();
        var calls = 0;
        s.FavoritesChanged += (_, _) => calls++;

        s.SetFavorites(["IMPACT", " ", "stencil"]);

        calls.ShouldBe(0);
        s.IsFavorite.ShouldBeTrue();
        s.Favorites.Count.ShouldBe(2);
    }

    [Fact]
    public void Prazan_odabir_iz_filtriranog_popisa_ne_brise_trenutni_font()
    {
        var s = Make();

        s.Family = null!;

        s.Family.ShouldBe("Impact");
    }
}
