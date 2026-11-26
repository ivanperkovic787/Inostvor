using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// Namjena konture (Zadrži komad / Zadrži lim / Rez po liniji): model, mapiranje CAM ulaza (topologija, više razina),
/// otisak i grupiranje za Nesting. Geometrija putanje (kerf, lead, smjer) provjerava se u integracijskim testovima.
/// </summary>
public sealed class ContourPurposeTests
{
    private static readonly int[] I0 = [0];
    private static readonly int[] I012 = [0, 1, 2];
    private static readonly int[] I1 = [1];
    private static readonly int[] I2 = [2];
    private static readonly int[] I02 = [0, 2];
    private static readonly int[] I1234 = [1, 2, 3, 4];
    private static readonly int[] I01234 = [0, 1, 2, 3, 4];
    private static readonly int[] I88 = [88];
    private static readonly int[] I1And77 = [1, 77];
    private static readonly int[] I1030388 = [1, 0, 3, 88];
    private static readonly int[] I1Only = [1];
    private static readonly string[] KomadLinija = ["komad", "linija"];

    private static Contour Rect(int id, double x0, double y0, double x1, double y1, ContourKind kind, bool ccw)
    {
        var p = ccw
            ? new[] { new Point2(x0, y0), new Point2(x1, y0), new Point2(x1, y1), new Point2(x0, y1) }
            : new[] { new Point2(x0, y0), new Point2(x0, y1), new Point2(x1, y1), new Point2(x1, y0) };
        return new Contour(id, new Polyline2([new LineSeg(p[0], p[1]), new LineSeg(p[1], p[2]), new LineSeg(p[2], p[3]), new LineSeg(p[3], p[0])]), "0", kind, false);
    }

    private static Contour Open(int id, double x0, double y0, double x1, double y1)
        => new(id, new Polyline2([new LineSeg(new Point2(x0, y0), new Point2(x1, y1))]), "0", ContourKind.Open, false);

    // Tri razine: ploča (0), rupa u njoj (1), otok u rupi (2), otvorena crta u rupi (3), otvorena crta VANI (4).
    private static List<Contour> ThreeLevels() =>
    [
        Rect(0, 0, 0, 100, 100, ContourKind.Outer, ccw: true),
        Rect(1, 20, 20, 80, 80, ContourKind.Hole, ccw: false),
        Rect(2, 40, 40, 60, 60, ContourKind.Outer, ccw: true),
        Open(3, 25, 25, 30, 25),
        Open(4, 200, 0, 210, 0),
    ];

    private static List<Contour> Map(
        List<Contour> contours, int[] keepSheet, int[] onLine, out List<int> ignored, out Dictionary<int, int> dropped, out List<int> ignoredOnLine,
        LeadSide leadSide = LeadSide.Auto)
        => ContourPurposeMapper.Apply(
            contours, [.. keepSheet.Select(i => new ContourId(i))], [.. onLine.Select(i => new ContourId(i))], leadSide,
            out ignored, out dropped, out ignoredOnLine);

    // ------------------------------------------------------------ model

    [Fact]
    public void Part_ZadanoJeZadrziKomad_StarijiJobBezPoljaNemaOznaka()
    {
        var part = new Part { Name = "P", Source = PartSource.FromShape("x", new Dictionary<string, double>()) };

        part.KeepSheetContourIds.ShouldBeEmpty();
        part.CutOnLineContourIds.ShouldBeEmpty();
        part.PurposeOf(0).ShouldBe(ContourPurpose.KeepPiece);
    }

    [Fact]
    public void WithPurpose_Iskljucivo_JednaListaPoKonturi_OstaleNetaknute()
    {
        var part = new Part { Name = "P", Source = PartSource.FromShape("x", new Dictionary<string, double>()) };

        var a = part.WithPurpose(I012, ContourPurpose.KeepSheet);
        a.PurposeOf(1).ShouldBe(ContourPurpose.KeepSheet);

        var b = a.WithPurpose(I1, ContourPurpose.CutOnLine);   // premjesti 1 iz „lim" u „po liniji"
        b.PurposeOf(0).ShouldBe(ContourPurpose.KeepSheet);       // netaknuta
        b.PurposeOf(1).ShouldBe(ContourPurpose.CutOnLine);
        b.KeepSheetContourIds.Select(c => c.Value).ShouldBe(I02);
        b.CutOnLineContourIds.Select(c => c.Value).ShouldBe(I1Only);

        var c2 = b.WithPurpose(I012, ContourPurpose.KeepPiece); // čisto stanje
        c2.KeepSheetContourIds.ShouldBeEmpty();
        c2.CutOnLineContourIds.ShouldBeEmpty();
    }

    // ------------------------------------------------------------ mapiranje: topologija

    [Fact]
    public void ZadrziLim_NaPloci_PločaSePreskace_UnutarnjeKonturePostajuKandidati_Netaknute()
    {
        var result = Map(ThreeLevels(), I0, [], out var ignored, out var kept, out _);

        ignored.ShouldBeEmpty();
        kept[0].ShouldBe(3); // rupa, otok i otvorena crta unutar ploče ostaju u rezu
        result.Select(c => c.Id).ShouldBe(I1234); // ploča (rub lima) se ne reže; vanjska otvorena crta ostaje

        result.Single(c => c.Id == 1).Kind.ShouldBe(ContourKind.Hole);   // rupa ostaje rupa (kerf/lead po klasifikaciji)
        result.Single(c => c.Id == 2).Kind.ShouldBe(ContourKind.Outer);  // otok ostaje (valjana unutarnja kontura)
        result.Single(c => c.Id == 3).Kind.ShouldBe(ContourKind.Open);
        result.Single(c => c.Id == 4).Kind.ShouldBe(ContourKind.Open);
    }

    [Fact]
    public void ZadrziLim_NaOtokuBezUnutarnjih_ReseSeKaoOtvor_ObrnutSmjerKindHole_PločaIRupaNetaknuti()
    {
        var result = Map(ThreeLevels(), I2, [], out _, out var kept, out _);

        kept[2].ShouldBe(0);
        result.Select(c => c.Id).ShouldBe(I01234);
        var opening = result.Single(c => c.Id == 2);
        opening.Kind.ShouldBe(ContourKind.Hole);                      // otvor u limu: kerf s materijalne strane
        opening.Polyline[0].EndPoint.ShouldBe(new Point2(40, 60));    // obrnut smjer (izvorno prvi segment u +X)
        result.Single(c => c.Id == 0).Kind.ShouldBe(ContourKind.Outer);
        result.Single(c => c.Id == 1).Kind.ShouldBe(ContourKind.Hole);
    }

    [Fact]
    public void ZadrziLim_PločaIOtok_PločaSePreskace_OtokBezUnutarnjihSeRezeKaoOtvor()
    {
        var result = Map(ThreeLevels(), I02, [], out _, out var kept, out _);

        result.Select(c => c.Id).ShouldBe(I1234);
        kept[0].ShouldBe(3);
        kept[2].ShouldBe(0);
        result.Single(c => c.Id == 2).Kind.ShouldBe(ContourKind.Hole);
        result.Single(c => c.Id == 1).Kind.ShouldBe(ContourKind.Hole);
    }

    [Fact]
    public void ZadrziLim_IdKojiNijeVanjskaIliNePostoji_Ignorira_BezPromjene()
    {
        var result = Map(ThreeLevels(), I1And77, [], out var ignored, out _, out _);

        ignored.ShouldBe(I1And77);
        result.Count.ShouldBe(5);
        result.Single(c => c.Id == 1).Kind.ShouldBe(ContourKind.Hole);
        result.Single(c => c.Id == 0).Kind.ShouldBe(ContourKind.Outer);
    }

    [Fact]
    public void RezPoLiniji_OznacavaSamoOdabrane_KindSeNeMijenja_NestajeIgnoriran()
    {
        var result = Map(ThreeLevels(), [], I1030388, out var ignored, out _, out var ignoredOnLine);

        ignored.ShouldBeEmpty();
        ignoredOnLine.ShouldBe(I88);
        result.Single(c => c.Id == 1).CutOnLine.ShouldBeTrue();
        result.Single(c => c.Id == 1).Kind.ShouldBe(ContourKind.Hole);   // klasifikacija i smjer netaknuti
        result.Single(c => c.Id == 0).CutOnLine.ShouldBeTrue();
        result.Single(c => c.Id == 0).Kind.ShouldBe(ContourKind.Outer);
        result.Single(c => c.Id == 3).CutOnLine.ShouldBeFalse(" otvorena se ionako reže po središnjici");
        result.Single(c => c.Id == 2).CutOnLine.ShouldBeFalse();
    }

    [Fact]
    public void RezPoLiniji_IZadrziLimNaIstojKonturi_PrednostImaZadrziLim()
    {
        var result = Map(ThreeLevels(), I0, I0, out _, out _, out _);

        result.ShouldNotContain(c => c.Id == 0); // rub lima se ne reže, ni „po liniji"
    }

    [Fact]
    public void PraznaNamjena_VracaIstuListuBezIzmjena()
    {
        var input = ThreeLevels();

        var result = Map(input, [], [], out _, out _, out _);

        result.Count.ShouldBe(input.Count);
        for (var i = 0; i < input.Count; i++)
        {
            result[i].ShouldBeSameAs(input[i]);
        }
    }

    // ------------------------------------------------------------ strana lead-in/out

    [Fact]
    public void StranaLeada_OznacavaSamoZatvoreneKonture_KerfKlasifikacijaINamjenaNetaknuti()
    {
        var result = Map(ThreeLevels(), I0, [], out _, out _, out _, LeadSide.Inside);

        result.Where(c => c.Kind != ContourKind.Open).ShouldAllBe(c => c.LeadSide == LeadSide.Inside);
        result.Where(c => c.Kind == ContourKind.Open).ShouldAllBe(c => c.LeadSide == LeadSide.Auto);
        result.Single(c => c.Id == 1).Kind.ShouldBe(ContourKind.Hole); // klasifikacija = strana kerfa nepromijenjena
        result.ShouldAllBe(c => !c.CutOnLine);                          // namjena se ne mijenja

        var onLine = Map(ThreeLevels(), [], I1030388, out _, out _, out _, LeadSide.Outside);
        onLine.Single(c => c.Id == 1).CutOnLine.ShouldBeTrue();       // „Rez po liniji" + strana leada su neovisni
        onLine.Single(c => c.Id == 1).LeadSide.ShouldBe(LeadSide.Outside);
    }

    [Fact]
    public void StranaLeada_Automatski_VracaIstuListuBezIzmjena()
    {
        var input = ThreeLevels();

        var result = Map(input, [], [], out _, out _, out _, LeadSide.Auto);

        for (var i = 0; i < input.Count; i++)
        {
            result[i].ShouldBeSameAs(input[i]);
        }
    }

    [Fact]
    public void StranaLeada_Otisak_AutoJeNepromijenjen_SvakaStranaJeRazlicita()
    {
        var fingerprints = TestFingerprints.Create();
        var part = new Part { Name = "P", Source = PartSource.FromShape("x", new Dictionary<string, double> { ["a"] = 1 }) };

        var none = fingerprints.Compute(part, []);
        fingerprints.Compute(part with { LeadSide = LeadSide.Auto }, []).ShouldBe(none);
        var inside = fingerprints.Compute(part with { LeadSide = LeadSide.Inside }, []);
        var outside = fingerprints.Compute(part with { LeadSide = LeadSide.Outside }, []);
        inside.ShouldNotBe(none);
        outside.ShouldNotBe(none);
        inside.ShouldNotBe(outside);
    }

    // ------------------------------------------------------------ otisak

    [Fact]
    public void Otisak_PrazanSkup_NepromijenjenBezNamjene_RazlicitZaSvakuNamjenu()
    {
        var fingerprints = TestFingerprints.Create();
        var part = new Part { Name = "P", Source = PartSource.FromShape("x", new Dictionary<string, double> { ["a"] = 1 }) };

        var none = fingerprints.Compute(part, []);
        fingerprints.Compute(part.WithPurpose(I0, ContourPurpose.KeepPiece), []).ShouldBe(none);

        var sheet = fingerprints.Compute(part.WithPurpose(I0, ContourPurpose.KeepSheet), []);
        var line = fingerprints.Compute(part.WithPurpose(I0, ContourPurpose.CutOnLine), []);
        sheet.ShouldNotBe(none);
        line.ShouldNotBe(none);
        sheet.ShouldNotBe(line);
        fingerprints.Compute(part.WithPurpose(I1, ContourPurpose.KeepSheet), []).ShouldNotBe(sheet); // druga kontura = drugi otisak
    }

    // ------------------------------------------------------------ Nesting grupiranje

    private static readonly MachineProfile Machine = new() { Id = Guid.NewGuid(), Name = "Plazma", PostProcessorId = "p" };

    private static Part Classified(string name) => new()
    {
        Name = name,
        Source = PartSource.FromShape("x", new Dictionary<string, double>()),
        Machine = Machine,
        Material = "Čelik",
        ThicknessMm = 3.0,
    };

    [Fact]
    public void Nesting_ZadrziLim_NijeKomad_VidiSeUNijeZaNestingSRazlogom_RezPoLinijiOstajeRasporediv()
    {
        var piece = Classified("komad");
        var sheet = Classified("lim").WithPurpose(I0, ContourPurpose.KeepSheet);
        var line = Classified("linija").WithPurpose(I0, ContourPurpose.CutOnLine);

        var grouping = ManufacturingGrouping.From([piece, sheet, line]);

        grouping.Groups.Single().Parts.Select(p => p.Name).ShouldBe(KomadLinija);
        var unclassified = grouping.Unclassified.ShouldHaveSingleItem();
        unclassified.Part.Name.ShouldBe("lim");
        unclassified.Reason.ShouldContain("Zadrži lim");
    }
}
