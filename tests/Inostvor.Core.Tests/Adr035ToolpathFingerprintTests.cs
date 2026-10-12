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
/// ADR-035 Inc 1 — ugovor ključa valjanosti per-part toolpath cachea (<see cref="SinglePartFingerprint.ToolpathValidity"/>).
/// Ugovor: SheetProgram otisak (geometrija + placement + debljina + tehnologija-snapshot) + Material + PipelineVersion,
/// i NIŠTA više. Machine namjerno IZVAN (ADR-034). 8 obaveznih testova iz ADR-035 §7.
/// </summary>
public sealed class Adr035ToolpathFingerprintTests
{
    private static readonly PartFingerprintService Fp = TestFingerprints.Create();

    private static Part BasePart()
    {
        var part = new Part
        {
            Name = "P",
            Source = PartSource.FromShape("inostvor.shape.ring", new Dictionary<string, double> { ["outerDiameter"] = 100.0 }),
            Material = "Aluminij",
            ThicknessMm = 2.0,
            Machine = new MachineProfile { Name = "UC300ETH", PostProcessorId = "inostvor.post.mach3" },
        };
        var profile = new TechnologyEntry { Name = "Aluminij-2mm", Material = "Aluminij", ThicknessMm = 2.0, Settings = TechnologySettings.Default };
        return TechnologyApplication.Apply(part, profile, DateTime.UtcNow);
    }

    private static Placement Place(double rotation = 0.0)
        => new() { PartId = Guid.NewGuid(), SheetId = Guid.NewGuid(), Position = new Point2(0, 0), RotationDegrees = rotation };

    // Ključ valjanosti = SheetProgram(PartProcessingFingerprint, placement) + Material + PipelineVersion.
    private static string Validity(Part part, Placement placement)
    {
        var ppf = Fp.Compute(part, []);
        var sheet = SinglePartFingerprint.SheetProgram(ppf.Value, placement);
        return SinglePartFingerprint.ToolpathValidity(sheet, part.Material, CacheKey.PipelineVersion);
    }

    [Fact] // #1 — validan Toolpath → Save/Load → ostaje Ready (isti ulaz ⇒ isti ključ ⇒ cache valjan)
    public void IstiUlaz_IstiKljuc_OstajeValjan()
    {
        var part = BasePart();
        var placement = Place();

        Validity(part, placement).ShouldBe(Validity(part, placement));
    }

    [Fact] // #2 — nevaljan Toolpath → Save/Load → ponovni izračun (promijenjen ulaz ⇒ drukčiji ključ ⇒ cache odbačen)
    public void PromijenjenUlaz_DrukcijiKljuc_TraziPonovniIzracun()
    {
        var basePart = BasePart();
        var changed = basePart with { ThicknessMm = 5.0 };

        Validity(changed, Place()).ShouldNotBe(Validity(basePart, Place()));
    }

    [Fact] // #3 — promjena Machine → Toolpath ostaje valjan (Machine NIJE u ključu; ADR-034)
    public void PromjenaMachine_KljucNepromijenjen_ToolpathValjan()
    {
        var basePart = BasePart();
        var drugiStroj = basePart with { Machine = new MachineProfile { Name = "Mach Router", PostProcessorId = "inostvor.post.ec300" } };

        Validity(drugiStroj, Place()).ShouldBe(Validity(basePart, Place()));
    }

    [Fact] // #4 — promjena geometrije → invalidacija
    public void PromjenaGeometrije_Invalidacija()
    {
        var basePart = BasePart();
        var drukcija = basePart with
        {
            Source = PartSource.FromShape("inostvor.shape.ring", new Dictionary<string, double> { ["outerDiameter"] = 120.0 }),
        };

        Validity(drukcija, Place()).ShouldNotBe(Validity(basePart, Place()));
    }

    [Fact] // #5 — promjena placementa (rotacija) → invalidacija
    public void PromjenaPlacementa_Invalidacija()
    {
        var part = BasePart();

        Validity(part, Place(rotation: 90)).ShouldNotBe(Validity(part, Place(rotation: 0)));
    }

    [Fact] // #6 — promjena tehnologije (snapshot parametara) → invalidacija
    public void PromjenaTehnologije_Invalidacija()
    {
        var basePart = BasePart();
        var drugaTehnologija = TechnologyApplication.Apply(
            BasePart(),
            new TechnologyEntry { Name = "drugi", Material = "Aluminij", ThicknessMm = 2.0, Settings = TechnologySettings.Default with { KerfWidth = 3.0 } },
            DateTime.UtcNow);

        Validity(drugaTehnologija, Place()).ShouldNotBe(Validity(basePart, Place()));
    }

    [Fact] // #7 — promjena Material → invalidacija (Material je EKSPLICITAN u ključu; PartProcessingFingerprint ga ne pokriva)
    public void PromjenaMaterial_Invalidacija()
    {
        var basePart = BasePart();
        var drugiMaterijal = basePart with { Material = "Čelik" };

        Validity(drugiMaterijal, Place()).ShouldNotBe(Validity(basePart, Place()));
    }

    [Fact] // #8 — promjena Thickness → invalidacija
    public void PromjenaThickness_Invalidacija()
    {
        var basePart = BasePart();
        var drugaDebljina = basePart with { ThicknessMm = 3.0 };

        Validity(drugaDebljina, Place()).ShouldNotBe(Validity(basePart, Place()));
    }
}
