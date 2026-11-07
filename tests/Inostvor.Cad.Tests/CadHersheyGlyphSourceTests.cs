using Inostvor.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Ugrađeni jednolinijski (Hershey) fontovi: šest stilova, otvoreni potezi, hrvatski dijakritici i izrada Vector Texta.</summary>
public sealed class CadHersheyGlyphSourceTests
{
    private static readonly CadHersheyGlyphSource Source = new(null);

    [Fact]
    public void Nudi_sest_razlicitih_jednolinijskih_fontova()
    {
        CadHersheyGlyphSource.FontNames.Count.ShouldBe(6);
        CadHersheyGlyphSource.FontNames.Distinct().Count().ShouldBe(6);
        Source.Families.ShouldBe(CadHersheyGlyphSource.FontNames);
        CadHersheyGlyphSource.FontNames.ShouldAllBe(n => Source.IsSingleLine(n));
        Source.IsSingleLine("Arial").ShouldBeFalse();
    }

    [Fact]
    public void Svaki_font_daje_otvorene_poteze_visine_velikog_slova_jedan()
    {
        foreach (var name in CadHersheyGlyphSource.FontNames)
        {
            var a = Source.GetOutline(name, 'A').ShouldNotBeNull(name);
            a.Contours.ShouldNotBeEmpty();
            a.Contours.ShouldAllBe(c => c.Count >= 2);
            a.Advance.ShouldBeGreaterThan(0);
            a.Contours.SelectMany(c => c).Max(p => p.Y).ShouldBe(1.0, 0.25);
        }
    }

    [Fact]
    public void Stilovi_se_medusobno_razlikuju()
    {
        var shapes = CadHersheyGlyphSource.FontNames
            .Select(n => string.Join('|', Source.GetOutline(n, 'R')!.Contours.Select(c => string.Join(' ', c.Select(p => $"{p.X:F2},{p.Y:F2}")))))
            .Distinct()
            .Count();

        shapes.ShouldBe(6);
    }

    [Fact]
    public void Hrvatski_znakovi_imaju_obris_iznad_osnovnog_slova()
    {
        foreach (var ch in "čćšžđČĆŠŽĐ")
        {
            var outline = Source.GetOutline("Hershey Simplex", ch).ShouldNotBeNull(ch.ToString());
            outline.Contours.Count.ShouldBeGreaterThan(Source.GetOutline("Hershey Simplex", ch switch { 'č' or 'ć' => 'c', 'š' => 's', 'ž' => 'z', 'đ' => 'd', 'Č' or 'Ć' => 'C', 'Š' => 'S', 'Ž' => 'Z', _ => 'D' })!.Contours.Count);
        }

        Source.GetOutline("Hershey Simplex", '€').ShouldBeNull();
    }

    [Fact]
    public void Vector_Text_s_Hershey_fontom_ima_otvorene_konture()
    {
        var spec = new CadVectorTextSpec("Čaša đ 12", "Hershey Italic", 10, 1.0, CadVectorTextMode.Straight, CadTextAlignment.Left);

        var text = CadVectorTextObject.Create(Source, spec, "0", new CadPoint(0, 0), new CadPoint(1, 0), new CadPoint(0, 1), out var failure).ShouldNotBeNull(failure);

        text.IsSingleLine.ShouldBeTrue();
        text.ContoursClosed.ShouldBeFalse();
        text.Contours.Count.ShouldBeGreaterThan(10);
    }
}
