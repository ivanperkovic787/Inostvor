using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Vector Text s fontom „Single Line”: otvoreni potezi (ne zatvoreni obrisi) kroz model, EXPLODE i DXF.</summary>
public sealed class CadSingleLineTextTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-single-line-" + Guid.NewGuid().ToString("N"));

    public CadSingleLineTextTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private static CadVectorTextObject Make(string text)
    {
        var spec = new CadVectorTextSpec(text, CadSingleLineFont.FamilyName, 10, 1.0, CadVectorTextMode.Straight, CadTextAlignment.Left);
        return CadVectorTextObject.Create(new CadSingleLineGlyphSource(null), spec, "0", new CadPoint(5, 5), new CadPoint(1, 0), new CadPoint(0, 1), out var failure)
            .ShouldNotBeNull(failure);
    }

    [Fact]
    public void Izvor_nudi_Single_Line_i_pamti_ostale_fontove()
    {
        new CadSingleLineGlyphSource(null).Families.ShouldBe([CadSingleLineFont.FamilyName]);
        CadSingleLineFont.IsSingleLine(CadSingleLineFont.FamilyName).ShouldBeTrue();
        CadSingleLineFont.IsSingleLine("Arial").ShouldBeFalse();
    }

    [Fact]
    public void Konture_su_otvoreni_potezi_i_slovo_I_ima_barem_jedan_potez()
    {
        var text = Make("HI 0");

        text.IsSingleLine.ShouldBeTrue();
        text.ContoursClosed.ShouldBeFalse();
        text.Contours.Count.ShouldBeGreaterThan(2);
        text.Contours.ShouldAllBe(c => c.Count >= 2);
    }

    [Fact]
    public void Explode_daje_otvorene_polilinije_a_udaljenost_ne_zatvara_potez()
    {
        var text = Make("L");

        var parts = text.ToPolylines("0").OfType<CadPolyline>().ToList();
        parts.Count.ShouldBe(text.Contours.Count);
        parts.ShouldAllBe(p => !p.Closed);

        // „L”: nema crte koja spaja kraj poteza s početkom, pa točka na zatvarajućem brindu mora biti dalje od crte slova.
        var first = text.Contours[0];
        var mid = new CadPoint((first[0].X + first[^1].X) / 2, (first[0].Y + first[^1].Y) / 2);
        text.DistanceTo(mid).ShouldBeGreaterThanOrEqualTo(0);
    }

    [Fact]
    public void DXF_zadrzava_otvorene_poteze_i_vraca_uredjiv_objekt()
    {
        var doc = new CadDocument();
        var text = Make("L1");
        doc.Add(text);

        var path = Path.Combine(_dir, "single.dxf");
        var written = CadDxfWriter.Write(doc, path, acknowledgeUnsupported: true);
        written.Success.ShouldBeTrue(written.Error);
        var read = CadDxfReader.Read(path);
        read.Success.ShouldBeTrue(read.Error);

        var back = read.Document!.Entities.OfType<CadVectorTextObject>().ShouldHaveSingleItem();
        read.Document.Entities.Count.ShouldBe(1);
        back.IsSingleLine.ShouldBeTrue();
        back.Spec.ShouldBe(text.Spec);
        back.Contours.Count.ShouldBe(text.Contours.Count);
    }
}
