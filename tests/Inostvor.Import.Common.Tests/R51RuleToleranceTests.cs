using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Project;
using Inostvor.Import.NetDxf;
using Shouldly;
using Xunit;

namespace Inostvor.Import.Common.Tests;

/// <summary>
/// Common v5.1, korak V3 (docs/design/R3-DWG-PLAN.md §16.19.6, odluka B2 (a), I-5): tolerancija tessellacije je
/// KONSTANTA pravila pretvorbe (0,01 mm, verzija pravila 6). Postavka različite vrijednosti odbija se iznimkom — nikad
/// tiho ignoriranje. <c>PipelineVersion</c> ostaje 11 (pravilo F0: promjena pretvorbe diže samo RulesVersion).
/// </summary>
public sealed class R51RuleToleranceTests
{
    [Fact]
    public void I5_KonstantaPravila_FiksiranaUzVerziju6()
    {
        CadConversionRules.TessellationToleranceMm.ShouldBe(0.01);
        CadConversionRules.Version.ShouldBe(6, "promjena tolerancije zahtijeva novu verziju pravila");
        ImportSettings.Default.TessellationTolerance.ShouldBe(CadConversionRules.TessellationToleranceMm);
        CacheKey.PipelineVersion.ShouldBe(11);
    }

    [Theory]
    [InlineData(0.02)]
    [InlineData(0.005)]
    [InlineData(double.NaN)]
    public void I5_DrugaTolerancija_Iznimka_UPretvorbiIImporteru(double tolerance)
    {
        var settings = new ImportSettings { TessellationTolerance = tolerance };
        var document = new CadDocument(CadUnits.Millimeters, "Millimeters", []);

        Should.Throw<ArgumentOutOfRangeException>(() => CadConversion.Convert(document, settings));
        Should.Throw<ArgumentOutOfRangeException>(() => new NetDxfImporter(settings));
    }

    [Fact]
    public void I5_ZadanaTolerancija_Prihvacena()
    {
        CadConversion.Convert(new CadDocument(CadUnits.Millimeters, "Millimeters", []), ImportSettings.Default).Success.ShouldBeTrue();
        new NetDxfImporter(new ImportSettings { TessellationTolerance = 0.01 }).Name.ShouldBe("netDxf");
    }
}
