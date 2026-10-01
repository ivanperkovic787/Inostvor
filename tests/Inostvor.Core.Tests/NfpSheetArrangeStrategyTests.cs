using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// N5.4 4.4d — NFP raspoređivač nad EGZAKTNIM pravokutnim NFP-om (bez Clippera).
///
/// <para>Za dva osno poravnata pravokutnika NFP je pravokutnik
/// <c>[A.min − B.max, A.max − B.min]</c> (napuhani obrisi), pa su očekivani položaji točni brojevi.
/// Stvarna geometrija (Clipper) je u Integration testu.</para>
/// </summary>
public sealed class NfpSheetArrangeStrategyTests
{
    private const double Razmak = 4.0;

    private static readonly Guid Lim = new("00000000-0000-0000-0000-0000000000f0");

    private static readonly Guid P = new("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid Q = new("00000000-0000-0000-0000-00000000000b");

    // ---- Lažni servisi: pravokutni dijelovi -----------------------------------------------------------

    /// <summary>Dio = pravokutnik w × h s ishodištem u donjem lijevom kutu; pod 90° dimenzije se zamijene.</summary>
    private sealed class PravokutnaGeometrija(Dictionary<Guid, (double W, double H)> dijelovi, HashSet<Guid>? poOkviru = null)
        : INestingGeometryService
    {
        public NestingPolygon? Resolve(Part part, IReadOnlyList<ProjectDxfSource> dxfSources, NestingGeometryOptions options)
            => throw new InvalidOperationException("Ne smije se zvati.");

        public NestingOutlineResult FromContours(Guid partId, IReadOnlyList<Contour> contours, double rotationDegrees, NestingGeometryOptions options)
        {
            var kut = ((rotationDegrees % 360.0) + 360.0) % 360.0;
            var (w, h) = Dimenzije(dijelovi[partId], kut);
            var d = options.SpacingBetweenPartsMm / 2.0;
            Point2[] obris = [new(-d, -d), new(w + d, -d), new(w + d, h + d), new(-d, h + d)];
            var poligon = new NestingPolygon
            {
                PartId = partId,
                Outline = obris,
                Bounds = Aabb.FromPoints(obris),
                Key = new NestingGeometryKey(
                    new NestingGeometryFingerprint(FormattableString.Invariant($"{partId}")),
                    kut,
                    options.SpacingBetweenPartsMm,
                    options.TessellationToleranceMm),
            };

            return poOkviru?.Contains(partId) == true
                ? NestingOutlineResult.BoundingFrame(poligon)
                : NestingOutlineResult.Outline(poligon);
        }
    }

    /// <summary>Egzaktan NFP dvaju pravokutnika: translacije pomičnog pri kojima se preklapaju.</summary>
    private sealed class PravokutnaKolizija : INestingCollisionService
    {
        public NfpRegion GetForbiddenTranslations(NestingPolygon stationary, NestingPolygon moving)
        {
            var a = stationary.Bounds;
            var b = moving.Bounds;
            Point2[] obris =
            [
                new(a.MinX - b.MaxX, a.MinY - b.MaxY),
                new(a.MaxX - b.MinX, a.MinY - b.MaxY),
                new(a.MaxX - b.MinX, a.MaxY - b.MinY),
                new(a.MinX - b.MaxX, a.MaxY - b.MinY),
            ];
            return new NfpRegion
            {
                Stationary = stationary.Key,
                Moving = moving.Key,
                Outline = obris,
                Bounds = Aabb.FromPoints(obris),
            };
        }
    }

    private static (double W, double H) Dimenzije((double W, double H) d, double kut)
        => kut is 90.0 or 270.0 ? (d.H, d.W) : d;

    // ---- Graditelji ------------------------------------------------------------------------------------

    private sealed record Postava(SheetArrangeInput Ulaz, PreparedNfpSet Skup);

    private static Postava Pripremi(
        Aabb usable,
        Dictionary<Guid, (double W, double H)> dijelovi,
        (Guid Id, Guid PartId)[] placementi,
        double[] kutovi,
        HashSet<Guid>? poOkviru = null)
    {
        var placements = placementi
            .Select(p => new Placement { Id = p.Id, PartId = p.PartId, SheetId = Lim })
            .ToList();

        var okviri = new Dictionary<SheetArrangeOrientationKey, Aabb>();
        foreach (var p in placements)
        {
            foreach (var kut in kutovi)
            {
                var (w, h) = Dimenzije(dijelovi[p.PartId], kut);
                okviri[new SheetArrangeOrientationKey(p.Id, kut)] = new Aabb(0.0, 0.0, w, h);
            }
        }

        var ulaz = new SheetArrangeInput
        {
            UsableSheetBounds = usable,
            SpacingBetweenPartsMm = Razmak,
            AllowedRotationsDegrees = kutovi,
            Placements = placements,
            OrientedBounds = okviri,
        };

        var producent = new PreparedNfpSetBuilder(new PravokutnaGeometrija(dijelovi, poOkviru), new PravokutnaKolizija());
        var razrjesenje = producent.ResolveVariants(
            new NfpPreparationInput
            {
                Parts = [.. placements.Select(p => p.PartId).Distinct()
                    .Select(id => new NfpPartContours { PartId = id, Contours = [] })],
                RotationsDegrees = kutovi,
                Options = new NestingGeometryOptions
                {
                    SpacingBetweenPartsMm = Razmak,
                    TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
                },
            },
            CancellationToken.None);

        return new Postava(ulaz, producent.PreparePairs(razrjesenje, null, CancellationToken.None));
    }

    private static Guid Id(int n) => new(FormattableString.Invariant($"00000000-0000-0000-0000-{n:D12}"));

    private static Dictionary<Guid, (Point2 Polozaj, double Kut)> Mapa(SheetArrangeResult r)
        => r.Placements.ToDictionary(p => p.Id, p => (p.Position, p.RotationDegrees));

    // ---- Testovi ---------------------------------------------------------------------------------------

    /// <summary>
    /// Prvi komad DODIRUJE donji lijevi rub korisne plohe — IFP iz sirovog okvira, bez razmaka/2 prema
    /// rubu (odluka A).
    /// </summary>
    [Fact]
    public void JedanKomad_DodirujeRubPloheBezPolaRazmaka()
    {
        var p1 = Id(1);
        var s = Pripremi(new Aabb(10.0, 10.0, 510.0, 310.0),
            new Dictionary<Guid, (double, double)> { [P] = (100.0, 60.0) }, [(p1, P)], [0.0]);

        var r = new NfpSheetArrangeStrategy().Arrange(s.Ulaz, s.Skup);

        r.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        var komad = r.Placements.Single();
        komad.Position.ShouldBe(new Point2(10.0, 10.0));
        komad.BoundingBox.ShouldBe(new Aabb(10.0, 10.0, 110.0, 70.0));
    }

    /// <summary>
    /// Drugi komad sjeda na donji rub, uz prvi, na TOČNO zadani razmak. Položaj (114, 10) nije vrh ni
    /// NFP-a ni IFP-a — postoji samo kao presjek desnog brida NFP-a s donjim rubom IFP-a.
    /// </summary>
    [Fact]
    public void DrugiKomad_UzRubIUzSusjeda_PresjekNfpIRubaIfp()
    {
        var s = Pripremi(new Aabb(10.0, 10.0, 510.0, 310.0),
            new Dictionary<Guid, (double, double)> { [P] = (100.0, 60.0) }, [(Id(1), P), (Id(2), P)], [0.0]);

        var r = new NfpSheetArrangeStrategy().Arrange(s.Ulaz, s.Skup);

        r.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        var polozaji = r.Placements.Select(p => p.Position).OrderBy(p => p.X).ToList();
        polozaji[0].X.ShouldBe(10.0, 1e-9);
        polozaji[0].Y.ShouldBe(10.0, 1e-9);
        polozaji[1].X.ShouldBe(10.0 + 100.0 + Razmak, 1e-9);
        polozaji[1].Y.ShouldBe(10.0, 1e-9);
    }

    /// <summary>Pod 0° ne stane (300 > 250), pod 90° stane → komad se zakrene.</summary>
    [Fact]
    public void KomadKojiStaneSamoZakrenut_ZakreneSe()
    {
        var p1 = Id(1);
        var s = Pripremi(new Aabb(0.0, 0.0, 250.0, 400.0),
            new Dictionary<Guid, (double, double)> { [P] = (300.0, 100.0) }, [(p1, P)], [0.0, 90.0]);

        var r = new NfpSheetArrangeStrategy().Arrange(s.Ulaz, s.Skup);

        r.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        r.Placements.Single().RotationDegrees.ShouldBe(90.0);
    }

    [Fact]
    public void KomadNeStaneNiPodJednimKutom_PieceDoesNotFit()
    {
        var velik = Id(7);
        var s = Pripremi(new Aabb(0.0, 0.0, 500.0, 300.0),
            new Dictionary<Guid, (double, double)> { [P] = (100.0, 50.0), [Q] = (600.0, 600.0) },
            [(Id(1), P), (velik, Q)], [0.0, 90.0]);

        var r = new NfpSheetArrangeStrategy().Arrange(s.Ulaz, s.Skup);

        r.Outcome.ShouldBe(SheetArrangeOutcome.PieceDoesNotFit);
        r.FailedPlacementId.ShouldBe(velik);
    }

    /// <summary>Svaki pojedinačno stane, oba zajedno ne → kolektivni uzrok.</summary>
    [Fact]
    public void SviPojedinacnoStanuZajednoNe_CannotArrangeAll()
    {
        var s = Pripremi(new Aabb(0.0, 0.0, 250.0, 100.0),
            new Dictionary<Guid, (double, double)> { [P] = (200.0, 80.0) }, [(Id(1), P), (Id(2), P)], [0.0]);

        var r = new NfpSheetArrangeStrategy().Arrange(s.Ulaz, s.Skup);

        r.Outcome.ShouldBe(SheetArrangeOutcome.CannotArrangeAll);
    }

    /// <summary>
    /// Determinizam po IDENTITETU: preslikavanje <c>Placement.Id → (Position, Rotation)</c> isto je bez
    /// obzira na redoslijed placementa na ulazu (N5.2 identitet).
    /// </summary>
    [Fact]
    public void RedoslijedUlaza_NeMijenjaRasporedPoIdentitetu()
    {
        var dijelovi = new Dictionary<Guid, (double, double)> { [P] = (100.0, 60.0), [Q] = (40.0, 90.0) };
        (Guid, Guid)[] placementi = [(Id(1), P), (Id(2), Q), (Id(3), P), (Id(4), Q), (Id(5), P)];
        var usable = new Aabb(0.0, 0.0, 400.0, 300.0);

        var a = Pripremi(usable, dijelovi, placementi, [0.0, 90.0]);
        var b = Pripremi(usable, dijelovi, [.. Enumerable.Reverse(placementi)], [0.0, 90.0]);

        var ra = new NfpSheetArrangeStrategy().Arrange(a.Ulaz, a.Skup);
        var rb = new NfpSheetArrangeStrategy().Arrange(b.Ulaz, b.Skup);

        ra.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        rb.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        Mapa(rb).ShouldBe(Mapa(ra), ignoreOrder: true);

        // Izlaz je u ORIGINALNOM poretku svakog ulaza.
        rb.Placements.Select(p => p.Id).ShouldBe(b.Ulaz.Placements.Select(p => p.Id), ignoreOrder: false);
    }

    /// <summary>AABB predfiltar samo odbacuje nemoguće parove: isti ulaz i skup → isti raspored s filtrom i bez.</summary>
    [Fact]
    public void Predfiltar_NeMijenjaRezultat()
    {
        var dijelovi = new Dictionary<Guid, (double, double)> { [P] = (100.0, 60.0), [Q] = (40.0, 90.0) };
        var s = Pripremi(new Aabb(0.0, 0.0, 400.0, 300.0), dijelovi,
            [(Id(1), P), (Id(2), Q), (Id(3), P), (Id(4), Q), (Id(5), P), (Id(6), Q)], [0.0, 90.0]);

        var sFiltrom = new NfpSheetArrangeStrategy(prefilter: true).Arrange(s.Ulaz, s.Skup);
        var bezFiltra = new NfpSheetArrangeStrategy(prefilter: false).Arrange(s.Ulaz, s.Skup);

        sFiltrom.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        bezFiltra.Outcome.ShouldBe(sFiltrom.Outcome);
        Mapa(bezFiltra).ShouldBe(Mapa(sFiltrom), ignoreOrder: true);
    }

    /// <summary>
    /// N5.7 P1b: filtar bridova u NFP × NFP samo preskače bridove izvan preklapanja okvira para — isti ulaz i
    /// skup → isti raspored s filtrom i bez njega, i uz uključen i uz isključen predfiltar.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FiltarBridova_NeMijenjaRezultat(bool predfiltar)
    {
        var dijelovi = new Dictionary<Guid, (double, double)> { [P] = (100.0, 60.0), [Q] = (40.0, 90.0) };
        var s = Pripremi(new Aabb(0.0, 0.0, 400.0, 300.0), dijelovi,
            [(Id(1), P), (Id(2), Q), (Id(3), P), (Id(4), Q), (Id(5), P), (Id(6), Q), (Id(7), P), (Id(8), Q)], [0.0, 90.0]);

        var sFiltrom = new NfpSheetArrangeStrategy(predfiltar, edgeFilter: true).Arrange(s.Ulaz, s.Skup);
        var bezFiltra = new NfpSheetArrangeStrategy(predfiltar, edgeFilter: false).Arrange(s.Ulaz, s.Skup);

        sFiltrom.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        bezFiltra.Outcome.ShouldBe(sFiltrom.Outcome);
        Mapa(bezFiltra).ShouldBe(Mapa(sFiltrom), ignoreOrder: true);
    }

    /// <summary>
    /// N5.7 P2b: predikat „brid unutar ε" daje istu odluku kao točna minimalna udaljenost — isti raspored s
    /// predikatom i bez njega, uz predfiltar ON i OFF. Raspored sadrži komade na TOČNO zadanom razmaku, dakle
    /// kandidate na granici NFP-a (grana kontakta, udaljenost ≤ ε).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PredikatEpsilon_NeMijenjaRezultat(bool predfiltar)
    {
        var dijelovi = new Dictionary<Guid, (double, double)> { [P] = (100.0, 60.0), [Q] = (40.0, 90.0) };
        var s = Pripremi(new Aabb(0.0, 0.0, 400.0, 300.0), dijelovi,
            [(Id(1), P), (Id(2), Q), (Id(3), P), (Id(4), Q), (Id(5), P), (Id(6), Q), (Id(7), P), (Id(8), Q)], [0.0, 90.0]);

        var sPredikatom = new NfpSheetArrangeStrategy(predfiltar, edgeFilter: true, epsilonPredicate: true).Arrange(s.Ulaz, s.Skup);
        var bezPredikata = new NfpSheetArrangeStrategy(predfiltar, edgeFilter: true, epsilonPredicate: false).Arrange(s.Ulaz, s.Skup);

        sPredikatom.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        bezPredikata.Outcome.ShouldBe(sPredikatom.Outcome);
        Mapa(bezPredikata).ShouldBe(Mapa(sPredikatom), ignoreOrder: true);

        // Kontakt je stvarno u igri: barem dva komada su na točno zadanom razmaku (okviri su sirovi, bez razmaka).
        var okviri = sPredikatom.Placements.Select(p => p.BoundingBox).ToList();
        okviri.Any(a => okviri.Any(b =>
                Math.Abs(b.MinX - a.MaxX - Razmak) < 1e-6 || Math.Abs(b.MinY - a.MaxY - Razmak) < 1e-6))
            .ShouldBeTrue("raspored mora sadržavati komade na točno zadanom razmaku (kontakt na granici NFP-a)");
    }

    /// <summary>
    /// N5.7 P3: indeks bridova po Y samo sužava skup bridova za PIP i predikat ε, uz isti točan test — isti raspored
    /// (isti položaj i kut za svaki komad, isti ishod) s indeksom i bez njega, za predfiltar ON/OFF i predikat ON/OFF.
    /// Raspored sadrži komade na TOČNO zadanom razmaku, dakle kandidate na granici NFP-a.
    /// </summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void IndeksBridova_NeMijenjaRezultat(bool predfiltar, bool predikat)
    {
        var dijelovi = new Dictionary<Guid, (double, double)> { [P] = (100.0, 60.0), [Q] = (40.0, 90.0) };
        var s = Pripremi(new Aabb(0.0, 0.0, 400.0, 300.0), dijelovi,
            [(Id(1), P), (Id(2), Q), (Id(3), P), (Id(4), Q), (Id(5), P), (Id(6), Q), (Id(7), P), (Id(8), Q)], [0.0, 90.0]);

        var sIndeksom = new NfpSheetArrangeStrategy(predfiltar, edgeFilter: true, epsilonPredicate: predikat, edgeIndex: true).Arrange(s.Ulaz, s.Skup);
        var bezIndeksa = new NfpSheetArrangeStrategy(predfiltar, edgeFilter: true, epsilonPredicate: predikat, edgeIndex: false).Arrange(s.Ulaz, s.Skup);

        sIndeksom.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        bezIndeksa.Outcome.ShouldBe(sIndeksom.Outcome);
        Mapa(bezIndeksa).ShouldBe(Mapa(sIndeksom), ignoreOrder: true);

        var okviri = sIndeksom.Placements.Select(p => p.BoundingBox).ToList();
        okviri.Any(a => okviri.Any(b =>
                Math.Abs(b.MinX - a.MaxX - Razmak) < 1e-6 || Math.Abs(b.MinY - a.MaxY - Razmak) < 1e-6))
            .ShouldBeTrue("raspored mora sadržavati komade na točno zadanom razmaku (kontakt na granici NFP-a)");
    }

    /// <summary>Drugo pokretanje nad vlastitim rezultatom → <c>NoChange</c>.</summary>
    [Fact]
    public void DrugoPokretanje_NoChange()
    {
        var s = Pripremi(new Aabb(0.0, 0.0, 400.0, 300.0),
            new Dictionary<Guid, (double, double)> { [P] = (100.0, 60.0) }, [(Id(1), P), (Id(2), P)], [0.0]);
        var strategija = new NfpSheetArrangeStrategy();

        var prvi = strategija.Arrange(s.Ulaz, s.Skup);
        var drugi = strategija.Arrange(s.Ulaz with { Placements = prvi.Placements }, s.Skup);

        prvi.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        drugi.Outcome.ShouldBe(SheetArrangeOutcome.NoChange);
    }

    /// <summary>Dio po okviru (više tijela, S7) slaže se kao svaki drugi.</summary>
    [Fact]
    public void DioPoOkviru_SlazeSeNormalno()
    {
        var s = Pripremi(new Aabb(0.0, 0.0, 400.0, 300.0),
            new Dictionary<Guid, (double, double)> { [P] = (100.0, 60.0), [Q] = (80.0, 80.0) },
            [(Id(1), P), (Id(2), Q)], [0.0], poOkviru: new HashSet<Guid> { Q });

        var r = new NfpSheetArrangeStrategy().Arrange(s.Ulaz, s.Skup);

        r.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        r.Placements.Count.ShouldBe(2);
    }

    [Fact]
    public void NaslijedenaArrange_Baca()
    {
        var s = Pripremi(new Aabb(0.0, 0.0, 400.0, 300.0),
            new Dictionary<Guid, (double, double)> { [P] = (100.0, 60.0) }, [(Id(1), P)], [0.0]);

        Should.Throw<InvalidOperationException>(() => new NfpSheetArrangeStrategy().Arrange(s.Ulaz));
    }
}
