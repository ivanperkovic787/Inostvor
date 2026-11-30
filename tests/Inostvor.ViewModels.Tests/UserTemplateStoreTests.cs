using Inostvor.Core.Abstractions;
using Inostvor.ViewModels;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>„Moji predlošci": spremanje u mapu, prijenos (nova instanca čita isto), skrivanje ugrađenih, zadnje mjere, brisanje.</summary>
public sealed class UserTemplateStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-predlosci-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void PraznaMapa_PraznaBiblioteka_SamoZadanaGrupa()
    {
        var store = new UserTemplateStore(_dir);
        store.Templates.ShouldBeEmpty();
        store.HiddenIds.ShouldBeEmpty();
        store.Groups.ShouldBe([UserTemplateStore.DefaultGroup]);
    }

    [Fact]
    public void Oblik_SeSpremaIPonovnoCita()
    {
        var store = new UserTemplateStore(_dir);
        store.AddShape("Nosač 200", "Kupac A", "shop.rect.plate", new Dictionary<string, double> { ["b"] = 200, ["h"] = 80 });

        var reopened = new UserTemplateStore(_dir);
        var t = reopened.Templates.ShouldHaveSingleItem();
        t.Name.ShouldBe("Nosač 200");
        t.Group.ShouldBe("Kupac A");
        t.Kind.ShouldBe(UserTemplateKind.Shape);
        t.TemplateId.ShouldBe("shop.rect.plate");
        t.Values!["b"].ShouldBe(200);
        reopened.Groups.ShouldContain("Kupac A");
    }

    [Fact]
    public void Crtez_SeKopiraUMapu_IBriseSPredloskom()
    {
        var source = Path.Combine(Path.GetTempPath(), "src-" + Guid.NewGuid().ToString("N") + ".dxf");
        File.WriteAllText(source, "0\nEOF\n");
        try
        {
            var store = new UserTemplateStore(_dir);
            var t = store.AddDrawing("Moj crtež", null, source);
            var copy = store.DrawingPath(t);
            copy.ShouldNotBeNull();
            File.Exists(copy).ShouldBeTrue();
            UserTemplateStore.GroupOf(t).ShouldBe(UserTemplateStore.DefaultGroup);

            File.Delete(source);
            File.Exists(copy).ShouldBeTrue(); // biblioteka ne ovisi o originalu

            store.Remove(t.Id).ShouldBeTrue();
            File.Exists(copy).ShouldBeFalse();
            new UserTemplateStore(_dir).Templates.ShouldBeEmpty();
        }
        finally
        {
            if (File.Exists(source))
            {
                File.Delete(source);
            }
        }
    }

    [Fact]
    public void UgradeniOblik_SeSkrivaIVraca_IPamtiSe()
    {
        var store = new UserTemplateStore(_dir);
        store.Hide("shop.ring.ring");
        new UserTemplateStore(_dir).IsHidden("shop.ring.ring").ShouldBeTrue();

        store.Unhide("shop.ring.ring");
        new UserTemplateStore(_dir).IsHidden("shop.ring.ring").ShouldBeFalse();
    }

    [Fact]
    public void ZadnjeMjere_SePamtePoObliku()
    {
        var store = new UserTemplateStore(_dir);
        store.LastValues("shop.lug.straight").ShouldBeNull();
        store.RememberValues("shop.lug.straight", new Dictionary<string, double> { ["b"] = 90 });
        new UserTemplateStore(_dir).LastValues("shop.lug.straight")!["b"].ShouldBe(90);
    }

    [Fact]
    public void OstecenaDatoteka_NeBaca_PraznaBiblioteka()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "templates.json"), "{ ovo nije json");
        var store = new UserTemplateStore(_dir);
        store.Templates.ShouldBeEmpty();
    }

    [Fact]
    public void Nedavno_NajnovijiPrvi_BezDuplikata_Najvise20()
    {
        var store = new UserTemplateStore(_dir);
        store.AddRecent("A", "shop.rect.plate", new Dictionary<string, double> { ["b"] = 100 }, null);
        store.AddRecent("B", "shop.rect.plate", new Dictionary<string, double> { ["b"] = 200 }, null);
        store.AddRecent("A2", "shop.rect.plate", new Dictionary<string, double> { ["b"] = 100 }, null);

        store.Recent.Select(r => r.Name).ShouldBe(["A2", "B"]);
        for (var i = 0; i < 30; i++)
        {
            store.AddRecent("X" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), "shop.ring.ring", new Dictionary<string, double> { ["d1"] = 100 + i }, null);
        }

        var reopened = new UserTemplateStore(_dir);
        reopened.Recent.Count.ShouldBe(UserTemplateStore.RecentCapacity);
        reopened.Recent[0].Name.ShouldBe("X29");
        reopened.Recent[0].Values!["d1"].ShouldBe(129);
    }

    [Fact]
    public void Preimenovanje_IPremjestanje_SePamte()
    {
        var store = new UserTemplateStore(_dir);
        var t = store.AddShape("Staro", null, "shop.rect.plate", new Dictionary<string, double>());
        store.Rename(t.Id, "Novo").ShouldBeTrue();
        store.MoveToGroup(t.Id, "Kupac B").ShouldBeTrue();

        var r = new UserTemplateStore(_dir).Templates.ShouldHaveSingleItem();
        r.Name.ShouldBe("Novo");
        r.Group.ShouldBe("Kupac B");
    }

    [Fact]
    public void UgradeniOblik_KorisnickiNaziv_IVracanjeIzvornog()
    {
        var store = new UserTemplateStore(_dir);
        store.SetAlias("shop.lug.straight", "Moja ušica");
        new UserTemplateStore(_dir).AliasOf("shop.lug.straight").ShouldBe("Moja ušica");

        store.SetAlias("shop.lug.straight", null);
        new UserTemplateStore(_dir).AliasOf("shop.lug.straight").ShouldBeNull();
    }

    [Fact]
    public void Katalog_StariObliciIduUOstalo_NoviUSvojeGrupe()
    {
        ShapeCatalogViewModel.GroupLabel(ShapeCategory.Gears).ShouldBe(ShapeCatalogViewModel.LegacyGroup);
        ShapeCatalogViewModel.IsLegacyCategory(ShapeCategory.Standard).ShouldBeTrue();
        ShapeCatalogViewModel.GroupLabel(ShapeCategory.RectPlates).ShouldBe("Pravokutne ploče");
        ShapeCatalogViewModel.IsLegacyCategory(ShapeCategory.Developments).ShouldBeFalse();
        ShapeCatalogViewModel.ShopGroups.Count.ShouldBe(9);
        ShapeCatalogViewModel.ShopGroups.ShouldNotContain(ShapeCatalogViewModel.LegacyGroup);
        ShapeCatalogViewModel.LegacyGroup.ShouldBe("Ostalo");
        ShapeCatalogViewModel.IsSupersededId("lib.plate.flange8").ShouldBeTrue();
        ShapeCatalogViewModel.IsSupersededId("lib.plate.flangebore12").ShouldBeTrue();
        ShapeCatalogViewModel.IsSupersededId("std.circle").ShouldBeTrue();
        ShapeCatalogViewModel.IsSupersededId("lib.plate.flange.hex").ShouldBeFalse();
        ShapeCatalogViewModel.IsSupersededId("lib.prof.arrow").ShouldBeFalse();
    }

    [Theory]
    [InlineData("lib.prof.c", ShapeCategory.Profiles, "Profili")]
    [InlineData("shop.prof.h", ShapeCategory.ShopProfiles, "Profili")]
    [InlineData("shop.prof.cross", ShapeCategory.ShopProfiles, "Ostalo")]
    [InlineData("lib.prof.comb", ShapeCategory.Profiles, "Ostalo")]
    [InlineData("lib.prof.latincross", ShapeCategory.Profiles, "Ostalo")]
    [InlineData("lib.prof.step", ShapeCategory.Profiles, "Ostalo")]
    [InlineData("lib.prof.notch", ShapeCategory.Profiles, "Ostalo")]
    public void Profili_SamoStvarniProfili_KrizeviCesaljStepeniceUOstalo(string id, ShapeCategory category, string group)
    {
        var template = Substitute.For<IShapeTemplate>();
        template.Id.Returns(id);
        template.Category.Returns(category);

        ShapeCatalogViewModel.GroupFor(template).ShouldBe(group);
    }
}
