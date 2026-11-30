using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Geometry.Contours;
using Inostvor.Geometry.Shapes;
using Shouldly;
using Xunit;

namespace Inostvor.Geometry.Tests;

/// <summary>Novi radionički katalog (shop.*): defaulti daju jedan zatvoreni komad, shema ima kote, mjere iz normi su točne.</summary>
public sealed class ShopShapesTests
{
    private static readonly IReadOnlyList<IShapeTemplate> Catalog = ShopShapes.Create();

    private static readonly ShapeCategory[] NewCategories =
    [
        ShapeCategory.RectPlates, ShapeCategory.ShopProfiles, ShapeCategory.Triangles, ShapeCategory.Lugs, ShapeCategory.Links,
        ShapeCategory.Rings, ShapeCategory.Flanges, ShapeCategory.Washers, ShapeCategory.Developments,
    ];

    public static TheoryData<string> AllIds()
    {
        var data = new TheoryData<string>();
        foreach (var t in Catalog)
        {
            data.Add(t.Id);
        }

        return data;
    }

    private static IReadOnlyList<Contour> Contours(IShapeTemplate t, ShapeParameterSet values)
    {
        var built = new ContourBuilder().Build(t.Generate(values), ContourBuildSettings.Default);
        return new ContourClassifier().Classify(built.Contours);
    }

    [Fact]
    public void Katalog_Ima_Najmanje45Oblika_JedinstveneIdISamoNoveKategorije()
    {
        Catalog.Count.ShouldBeGreaterThanOrEqualTo(45);
        Catalog.Select(t => t.Id).Distinct(StringComparer.Ordinal).Count().ShouldBe(Catalog.Count);
        Catalog.All(t => t.Id.StartsWith("shop.", StringComparison.Ordinal)).ShouldBeTrue();
        Catalog.All(t => NewCategories.Contains(t.Category)).ShouldBeTrue();
        foreach (var c in NewCategories)
        {
            Catalog.Any(t => t.Category == c).ShouldBeTrue($"kategorija {c} je prazna");
        }
    }

    [Theory]
    [MemberData(nameof(AllIds))]
    public void Oblik_Defaulti_JedanZatvoreniKomad_UIshodistu(string id)
    {
        var t = Catalog.Single(x => x.Id == id);
        var values = ShapeParameterSet.FromDefaults(t.Parameters);

        t.Validate(values).ShouldBeEmpty();
        var contours = Contours(t, values);
        contours.ShouldNotBeEmpty();
        contours.All(c => c.IsClosed).ShouldBeTrue($"{id}: sve konture moraju biti zatvorene");
        contours.Count(c => c.Kind == ContourKind.Outer).ShouldBe(1, $"{id}: točno jedan vanjski obris");
        contours.Min(c => c.Bounds.MinX).ShouldBe(0.0, 1e-6);
        contours.Min(c => c.Bounds.MinY).ShouldBe(0.0, 1e-6);
    }

    [Theory]
    [MemberData(nameof(AllIds))]
    public void Oblik_ImaShemuSKotama_KojeSuUOkviruOblika(string id)
    {
        var t = Catalog.Single(x => x.Id == id);
        var values = ShapeParameterSet.FromDefaults(t.Parameters);

        t.ShouldBeAssignableTo<IShapeDimensioned>();
        var dims = ((IShapeDimensioned)t).Dimensions(values);
        dims.ShouldNotBeEmpty();
        dims.All(d => !string.IsNullOrWhiteSpace(d.Label)).ShouldBeTrue();

        var contours = Contours(t, values);
        double w = contours.Max(c => c.Bounds.MaxX), h = contours.Max(c => c.Bounds.MaxY);
        var margin = Math.Max(w, h);
        foreach (var d in dims)
        {
            d.X1.ShouldBeInRange(-margin, w + margin, $"{id}: kota {d.Label}");
            d.Y1.ShouldBeInRange(-margin, h + margin, $"{id}: kota {d.Label}");
        }
    }

    [Theory]
    [MemberData(nameof(AllIds))]
    public void Oblik_ParametriImajuOznakuINaziv(string id)
    {
        var t = Catalog.Single(x => x.Id == id);
        t.Parameters.ShouldNotBeEmpty();
        t.Parameters.Select(p => p.Key).Distinct(StringComparer.Ordinal).Count().ShouldBe(t.Parameters.Count);
        t.Parameters.All(p => p.Key.Length <= 3 && !string.IsNullOrWhiteSpace(p.DisplayName)).ShouldBeTrue();
        t.Parameters.Where(p => p.Type == ParameterType.Enum).All(p => p.Choices is { Count: > 1 }).ShouldBeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void PravokutnaPloca_SvakaVrstaKuta_ZatvorenaIIstogOkvira(int type)
    {
        var t = Catalog.Single(x => x.Id == "shop.rect.plate");
        var values = ShapeParameterSet.FromDefaults(t.Parameters).With("T", type).With("r", 15).With("ds", 12).With("d1", 30);

        t.Validate(values).ShouldBeEmpty();
        var contours = Contours(t, values);
        contours.Count.ShouldBe(2);
        contours.All(c => c.IsClosed).ShouldBeTrue();
        var outer = contours.Single(c => c.Kind == ContourKind.Outer);
        outer.Bounds.MaxX.ShouldBe(200.0, 1e-6);
        outer.Bounds.MaxY.ShouldBe(100.0, 1e-6);
    }

    [Fact]
    public void PravokutnaPloca_PojedinacniKutovi_RazliciteVrste()
    {
        var t = Catalog.Single(x => x.Id == "shop.rect.plate");
        var values = ShapeParameterSet.FromDefaults(t.Parameters)
            .With("pc", 1).With("T1", 1).With("k1", 20).With("T2", 2).With("k2", 15).With("T3", 3).With("k3", 10).With("T4", 4).With("k4", 12);

        t.Validate(values).ShouldBeEmpty();
        var contours = Contours(t, values);
        contours.Single().IsClosed.ShouldBeTrue();
    }

    [Fact]
    public void PravokutnaPloca_PrevelikiKutovi_NisuValjani()
    {
        var t = Catalog.Single(x => x.Id == "shop.rect.plate");
        var values = ShapeParameterSet.FromDefaults(t.Parameters).With("T", 1).With("r", 60);
        t.Validate(values).ShouldNotBeEmpty();
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    public void IzrezNaRubu_SveVrste_Zatvorene(int kind, bool both)
    {
        var t = Catalog.Single(x => x.Id == "shop.rect.notch");
        var values = ShapeParameterSet.FromDefaults(t.Parameters).With("v", kind).With("ob", both ? 1 : 0).With("e", 40);
        t.Validate(values).ShouldBeEmpty();
        Contours(t, values).Single().IsClosed.ShouldBeTrue();
    }

    [Fact]
    public void KvadratnaPrirubnica_PoObodu_IVidljivostPolja()
    {
        var t = Catalog.Single(x => x.Id == "shop.fl.square");
        var vis = (IShapeParameterVisibility)t;
        var corners = ShapeParameterSet.FromDefaults(t.Parameters).With("v", 0);
        vis.IsParameterVisible("x", corners).ShouldBeTrue();
        vis.IsParameterVisible("k", corners).ShouldBeFalse();
        vis.IsParameterVisible("ns", corners).ShouldBeFalse();

        // Po obodu, 4 rupe po stranici → 12 rupa + središnji otvor + obris.
        var perimeter = ShapeParameterSet.FromDefaults(t.Parameters).With("v", 1).With("ns", 4);
        vis.IsParameterVisible("ns", perimeter).ShouldBeTrue();
        t.Validate(perimeter).ShouldBeEmpty();
        Contours(t, perimeter).Count.ShouldBe(14);
    }

    [Fact]
    public void SuzenaUsica_RavniDioUzBazu_Zatvorena()
    {
        var t = Catalog.Single(x => x.Id == "shop.lug.tapered");
        foreach (var v in new[] { 0.0, 1.0 })
        {
            var values = ShapeParameterSet.FromDefaults(t.Parameters).With("c", 25).With("v", v);
            t.Validate(values).ShouldBeEmpty();
            var outer = Contours(t, values).Single(c => c.Kind == ContourKind.Outer);
            outer.IsClosed.ShouldBeTrue();
            outer.Bounds.MaxX.ShouldBe(120.0, 1e-6);
        }
    }

    [Fact]
    public void En1092_Dn100Pn16_MjereIzTablice()
    {
        var row = En1092.Row(Array.IndexOf(En1092.Dn, 100), Array.IndexOf(En1092.Pn, 16));
        row.D.ShouldBe(220);
        row.K.ShouldBe(180);
        row.L.ShouldBe(18);
        row.N.ShouldBe(8);
        row.B.ShouldBe(116);
    }

    [Fact]
    public void En1092_SviDnPn_DajuIspravnuPrirubnicu()
    {
        var t = Catalog.Single(x => x.Id == "shop.fl.en1092");
        for (var dn = 0; dn < En1092.Dn.Length; dn++)
        {
            for (var pn = 0; pn < En1092.Pn.Length; pn++)
            {
                var row = En1092.Row(dn, pn);
                (row.K + row.L).ShouldBeLessThan(row.D);
                (row.K - row.L).ShouldBeGreaterThan(row.B);
                var values = ShapeParameterSet.FromDefaults(t.Parameters).With("DN", dn).With("PN", pn);
                Contours(t, values).Count.ShouldBe(row.N + 2);
            }
        }
    }

    [Fact]
    public void Podloska_Din125_M10()
    {
        var t = Catalog.Single(x => x.Id == "shop.wash.norm");
        var values = ShapeParameterSet.FromDefaults(t.Parameters).With("nr", 0).With("M", Array.IndexOf(Washers.M, 10.0));
        var outer = Contours(t, values).Single(c => c.Kind == ContourKind.Outer);
        outer.Bounds.MaxX.ShouldBe(20.0, 1e-6);
    }

    [Fact]
    public void RazvojStosca_DuljinaLukaJednakaOpsegu()
    {
        // Plašt krnjeg stošca: vanjski luk razvoja = π·D1.
        var t = Catalog.Single(x => x.Id == "shop.dev.cone");
        var values = ShapeParameterSet.FromDefaults(t.Parameters);
        var entities = t.Generate(values);
        var arcs = entities.SelectMany(e => e.Segments).OfType<Inostvor.Kernel.Primitives.ArcSeg>().ToList();
        arcs.Max(a => a.Length).ShouldBe(Math.PI * 400.0, 1e-6);
        arcs.Min(a => a.Length).ShouldBe(Math.PI * 200.0, 1e-6);
    }

    [Fact]
    public void RazvojPrijelaza_DonjiBridoviImajuStranicuKvadrata()
    {
        var pts = ShopDevelopments.SquareToRound(400, 250, 300, 8);
        pts[0].DistanceTo(pts[1]).ShouldBe(200.0, 1e-6);
        pts[1].DistanceTo(pts[2]).ShouldBe(400.0, 1e-6);
        pts[2].DistanceTo(pts[3]).ShouldBe(400.0, 1e-6);
        pts[3].DistanceTo(pts[4]).ShouldBe(400.0, 1e-6);
        pts[4].DistanceTo(pts[5]).ShouldBe(200.0, 1e-6);

        // Gornji brid (luk) ima duljinu opsega kruga (poligonalno, n = 8 po četvrtini → blizu π·D).
        double arc = 0;
        for (var i = 6; i < pts.Length - 1; i++)
        {
            arc += pts[i].DistanceTo(pts[i + 1]);
        }

        arc.ShouldBe(Math.PI * 250.0, Math.PI * 250.0 * 0.01);
    }

    [Fact]
    public void Kote_PomaknuteKaoIOblik()
    {
        // Prsten je građen oko (0,0); nakon pomaka u ishodište središte je (r, r) — kota promjera mora krenuti iz središta.
        var t = Catalog.Single(x => x.Id == "shop.ring.ring");
        var values = ShapeParameterSet.FromDefaults(t.Parameters);
        var dia = ((IShapeDimensioned)t).Dimensions(values).First(d => d.Label == "d1");
        dia.X1.ShouldBe(100.0, 1e-6);
        dia.Y1.ShouldBe(100.0, 1e-6);
    }
}
