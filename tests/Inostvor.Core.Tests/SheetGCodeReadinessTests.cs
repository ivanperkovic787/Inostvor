using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// N4 gate: smije li lim uopće u postprocesor.
///
/// PRAVILO JE SVE ILI NIŠTA. Nijedan test ovdje ne provjerava „izvezi ispravne, preskoči neispravne" — takvo
/// ponašanje je izričito odbačeno, jer program s tiho izostavljenim komadom izgleda ispravno na ekranu, a na
/// stroju nije.
///
/// AUTORITET STROJA: <c>NestedSheet.MachineId</c> je ključ, a profil dolazi iz <c>Part.Machine</c> snapshota.
/// Biblioteka strojeva se ne dira — inače bi isti dio dao različit G-kod iz Single Parta i s lima (nalaz 10.8).
/// </summary>
public sealed class SheetGCodeReadinessTests
{
    private static readonly Guid MachineId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static MachineProfile Machine(
        string name = "Plasma 1", double safeZ = 10.0, string probe = "M31", string post = "inostvor.post.mach3")
        => new()
        {
            Id = MachineId,
            Name = name,
            PostProcessorId = post,
            SafeZ = safeZ,
            ProbeMacro = probe,
        };

    private static Part PartOf(MachineProfile? machine, string name = "P1")
        => new()
        {
            Name = name,
            Source = PartSource.FromDxf(Guid.NewGuid()),
            Material = "Čelik",
            ThicknessMm = 5.0,
            Machine = machine,
            Technology = TechnologySettings.Default,
            TechnologyProvenance = new TechnologyProvenance
            {
                MaterialAtApply = "Čelik",
                ThicknessMmAtApply = 5.0,
            },
        };

    private static PartResult ResultOf(Part part, bool withToolpath = true)
        => new()
        {
            PartId = part.Id,
            Validation = new ValidationReport([]),
            HasToolpath = withToolpath,
            Toolpaths = withToolpath
                ? [new PartToolpath { Program = ToolpathProgram.Empty }]
                : [],
        };

    private static NestedSheet SheetWith(Guid machineId, params Part[] parts)
    {
        var sheetId = Guid.NewGuid();
        return new NestedSheet
        {
            Id = sheetId,
            SheetStockId = Guid.NewGuid(),
            MachineId = machineId,
            Placements = [.. parts.Select(p => new Placement { PartId = p.Id, SheetId = sheetId })],
        };
    }

    private static SheetGCodeReadiness Evaluate(NestedSheet sheet, params (Part Part, PartResult? Result)[] parts)
        => SheetGCodeReadinessEvaluator.Evaluate(new SheetGCodeReadinessInput
        {
            Sheet = sheet,
            Parts = parts.ToDictionary(p => p.Part.Id, p => p.Part),
            Results = parts
                .Where(p => p.Result is not null)
                .ToDictionary(p => p.Part.Id, p => p.Result!),
        });

    [Fact]
    public void DvaSpremnaKomada_LimJeSpreman()
    {
        var machine = Machine();
        var a = PartOf(machine, "A");
        var b = PartOf(machine, "B");

        var readiness = Evaluate(SheetWith(MachineId, a, b), (a, ResultOf(a)), (b, ResultOf(b)));

        readiness.Ready.ShouldBeTrue();
        readiness.BlockedReason.ShouldBeEmpty();
        readiness.Machine.ShouldBe(machine);
    }

    [Fact]
    public void PrazanLim_Blokiran()
    {
        var readiness = Evaluate(SheetWith(MachineId));

        readiness.Ready.ShouldBeFalse();
        readiness.BlockedReason.ShouldContain("nema nijedne postavljene pozicije");
        readiness.Machine.ShouldBeNull();
    }

    /// <summary><c>Guid.Empty</c> = lim bez strojnog konteksta (stari raspored, ShelfNestingStrategy).</summary>
    [Fact]
    public void LimBezStroja_Blokiran()
    {
        var machine = Machine();
        var a = PartOf(machine);

        var readiness = Evaluate(SheetWith(Guid.Empty, a), (a, ResultOf(a)));

        readiness.Ready.ShouldBeFalse();
        readiness.BlockedReason.ShouldContain("nema određen stroj");
    }

    [Fact]
    public void PlacementBezPozicije_Blokiran()
    {
        var machine = Machine();
        var a = PartOf(machine);

        // Lim zna za dio, ali posao ga više nema — ništa se ne prosljeđuje composeru (koji bi bacio).
        var readiness = Evaluate(SheetWith(MachineId, a));

        readiness.Ready.ShouldBeFalse();
        readiness.BlockedReason.ShouldContain("više ne postoji u poslu");
    }

    [Fact]
    public void PozicijaBezPutanje_Blokiran()
    {
        var machine = Machine();
        var a = PartOf(machine, "A");

        var readiness = Evaluate(SheetWith(MachineId, a), (a, ResultOf(a, withToolpath: false)));

        readiness.Ready.ShouldBeFalse();
        readiness.BlockedReason.ShouldContain("nema izrađenu putanju");
        readiness.BlockedReason.ShouldContain("A");
    }

    [Fact]
    public void PozicijaBezRezultata_Blokiran()
    {
        var machine = Machine();
        var a = PartOf(machine, "A");

        var readiness = Evaluate(SheetWith(MachineId, a), (a, null));

        readiness.Ready.ShouldBeFalse();
        readiness.BlockedReason.ShouldContain("nema izrađenu putanju");
    }

    /// <summary>ADR-033/034: promijenjen materijal razbije proveniencijsko podudaranje → snapshot je nekompatibilan.</summary>
    [Fact]
    public void NekompatibilnaTehnologija_Blokiran()
    {
        var machine = Machine();
        var a = PartOf(machine, "A") with { Material = "Aluminij" };

        var readiness = Evaluate(SheetWith(MachineId, a), (a, ResultOf(a)));

        readiness.Ready.ShouldBeFalse();
        readiness.BlockedReason.ShouldContain("tehnologija ne odgovara");
    }

    [Fact]
    public void PozicijaDrugogStroja_Blokiran()
    {
        var mine = Machine();
        var other = Machine() with { Id = Guid.NewGuid(), Name = "Plasma 2" };
        var a = PartOf(mine, "A");
        var b = PartOf(other, "B");

        var readiness = Evaluate(SheetWith(MachineId, a, b), (a, ResultOf(a)), (b, ResultOf(b)));

        readiness.Ready.ShouldBeFalse();
        readiness.BlockedReason.ShouldContain("pripada drugom stroju");
        readiness.BlockedReason.ShouldContain("B");
    }

    [Fact]
    public void PozicijaBezStroja_Blokiran()
    {
        var a = PartOf(null, "A");

        var readiness = Evaluate(SheetWith(MachineId, a), (a, ResultOf(a)));

        readiness.Ready.ShouldBeFalse();
        readiness.BlockedReason.ShouldContain("pripada drugom stroju");
    }

    /// <summary>
    /// ISTI Id, RAZLIČIT snapshot — biblioteka je uređena između dviju klasifikacija. Ne bira se nijedan
    /// snapshot: razlika je u SafeZ-u, dakle u tome koliko se visoko stroj diže.
    /// </summary>
    [Fact]
    public void RazidjeniSnapshotiIstogStroja_Blokiran()
    {
        var a = PartOf(Machine(safeZ: 10.0), "A");
        var b = PartOf(Machine(safeZ: 25.0), "B");

        var readiness = Evaluate(SheetWith(MachineId, a, b), (a, ResultOf(a)), (b, ResultOf(b)));

        readiness.Ready.ShouldBeFalse();
        readiness.BlockedReason.ShouldContain("nisu međusobno usklađeni");
        readiness.Machine.ShouldBeNull();
    }

    /// <summary>Razilaženje se traži po CIJELOM limu, ne samo među susjedima.</summary>
    [Fact]
    public void RazidjeniSnapshot_NaTrecemKomadu_Blokiran()
    {
        var a = PartOf(Machine(probe: "M31"), "A");
        var b = PartOf(Machine(probe: "M31"), "B");
        var c = PartOf(Machine(probe: ""), "C");

        var readiness = Evaluate(
            SheetWith(MachineId, a, b, c), (a, ResultOf(a)), (b, ResultOf(b)), (c, ResultOf(c)));

        readiness.Ready.ShouldBeFalse();
        readiness.BlockedReason.ShouldContain("nisu međusobno usklađeni");
    }

    /// <summary>
    /// JEDAN neispravan komad među ispravnima blokira SVE. Ovo je test odluke, ne implementacije: da ikad
    /// netko uvede „izvezi što možeš", pada upravo ovdje.
    /// </summary>
    [Fact]
    public void JedanNeispravanOdTri_BlokiraCijeliLim()
    {
        var machine = Machine();
        var a = PartOf(machine, "A");
        var b = PartOf(machine, "B");
        var c = PartOf(machine, "C");

        var readiness = Evaluate(
            SheetWith(MachineId, a, b, c),
            (a, ResultOf(a)),
            (b, ResultOf(b, withToolpath: false)),
            (c, ResultOf(c)));

        readiness.Ready.ShouldBeFalse();
        readiness.BlockedReason.ShouldContain("B");
    }

    /// <summary>
    /// SVI problemi odjednom (zahtjev Ivana): operater vidi cijeli popis, ne jednu po jednu poziciju. Više komada
    /// iste pozicije broji se jednom.
    /// </summary>
    [Fact]
    public void ViseProblema_SviNavedeniOdjednom()
    {
        var mine = Machine();
        var other = Machine() with { Id = Guid.NewGuid(), Name = "Plasma 2" };
        var a = PartOf(mine, "A");
        var b = PartOf(mine, "B");
        var c = PartOf(mine, "C");
        var d = PartOf(other, "D");
        var sheet = SheetWith(MachineId, a, b, b, c, d);

        var readiness = Evaluate(
            sheet,
            (a, ResultOf(a)),
            (b, ResultOf(b, withToolpath: false)),
            (c, ResultOf(c, withToolpath: false)),
            (d, ResultOf(d)));

        readiness.Ready.ShouldBeFalse();
        readiness.BlockedReason.ShouldContain("Pozicije B, C nemaju izrađenu putanju reza.");
        readiness.BlockedReason.ShouldContain("Pozicija D pripada drugom stroju od lima.");
        readiness.BlockedReason.ShouldNotContain("Pozicija A ");
    }
}

/// <summary>
/// Proizvodna ekvivalencija snapshota stroja. Ključ namjerno NE sadrži polja koja postprocesor ne čita —
/// mjereno u <c>Inostvor.Post</c>: <c>SafeZ</c>, <c>ProbeMacro</c>, <c>Name</c>, <c>PostProcessorId</c>.
/// </summary>
public sealed class MachineProductionTests
{
    private static MachineProfile Profile()
        => new()
        {
            Id = Guid.Parse("22222222-2222-2222-2222-222222222222"),
            Name = "Plasma 1",
            PostProcessorId = "inostvor.post.mach3",
            SafeZ = 10.0,
            ProbeMacro = "M31",
        };

    [Fact]
    public void DvijeNezavisneKopije_SuEkvivalentne()
        => MachineProduction.AreEquivalent(Profile(), Profile()).ShouldBeTrue();

    [Fact]
    public void RazlicitSafeZ_NijeEkvivalentno()
        => MachineProduction.AreEquivalent(Profile(), Profile() with { SafeZ = 12.0 }).ShouldBeFalse();

    [Fact]
    public void RazlicitProbeMacro_NijeEkvivalentno()
        => MachineProduction.AreEquivalent(Profile(), Profile() with { ProbeMacro = "" }).ShouldBeFalse();

    [Fact]
    public void RazlicitPostprocesor_NijeEkvivalentno()
        => MachineProduction.AreEquivalent(Profile(), Profile() with { PostProcessorId = "inostvor.post.ec300" })
            .ShouldBeFalse();

    [Fact]
    public void RazlicitNaziv_NijeEkvivalentno()
        => MachineProduction.AreEquivalent(Profile(), Profile() with { Name = "Plasma 2" }).ShouldBeFalse();

    /// <summary>
    /// Polja koja postprocesor NE čita ne smiju blokirati lim: operater koji je upisao proizvođača ili
    /// dimenziju stola nije promijenio nijedan redak G-koda.
    /// </summary>
    [Fact]
    public void ProizvodnoNebitnaPolja_NeRazlikuju()
    {
        var other = Profile() with
        {
            Manufacturer = "Netko drugi",
            TableWidth = 3000,
            TableHeight = 6000,
            Capabilities = [MachineCapability.Thc],
        };

        MachineProduction.AreEquivalent(Profile(), other).ShouldBeTrue();
    }

    /// <summary>
    /// ZAŠTO OVAJ TIP UOPĆE POSTOJI: ugrađena jednakost zapisa uspoređuje kolekcije REFERENCOM, pa dvije
    /// sadržajno identične kopije nisu jednake. Kad ovo jednom prestane vrijediti, `MachineProduction` se
    /// može preispitati — ali dok vrijedi, `==` nije zamjena.
    /// </summary>
    [Fact]
    public void UgradjenaJednakostZapisa_NIJEUpotrebljiva()
    {
        var a = Profile() with { Capabilities = [MachineCapability.Thc] };
        var b = Profile() with { Capabilities = [MachineCapability.Thc] };

        a.ShouldNotBe(b);                                    // dvije liste, ista sadržaja — različite reference
        MachineProduction.AreEquivalent(a, b).ShouldBeTrue(); // proizvodno su isti stroj
    }

    [Fact]
    public void Null_NijeEkvivalentanProfilu()
    {
        MachineProduction.AreEquivalent(null, Profile()).ShouldBeFalse();
        MachineProduction.AreEquivalent(Profile(), null).ShouldBeFalse();
        MachineProduction.AreEquivalent(null, null).ShouldBeTrue();
    }
}
