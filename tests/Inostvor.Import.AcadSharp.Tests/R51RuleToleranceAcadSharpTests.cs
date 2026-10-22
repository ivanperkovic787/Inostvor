using Inostvor.Core.Model.Import;
using Inostvor.Import.Common;
using Shouldly;
using Xunit;

namespace Inostvor.Import.AcadSharp.Tests;

/// <summary>
/// Common v5.1, korak V3 (I-5): DWG importer odbija toleranciju različitu od konstante pravila već pri konstrukciji,
/// isto kao DXF importer; verzija pravila DWG puta = verzija zajedničke pretvorbe (6).
/// </summary>
public sealed class R51RuleToleranceAcadSharpTests
{
    [Fact]
    public void I5_DrugaTolerancija_Iznimka()
        => Should.Throw<ArgumentOutOfRangeException>(() => new AcadSharpImporter(new ImportSettings { TessellationTolerance = 0.02 }));

    [Fact]
    public void I5_ZadanaTolerancija_IVerzija7()
    {
        new AcadSharpImporter(ImportSettings.Default).Name.ShouldBe("ACadSharp");
        AcadSharpImporter.ConversionRulesVersion.ShouldBe(7);
        CadConversionRules.TessellationToleranceMm.ShouldBe(0.01);
    }
}
