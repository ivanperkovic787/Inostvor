using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-033: Part je autoritet klasifikacije, profil je recept. Apply NIKAD ne mijenja Material/Thickness/Machine
/// dijela; promjena klasifikacije čini primijenjenu tehnologiju nekompatibilnom (bez auto-prebacivanja).
/// </summary>
public sealed class TechnologyCompatibilityTests
{
    private static readonly MachineProfile Parkside = new() { Name = "Parkside", PostProcessorId = "inostvor.post.mach3" };

    private static Part ClassifiedPart(double thickness = 5.0) => new()
    {
        Name = "P",
        Source = PartSource.FromShape("x", new Dictionary<string, double>()),
        Material = "Čelik",
        ThicknessMm = thickness,
        Machine = Parkside,
    };

    private static TechnologyEntry Profile(double thickness) => new()
    {
        Id = Guid.NewGuid(),
        Name = "Čelik profil",
        Material = "Čelik",
        ThicknessMm = thickness,
        DefaultMachineProfileId = Parkside.Id,
        Settings = TechnologySettings.Default,
    };

    [Fact]
    public void Apply_NeMijenjaKlasifikaciju_PamtiJuUProvenienciji()
    {
        // Test A: Part = Čelik / 5 mm / Parkside → primjena profila → Part OSTAJE Čelik / 5 mm / Parkside.
        var part = ClassifiedPart(5.0);

        var applied = TechnologyApplication.Apply(part, Profile(5.0), DateTime.UtcNow);

        applied.Material.ShouldBe("Čelik");          // NE promijenjeno profilom
        applied.ThicknessMm.ShouldBe(5.0);           // NE promijenjeno profilom
        applied.Machine!.Name.ShouldBe("Parkside");  // NE promijenjeno profilom
        applied.Technology.ShouldNotBeNull();        // snapshot reznih parametara postavljen
        applied.TechnologyProvenance!.MaterialAtApply.ShouldBe("Čelik");
        applied.TechnologyProvenance.ThicknessMmAtApply.ShouldBe(5.0);
        applied.TechnologyProvenance.MachineIdAtApply.ShouldBe(Parkside.Id);
        TechnologyCompatibility.IsCompatible(applied).ShouldBeTrue();
    }

    [Fact]
    public void PromjenaDebljine_CiniTehnologijuNekompatibilnom()
    {
        // Test C (domenski): primijenjeno za 2 mm, dio promijenjen na 5 mm → nekompatibilno.
        var applied = TechnologyApplication.Apply(ClassifiedPart(2.0), Profile(2.0), DateTime.UtcNow);
        TechnologyCompatibility.IsCompatible(applied).ShouldBeTrue();

        TechnologyCompatibility.IsCompatible(applied with { ThicknessMm = 5.0 }).ShouldBeFalse();
    }

    [Fact]
    public void PromjenaMaterijala_CiniTehnologijuNekompatibilnom()
    {
        var applied = TechnologyApplication.Apply(ClassifiedPart(2.0), Profile(2.0), DateTime.UtcNow);
        TechnologyCompatibility.IsCompatible(applied with { Material = "INOX" }).ShouldBeFalse();
    }

    [Fact]
    public void PromjenaStroja_NeCiniTehnologijuNekompatibilnom()
    {
        // ADR-034: stroj NIJE dio kompatibilnosti — promjena kontrolera ne obara G2 (prlja samo G-kod/izvoz).
        var applied = TechnologyApplication.Apply(ClassifiedPart(2.0), Profile(2.0), DateTime.UtcNow);
        var drugiStroj = new MachineProfile { Name = "Drugi kontroler", PostProcessorId = "inostvor.post.mach3" };

        TechnologyCompatibility.IsCompatible(applied with { Machine = drugiStroj }).ShouldBeTrue();
    }

    [Fact]
    public void BezTehnologije_Nekompatibilno()
        => TechnologyCompatibility.IsCompatible(ClassifiedPart()).ShouldBeFalse();

    [Fact]
    public void RucnaTehnologijaBezProveniencije_NeBlokira()
    {
        // Legacy: ručno postavljena tehnologija bez proveniencije → ne blokiramo (nema referentne klasifikacije).
        var part = ClassifiedPart() with { Technology = TechnologySettings.Default, TechnologyProvenance = null };
        TechnologyCompatibility.IsCompatible(part).ShouldBeTrue();
    }
}
