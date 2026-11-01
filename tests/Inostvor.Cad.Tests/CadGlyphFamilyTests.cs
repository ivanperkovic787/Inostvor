using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Sistemski (TrueType) fontovi kota: obrisi iz <see cref="ICadGlyphSource"/> te povratak na ugrađeni jednolinijski font.</summary>
public sealed class CadGlyphFamilyTests
{
    private const string Family = "TestFamily";

    /// <summary>Znakovi A i B su kvadrati 0,5×1 s pomakom 0,6; svi drugi znakovi nisu dostupni.</summary>
    private sealed class FakeSource : ICadGlyphSource
    {
        public IReadOnlyList<string> Families => [Family];

        public CadGlyphOutline? GetOutline(string family, char ch)
        {
            if (family != Family || ch is not ('A' or 'B'))
            {
                return null;
            }

            IReadOnlyList<CadPoint> square = [new(0, 0), new(0.5, 0), new(0.5, 1), new(0, 1), new(0, 0)];
            return new CadGlyphOutline([square], 0.6);
        }
    }

    private static T WithSource<T>(Func<T> action)
    {
        var previous = CadGlyphs.Source;
        CadGlyphs.Source = new FakeSource();
        try
        {
            return action();
        }
        finally
        {
            CadGlyphs.Source = previous;
        }
    }

    [Fact]
    public void Width_ObitaljaIzIzvora_KoristiAdvanceEmova()
    {
        var width = WithSource(() => CadStrokeFont.Width("AB", 10, CadDimFont.Standard, Family));

        width.ShouldBe(12, 1e-9); // (0,6 + 0,6) · visina 10
    }

    [Fact]
    public void Width_IzvedbaFontaMnoziSirinu()
    {
        var standard = WithSource(() => CadStrokeFont.Width("AB", 10, CadDimFont.Standard, Family));
        var wide = WithSource(() => CadStrokeFont.Width("AB", 10, CadDimFont.Wide, Family));

        wide.ShouldBe(standard * CadStrokeFont.WidthFactor(CadDimFont.Wide), 1e-9);
    }

    [Fact]
    public void Width_NepoznatZnak_VracaUgradjeniFont()
    {
        var builtIn = CadStrokeFont.Width("AZ", 10, CadDimFont.Standard);

        var width = WithSource(() => CadStrokeFont.Width("AZ", 10, CadDimFont.Standard, Family)); // Z izvor ne zna

        width.ShouldBe(builtIn, 1e-9);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Width_BezObitelji_UvijekUgradjeniFont(string? family)
    {
        var builtIn = CadStrokeFont.Width("AB", 10, CadDimFont.Standard);

        var width = WithSource(() => CadStrokeFont.Width("AB", 10, CadDimFont.Standard, family));

        width.ShouldBe(builtIn, 1e-9);
    }

    [Fact]
    public void Width_BezIzvora_UgradjeniFontBezIznimke()
    {
        var previous = CadGlyphs.Source;
        CadGlyphs.Source = null;
        try
        {
            CadStrokeFont.Width("AB", 10, CadDimFont.Standard, Family)
                .ShouldBe(CadStrokeFont.Width("AB", 10, CadDimFont.Standard), 1e-9);
        }
        finally
        {
            CadGlyphs.Source = previous;
        }
    }

    [Fact]
    public void Layout_ObitaljaIzIzvora_CentrirajeBlokOkoSredista()
    {
        var strokes = WithSource(() => CadStrokeFont.Layout("A", 10, new CadPoint(100, 50), 0, CadDimFont.Standard, Family));

        strokes.Count.ShouldBe(1); // jedna kontura
        var xs = strokes[0].Select(p => p.X).ToList();
        var ys = strokes[0].Select(p => p.Y).ToList();
        // širina bloka 0,6·10 = 6, visina 10, središte (100, 50)
        xs.Min().ShouldBe(97, 1e-9);
        xs.Max().ShouldBe(102, 1e-9); // znak je 0,5 širok unutar advancea 0,6
        ys.Min().ShouldBe(45, 1e-9);
        ys.Max().ShouldBe(55, 1e-9);
    }

    [Fact]
    public void Layout_ZakretOko90Stupnjeva_ZamjenjujeOsi()
    {
        var strokes = WithSource(() => CadStrokeFont.Layout("A", 10, new CadPoint(0, 0), Math.PI / 2, CadDimFont.Standard, Family));

        var xs = strokes[0].Select(p => p.X).ToList();
        var ys = strokes[0].Select(p => p.Y).ToList();
        xs.Min().ShouldBe(-5, 1e-9);
        xs.Max().ShouldBe(5, 1e-9);
        ys.Min().ShouldBe(-3, 1e-9);
        ys.Max().ShouldBe(2, 1e-9);
    }

    [Fact]
    public void DimStyle_ZadanaObitelj_JePrazna()
        => CadDimStyle.Default.FontFamily.ShouldBeEmpty();

    [Fact]
    public void Families_IzvorPopisujeDostupneObitelji()
    {
        var families = WithSource(() => CadGlyphs.Source!.Families);

        families.ShouldBe(new[] { Family });
    }
}
