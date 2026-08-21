using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Data.Project;
using Shouldly;
using Xunit;

namespace Inostvor.Data.Tests;

/// <summary>
/// Smoke: JOB s VIŠE STROJEVA preživi Save → Load bez normalizacije (ADR-033 §Part.Machine + ADR-034).
/// Pokriva provjere:
///  #7 klasifikacija (Machine/Material/Thickness) i tehnologija (snapshot + provenance) ostaju nakon round-tripa,
///  #8 toolpath se NE persistira (Cache = null; nakon učitavanja Ready traži ponovni izračun — ADR-032 §10-F),
///  #10 tri Parta s tri RAZLIČITA stroja ostaju različiti (nema svođenja na jedan Document.Machine).
/// </summary>
public sealed class MultiMachineRoundTripSmokeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("inostvor_mm_").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static MachineProfile Machine(string name, string post)
        => new() { Name = name, PostProcessorId = post };

    private static Part ClassifiedPart(string name, string material, double thickness, MachineProfile machine)
    {
        var part = new Part
        {
            Name = name,
            Source = PartSource.FromShape("inostvor.shape.ring", new Dictionary<string, double>()),
            Material = material,
            ThicknessMm = thickness,
            Machine = machine,
        };
        var profile = new TechnologyEntry { Name = $"{material}-{thickness}mm", Material = material, ThicknessMm = thickness };
        return TechnologyApplication.Apply(part, profile, DateTime.UtcNow);
    }

    [Fact]
    public async Task MultiMachineJob_RoundTrip_KlasifikacijaITehnologijaOcuvane_BezNormalizacije()
    {
        var machA = Machine("UC300ETH Plasma", "inostvor.post.mach3");
        var machB = Machine("Mach Router", "inostvor.post.ec300");
        var machC = Machine("Mach Plasma", "inostvor.post.mach3");

        var doc = new ProjectDocument
        {
            Name = "Multi-machine job",
            // Document.Machine je LEGACY seed — NAMJERNO različit od svih Part.Machine da dokažemo da se Partovi ne svode na njega.
            Machine = Machine("LEGACY-DOC-MACHINE", "inostvor.post.mach3"),
            Parts =
            [
                ClassifiedPart("A", "Aluminij", 2.0, machA),
                ClassifiedPart("B", "Čelik", 3.0, machB),
                ClassifiedPart("C", "Aluminij", 2.0, machC),
            ],
        };

        var path = Path.Combine(_dir, "mm.ino");
        var store = new ProjectStore([]);
        await store.SaveAsync(doc, path);
        var loaded = await store.LoadAsync(path);

        // #8: toolpath se ne sprema — nema valjanog cachea (Ready se nakon učitavanja mora ponovno izračunati).
        loaded.Cache.ShouldBeNull();

        loaded.Document.Parts.Count.ShouldBe(3);
        var a = loaded.Document.Parts.Single(p => p.Name == "A");
        var b = loaded.Document.Parts.Single(p => p.Name == "B");
        var c = loaded.Document.Parts.Single(p => p.Name == "C");

        // #10: svaki Part zadržao SVOJ stroj (tri različita postprocesora) — bez normalizacije na Document.Machine.
        a.Machine!.Name.ShouldBe("UC300ETH Plasma");
        b.Machine!.Name.ShouldBe("Mach Router");
        b.Machine.PostProcessorId.ShouldBe("inostvor.post.ec300");
        c.Machine!.Name.ShouldBe("Mach Plasma");
        new[] { a.Machine.Id, b.Machine.Id, c.Machine.Id }.Distinct().Count().ShouldBe(3);

        // #7: klasifikacija (materijal/debljina) + tehnologija (snapshot + provenance) preživjeli round-trip.
        a.Material.ShouldBe("Aluminij");
        a.ThicknessMm.ShouldBe(2.0);
        b.Material.ShouldBe("Čelik");
        b.ThicknessMm.ShouldBe(3.0);
        foreach (var p in loaded.Document.Parts)
        {
            p.Technology.ShouldNotBeNull();
            p.TechnologyProvenance.ShouldNotBeNull();
            p.TechnologyProvenance!.MaterialAtApply.ShouldBe(p.Material);
            p.TechnologyProvenance.ThicknessMmAtApply.ShouldBe(p.ThicknessMm);
        }
    }
}
