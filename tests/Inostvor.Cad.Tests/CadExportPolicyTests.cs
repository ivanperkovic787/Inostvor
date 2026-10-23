using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

public class CadExportPolicyTests
{
    [Fact]
    public void PrepisivanjeIzvora_JeZabranjeno_UvijekIUz_Potvrdu()
    {
        CadExportPolicy.CanOverwriteSource.ShouldBeFalse();
        var source = Path.Combine(Path.GetTempPath(), "inostvor-cad-izvor.dxf");
        var doc = new CadDocument(source);
        var a = CadExportPolicy.Assess(doc, source);
        a.Allowed.ShouldBeFalse();
        a.RefusalReason.ShouldNotBeNullOrEmpty();
        // isto odredište napisano drukčije (relativni segmenti, velika/mala slova)
        var alt = Path.Combine(Path.GetTempPath(), "x", "..", "INOSTVOR-CAD-IZVOR.DXF");
        CadExportPolicy.Assess(doc, alt).Allowed.ShouldBeFalse();
    }

    [Fact]
    public void NovaDatoteka_BezNepodrzanih_NeTrebaPotvrdu()
    {
        var doc = new CadDocument(Path.Combine(Path.GetTempPath(), "a.dxf"));
        var a = CadExportPolicy.Assess(doc, Path.Combine(Path.GetTempPath(), "b.dxf"));
        a.Allowed.ShouldBeTrue();
        a.RequiresAcknowledgement.ShouldBeFalse();
        a.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public void Nepodrzani_ZahtijevajuPotvrdu_IZaUpozorenjeNavodeTipIBroj()
    {
        var doc = new CadDocument();
        doc.RegisterUnsupported(new UnsupportedEntity("REGION", "0", "1", "x"));
        doc.RegisterUnsupported(new UnsupportedEntity("REGION", "0", "2", "x"));
        var a = CadExportPolicy.Assess(doc, Path.Combine(Path.GetTempPath(), "novi.dxf"));
        a.Allowed.ShouldBeTrue();
        a.RequiresAcknowledgement.ShouldBeTrue();
        a.Warnings.Count.ShouldBe(1);
        a.Warnings[0].ShouldContain("REGION × 2");
    }
}
