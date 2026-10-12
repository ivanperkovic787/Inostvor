using Inostvor.Core.Model.Project;
using Shouldly;
using Xunit;

namespace Inostvor.Import.NetDxf.Tests;

/// <summary>
/// F0 (ADR-047 §5.4, plan F0 T6): identitet netDxf uvoza. Verzija paketa čita se iz STVARNOG assemblyja i mora biti
/// ona fiksirana u Directory.Packages.props — nadogradnja paketa obara ovaj test dok se svjesno ne pregleda (D4).
/// </summary>
public sealed class NetDxfImportIdentityProviderTests
{
    private const string PinnedNetDxfVersion = "3.0.1"; // Directory.Packages.props

    private static readonly ProjectDxfSource Source = ProjectDxfSource.Create("a.dxf", "C:/x/a.dxf", "abc");

    [Fact]
    public void Identitet_IzStvarnogAssemblyja()
    {
        var identity = new NetDxfImportIdentityProvider().GetIdentity(Source);

        identity.Format.ShouldBe("DXF");
        identity.ImporterId.ShouldBe("netDxf");
        identity.RulesVersion.ShouldBe(NetDxfImporter.ConversionRulesVersion);
        identity.PackageVersion.ShouldBe(PinnedNetDxfVersion);
    }

    [Fact] // metapodaci iza '+' (hash commita) nisu dio verzije paketa
    public void VerzijaPaketa_BezMetapodataka()
        => NetDxfImportIdentityProvider.PackageVersionOf(typeof(global::netDxf.DxfDocument).Assembly)
            .ShouldNotContain("+");

    [Fact] // promjena samo paketa ili samo pravila daje drukčiji kanonski redak
    public void PaketIPravila_NeovisnoMijenjajuIdentitet()
    {
        var baseLine = new NetDxfImportIdentityProvider("3.0.1", 1).GetIdentity(Source).Canonical();

        new NetDxfImportIdentityProvider("3.0.2", 1).GetIdentity(Source).Canonical().ShouldNotBe(baseLine);
        new NetDxfImportIdentityProvider("3.0.1", 2).GetIdentity(Source).Canonical().ShouldNotBe(baseLine);
    }
}
