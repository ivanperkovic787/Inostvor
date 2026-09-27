using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-046 §5.3 — R-1: planer re-referenciranja po prijeđenom putu. BEZ WIRINGA: ovaj inkrement ne dira
/// emisiju i ne smije promijeniti nijedan znak G-koda.
///
/// <para>Geometrija testova je namjerno okrugla da se put može izbrojati napamet, a ne izvesti iz
/// implementacije: sekvence su vodoravne linije poznate duljine na poznatim razmacima.</para>
/// </summary>
public sealed class ReferencePlannerTests
{
    /// <summary>Ravna sekvenca: probod u (x, 0), rez duljine <paramref name="length"/> udesno.</summary>
    private static CutSequence Line(int id, double x, double length)
        => new(id, new Point2(x, 0),
        [
            new CutMove(new LineSeg(new Point2(x, 0), new Point2(x + length, 0)), MoveKind.Cut, 3000.0),
        ]);

    private static ToolpathProgram Program(params CutSequence[] sequences)
        => new(sequences, [], TechnologySettings.Default,
            new ToolpathStatistics(0, 0, 0, 0, 0, sequences.Length));

    private static SheetProgram Sheet(params ToolpathProgram[] programs)
        => new()
        {
            SheetId = Guid.NewGuid(),
            Operations = [.. programs.Select(p => new PlacementOperation
            {
                PlacementId = Guid.NewGuid(),
                Toolpath = p,
            })],
            Statistics = new SheetStatistics(0, 0, 0, 0, 0, 0, programs.Length),
        };

    // ---- Prag 0: zatečeno ponašanje ------------------------------------------------------------------

    /// <summary>
    /// UGOVOR MIGRACIJE: <c>0</c> mora dati referencu na svakoj sekvenci, jer je to točno ono što
    /// emisija danas radi (<c>Probe</c> korak je bezuvjetan). O tome ovisi da R-2 ne promijeni goldene.
    /// </summary>
    [Fact]
    public void PragNula_ReferencaNaSvakojSekvenci()
    {
        var program = Program(Line(1, 0, 10), Line(2, 100, 10), Line(3, 200, 10));

        ReferencePlanner.PlanReferences(program, 0.0).ShouldBe([0, 1, 2]);
    }

    /// <summary>Negativan prag nije stanje modela; tumači se kao 0 — češće, ne rjeđe.</summary>
    [Fact]
    public void NegativanPrag_PonasaSeKaoNula()
        => ReferencePlanner.PlanReferences(Program(Line(1, 0, 10), Line(2, 50, 10)), -5.0)
            .ShouldBe([0, 1]);

    // ---- Prva sekvenca ------------------------------------------------------------------------------

    /// <summary>
    /// Prvi probod referencira UVIJEK, koliko god prag bio velik. Korpus je u tome jednoglasan
    /// (svi inicijaliziraju brojač na vrijednost koja prag odmah prekoračuje).
    /// </summary>
    [Fact]
    public void OgromanPrag_IpakReferenciraPrvuSekvencu()
    {
        var program = Program(Line(1, 0, 10), Line(2, 20, 10), Line(3, 40, 10));

        ReferencePlanner.PlanReferences(program, 1_000_000.0).ShouldBe([0]);
    }

    [Fact]
    public void PrazanProgram_NemaPlana()
        => ReferencePlanner.PlanReferences(Program(), 100.0).ShouldBeEmpty();

    // ---- Akumulacija ---------------------------------------------------------------------------------

    /// <summary>
    /// Izbrojivo napamet. Prag 100. Sekvenca 1: probod (0,0) — referenca, brojač 0; rez 10 → 10.
    /// Sekvenca 2: hod (10,0)→(60,0) = 50 → 60; 60 &lt; 100, bez reference; rez 10 → 70.
    /// Sekvenca 3: hod (70,0)→(200,0) = 130 → 200; 200 ≥ 100 → REFERENCA.
    /// </summary>
    [Fact]
    public void PragSeMjeriHodomPlusRezom()
    {
        var program = Program(Line(1, 0, 10), Line(2, 60, 10), Line(3, 200, 10));

        ReferencePlanner.PlanReferences(program, 100.0).ShouldBe([0, 2]);
    }

    /// <summary>
    /// NAŠA SEMANTIČKA ODLUKA (3 od 43 posta luk ne broje, mi ga brojimo): duljina luka ulazi u brojač.
    ///
    /// <para>Dokazuje se usporedbom, ne apsolutnim brojem: dvije inače identične putanje, jedna s
    /// dugačkim lukom umjesto kratke linije. Ako luk ne bi ulazio, planovi bi bili jednaki.</para>
    /// </summary>
    [Fact]
    public void DuljinaLuka_UlaziUBrojac()
    {
        // Polukrug r=50 → duljina π·50 ≈ 157 mm; ista početna i završna točka kao linija duljine 100.
        var luk = new CutSequence(1, new Point2(0, 0),
        [
            new CutMove(new ArcSeg(new Point2(50, 0), 50, Math.PI, -Math.PI), MoveKind.Cut, 3000.0),
        ]);
        var kratka = Line(1, 0, 100);
        var sljedeca = Line(2, 100, 10);

        var sLukom = ReferencePlanner.PlanReferences(Program(luk, sljedeca), 150.0);
        var sLinijom = ReferencePlanner.PlanReferences(Program(kratka, sljedeca), 150.0);

        sLukom.ShouldBe([0, 1]);      // 157 > 150 → druga sekvenca referencira
        sLinijom.ShouldBe([0]);       // 100 < 150 → ne referencira
    }

    /// <summary>Planer je čista funkcija — dva poziva nad istim ulazom daju isto.</summary>
    [Fact]
    public void BrojacNePamtiIzmeduPoziva()
    {
        var program = Program(Line(1, 0, 10), Line(2, 200, 10));

        var prvi = ReferencePlanner.PlanReferences(program, 100.0);
        var drugi = ReferencePlanner.PlanReferences(program, 100.0);

        drugi.ShouldBe(prvi);
    }

    /// <summary>Plan ne dira ulaz (ADR-042: planer ne mijenja program).</summary>
    [Fact]
    public void ProgramOstajeNetaknut()
    {
        var program = Program(Line(7, 0, 10), Line(9, 200, 10));

        ReferencePlanner.PlanReferences(program, 100.0);

        program.Sequences.Count.ShouldBe(2);
        program.Sequences[0].SourceContourId.ShouldBe(7);
    }

    // ---- Lim: kontinuitet i GLOBALNI indeksi ---------------------------------------------------------

    /// <summary>
    /// JEZGRA INKREMENTA. Brojač NE smije se resetirati na granici komada — zbog toga je potpis dobio
    /// zaseban ulaz za lim.
    ///
    /// <para>Prag 100. Program A: sekvenca 0 (referenca, rez 10 → 10), sekvenca 1 (hod 50 → 60, bez
    /// reference, rez 10 → 70). Program B počinje na globalnom indeksu 2: hod (70,0)→(200,0) = 130 →
    /// 200 ≥ 100 → REFERENCA. Da se brojač resetirao na granici, ta referenca ne bi pala ovdje.</para>
    /// </summary>
    [Fact]
    public void Lim_BrojacTecePrekoGraniceKomada()
    {
        var a = Program(Line(1, 0, 10), Line(2, 60, 10));
        var b = Program(Line(3, 200, 10), Line(4, 220, 10));

        ReferencePlanner.PlanReferences(Sheet(a, b), 100.0).ShouldBe([0, 2]);
    }

    /// <summary>
    /// Indeksi su GLOBALNI, ne lokalni po operaciji. Ne provjerava se samo vrijednost popisa nego da
    /// referenca u drugom programu doista nosi pomak od broja sekvenci prvoga — to je tvrdnja zbog koje
    /// je potpis promijenjen.
    /// </summary>
    [Fact]
    public void Lim_IndeksiSuGlobalni_NeLokalni()
    {
        const int uPrvom = 3;
        var a = Program(Line(1, 0, 5), Line(2, 10, 5), Line(3, 20, 5));
        var b = Program(Line(4, 1000, 5), Line(5, 2000, 5));

        var plan = ReferencePlanner.PlanReferences(Sheet(a, b), 500.0);

        // Prva sekvenca lima + oba velika skoka u drugom programu.
        plan.ShouldBe([0, uPrvom + 0, uPrvom + 1]);

        // Nijedan indeks ne smije biti lokalni indeks drugog programa (0 ili 1) osim prve sekvence lima.
        plan.Count(i => i < uPrvom).ShouldBe(1);
    }

    /// <summary>Prag 0 na limu: svaka sekvenca svakog programa, uzastopnim globalnim indeksima.</summary>
    [Fact]
    public void Lim_PragNula_SveSekvenceGlobalno()
    {
        var a = Program(Line(1, 0, 5), Line(2, 10, 5));
        var b = Program(Line(3, 20, 5));

        ReferencePlanner.PlanReferences(Sheet(a, b), 0.0).ShouldBe([0, 1, 2]);
    }

    /// <summary>
    /// Jedan program kao lim s jednom operacijom mora dati isti plan kao izravan poziv — dokaz da
    /// sheet-planer ne duplicira semantiku nego je samo ulančava.
    /// </summary>
    [Fact]
    public void Lim_SJednomOperacijom_JeIstoStoIProgram()
    {
        var program = Program(Line(1, 0, 10), Line(2, 60, 10), Line(3, 200, 10));

        ReferencePlanner.PlanReferences(Sheet(program), 100.0)
            .ShouldBe(ReferencePlanner.PlanReferences(program, 100.0));
    }

    // ---- Model ---------------------------------------------------------------------------------------

    /// <summary>Default je zatečeno ponašanje: referenca prije svakog proboda.</summary>
    [Fact]
    public void DefaultPrag_JeNula()
        => new MachineProfile { Name = "t", PostProcessorId = "t" }.ReferenceDistanceMm.ShouldBe(0.0);
}
