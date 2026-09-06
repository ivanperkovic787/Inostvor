using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-032 Single Part MVP (domenski dio): LayoutFactory (1/1/1 + virtualni okvir), G1–G6 evaluator,
/// dirty/fingerprint + PLACEMENT INVARIANT, i auto-naming G-koda.
/// </summary>
public sealed class SinglePartTests
{
    private static readonly Guid Part = Guid.NewGuid();
    private static readonly Aabb Bounds = new(0, 0, 100, 50); // 100×50 mm dio

    // ---- LayoutFactory ----

    [Fact]
    public void Layout_BezLima_VirtualniOkvir_BboxPlusMargina()
    {
        var layout = SinglePartLayoutFactory.Create(Part, Bounds, rotationDegrees: 0, marginMm: 10, sheet: null);

        var sheet = layout.Sheets.ShouldHaveSingleItem();
        sheet.SheetStockId.ShouldBe(Guid.Empty);          // virtualni okvir NIJE zaliha
        sheet.Width.ShouldBe(120.0, 1e-9);                // 100 + 2×10
        sheet.Height.ShouldBe(70.0, 1e-9);                // 50 + 2×10
        SinglePartLayoutFactory.FitsOnSheet(layout).ShouldBeTrue();
        layout.Unplaced.ShouldBeEmpty();
    }

    [Fact]
    public void Layout_StvarniLim_Stane_ILima_PreMali()
    {
        var big = new SheetStock { Width = 1000, Height = 2000 };
        SinglePartLayoutFactory.FitsOnSheet(
            SinglePartLayoutFactory.Create(Part, Bounds, 0, 10, big)).ShouldBeTrue();

        var small = new SheetStock { Width = 80, Height = 40 }; // manji od dijela
        var tight = SinglePartLayoutFactory.Create(Part, Bounds, 0, 10, small);
        SinglePartLayoutFactory.FitsOnSheet(tight).ShouldBeFalse();
        tight.Unplaced.ShouldHaveSingleItem().PartId.ShouldBe(Part);
    }

    [Fact]
    public void Layout_KoristiZadaneRotiraneGranice_RotacijaUPlacementu()
    {
        // 2·C-3b1e: rotacija je odgovornost pozivatelja (transformira geometriju); factory sizira iz ZADANIH
        // (već rotiranih, tijesnih) granica i samo PAMTI kut u placementu. (0,0,100,50) rotiran 90° = (-50,0,0,100).
        var rotated = new Aabb(-50, 0, 0, 100);
        var layout = SinglePartLayoutFactory.Create(Part, rotated, rotationDegrees: 90, marginMm: 10, sheet: null);

        var sheet = layout.Sheets[0];
        sheet.Width.ShouldBe(70.0, 1e-6);   // 50 + 20
        sheet.Height.ShouldBe(120.0, 1e-6); // 100 + 20
        layout.Sheets[0].Placements[0].RotationDegrees.ShouldBe(90); // kut se čuva za PlacementTransform nizvodno
    }

    // ---- ReadyForGCode gate-ovi ----

    private static SinglePartReadinessInput ReadyInput() => new()
    {
        Validation = new ValidationReport([]),
        HasTechnology = true,
        Material = "S235JR",
        ThicknessMm = 2.0,
        MachineId = Guid.NewGuid(),
        FitsOnSheet = true,
        IsFresh = true,
        HasToolpath = true,
    };

    [Fact]
    public void Ready_SviGateoviDrze_SpremnoZaGcode()
    {
        var r = ReadyForGCodeEvaluator.Evaluate(ReadyInput());
        r.ReadyForGCode.ShouldBeTrue();

        // Nalaz 7.5: bilo ih je 6, sada 7 — dodan je G7 („rezultat odgovara DXF-u"). Bez proizvodnih nalaza
        // koji mijenjaju topologiju G7 je trivijalno prolazan, pa se ovaj scenarij ponaša isto kao prije.
        r.Gates.Count.ShouldBe(7);
        r.Gates.ShouldAllBe(g => g.Passed);
    }

    [Fact]
    public void Ready_BezTehnologije_G2Pada_NijeSpremno()
    {
        var r = ReadyForGCodeEvaluator.Evaluate(ReadyInput() with { HasTechnology = false });
        r.ReadyForGCode.ShouldBeFalse();
        r.Gates.ShouldContain(g => g.Code == "G2" && !g.Passed);
    }

    [Fact]
    public void Ready_TehnologijaNekompatibilna_G2Pada_NijeSpremno()
    {
        // ADR-033: tehnologija dodijeljena ALI nekompatibilna s klasifikacijom (npr. promijenjena debljina) → G2 pada.
        var r = ReadyForGCodeEvaluator.Evaluate(ReadyInput() with { HasTechnology = true, TechnologyCompatible = false });
        r.ReadyForGCode.ShouldBeFalse();
        r.Gates.ShouldContain(g => g.Code == "G2" && !g.Passed && g.Message.Contains("nije kompatibilna"));
    }

    [Fact]
    public void Ready_NeriješenaGreška_G1Pada_AliIsključena_Prolazi()
    {
        var report = new ValidationReport([new ValidationIssue(ValidationSeverity.Error, "SELF_INTERSECTION", "x", 3)]);

        // Greška na konturi #3 koja NIJE isključena → G1 pada.
        ReadyForGCodeEvaluator.Evaluate(ReadyInput() with { Validation = report })
            .Gates.ShouldContain(g => g.Code == "G1" && !g.Passed);

        // Ista greška, ali kontura #3 svjesno isključena iz reza → G1 prolazi (riješeno odlukom).
        ReadyForGCodeEvaluator.Evaluate(ReadyInput() with { Validation = report, ExcludedContourIds = [3] })
            .Gates.ShouldContain(g => g.Code == "G1" && g.Passed);
    }

    [Fact]
    public void Ready_NijeSvjeze_G5Pada()
        => ReadyForGCodeEvaluator.Evaluate(ReadyInput() with { IsFresh = false })
            .Gates.ShouldContain(g => g.Code == "G5" && !g.Passed);

    [Fact]
    public void Ready_G6_AutoIzostavljanjeNijeTiho()
    {
        var r = ReadyForGCodeEvaluator.Evaluate(ReadyInput() with { AutoExcludedCount = 2 });
        r.ReadyForGCode.ShouldBeTrue(); // rez postoji
        r.Gates.ShouldContain(g => g.Code == "G6" && g.Message.Contains("auto-izostavljeno")); // vidljivo (E)
    }

    [Fact]
    public void Ready_BezPutanje_G6Pada()
        => ReadyForGCodeEvaluator.Evaluate(ReadyInput() with { HasToolpath = false })
            .Gates.ShouldContain(g => g.Code == "G6" && !g.Passed && g.Message.Contains("Nema valjanog reza"));

    // ---- Fingerprint / PLACEMENT INVARIANT ----

    private static Placement PlacementOf(NestingLayout layout) => layout.Sheets[0].Placements[0];

    [Fact]
    public void Fingerprint_Rotacija_MijenjaSheetProgram_IGcode()
    {
        const string partFp = "PART_FP";
        var p0 = PlacementOf(SinglePartLayoutFactory.Create(Part, Bounds, 0, 10, null));
        var p90 = PlacementOf(SinglePartLayoutFactory.Create(Part, Bounds, 90, 10, null));

        var sp0 = SinglePartFingerprint.SheetProgram(partFp, p0);
        var sp90 = SinglePartFingerprint.SheetProgram(partFp, p90);
        sp90.ShouldNotBe(sp0); // rotacija → dirty

        var machine = Guid.NewGuid();
        SinglePartFingerprint.GCode(sp90, machine, "mach3", PausePolicy.Disabled)
            .ShouldNotBe(SinglePartFingerprint.GCode(sp0, machine, "mach3", PausePolicy.Disabled));
    }

    [Fact]
    public void Fingerprint_SamoDimenzijaLima_NePrljaSheetProgram()
    {
        const string partFp = "PART_FP";
        // Isti dio/rotacija/margina, RAZLIČIT lim → placement (pozicija/rotacija) identičan → isti otisak.
        var onSmall = PlacementOf(SinglePartLayoutFactory.Create(Part, Bounds, 0, 10, new SheetStock { Width = 500, Height = 500 }));
        var onBig = PlacementOf(SinglePartLayoutFactory.Create(Part, Bounds, 0, 10, new SheetStock { Width = 1000, Height = 2000 }));

        onBig.Position.ShouldBe(onSmall.Position); // placement invariant: pozicija ne ovisi o dimenziji lima
        SinglePartFingerprint.SheetProgram(partFp, onBig)
            .ShouldBe(SinglePartFingerprint.SheetProgram(partFp, onSmall)); // → putanja se NE regenerira
    }

    [Fact]
    public void Fingerprint_PartToolpathPromjena_MijenjaSveNizvodno()
    {
        var p = PlacementOf(SinglePartLayoutFactory.Create(Part, Bounds, 0, 10, null));
        SinglePartFingerprint.SheetProgram("FP_B", p)
            .ShouldNotBe(SinglePartFingerprint.SheetProgram("FP_A", p)); // geometrija/nul-točka/tehnologija → dirty
    }

    // ---- G-code naming ----

    [Fact]
    public void Naming_JobPozicijaTehnologijaDatum()
        => GCodeNaming.Suggest("Ograda 2026", "P01", "Čelik 2 mm", new DateTime(2026, 8, 9, 0, 0, 0, DateTimeKind.Utc))
            .ShouldBe("Ograda2026-P01-Čelik2mm-20260809");

    [Fact]
    public void Naming_PreskačePrazneDijelove()
        => GCodeNaming.Suggest("Job", "", "  ", new DateTime(2026, 8, 9, 0, 0, 0, DateTimeKind.Utc))
            .ShouldBe("Job-20260809");
}
