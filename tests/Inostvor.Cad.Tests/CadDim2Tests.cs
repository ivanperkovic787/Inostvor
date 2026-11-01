using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>DIM2: sloj DIMENSION, EXPLODE kota (tekst i strelice kao blokovi), gripovi, izvedbe fonta i skraćena kotna linija polumjera.</summary>
public sealed class CadDim2Tests
{
    private static CadDimension Linear()
        => new(1, "DIMENSION", CadDimKind.Linear, CadDimStyle.Default, new CadPoint(0, 0), new CadPoint(100, 0), new CadPoint(50, 20), default);

    private static CadDimension Radius(double lineStart = 0)
        => new(2, "DIMENSION", CadDimKind.Radius, CadDimStyle.Default, new CadPoint(0, 0), new CadPoint(20, 0), default, default) { LineStart = lineStart };

    [Fact]
    public void DimensionLayer_JeCijan()
    {
        CadDimension.DimensionLayer.Name.ShouldBe("DIMENSION");
        CadDimension.DimensionLayer.ColorIndex.ShouldBe(4);
    }

    [Fact]
    public void Explode_Kote_DajeLinijeStrelicaBlokoveITekstBlok()
    {
        var parts = CadExplode.Of(Linear(), "0");

        parts.ShouldNotBeNull();
        parts.ShouldNotContain(e => e is CadDimension);
        parts.OfType<CadLine>().ShouldNotBeEmpty();
        parts.OfType<CadBlock>().Count(b => b.Kind == CadBlockKind.Arrow).ShouldBe(2);
        parts.OfType<CadBlock>().Count(b => b.Kind == CadBlockKind.Text).ShouldBe(1);
        parts.ShouldAllBe(e => e.Layer == "0");
    }

    [Fact]
    public void Explode_TekstBlok_DajeLinije_ArrowBlokSeNeRazbija()
    {
        var parts = CadExplode.Of(Linear(), "0")!;
        var text = parts.OfType<CadBlock>().Single(b => b.Kind == CadBlockKind.Text);
        var arrow = parts.OfType<CadBlock>().First(b => b.Kind == CadBlockKind.Arrow);

        var lines = CadExplode.Of(text, "L");
        lines.ShouldNotBeNull();
        lines.ShouldNotBeEmpty();
        lines.ShouldAllBe(e => e is CadLine && e.Layer == "L");
        CadExplode.Of(arrow, "0").ShouldBeNull();
        CadExplode.Of(new CadLine(3, "0", default, new CadPoint(1, 1)), "0").ShouldBeNull();
    }

    [Fact]
    public void Block_PomakSePrimjenjujeNaPoteze()
    {
        var block = new CadBlock(5, "0", CadBlockKind.Arrow, [[new CadPoint(0, 0), new CadPoint(1, 0)]]);

        var moved = CadTransforms.Move(block, 10, 5).ShouldBeOfType<CadBlock>();

        moved.Strokes[0][0].ShouldBe(new CadPoint(10, 5));
        moved.Strokes[0][1].ShouldBe(new CadPoint(11, 5));
    }

    [Fact]
    public void Grips_Linija_RastezePocetakIKraj()
    {
        var line = new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(10, 0));

        CadGrips.Of(line).Count.ShouldBe(3);
        var moved = CadGrips.Stretch(line, 0, new CadPoint(-5, 2)).ShouldBeOfType<CadLine>();
        moved.Start.ShouldBe(new CadPoint(-5, 2));
        moved.End.ShouldBe(new CadPoint(10, 0));
        var shifted = CadGrips.Stretch(line, 2, new CadPoint(5, 3)).ShouldBeOfType<CadLine>();
        shifted.Start.ShouldBe(new CadPoint(0, 3));
        shifted.End.ShouldBe(new CadPoint(10, 3));
    }

    [Fact]
    public void Grips_Kruznica_KvadrantMijenjaPolumjer_SredisteMice()
    {
        var circle = new CadCircle(1, "0", new CadPoint(0, 0), 5);

        var bigger = CadGrips.Stretch(circle, 1, new CadPoint(8, 0)).ShouldBeOfType<CadCircle>();
        bigger.Radius.ShouldBe(8, 1e-9);
        var moved = CadGrips.Stretch(circle, 0, new CadPoint(3, 4)).ShouldBeOfType<CadCircle>();
        moved.Center.ShouldBe(new CadPoint(3, 4));
        moved.Radius.ShouldBe(5, 1e-9);
        CadGrips.Stretch(circle, 1, new CadPoint(0, 0)).ShouldBeNull();
    }

    [Fact]
    public void Grips_Kota_TekstSeMiceLijevoDesno_KotnaLinijaGore()
    {
        var dim = Linear();

        CadGrips.Of(dim).Count.ShouldBe(4);
        var text = CadGrips.Stretch(dim, 0, new CadPoint(70, 25)).ShouldBeOfType<CadDimension>();
        text.TextPosition.ShouldBe(new CadPoint(70, 25));
        var line = CadGrips.Stretch(dim, 1, new CadPoint(50, 40)).ShouldBeOfType<CadDimension>();
        line.P3.ShouldBe(new CadPoint(50, 40));
        line.Measurement.ShouldBe(100, 1e-9);
    }

    [Fact]
    public void Grips_Polumjer_PocetakLinijeSeSkracuje()
    {
        var dim = Radius();

        CadGrips.Of(dim).Count.ShouldBe(2);
        var shortened = CadGrips.Stretch(dim, 1, new CadPoint(6, 0)).ShouldBeOfType<CadDimension>();
        shortened.LineStart.ShouldBe(6, 1e-9);
        CadGrips.Stretch(dim, 1, new CadPoint(-4, 0)).ShouldBeOfType<CadDimension>().LineStart.ShouldBe(0, 1e-9);
    }

    [Fact]
    public void Radius_SkracenaLinijaNeIdeDoSredista()
    {
        var full = CadDimGeometry.Build(Radius());
        var shortened = CadDimGeometry.Build(Radius(8));

        MinX(full).ShouldBeLessThan(1.0);
        MinX(shortened).ShouldBeGreaterThanOrEqualTo(8 - 1e-9);
    }

    private static double MinX(CadDimGraphic picture)
        => picture.Lines.Take(picture.BodyLineCount).SelectMany(l => l).Min(p => p.X);

    [Fact]
    public void Font_SirinaIzvedbi()
    {
        var standard = CadStrokeFont.Width("120.5", 2.5, CadDimFont.Standard);
        CadStrokeFont.Width("120.5", 2.5, CadDimFont.Wide).ShouldBeGreaterThan(standard);
        CadStrokeFont.Width("120.5", 2.5, CadDimFont.Narrow).ShouldBeLessThan(standard);
        CadStrokeFont.Width("120.5", 2.5).ShouldBe(standard, 1e-12);
    }

    [Fact]
    public void Font_KurzivNagibaGornjeTocke()
    {
        var upright = CadStrokeFont.Layout("1", 7, default, 0, CadDimFont.Standard);
        var italic = CadStrokeFont.Layout("1", 7, default, 0, CadDimFont.Italic);

        var top = (IReadOnlyList<IReadOnlyList<CadPoint>> s) => s.SelectMany(x => x).MaxBy(p => p.Y);
        top(italic).X.ShouldBeGreaterThan(top(upright).X);
    }

    [Fact]
    public void Stil_NepoznatFontNijeIspravan()
    {
        CadDimStyle.Default.Validate().ShouldBeNull();
        (CadDimStyle.Default with { Font = (CadDimFont)99 }).Validate().ShouldNotBeNull();
    }
}
