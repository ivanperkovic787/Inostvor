using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// Smoke test aktualnog proizvodnog toka (ADR-033 klasifikacija + ADR-034 Machine↔Technology razdvajanje)
/// na domenskoj razini — bez UI-ja. Pokriva provjere:
///  #4 tehnologija se filtrira SAMO po Material + Thickness (stroj nije u ključu),
///  #5 primjena tehnologije NIKAD ne mijenja klasifikaciju Parta (Material/Thickness/Machine),
///  #6 promjena stroja NAKON primjene → toolpath ostaje valjan, G-code postaje dirty,
///  #9 svaki Part pri izvozu koristi svoj Machine/PostProcessor (ulazi u G-code otisak).
/// Round-trip (#7/#8/#10) je u Inostvor.Data.Tests (stvarni ProjectStore).
/// </summary>
public sealed class Adr034FlowSmokeTests
{
    private static MachineProfile Machine(string name, string post)
        => new() { Name = name, PostProcessorId = post };

    private static TechnologyEntry Profile(string name, string material, double thickness)
        => new()
        {
            Name = name,
            Material = material,
            ThicknessMm = thickness,
            Settings = TechnologySettings.Default,
            Status = ProfileStatus.Experimental,
            Version = 1,
        };

    private static Part Part(string material, double thickness, MachineProfile machine)
        => new()
        {
            Name = "P1",
            Source = PartSource.FromShape("inostvor.shape.ring", new Dictionary<string, double>()),
            Material = material,
            ThicknessMm = thickness,
            Machine = machine,
        };

    [Fact] // #4 — lookup SAMO po materijal + debljina; stroj nije parametar ni filtar
    public void Lookup_FiltriraSamoPoMaterijaluIDebljini_StrojIrelevantan()
    {
        var alu2 = Profile("Aluminij-2mm", "Aluminij", 2.0) with { DefaultMachineProfileId = Guid.NewGuid() };
        var celik2 = Profile("Celik-2mm", "Čelik", 2.0);
        var alu3 = Profile("Aluminij-3mm", "Aluminij", 3.0);
        var profiles = new[] { alu2, celik2, alu3 };

        var found = TechnologyProfileLookup.Find(profiles, "Aluminij", 2.0);

        found.ShouldHaveSingleItem().Name.ShouldBe("Aluminij-2mm"); // ni Čelik-2mm ni Aluminij-3mm
    }

    [Fact] // #5 — primjena tehnologije ne dira klasifikaciju (Material/Thickness/Machine ostaju)
    public void Apply_NeMijenjaKlasifikacijuParta()
    {
        var mach = Machine("UC300ETH", "inostvor.post.mach3");
        var part = Part("Aluminij", 2.0, mach);
        var profile = Profile("Aluminij-2mm-Everlast52i", "Aluminij", 2.0);

        var applied = TechnologyApplication.Apply(part, profile, DateTime.UtcNow);

        applied.Material.ShouldBe("Aluminij");         // nepromijenjen
        applied.ThicknessMm.ShouldBe(2.0);             // nepromijenjen
        applied.Machine.ShouldBe(mach);                // nepromijenjen
        applied.Technology.ShouldNotBeNull();          // snapshot parametara postavljen
        applied.TechnologyProvenance.ShouldNotBeNull();
        applied.TechnologyProvenance!.MaterialAtApply.ShouldBe("Aluminij");
        applied.TechnologyProvenance.ThicknessMmAtApply.ShouldBe(2.0);
    }

    [Fact] // #6 + #9 — promjena stroja: toolpath fp NEPROMIJENJEN (valjan), G-code fp RAZLIČIT (dirty); compat ostaje
    public void MachineChange_ToolpathValjan_GcodeDirty()
    {
        var machA = Machine("UC300ETH", "inostvor.post.mach3");
        var machB = Machine("Mach Router", "inostvor.post.ec300");
        var pause = PausePolicy.Disabled;
        var placement = new Placement { PartId = Guid.NewGuid(), SheetId = Guid.NewGuid(), Position = new Point2(0, 0) };

        // Otisak putanje (SheetProgram) NE ovisi o stroju — isti bez obzira na stroj.
        const string partToolpathFp = "toolpath-fp-abc";
        var sheetFp = SinglePartFingerprint.SheetProgram(partToolpathFp, placement);

        // #9: G-code otisak nosi stroj + njegov postprocesor → različiti strojevi = različit G-code.
        var gcodeA = SinglePartFingerprint.GCode(sheetFp, machA.Id, machA.PostProcessorId, pause);
        var gcodeB = SinglePartFingerprint.GCode(sheetFp, machB.Id, machB.PostProcessorId, pause);

        gcodeA.ShouldNotBe(gcodeB);                    // #6: promjena stroja → G-code dirty
        SinglePartFingerprint.SheetProgram(partToolpathFp, placement).ShouldBe(sheetFp); // toolpath fp stabilan → valjan

        // Kompatibilnost tehnologije ostaje (ADR-034: stroj se NE uspoređuje).
        var applied = TechnologyApplication.Apply(Part("Aluminij", 2.0, machA), Profile("t", "Aluminij", 2.0), DateTime.UtcNow);
        TechnologyCompatibility.IsCompatible(applied with { Machine = machB }).ShouldBeTrue();

        // Ali promjena KLASIFIKACIJE (materijal) invalidira tehnologiju (G2 pada) — granica ispravna.
        TechnologyCompatibility.IsCompatible(applied with { Material = "Čelik" }).ShouldBeFalse();
    }
}
