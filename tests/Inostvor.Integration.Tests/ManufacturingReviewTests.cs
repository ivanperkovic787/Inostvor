using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Toolpath;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// Manufacturing Review (ADR-007) nad regresijskim DXF-ovima — po jedan po tipu
/// topološke promjene (tests/TestData/Regression) — te nad stvarnim proizvodnim
/// dijelom (LUBANJA) čija je uska rupa i otkrila problem.
/// </summary>
public sealed class ManufacturingReviewTests
{
    private static readonly TechnologySettings Kerf15 = TechnologySettings.Default with { KerfWidth = 1.5 };

    private static string Regression(string fileName)
        => Path.Combine(Path.GetDirectoryName(IntegrationChain.ByVendor("x"))!, "..", "Regression", fileName);

    [Fact]
    public void Bucica_KerfRazdvajaKanal_TocnoJedanNalaz()
    {
        var r = IntegrationChain.RunFull(Regression("kerf_split_dumbbell.dxf"), Kerf15);

        var finding = r.Review.ShouldHaveSingleItem();
        finding.Code.ShouldBe("KERF_SPLITS_CONTOUR");
        finding.Message.ShouldContain("2 odvojena reza");
        finding.Suggestions.ShouldContain(s => s.Kind == RepairKind.BridgeIslands);

        // Stvarna posljedica u putanji: 2 konture → 3 sekvence (rupa se reže dvaput).
        r.Contours.Count.ShouldBe(2);
        r.Program.Sequences.Count.ShouldBe(3);
    }

    [Fact]
    public void MalaRupa_KerfJeUklanja_TocnoJedanNalaz()
    {
        var r = IntegrationChain.RunFull(Regression("kerf_removes_tiny_hole.dxf"), Kerf15);

        var finding = r.Review.ShouldHaveSingleItem();
        finding.Code.ShouldBe("KERF_REMOVES_CONTOUR");
        finding.Message.ShouldContain("NEĆE izrezati");
        finding.Suggestions.ShouldContain(s => s.Kind == RepairKind.RemoveTinyHole);

        // Stvarna posljedica: 2 konture, ali samo 1 sekvenca — rupa je tiho nestala.
        r.Contours.Count.ShouldBe(2);
        r.Program.Sequences.Count.ShouldBe(1);
    }

    [Fact]
    public void Lubanja_ReviewObjasnjava22Sekvence()
    {
        // Stvarni dio: 21 kontura → 22 sekvence. Review mora identificirati TOČNO
        // onu usku rupu čiji se offset raspada — anomalija više nije tiha.
        var r = IntegrationChain.RunFull(IntegrationChain.ByVendor("LUBANJA_VW_200x190.dxf"));

        var finding = r.Review.ShouldHaveSingleItem();
        finding.Code.ShouldBe("KERF_SPLITS_CONTOUR");

        // Konzistentnost s putanjom: broj sekvenci = broj kontura + (otoci - 1).
        r.Program.Sequences.Count.ShouldBe(22);
        r.Contours.Count.ShouldBe(21);
    }

    [Fact]
    public void CistaGeometrija_BezNalaza()
    {
        var r = IntegrationChain.RunFull(IntegrationChain.ByVendor("fi55.dxf"));

        r.Review.ShouldBeEmpty();
        r.LeadFindings.ShouldBeEmpty(); // ⌀55 rupa ima mjesta za lead
    }

    [Fact]
    public void Lubanja_UskiProrez_LeadIzostavljen_Prijavljen()
    {
        // Stvarni dio: uski prorez (#9) je pretanak za lead — plamen probija na rezu.
        // Dijagnostika to mora učiniti vidljivim (LEAD_OMITTED), a ne šutjeti.
        var r = IntegrationChain.RunFull(IntegrationChain.ByVendor("LUBANJA_VW_200x190.dxf"),
            TechnologySettings.Default with { KerfWidth = 1.5, LeadInStyle = LeadStyle.Arc, LeadInLength = 4.0 });

        r.LeadFindings.ShouldContain(f => f.Code == "LEAD_OMITTED");
    }

    [Fact]
    public void Stanica100x100_IzostavljanjeSamoNaPretankima_ProstraneDobivajuPunLead()
    {
        // REGRESIJA (100x100_20xHF, terenski test): kvadratne i okrugle rupe s dovoljno
        // otpada dobivale su LEAD_OMITTED zbog heuristike fiksnog razmaka (AttachSkip).
        // Garancija na stvarnom produkcijskom dijelu:
        //  (1) LEAD_OMITTED SAMO na stvarno pretankim konturama (prorezi 70×3 mm),
        //  (2) prostrane rupe (20×20 kvadrat + dvije ⌀20) dobivaju lead PUNE duljine,
        //  (3) nijedna lead-točka ne izlazi iz okvira svoje rupe (ne reže dio).
        var tech = TechnologySettings.Default with
        {
            KerfWidth = 1.5,
            LeadInStyle = LeadStyle.Arc,
            LeadInLength = 4.0,
            LeadOutStyle = LeadStyle.Line,
            LeadOutLength = 2.0,
        };
        var r = IntegrationChain.RunFull(IntegrationChain.ByVendor("100x100_20xHF.dxf"), tech);
        var byId = r.Contours.ToDictionary(c => c.Id);

        // (1) Nad-izostavljanje (izvorni bug): svaki LEAD_OMITTED mora biti na konturi
        //     čija je MANJA dimenzija okvira pretanka za lead. Prostrana kontura NIKAD
        //     tiho izostavljena.
        r.LeadFindings.ShouldContain(f => f.Code == "LEAD_OMITTED");
        foreach (var f in r.LeadFindings.Where(f => f.Code == "LEAD_OMITTED"))
        {
            var b = byId[f.ContourId].Bounds;
            Math.Min(b.Width, b.Height).ShouldBeLessThan(4.0, FormattableString.Invariant(
                $"kontura #{f.ContourId} ({b.Width:0.#}×{b.Height:0.#} mm) izostavljena iako ima mjesta"));
        }

        // (2) Soba ⇒ pun lead: sve rupe s okvirom ~20×20 (kruti kvadrat + dvije ⌀20)
        //     moraju dobiti lead pune duljine (lučni put ≥ tražena 4 mm).
        var roomy = r.Contours.Where(c => c.Kind == Inostvor.Core.Model.Geometry.ContourKind.Hole
            && Math.Abs(c.Bounds.Width - 20.0) < 0.5 && Math.Abs(c.Bounds.Height - 20.0) < 0.5).ToList();
        roomy.Count.ShouldBe(3, "20×20 kvadrat + dvije ⌀20 rupe");
        foreach (var c in roomy)
        {
            var leadIn = r.Program.Sequences.Where(s => s.SourceContourId == c.Id)
                .SelectMany(s => s.Moves).Where(m => m.Kind == MoveKind.LeadIn).Sum(m => m.Length);
            leadIn.ShouldBeGreaterThanOrEqualTo(tech.LeadInLength, FormattableString.Invariant(
                $"prostrana rupa #{c.Id} ({c.Bounds.Width:0.#}×{c.Bounds.Height:0.#} mm) mora dobiti pun lead"));
        }

        // (3) Sigurnost: nijedna lead-točka izvan okvira svoje rupe (ne zarezuje dio).
        foreach (var hole in r.Contours.Where(c => c.Kind == Inostvor.Core.Model.Geometry.ContourKind.Hole))
        {
            var b = hole.Bounds;
            var leadPoints = r.Program.Sequences
                .Where(s => s.SourceContourId == hole.Id)
                .SelectMany(s => s.Moves)
                .Where(m => m.Kind is MoveKind.LeadIn or MoveKind.LeadOut)
                .SelectMany(m => Enumerable.Range(0, 17).Select(k => m.Geometry.PointAt(k / 16.0)));

            foreach (var p in leadPoints)
            {
                (p.X >= b.MinX - 0.05 && p.X <= b.MaxX + 0.05 && p.Y >= b.MinY - 0.05 && p.Y <= b.MaxY + 0.05)
                    .ShouldBeTrue(FormattableString.Invariant(
                        $"lead-točka ({p.X:0.##},{p.Y:0.##}) izvan okvira rupe #{hole.Id}"));
            }
        }
    }

    [Fact]
    public void MaleRupe_LeadoviNikadIzvanRupe()
    {
        // REGRESIJA (test1.dxf, stvarni DXF): lead 4 mm na rupi ⌀6 rezao je IZVAN
        // rupe u materijal dijela. Garancija: sve lead točke svake rupe unutar
        // okvira te rupe (unit testovi pokrivaju strogu geometriju kruga).
        var r = IntegrationChain.RunFull(Regression("leads_small_holes.dxf"), Kerf15);

        r.Report.HasErrors.ShouldBeFalse();
        foreach (var hole in r.Contours.Where(c => c.Kind == Inostvor.Core.Model.Geometry.ContourKind.Hole))
        {
            var bounds = hole.Bounds;
            var leadPoints = r.Program.Sequences
                .Where(s => s.SourceContourId == hole.Id)
                .SelectMany(s => s.Moves)
                .Where(m => m.Kind is MoveKind.LeadIn or MoveKind.LeadOut)
                .SelectMany(m => Enumerable.Range(0, 17).Select(k => m.Geometry.PointAt(k / 16.0)));

            foreach (var p in leadPoints)
            {
                (p.X >= bounds.MinX - 0.01 && p.X <= bounds.MaxX + 0.01
                    && p.Y >= bounds.MinY - 0.01 && p.Y <= bounds.MaxY + 0.01)
                    .ShouldBeTrue(FormattableString.Invariant(
                        $"lead točka ({p.X:0.###},{p.Y:0.###}) izvan okvira rupe #{hole.Id} — rezala bi dio"));
            }
        }
    }
}
