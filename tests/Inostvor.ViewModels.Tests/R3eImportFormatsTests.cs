using Inostvor.Core.Model.Import;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// R3-E E2 (R3-D20, R3-D21): format izvora po ekstenziji i statusna poruka uvoza sa sažetkom SVIH preskočenih
/// entiteta (ne samo prvih 20 iz loga); granica upozorenja javlja se znakom „+".
/// </summary>
public sealed class R3eImportFormatsTests
{
    [Theory]
    [InlineData(@"C:\p\Nosac.dwg", "DWG")]
    [InlineData(@"C:\p\Nosac.DWG", "DWG")]
    [InlineData(@"C:\p\Nosac.dxf", "DXF")]
    [InlineData(@"C:\p\Nosac.Dxf", "DXF")]
    [InlineData(@"C:\p\Nosac", "DXF")]
    public void FormatOf_PoEkstenziji(string path, string expected) => ImportFormats.FormatOf(path).ShouldBe(expected);

    [Fact]
    public void Status_BezPreskocenih_KaoPrije()
        => ImportFormats.LoadedStatus(@"C:\p\a.dwg", Result(0, 0)).ShouldBe("Učitano: a.dwg");

    [Fact]
    public void Status_BrojiSvePreskocene_ViseOd20()
    {
        var status = ImportFormats.LoadedStatus(@"C:\p\a.dwg", Result(25, 3));
        status.ShouldStartWith("Učitano: a.dwg");
        status.ShouldContain("preskočeno entiteta: 25 ");
    }

    [Fact]
    public void Status_GranicaUpozorenja_OznacenaPlusom()
    {
        var withLimit = Result(30, 0, truncated: true);
        ImportFormats.LoadedStatus(@"C:\p\a.dwg", withLimit).ShouldContain("preskočeno entiteta: 30+");
    }

    /// <summary><paramref name="skipped"/> nepodržanih + <paramref name="other"/> upozorenja koja nisu preskakanje.</summary>
    private static ImportResult Result(int skipped, int other, bool truncated = false)
    {
        var warnings = new List<ImportWarning>();
        warnings.AddRange(Enumerable.Range(0, skipped).Select(_ => new ImportWarning(ImportWarningCodes.UnsupportedEntity, "razlog")));
        warnings.AddRange(Enumerable.Range(0, other).Select(_ => new ImportWarning(ImportWarningCodes.SplineTessellated, "teselacija")));
        if (truncated)
        {
            warnings.Add(new ImportWarning(ImportWarningCodes.WarningLimitReached, "granica"));
        }

        return ImportResult.Ok([], warnings, "Millimeters", 1.0, []);
    }
}
