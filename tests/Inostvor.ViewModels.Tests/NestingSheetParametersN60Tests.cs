using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Geometry.Contours;
using Inostvor.Kernel.Primitives;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// N6.0 (<c>docs/design/N6-0-MINIPLAN-MARGINE.md</c>, D1): pri materijalizaciji lim dobiva marginu i razmak iz
/// tehnologije (materijal + debljina), inače iz profila posla (Fallback); poslije su LIM jedini autoritet —
/// ručni smještaj i S1 čitaju vrijednosti lima, ne profila.
/// </summary>
public sealed class NestingSheetParametersN60Tests
{
    private static readonly MachineProfile Plazma = new() { Name = "Plazma", PostProcessorId = "inostvor.post.mach3" };

    [Fact]
    public void NoviLim_TehnologijaImaVrijednosti_IzvorTehnologija()
    {
        var nesting = Build(
            NestingProfile.Default with { MarginFromEdge = 0.0, SpacingBetweenParts = 0.0 },
            [Tehnologija(margina: 40.0, razmak: 8.0)],
            postavi: false);

        var lim = nesting.OpenSheet.ShouldNotBeNull();
        lim.EdgeMarginMm.ShouldBe(40.0);
        lim.EdgeMarginSource.ShouldBe(NestingValueSource.Technology);
        lim.PartSpacingMm.ShouldBe(8.0);
        lim.PartSpacingSource.ShouldBe(NestingValueSource.Technology);
    }

    [Fact]
    public void NoviLim_TehnologijaBezVrijednosti_IzvorFallbackIzProfila()
    {
        var nesting = Build(
            NestingProfile.Default with { MarginFromEdge = 12.0, SpacingBetweenParts = 7.0 },
            [Tehnologija(margina: null, razmak: null)],
            postavi: false);

        var lim = nesting.OpenSheet.ShouldNotBeNull();
        lim.EdgeMarginMm.ShouldBe(12.0);
        lim.EdgeMarginSource.ShouldBe(NestingValueSource.Fallback);
        lim.PartSpacingMm.ShouldBe(7.0);
        lim.PartSpacingSource.ShouldBe(NestingValueSource.Fallback);
    }

    [Fact]
    public void NoviLim_TehnologijaDrugeDebljine_Fallback()
    {
        var nesting = Build(NestingProfile.Default, [Tehnologija(margina: 40.0, razmak: 8.0) with { ThicknessMm = 3.0 }], postavi: false);

        var lim = nesting.OpenSheet.ShouldNotBeNull();
        lim.EdgeMarginMm.ShouldBe(10.0);
        lim.EdgeMarginSource.ShouldBe(NestingValueSource.Fallback);
        lim.PartSpacingMm.ShouldBe(5.0);
        lim.PartSpacingSource.ShouldBe(NestingValueSource.Fallback);
    }

    [Fact]
    public void NoviLim_SamoJednoPoljeUTehnologiji_IzvoriNeovisni()
    {
        var nesting = Build(
            NestingProfile.Default with { MarginFromEdge = 12.0, SpacingBetweenParts = 7.0 },
            [Tehnologija(margina: null, razmak: 3.0)],
            postavi: false);

        var lim = nesting.OpenSheet.ShouldNotBeNull();
        lim.EdgeMarginMm.ShouldBe(12.0);
        lim.EdgeMarginSource.ShouldBe(NestingValueSource.Fallback);
        lim.PartSpacingMm.ShouldBe(3.0);
        lim.PartSpacingSource.ShouldBe(NestingValueSource.Technology);
    }

    /// <summary>Ručni smještaj: prvi komad ide u kut KORISNE plohe lima (margina lima 40), ne profila (0).</summary>
    [Fact]
    public void RucniSmjestaj_KoristiMarginuLima()
    {
        var nesting = Build(
            NestingProfile.Default with { MarginFromEdge = 0.0, SpacingBetweenParts = 0.0 },
            [Tehnologija(margina: 40.0, razmak: 8.0)],
            postavi: true);
        var ploha = nesting.OpenSheetBounds.ShouldNotBeNull();

        var prvi = nesting.OpenSheetPlacements[0].Placement.BoundingBox;
        prvi.MinX.ShouldBe(ploha.MinX + 40.0, 0.001);
        prvi.MinY.ShouldBe(ploha.MinY + 40.0, 0.001);

        var drugi = nesting.OpenSheetPlacements[1].Placement.BoundingBox;
        drugi.MinX.ShouldBe(prvi.MaxX + 8.0, 0.001);   // razmak lima, ne profila
    }

    /// <summary>S1: razmak lima 8 (profil 0 = bez provjere) → komadi na 3 mm su povreda.</summary>
    [Fact]
    public void S1_KoristiRazmakLima()
    {
        var nesting = Build(
            NestingProfile.Default with { MarginFromEdge = 0.0, SpacingBetweenParts = 0.0 },
            [Tehnologija(margina: 0.0, razmak: 8.0)],
            postavi: true);
        var prvi = nesting.OpenSheetPlacements[0].Placement.BoundingBox;

        PomakniDrugiNa(nesting, prvi.MaxX + 3.0, prvi.MinY);

        nesting.OpenSheetPlacements.ShouldAllBe(p => !p.HasCollision);
        nesting.OpenSheetPlacements.ShouldAllBe(p => p.HasSpacingViolation);
    }

    // ---- Faza 2: izmjena na limu (D4, M5) -----------------------------------------------------------------

    [Fact]
    public void RucnaIzmjena_VrijednostiIIzvorManual_JedanKorakPovijesti()
    {
        var nesting = Build(NestingProfile.Default, [Tehnologija(margina: 40.0, razmak: 8.0)], postavi: false, out var job);
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        nesting.SetOpenSheetSpacing(25.0, 3.0);

        var lim = nesting.OpenSheet.ShouldNotBeNull();
        lim.EdgeMarginMm.ShouldBe(25.0);
        lim.EdgeMarginSource.ShouldBe(NestingValueSource.Manual);
        lim.PartSpacingMm.ShouldBe(3.0);
        lim.PartSpacingSource.ShouldBe(NestingValueSource.Manual);
        promjena.ShouldBe(1, "jedna izmjena = jedan korak povijesti");
        job.NestingLayout!.Sheets.ShouldHaveSingleItem().PartSpacingMm.ShouldBe(3.0, "autoritet je raspored posla");
        nesting.SheetSpacingLabel.ShouldBe("Margina 25 · Razmak 3");
        nesting.SheetEdgeMarginSourceText.ShouldBe("ručno");
    }

    [Fact]
    public void IzmjenaSamoRazmaka_MarginaZadrzavaIzvor()
    {
        var nesting = Build(NestingProfile.Default, [Tehnologija(margina: 40.0, razmak: 8.0)], postavi: false);

        nesting.SetOpenSheetSpacing(40.0, 3.0);

        var lim = nesting.OpenSheet.ShouldNotBeNull();
        lim.EdgeMarginSource.ShouldBe(NestingValueSource.Technology);
        lim.PartSpacingSource.ShouldBe(NestingValueSource.Manual);
    }

    [Fact]
    public void IsteVrijednosti_BezKorakaPovijesti()
    {
        var nesting = Build(NestingProfile.Default, [Tehnologija(margina: 40.0, razmak: 8.0)], postavi: false, out var job);
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        nesting.SetOpenSheetSpacing(40.0, 8.0);

        promjena.ShouldBe(0);
        nesting.OpenSheet!.EdgeMarginSource.ShouldBe(NestingValueSource.Technology);
    }

    [Theory]
    [InlineData(-1.0, 5.0)]
    [InlineData(10.0, -0.5)]
    [InlineData(double.NaN, 5.0)]
    [InlineData(10.0, double.PositiveInfinity)]
    public void NeispravnaVrijednost_BezPromjene(double margina, double razmak)
    {
        var nesting = Build(NestingProfile.Default, [], postavi: false, out var job);
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        nesting.SetOpenSheetSpacing(margina, razmak);

        promjena.ShouldBe(0);
        nesting.OpenSheet!.EdgeMarginMm.ShouldBe(10.0);
        nesting.OpenSheet.PartSpacingMm.ShouldBe(5.0);
    }

    [Fact]
    public void Naredba_ParsiraTekstSDecimalnimZarezom()
    {
        var nesting = Build(NestingProfile.Default, [], postavi: false);

        nesting.SheetEdgeMarginText = "12,5";
        nesting.SheetPartSpacingText = "4";
        nesting.ApplySheetSpacingCommand.Execute(null);

        nesting.OpenSheet!.EdgeMarginMm.ShouldBe(12.5);
        nesting.OpenSheet.PartSpacingMm.ShouldBe(4.0);
    }

    [Fact]
    public void Naredba_NeispravanTekst_VracaPrikazBezPromjene()
    {
        var nesting = Build(NestingProfile.Default, [], postavi: false);

        nesting.SheetEdgeMarginText = "abc";
        nesting.ApplySheetSpacingCommand.Execute(null);

        nesting.OpenSheet!.EdgeMarginMm.ShouldBe(10.0);
        nesting.SheetEdgeMarginText.ShouldBe("10");
    }

    /// <summary>D4: „Vrati na tehnologiju" primjenjuje TRENUTNU vrijednost tehnologije, ne onu iz trenutka stvaranja.</summary>
    [Fact]
    public void VratiNaTehnologiju_TrenutnaVrijednostTehnologije()
    {
        var tehnologije = new List<TechnologyEntry> { Tehnologija(margina: 40.0, razmak: 8.0) };
        var nesting = Build(NestingProfile.Default, tehnologije, postavi: false);
        nesting.SetOpenSheetSpacing(25.0, 3.0);

        tehnologije[0] = tehnologije[0] with { EdgeMarginMm = 30.0, PartSpacingMm = 6.0 };   // tehnologija izmijenjena
        nesting.ResetSheetSpacingToTechnologyCommand.Execute(null);

        var lim = nesting.OpenSheet.ShouldNotBeNull();
        lim.EdgeMarginMm.ShouldBe(30.0);
        lim.EdgeMarginSource.ShouldBe(NestingValueSource.Technology);
        lim.PartSpacingMm.ShouldBe(6.0);
        lim.PartSpacingSource.ShouldBe(NestingValueSource.Technology);
    }

    /// <summary>Invarijanta D1: izmjena tehnologije NE mijenja postojeći lim implicitno (samo na izričit zahtjev).</summary>
    [Fact]
    public void IzmjenaTehnologije_PostojeciLimNepromijenjen()
    {
        var tehnologije = new List<TechnologyEntry> { Tehnologija(margina: 40.0, razmak: 8.0) };
        var nesting = Build(NestingProfile.Default, tehnologije, postavi: true);

        tehnologije[0] = tehnologije[0] with { EdgeMarginMm = 30.0, PartSpacingMm = 6.0 };
        nesting.CloseSheetCommand.Execute(null);
        nesting.OpenSheetFor(nesting.Groups[0], nesting.Groups[0].Sheets[0]);

        nesting.OpenSheet!.EdgeMarginMm.ShouldBe(40.0);
        nesting.OpenSheet.PartSpacingMm.ShouldBe(8.0);
    }

    /// <summary>M5: povećan razmak lima → amber na komadima koji su sada preblizu; komadi se NE pomiču.</summary>
    [Fact]
    public void PovecanRazmak_AmberBezPomicanja()
    {
        var nesting = Build(
            NestingProfile.Default with { MarginFromEdge = 0.0, SpacingBetweenParts = 0.0 },
            [],
            postavi: true);
        var prvi = nesting.OpenSheetPlacements[0].Placement.BoundingBox;
        PomakniDrugiNa(nesting, prvi.MaxX + 3.0, prvi.MinY);
        nesting.OpenSheetPlacements.ShouldAllBe(p => !p.HasSpacingViolation, "preduvjet: razmak lima 0");
        var prije = nesting.OpenSheet!.Placements.Select(p => (p.Id, p.Position, p.RotationDegrees)).ToList();

        nesting.SetOpenSheetSpacing(0.0, 5.0);

        nesting.OpenSheetPlacements.ShouldAllBe(p => p.HasSpacingViolation);
        nesting.OpenSheet!.Placements.Select(p => (p.Id, p.Position, p.RotationDegrees)).ShouldBe(prije);
    }

    /// <summary>
    /// Povećana margina: komadi ostaju gdje jesu, ali su sada u zabranjenom pojasu — mora se javiti „presložite lim"
    /// i G-kod ne smije ostati dostupan (prije: ništa se nije dogodilo, a „Generiraj G-code" je ostao aktivan).
    /// </summary>
    [Fact]
    public void PovecanaMargina_KomadiUPojasuMargine_JavljaPreslagivanjeIBlokiraGKod()
    {
        var nesting = Build(
            NestingProfile.Default with { MarginFromEdge = 0.0, SpacingBetweenParts = 0.0 },
            [],
            postavi: true);
        var prije = nesting.OpenSheet!.Placements.Select(p => (p.Id, p.Position, p.RotationDegrees)).ToList();

        nesting.SetOpenSheetSpacing(50.0, 0.0);

        nesting.ArrangeStatus.ShouldContain("Presložite lim");
        nesting.ExportSheetGCodeBlockedReason.ShouldNotBeEmpty();
        nesting.OpenSheet!.Placements.Select(p => (p.Id, p.Position, p.RotationDegrees)).ShouldBe(prije);
    }

    /// <summary>Dva lima ISTE zalihe (dva stroja) s različitim vrijednostima: svaki ručni smještaj koristi svoje.</summary>
    [Fact]
    public void DvaLimaIsteZalihe_SvakiKoristiSvojeVrijednosti()
    {
        var (nesting, stock) = BuildDvaStroja();
        nesting.SheetApplyToAll = false;   // ovaj test provjerava vrijednosti PO LIMU (kvačica „Za sve limove isto" isključena)

        nesting.OpenSheetFor(nesting.Groups[0], stock);
        nesting.SetOpenSheetSpacing(40.0, 5.0);
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        var ploha = nesting.OpenSheetBounds!.Value;
        nesting.OpenSheetPlacements[0].Placement.BoundingBox.MinX.ShouldBe(ploha.MinX + 40.0, 0.001);
        var prviLim = nesting.OpenSheet!.Id;

        nesting.OpenSheetFor(nesting.Groups[1], stock);
        nesting.OpenSheet!.Id.ShouldNotBe(prviLim, "preduvjet: drugi lim iste zalihe");
        nesting.SetOpenSheetSpacing(15.0, 5.0);
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        nesting.OpenSheetPlacements[0].Placement.BoundingBox.MinX.ShouldBe(ploha.MinX + 15.0, 0.001);

        nesting.OpenSheetFor(nesting.Groups[0], stock);
        nesting.OpenSheet!.EdgeMarginMm.ShouldBe(40.0, "prvi lim zadržava svoju vrijednost");
    }

    /// <summary>Kvačica „Za sve limove isto": margina, razmak i postotak rupe prenose se na SVE limove, jednim korakom.</summary>
    [Fact]
    public void ZaSveLimoveIsto_PrenosiMarginuRazmakIPostotakRupeNaDrugiLim()
    {
        var (nesting, stock) = BuildDvaStroja();
        nesting.SheetApplyToAll = true;

        nesting.OpenSheetFor(nesting.Groups[0], stock);
        nesting.OpenSheetFor(nesting.Groups[1], stock);
        var drugiLim = nesting.OpenSheet!.Id;
        nesting.OpenSheetFor(nesting.Groups[0], stock);
        nesting.OpenSheet!.Id.ShouldNotBe(drugiLim, "preduvjet: dva različita lima");

        nesting.SetOpenSheetSpacing(40.0, 7.0, 60.0);

        nesting.OpenSheetFor(nesting.Groups[1], stock);
        nesting.OpenSheet!.Id.ShouldBe(drugiLim);
        nesting.OpenSheet.EdgeMarginMm.ShouldBe(40.0);
        nesting.OpenSheet.PartSpacingMm.ShouldBe(7.0);
        nesting.OpenSheet.HoleSpacingPercent.ShouldBe(60.0);
    }

    // ---- Razmak unutar rupe (postotak razmaka komada) ------------------------------------------------------

    [Fact]
    public void PostotakRupe_Zadano90_PrikazujeSeUPoljuFlyouta()
    {
        var nesting = Build(NestingProfile.Default, [], postavi: false);

        nesting.OpenSheet!.HoleSpacingPercent.ShouldBe(90.0);
        nesting.BeginSheetSpacingEdit();
        nesting.SheetHoleSpacingText.ShouldBe("90");
    }

    [Fact]
    public void PostotakRupe_ValjanUnos_Primjenjuje()
    {
        var nesting = Build(NestingProfile.Default, [], postavi: false);

        nesting.SetOpenSheetSpacing(20.0, 5.0, 70.0);

        nesting.OpenSheet!.HoleSpacingPercent.ShouldBe(70.0);
        nesting.OpenSheet.HoleSpacingMm.ShouldBe(3.5, 1e-9);
        nesting.SheetHoleSpacingText.ShouldBe("70");
    }

    [Theory]
    [InlineData(120.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    public void PostotakRupe_NevaljanUnos_LimNetaknut(double postotak)
    {
        var nesting = Build(NestingProfile.Default, [], postavi: false, out var job);
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        nesting.SetOpenSheetSpacing(20.0, 5.0, postotak);

        promjena.ShouldBe(0);
        nesting.OpenSheet!.HoleSpacingPercent.ShouldBe(90.0);
        nesting.SheetHoleSpacingText.ShouldBe("90", "invarijanta: polje se vraća na stvarno stanje lima");
    }

    // ---- Odluka A: flyout je privremeni editor, lim je autoritet ------------------------------------------

    [Fact]
    public void OtvaranjeFlyouta_PoljaUvijekPokazujuStanjeLima()
    {
        var nesting = Build(NestingProfile.Default, [], postavi: false);
        nesting.SetOpenSheetSpacing(20.0, 5.0);
        nesting.SheetEdgeMarginText = "10";   // ostatak nekog neprimijenjenog unosa
        nesting.SheetPartSpacingText = "3";

        nesting.BeginSheetSpacingEdit();

        nesting.SheetEdgeMarginText.ShouldBe("20");
        nesting.SheetPartSpacingText.ShouldBe("5");
    }

    [Fact]
    public void ZatvaranjeSIzmjenom_PrimjenjujeJedanKorak()
    {
        var nesting = Build(NestingProfile.Default, [], postavi: false, out var job);
        nesting.SetOpenSheetSpacing(20.0, 5.0);
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        nesting.BeginSheetSpacingEdit();
        nesting.SheetEdgeMarginText = "10";
        nesting.SheetPartSpacingText = "3";
        nesting.CommitSheetSpacingEdit();

        promjena.ShouldBe(1);
        nesting.OpenSheet!.EdgeMarginMm.ShouldBe(10.0);
        nesting.OpenSheet.PartSpacingMm.ShouldBe(3.0);
        nesting.SheetSpacingLabel.ShouldBe("Margina 10 · Razmak 3");
        nesting.SheetEdgeMarginText.ShouldBe("10");
        nesting.SheetPartSpacingText.ShouldBe("3");
    }

    [Fact]
    public void ZatvaranjeBezIzmjene_BezKoraka()
    {
        var nesting = Build(NestingProfile.Default, [], postavi: false, out var job);
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        nesting.BeginSheetSpacingEdit();
        nesting.CommitSheetSpacingEdit();

        promjena.ShouldBe(0);
    }

    [Theory]
    [InlineData("abc", "3")]
    [InlineData("10", "-3")]
    [InlineData("", "3")]
    public void ZatvaranjeSNevaljanimUnosom_LimNetaknut_PoljaJednakaLimu(string margina, string razmak)
    {
        var nesting = Build(NestingProfile.Default, [], postavi: false, out var job);
        nesting.SetOpenSheetSpacing(20.0, 5.0);
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        nesting.BeginSheetSpacingEdit();
        nesting.SheetEdgeMarginText = margina;
        nesting.SheetPartSpacingText = razmak;
        nesting.CommitSheetSpacingEdit();

        promjena.ShouldBe(0);
        nesting.OpenSheet!.EdgeMarginMm.ShouldBe(20.0);
        nesting.OpenSheet.PartSpacingMm.ShouldBe(5.0);
        nesting.SheetEdgeMarginText.ShouldBe("20", "invarijanta: nakon zatvaranja polja = lim");
        nesting.SheetPartSpacingText.ShouldBe("5");
    }

    /// <summary>
    /// Obavezni slučaj iz smokea: lim 20/5 → otvori → upiši 10/3 → zatvori (klik na Presloži lim) → raspored mora
    /// koristiti 10/3. Komadi su prije bili složeni s 30/12, pa se rezultat razlikuje od oba stara stanja.
    /// </summary>
    [Fact]
    public void ZatvaranjePaPresloziLim_RasporedKoristiNoveVrijednosti()
    {
        var nesting = Build(
            NestingProfile.Default with { MarginFromEdge = 30.0, SpacingBetweenParts = 12.0 },
            [],
            postavi: true,
            out _,
            new SheetArrangeStrategyProvider([new RowSheetArrangeStrategy()]));
        nesting.SetOpenSheetSpacing(20.0, 5.0);

        nesting.BeginSheetSpacingEdit();
        nesting.SheetEdgeMarginText = "10";
        nesting.SheetPartSpacingText = "3";
        nesting.CommitSheetSpacingEdit();   // Closing flyouta — prije naredbe
        nesting.ArrangeOpenSheet().ShouldBe(SheetArrangeOperationOutcome.Success);

        var ploha = nesting.OpenSheetBounds!.Value;
        var okviri = nesting.OpenSheetPlacements.Select(p => p.Placement.BoundingBox).ToList();
        okviri.Min(b => b.MinX).ShouldBe(ploha.MinX + 10.0, 0.001);
        okviri.Min(b => b.MinY).ShouldBe(ploha.MinY + 10.0, 0.001);
        Razmak(okviri[0], okviri[1]).ShouldBe(3.0, 0.001);
    }

    /// <summary>Razmak dvaju okvira koji se ne preklapaju: najveća od četiri razlike rubova.</summary>
    private static double Razmak(Aabb a, Aabb b)
        => new[] { b.MinX - a.MaxX, a.MinX - b.MaxX, b.MinY - a.MaxY, a.MinY - b.MaxY }.Max();

    // ---- Harness ---------------------------------------------------------------------------------------------

    private static TechnologyEntry Tehnologija(double? margina, double? razmak) => new()
    {
        Name = "Čelik 5 mm",
        Material = "Čelik",
        ThicknessMm = 5.0,
        EdgeMarginMm = margina,
        PartSpacingMm = razmak,
    };

    /// <summary>Dva kvadrata 100 × 100 na limu 2000 × 1000 (Čelik 5 mm); <paramref name="postavi"/> = oba ručno smještena.</summary>
    private static NestingViewModel Build(NestingProfile profil, List<TechnologyEntry> tehnologije, bool postavi)
        => Build(profil, tehnologije, postavi, out _);

    private static NestingViewModel Build(
        NestingProfile profil, List<TechnologyEntry> tehnologije, bool postavi, out JobViewModel job, ISheetArrangeStrategyProvider? arrange = null)
    {
        var stock = new SheetStock { Material = "Čelik", ThicknessMm = 5.0, Width = 2000, Height = 1000, Quantity = 1 };
        var nazivi = new[] { "A", "B" };
        var parts = nazivi.Select(n => new Part
        {
            Name = n,
            Source = PartSource.FromDxf(Guid.NewGuid()),
            Machine = Plazma,
            Material = "Čelik",
            ThicknessMm = 5.0,
            Quantity = 1,
        }).ToList();
        var kvadrat = Konture([Ring((0, 0), (100, 0), (100, 100), (0, 100))]);

        var processor = Substitute.For<IJobProcessor>();
        processor.Process(Arg.Any<ProjectDocument>()).Returns(ci => new JobResult
        {
            Parts = ci.Arg<ProjectDocument>().Parts
                .Select(p => new JobPartResult
                {
                    Part = p,
                    Result = new PartResult
                    {
                        PartId = p.Id,
                        Validation = new ValidationReport([]),
                        Contours = kvadrat,
                        Review = [],
                        Toolpaths = [],
                    },
                })
                .ToList(),
        });

        var catalog = Substitute.For<IShapeTemplateCatalog>();
        catalog.Templates.Returns([]);
        var technologies = Substitute.For<ITechnologyRepository>();
        technologies.GetAll().Returns(_ => [.. tehnologije]);   // živo: test smije promijeniti biblioteku
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });

        job = new JobViewModel(processor, catalog, technologies, report, Substitute.For<IFileHashService>(), new PartStageResolver());
        job.LoadDocument(new ProjectDocument { Name = "T", Parts = parts, Sheets = [stock], NestingProfile = profil });

        var nesting = new NestingViewModel(job, arrange: arrange);
        nesting.OpenSheetFor(nesting.Groups[0], stock);
        if (postavi)
        {
            foreach (var naziv in nazivi)
            {
                nesting.PlaceOnOpenSheet(nesting.OpenSheetParts.Single(s => s.Item.Part.Name == naziv));
            }

            nesting.OpenSheetPlacements.Count.ShouldBe(nazivi.Length);
        }

        return nesting;
    }

    /// <summary>Dva dijela, svaki na DRUGOM stroju, ista zaliha → dvije grupe, dva lima iste zalihe.</summary>
    private static (NestingViewModel Nesting, SheetStock Stock) BuildDvaStroja()
    {
        var stock = new SheetStock { Material = "Čelik", ThicknessMm = 5.0, Width = 2000, Height = 1000, Quantity = 2 };
        var drugiStroj = new MachineProfile { Name = "Plazma 2", PostProcessorId = "inostvor.post.mach3" };
        var parts = new[] { ("A", Plazma), ("B", drugiStroj) }.Select(d => new Part
        {
            Name = d.Item1,
            Source = PartSource.FromDxf(Guid.NewGuid()),
            Machine = d.Item2,
            Material = "Čelik",
            ThicknessMm = 5.0,
            Quantity = 1,
        }).ToList();
        var kvadrat = Konture([Ring((0, 0), (100, 0), (100, 100), (0, 100))]);

        var processor = Substitute.For<IJobProcessor>();
        processor.Process(Arg.Any<ProjectDocument>()).Returns(ci => new JobResult
        {
            Parts = ci.Arg<ProjectDocument>().Parts
                .Select(p => new JobPartResult
                {
                    Part = p,
                    Result = new PartResult
                    {
                        PartId = p.Id,
                        Validation = new ValidationReport([]),
                        Contours = kvadrat,
                        Review = [],
                        Toolpaths = [],
                    },
                })
                .ToList(),
        });

        var catalog = Substitute.For<IShapeTemplateCatalog>();
        catalog.Templates.Returns([]);
        var technologies = Substitute.For<ITechnologyRepository>();
        technologies.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });

        var job = new JobViewModel(processor, catalog, technologies, report, Substitute.For<IFileHashService>(), new PartStageResolver());
        job.LoadDocument(new ProjectDocument { Name = "T", Parts = parts, Sheets = [stock], NestingProfile = NestingProfile.Default });

        var nesting = new NestingViewModel(job);
        nesting.Groups.Count.ShouldBe(2, "preduvjet: dvije strojne grupe");
        return (nesting, stock);
    }

    private static void PomakniDrugiNa(NestingViewModel nesting, double x, double y)
    {
        var drugi = nesting.OpenSheetPlacements[1].Placement;
        var c = drugi.BoundingBox.Center;
        nesting.BeginDrag(c);
        nesting.EndDrag(c);
        nesting.BeginDrag(c);
        var cilj = new Point2(c.X + (x - drugi.BoundingBox.MinX), c.Y + (y - drugi.BoundingBox.MinY));
        nesting.DragTo(cilj);
        nesting.EndDrag(cilj);
    }

    private static LineSeg[] Ring(params (double X, double Y)[] tocke)
    {
        var bridovi = new LineSeg[tocke.Length];
        for (var i = 0; i < tocke.Length; i++)
        {
            var a = tocke[i];
            var b = tocke[(i + 1) % tocke.Length];
            bridovi[i] = new LineSeg(new Point2(a.X, a.Y), new Point2(b.X, b.Y));
        }

        return bridovi;
    }

    private static IReadOnlyList<Contour> Konture(LineSeg[][] prstenovi)
    {
        var entities = prstenovi.Select(r => new ImportedEntity(r, "0", "TEST", null)).ToArray();
        return new ContourClassifier().Classify(new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours);
    }
}
