using Inostvor.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Vector Text kao jedan objekt: stvaranje, preslikavanja (okvir), ponovna gradnja iz parametara, razbijanje.</summary>
public sealed class CadVectorTextObjectTests
{
    private const double Tol = 1e-6;

    private sealed class SquareSource : ICadGlyphSource
    {
        public IReadOnlyList<string> Families { get; } = ["Fake"];

        public CadGlyphOutline? GetOutline(string family, char ch)
        {
            if (ch != 'A')
            {
                return null;
            }

            IReadOnlyList<CadPoint> shape = [new(0, 0), new(0.6, 0), new(0.6, 1), new(0, 1), new(0, 0)];
            return new CadGlyphOutline([shape], 0.8);
        }
    }

    private static CadVectorTextSpec Spec(string text = "AA", double height = 10)
        => new(text, "Fake", height, 1.0, CadVectorTextMode.Straight, CadTextAlignment.Left);

    private static CadVectorTextObject Make(string text = "AA", double height = 10)
        => CadVectorTextObject.Create(new SquareSource(), Spec(text, height), "0", new CadPoint(5, 5), new CadPoint(1, 0), new CadPoint(0, 1), out _).ShouldNotBeNull();

    [Fact]
    public void Stvaranje_daje_zatvorene_konture_na_polozaju_okvira()
    {
        var t = Make();

        t.Contours.Count.ShouldBe(2);
        t.Contours.ShouldAllBe(c => c.Count == 4);
        t.Bounds.MinX.ShouldBe(5, Tol);
        t.Bounds.MinY.ShouldBe(5, Tol);
        t.Bounds.MaxY.ShouldBe(15, Tol);
        t.TypeName.ShouldBe("VTEXT");
    }

    [Fact]
    public void Ravan_tekst_pretvoren_u_tekst_na_krivulji_ne_zadrzava_stari_pomak_a_povratak_ide_na_donji_lijevi_kut()
    {
        var straight = Make("AA"); // okvir u (5, 5)
        var line = new CadLine(0, "0", new CadPoint(0, 100), new CadPoint(200, 100));
        var spec = straight.Spec with { Mode = CadVectorTextMode.Curve, Curve = line, Placement = CadTextPlacement.Above, Alignment = CadTextAlignment.Left };

        var curved = straight.RegenerateWithMode(new SquareSource(), spec, out var failure).ShouldNotBeNull(failure);

        curved.Origin.X.ShouldBe(0, Tol);
        curved.Origin.Y.ShouldBe(0, Tol);
        curved.Bounds.MinY.ShouldBeGreaterThanOrEqualTo(99); // tekst leži uz krivulju (y = 100), ne uz stari položaj (y = 5)

        var back = curved.RegenerateWithMode(new SquareSource(), curved.Spec with { Mode = CadVectorTextMode.Straight, Curve = null }, out failure).ShouldNotBeNull(failure);
        back.Origin.Y.ShouldBe(curved.Bounds.MinY, Tol);
        back.Bounds.MinY.ShouldBe(curved.Bounds.MinY, Tol);
    }

    [Fact]
    public void Tekst_na_krivulji_promjenom_krivulje_ide_na_novu_krivulju()
    {
        var first = new CadLine(0, "0", new CadPoint(0, 100), new CadPoint(200, 100));
        var spec = Spec("AA") with { Mode = CadVectorTextMode.Curve, Curve = first, Placement = CadTextPlacement.Above, Alignment = CadTextAlignment.Left };
        var onFirst = Make("AA").RegenerateWithMode(new SquareSource(), spec, out var failure).ShouldNotBeNull(failure);
        var second = new CadLine(0, "0", new CadPoint(0, 500), new CadPoint(200, 500));

        var moved = onFirst.RegenerateWithMode(new SquareSource(), onFirst.Spec with { Curve = second }, out failure).ShouldNotBeNull(failure);

        moved.Bounds.MinY.ShouldBeGreaterThanOrEqualTo(499);
    }

    [Fact]
    public void Znak_kojeg_font_nema_daje_neuspjeh_s_razlogom()
    {
        var t = CadVectorTextObject.Create(new SquareSource(), Spec("AB"), "0", new CadPoint(0, 0), new CadPoint(1, 0), new CadPoint(0, 1), out var failure);

        t.ShouldBeNull();
        failure.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public void Pomak_cuva_parametre_i_pomice_okvir_i_konture()
    {
        var t = Make();

        var moved = (CadVectorTextObject)CadTransforms.Move(t, 10, -3)!;

        moved.Spec.ShouldBe(t.Spec);
        moved.Origin.X.ShouldBe(15, Tol);
        moved.Origin.Y.ShouldBe(2, Tol);
        moved.Bounds.MinX.ShouldBe(t.Bounds.MinX + 10, Tol);
        moved.Bounds.MinY.ShouldBe(t.Bounds.MinY - 3, Tol);
    }

    [Fact]
    public void Zakret_i_zrcaljenje_ostavljaju_tekst_ponovno_izgradivim()
    {
        var t = Make();
        var source = new SquareSource();

        var rotated = (CadVectorTextObject)CadTransforms.Rotate(t, new CadPoint(0, 0), Math.PI / 2)!;
        var mirrored = (CadVectorTextObject)CadTransforms.Mirror(t, new CadPoint(0, 0), new CadPoint(0, 1))!;

        foreach (var moved in new[] { rotated, mirrored })
        {
            var rebuilt = moved.Regenerate(source, moved.Spec, out var failure).ShouldNotBeNull(failure);
            rebuilt.Contours.Count.ShouldBe(moved.Contours.Count);
            for (var i = 0; i < moved.Contours.Count; i++)
            {
                for (var k = 0; k < moved.Contours[i].Count; k++)
                {
                    rebuilt.Contours[i][k].X.ShouldBe(moved.Contours[i][k].X, Tol);
                    rebuilt.Contours[i][k].Y.ShouldBe(moved.Contours[i][k].Y, Tol);
                }
            }
        }
    }

    [Fact]
    public void Mjerilo_skalira_konture_i_cuva_parametre()
    {
        var t = Make();

        var scaled = (CadVectorTextObject)CadTransforms.Scale(t, new CadPoint(5, 5), 2)!;

        scaled.Spec.ShouldBe(t.Spec);
        (scaled.Bounds.MaxY - scaled.Bounds.MinY).ShouldBe(20, Tol);
    }

    [Fact]
    public void Ponovna_gradnja_s_novim_parametrima_cuva_id_i_okvir()
    {
        var t = Make() with { Id = 7 };

        var bigger = t.Regenerate(new SquareSource(), t.Spec with { Height = 20 }, out _).ShouldNotBeNull();

        bigger.Id.ShouldBe(7);
        bigger.Origin.ShouldBe(t.Origin);
        (bigger.Bounds.MaxY - bigger.Bounds.MinY).ShouldBe(20, Tol);
    }

    [Fact]
    public void Dva_retka_su_jedan_ispod_drugog_s_razmakom_redaka()
    {
        var t = Make("A\nA");

        t.Contours.Count.ShouldBe(2);
        var firstMinY = t.Contours[0].Min(p => p.Y);
        var secondMinY = t.Contours[1].Min(p => p.Y);
        (firstMinY - secondMinY).ShouldBe(CadVectorText.LineSpacingFactor * 10, Tol);
    }

    [Fact]
    public void Razmak_u_tekstu_pomice_sljedece_slovo_iako_font_nema_obris_razmaka()
    {
        var t = Make("A A");

        t.Contours.Count.ShouldBe(2);
        t.Bounds.MaxX.ShouldBe(5 + 8 + 3 + 6, Tol); // slovo (8) + razmak (3) + slovo (širina 6) od početka 5
    }

    [Fact]
    public void Visereci_tekst_u_okviru_popunjava_okvir_po_visini()
    {
        var spec = Spec("A\nA") with { Mode = CadVectorTextMode.Box, BoxWidth = 100, BoxHeight = 30 };
        var t = CadVectorTextObject.Create(new SquareSource(), spec, "0", new CadPoint(0, 0), new CadPoint(1, 0), new CadPoint(0, 1), out _).ShouldNotBeNull();

        t.Bounds.MinY.ShouldBe(0, Tol);
        t.Bounds.MaxY.ShouldBe(30, Tol);
    }

    [Theory]
    [InlineData(CadBoxMargin.None, 0.0, 100.0)]
    [InlineData(CadBoxMargin.Normal, 10.0, 90.0)]
    [InlineData(CadBoxMargin.Wide, 20.0, 80.0)]
    public void Margina_smjesta_tekst_u_sredinu_okvira(CadBoxMargin margin, double expectedMinX, double expectedMaxX)
    {
        var spec = Spec("A") with { Mode = CadVectorTextMode.Box, BoxWidth = 100, BoxHeight = 100, Stretch = true, Margin = margin };
        var t = CadVectorTextObject.Create(new SquareSource(), spec, "0", new CadPoint(0, 0), new CadPoint(1, 0), new CadPoint(0, 1), out _).ShouldNotBeNull();

        t.Bounds.MinX.ShouldBe(expectedMinX, Tol);
        t.Bounds.MaxX.ShouldBe(expectedMaxX, Tol);
        t.Bounds.MinY.ShouldBe(expectedMinX, Tol);
        t.Bounds.MaxY.ShouldBe(expectedMaxX, Tol);
    }

    private static CadVectorTextObject InBox(string text, double width, double height, CadBoxVerticalStretch v = CadBoxVerticalStretch.None, CadBoxHorizontalStretch h = CadBoxHorizontalStretch.None)
        => CadVectorTextObject.Create(
            new SquareSource(),
            Spec(text) with { Mode = CadVectorTextMode.Box, BoxWidth = width, BoxHeight = height, VerticalStretch = v, HorizontalStretch = h },
            "0",
            new CadPoint(0, 0),
            new CadPoint(1, 0),
            new CadPoint(0, 1),
            out _).ShouldNotBeNull();

    [Fact]
    public void Bez_rastezanja_tekst_ostaje_prirodne_sirine()
    {
        var t = InBox("AAA", 1000, 10);

        t.Bounds.MaxX.ShouldBe(22, Tol);
        t.Bounds.MaxY.ShouldBe(10, Tol);
    }

    [Fact]
    public void Kerning_razmice_slova_do_ruba_okvira_bez_promjene_visine()
    {
        var t = InBox("AAA", 1000, 10, h: CadBoxHorizontalStretch.Kerning);

        t.Bounds.MinX.ShouldBe(0, Tol);
        t.Bounds.MaxX.ShouldBe(1000, 1e-3);
        t.Bounds.MaxY.ShouldBe(10, Tol);
    }

    [Fact]
    public void Razmaci_rijeci_ispunjavaju_sirinu_a_slova_ostaju_ista()
    {
        var t = InBox("A A", 1000, 10, h: CadBoxHorizontalStretch.WordSpace);

        t.Bounds.MaxX.ShouldBe(1000, 1e-3);
        t.Contours.Count.ShouldBe(2);
        (t.Contours[0].Max(p => p.X) - t.Contours[0].Min(p => p.X)).ShouldBe(6, Tol); // slovo je i dalje široko 6
    }

    [Fact]
    public void Velicina_znakova_rasteze_slova_po_sirini()
    {
        var t = InBox("AAA", 1000, 10, h: CadBoxHorizontalStretch.CharSize);

        t.Bounds.MaxX.ShouldBe(1000, 1e-3);
        t.Bounds.MaxY.ShouldBe(10, Tol);
        (t.Contours[0].Max(p => p.X) - t.Contours[0].Min(p => p.X)).ShouldBeGreaterThan(6);
    }

    [Fact]
    public void Okomito_rastezanje_znakova_ispunjava_visinu()
    {
        var plain = InBox("AAA", 22, 100);
        var stretched = InBox("AAA", 22, 100, v: CadBoxVerticalStretch.Characters);

        plain.Bounds.MaxY.ShouldBe(10, Tol);
        stretched.Bounds.MaxY.ShouldBe(100, 1e-3);
        stretched.Bounds.MaxX.ShouldBe(22, 1e-3);
    }

    [Fact]
    public void Razmak_redaka_ispunjava_visinu_a_slova_ostaju_ista()
    {
        var t = InBox("A\nA", 6, 100, v: CadBoxVerticalStretch.LineSpace);

        t.Bounds.MinY.ShouldBe(0, 1e-3);
        t.Bounds.MaxY.ShouldBe(100, 1e-3);
        (t.Contours[0].Min(p => p.Y) - t.Contours[1].Min(p => p.Y)).ShouldBe(90, 1e-3);
        (t.Contours[0].Max(p => p.Y) - t.Contours[0].Min(p => p.Y)).ShouldBe(10, 1e-3);
    }

    [Fact]
    public void Tekst_na_krivulji_odbija_vise_redaka()
    {
        var curve = new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 0));
        var spec = Spec("A\nA") with { Mode = CadVectorTextMode.Curve, Curve = curve };

        var t = CadVectorTextObject.Create(new SquareSource(), spec, "0", new CadPoint(0, 0), new CadPoint(1, 0), new CadPoint(0, 1), out var failure);

        t.ShouldBeNull();
        failure.ShouldNotBeNull().ShouldContain("jedan redak");
    }

    [Fact]
    public void Razbijanje_daje_zatvorene_polilinije_a_ne_dužine()
    {
        var t = Make();

        var exploded = CadExplode.Of(t, "0").ShouldNotBeNull();

        exploded.Count.ShouldBe(2);
        exploded.ShouldAllBe(e => e is CadPolyline && ((CadPolyline)e).Closed);
    }
}
