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
    /// Generiranje kandidata po TRAKAMA (staje na prvoj traci s valjanim) daje točno isti raspored kao generiranje svih kandidata:
    /// isti ulaz i skup, uz više kutova i više komada (kandidati se protežu kroz nekoliko traka).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void KandidatiPoTrakama_NeMijenjajuRezultat(bool predfiltar)
    {
        var dijelovi = new Dictionary<Guid, (double, double)> { [P] = (100.0, 60.0), [Q] = (40.0, 90.0) };
        var s = Pripremi(new Aabb(0.0, 0.0, 400.0, 300.0), dijelovi,
            [(Id(1), P), (Id(2), Q), (Id(3), P), (Id(4), Q), (Id(5), P), (Id(6), Q), (Id(7), P), (Id(8), Q), (Id(9), P), (Id(10), Q), (Id(11), P), (Id(12), Q)],
            [0.0, 90.0]);

        var poTrakama = new NfpSheetArrangeStrategy(predfiltar, edgeFilter: true) { UseBands = true }.Arrange(s.Ulaz, s.Skup);
        var svi = new NfpSheetArrangeStrategy(predfiltar, edgeFilter: true) { UseBands = false }.Arrange(s.Ulaz, s.Skup);

        poTrakama.Outcome.ShouldBe(svi.Outcome);
        Mapa(poTrakama).ShouldBe(Mapa(svi), ignoreOrder: true);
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

    // ---- N5.10: izvor NFP-ova na zahtjev (dizajn; produkcija ga još ne koristi) ---------------------------

    /// <summary>Kolizijski servis koji broji pozive (i po želji nešto napravi nakon n-tog).</summary>
    private sealed class BrojecaKolizija(INestingCollisionService unutarnja, Action<int>? nakonPoziva = null) : INestingCollisionService
    {
        public int Poziva { get; private set; }

        public NfpRegion GetForbiddenTranslations(NestingPolygon stationary, NestingPolygon moving)
        {
            Poziva++;
            var region = unutarnja.GetForbiddenTranslations(stationary, moving);
            nakonPoziva?.Invoke(Poziva);
            return region;
        }
    }

    private sealed record LijenaPostava(SheetArrangeInput Ulaz, PreparedNfpSet Skup, LazyNfpProvider Izvor, BrojecaKolizija Kolizija);

    /// <summary>Isti ulaz kao <see cref="Pripremi"/>; uz pripremljeni skup i izvor na zahtjev nad zasebnim, brojećim servisom.</summary>
    private static LijenaPostava PripremiLijeno(
        Aabb usable,
        Dictionary<Guid, (double W, double H)> dijelovi,
        (Guid Id, Guid PartId)[] placementi,
        double[] kutovi,
        Action<int>? nakonPoziva = null)
    {
        var pripremljeno = Pripremi(usable, dijelovi, placementi, kutovi);
        var kolizija = new BrojecaKolizija(new PravokutnaKolizija(), nakonPoziva);
        var producent = new PreparedNfpSetBuilder(new PravokutnaGeometrija(dijelovi), kolizija);
        var razrjesenje = producent.ResolveVariants(
            new NfpPreparationInput
            {
                Parts = [.. pripremljeno.Ulaz.Placements.Select(p => p.PartId).Distinct()
                    .Select(id => new NfpPartContours { PartId = id, Contours = [] })],
                RotationsDegrees = kutovi,
                Options = new NestingGeometryOptions
                {
                    SpacingBetweenPartsMm = Razmak,
                    TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
                },
            },
            CancellationToken.None);

        return new LijenaPostava(pripremljeno.Ulaz, pripremljeno.Skup, producent.CreateLazyProvider(razrjesenje), kolizija);
    }

    /// <summary>Četiri RAZLIČITA dijela po jedan komad — svaki zatraženi par je drugi par.</summary>
    private static LijenaPostava CetiriRazlicita(Action<int>? nakonPoziva = null)
    {
        Guid a = Id(101), b = Id(102), c = Id(103), d = Id(104);
        var dijelovi = new Dictionary<Guid, (double, double)> { [a] = (100.0, 60.0), [b] = (40.0, 90.0), [c] = (80.0, 50.0), [d] = (60.0, 30.0) };
        return PripremiLijeno(new Aabb(0.0, 0.0, 400.0, 300.0), dijelovi,
            [(Id(1), a), (Id(2), b), (Id(3), c), (Id(4), d)], [0.0, 90.0], nakonPoziva);
    }

    /// <summary>
    /// N5.10 GATE: isti ulaz, isti FFD → izvor na zahtjev daje ISTI rezultat kao pripremljeni skup (ishod, položaj,
    /// kut i okvir svakog komada), uz predfiltar ON i OFF. Raspored sadrži kontakt na točno zadanom razmaku.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void IzvorNaZahtjev_IstiRezultatKaoPripremljeniSkup(bool predfiltar)
    {
        var dijelovi = new Dictionary<Guid, (double, double)> { [P] = (100.0, 60.0), [Q] = (40.0, 90.0) };
        var s = PripremiLijeno(new Aabb(0.0, 0.0, 400.0, 300.0), dijelovi,
            [(Id(1), P), (Id(2), Q), (Id(3), P), (Id(4), Q), (Id(5), P), (Id(6), Q), (Id(7), P), (Id(8), Q)], [0.0, 90.0]);

        var pripremljeno = new NfpSheetArrangeStrategy(predfiltar).Arrange(s.Ulaz, s.Skup);
        var naZahtjev = new NfpSheetArrangeStrategy(predfiltar).Arrange(s.Ulaz, s.Izvor, null, CancellationToken.None);

        pripremljeno.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        naZahtjev.Outcome.ShouldBe(pripremljeno.Outcome);
        Mapa(naZahtjev).ShouldBe(Mapa(pripremljeno), ignoreOrder: true);
        naZahtjev.Placements.Select(p => (p.Id, p.BoundingBox)).ShouldBe(pripremljeno.Placements.Select(p => (p.Id, p.BoundingBox)));

        var okviri = naZahtjev.Placements.Select(p => p.BoundingBox).ToList();
        okviri.Any(a => okviri.Any(b =>
                Math.Abs(b.MinX - a.MaxX - Razmak) < 1e-6 || Math.Abs(b.MinY - a.MaxY - Razmak) < 1e-6))
            .ShouldBeTrue("raspored mora sadržavati komade na točno zadanom razmaku (kontakt na granici NFP-a)");
    }

    /// <summary>
    /// N5.10: računaju se SAMO zatraženi parovi. Četiri različita dijela, dva kuta: pripremljeni skup ima 8² = 64
    /// para, a pretraga traži |kutova| · N(N − 1)/2 = 12 (nepomični pod izabranim kutom × pomični pod svakim).
    /// Isti rezultat kao pripremljeni skup.
    /// </summary>
    [Fact]
    public void IzvorNaZahtjev_RacunaSamoZatrazeneParove()
    {
        var s = CetiriRazlicita();

        var pripremljeno = new NfpSheetArrangeStrategy().Arrange(s.Ulaz, s.Skup);
        var naZahtjev = new NfpSheetArrangeStrategy().Arrange(s.Ulaz, s.Izvor, null, CancellationToken.None);

        naZahtjev.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        Mapa(naZahtjev).ShouldBe(Mapa(pripremljeno), ignoreOrder: true);
        s.Skup.NfpCount.ShouldBe(64);
        s.Izvor.DistinctPairs.ShouldBe(12);
        s.Kolizija.Poziva.ShouldBe(12, "svaki zatraženi par točno jednom u servis");
    }

    /// <summary>
    /// N5.10: prekid tijekom pretrage je STVARAN prekid rada — nakon prekida nijedan novi par se ne računa, nema
    /// rezultata.
    /// </summary>
    [Fact]
    public void IzvorNaZahtjev_PrekidTijekomPretrage_BacaINeRacunaDalje()
    {
        using var cts = new CancellationTokenSource();
        var s = CetiriRazlicita(n =>
        {
            if (n == 3)
            {
                cts.Cancel();
            }
        });

        Should.Throw<OperationCanceledException>(() => new NfpSheetArrangeStrategy().Arrange(s.Ulaz, s.Izvor, null, cts.Token));
        s.Kolizija.Poziva.ShouldBe(3);
    }

    /// <summary>N5.10: iste ulazne provjere kao pripremljeni skup — pogrešan razmak je greška ugovora, bez izračuna.</summary>
    [Fact]
    public void IzvorNaZahtjev_PogresanRazmak_BacaBezIzracuna()
    {
        var s = CetiriRazlicita();

        Should.Throw<InvalidOperationException>(
            () => new NfpSheetArrangeStrategy().Arrange(s.Ulaz with { SpacingBetweenPartsMm = Razmak + 1.0 }, s.Izvor, null, CancellationToken.None));
        s.Kolizija.Poziva.ShouldBe(0);
    }

    /// <summary>N5.10: ponovljeni zahtjev za isti par ne ide ponovno u servis; obris je isti kao u pripremljenom skupu.</summary>
    [Fact]
    public void IzvorNaZahtjev_PonovljeniZahtjev_JedanIzracunIstiObris()
    {
        var s = CetiriRazlicita();
        var a = s.Izvor.Variants[0];
        var b = s.Izvor.Variants[3];

        var prvi = s.Izvor.GetForbiddenTranslations(a, b, CancellationToken.None);
        var drugi = s.Izvor.GetForbiddenTranslations(a, b, CancellationToken.None);

        drugi.ShouldBeSameAs(prvi);
        s.Kolizija.Poziva.ShouldBe(1);
        s.Izvor.Requests.ShouldBe(2);
        prvi.Outline.ShouldBe(s.Skup.Get(a, b).Outline);
    }

    // ---- N5.10-M: napredak komad k / N, CreateProvider, javni ugovor nad izvorom ---------------------------

    private sealed class ListaNapretka : IProgress<SheetArrangeProgress>
    {
        public List<SheetArrangeProgress> Stavke { get; } = [];

        public void Report(SheetArrangeProgress value) => Stavke.Add(value);
    }

    /// <summary>N5.10: napredak je komad k / N — (0, N) prije prvog komada, pa (k, N) nakon svakog smještenog.</summary>
    [Fact]
    public void Napredak_KomadPoKomad_OdNuleDoN()
    {
        var s = CetiriRazlicita();
        var napredak = new ListaNapretka();

        new NfpSheetArrangeStrategy().Arrange(s.Ulaz, s.Izvor, napredak, CancellationToken.None)
            .Outcome.ShouldBe(SheetArrangeOutcome.Success);

        napredak.Stavke.ShouldBe(new SheetArrangeProgress[] { new(0, 4), new(1, 4), new(2, 4), new(3, 4), new(4, 4) });
    }

    /// <summary>N5.10: neuspjeh (<c>CannotArrangeAll</c>) nikad ne javi (N, N) — zadnji izvještaj je zadnji smješteni komad.</summary>
    [Fact]
    public void Napredak_CannotArrangeAll_BezZavrsnogIzvjestaja()
    {
        var dijelovi = new Dictionary<Guid, (double, double)> { [P] = (100.0, 60.0) };
        var s = PripremiLijeno(new Aabb(0.0, 0.0, 120.0, 70.0), dijelovi, [(Id(1), P), (Id(2), P)], [0.0]);
        var napredak = new ListaNapretka();

        new NfpSheetArrangeStrategy().Arrange(s.Ulaz, s.Izvor, napredak, CancellationToken.None)
            .Outcome.ShouldBe(SheetArrangeOutcome.CannotArrangeAll);

        napredak.Stavke.ShouldBe(new SheetArrangeProgress[] { new(0, 2), new(1, 2) });
    }

    /// <summary>N5.10: <c>CreateProvider</c> je jedino mjesto provjere razmaka i tolerancije — nesklad baca prije izračuna.</summary>
    [Fact]
    public void CreateProvider_DrugiRazmakIliTolerancija_Baca()
    {
        var kolizija = new BrojecaKolizija(new PravokutnaKolizija());
        var producent = new PreparedNfpSetBuilder(new PravokutnaGeometrija(new Dictionary<Guid, (double, double)> { [P] = (100.0, 60.0) }), kolizija);
        var opcije = new NestingGeometryOptions
        {
            SpacingBetweenPartsMm = Razmak,
            TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
        };
        var razrjesenje = producent.ResolveVariants(
            new NfpPreparationInput { Parts = [new NfpPartContours { PartId = P, Contours = [] }], RotationsDegrees = [0.0], Options = opcije },
            CancellationToken.None);

        producent.CreateProvider(razrjesenje, opcije).SpacingMm.ShouldBe(Razmak);
        Should.Throw<InvalidOperationException>(() => producent.CreateProvider(razrjesenje, opcije with { SpacingBetweenPartsMm = Razmak + 1.0 }));
        Should.Throw<InvalidOperationException>(() => producent.CreateProvider(razrjesenje, opcije with { TessellationToleranceMm = 0.5 }));
        kolizija.Poziva.ShouldBe(0);
    }

    /// <summary>N5.10: javni ugovor nad izvorom baca jednako kao nad pripremljenim skupom.</summary>
    [Fact]
    public void EnsureValid_NadIzvorom_PogresanRazmak_Baca()
    {
        var s = CetiriRazlicita();

        Should.Throw<InvalidOperationException>(
            () => NfpArrangeContract.EnsureValid(s.Ulaz with { SpacingBetweenPartsMm = Razmak + 1.0 }, (INfpProvider)s.Izvor));
        Should.Throw<InvalidOperationException>(
            () => NfpArrangeContract.EnsureValid(s.Ulaz with { SpacingBetweenPartsMm = Razmak + 1.0 }, s.Skup));
    }

    // ---- N5.11 M1: fiksni komadi u NFP pretrazi ----------------------------------------------------------

    /// <summary>Ulaz + fiksni komad dijela <paramref name="dio"/> pod 0°, donji lijevi kut u <paramref name="kut"/>.</summary>
    private static SheetArrangeInput SFiksnim(SheetArrangeInput ulaz, Guid dio, (double W, double H) dimenzije, Point2 kut)
    {
        var fiksni = new Placement { Id = Guid.NewGuid(), PartId = dio, SheetId = Lim, Position = kut };
        var okviri = new Dictionary<SheetArrangeOrientationKey, Aabb>(ulaz.OrientedBounds)
        {
            [new SheetArrangeOrientationKey(fiksni.Id, 0.0)] = new Aabb(0.0, 0.0, dimenzije.W, dimenzije.H),
        };
        return ulaz with { Fixed = [fiksni], OrientedBounds = okviri };
    }

    /// <summary>
    /// N5.11: kandidati se slažu oko fiksnog (NFP — razmak barem po jednoj osi), fiksni se ne vraća; izvor na zahtjev i
    /// pripremljeni skup daju ISTI rezultat i s fiksnim komadom.
    /// </summary>
    [Fact]
    public void Fiksni_KandidatiGaObilaze_IstoZaSkupIIzvor()
    {
        var dijelovi = new Dictionary<Guid, (double, double)> { [P] = (100.0, 60.0), [Q] = (40.0, 90.0) };
        var s = PripremiLijeno(new Aabb(0.0, 0.0, 400.0, 300.0), dijelovi,
            [(Id(1), Q), (Id(2), Q), (Id(3), Q), (Id(4), Q)], [0.0, 90.0]);
        // Fiksni dio P mora imati varijante u izvoru — P je u razrješenju samo ako je među dijelovima ulaza.
        var sP = PripremiLijeno(new Aabb(0.0, 0.0, 400.0, 300.0), dijelovi,
            [(Id(1), Q), (Id(2), Q), (Id(3), Q), (Id(4), Q), (Id(9), P)], [0.0, 90.0]);
        var ulaz = SFiksnim(s.Ulaz, P, (100.0, 60.0), new Point2(0.0, 0.0));

        var naZahtjev = new NfpSheetArrangeStrategy().Arrange(ulaz, sP.Izvor, null, CancellationToken.None);
        var pripremljeno = new NfpSheetArrangeStrategy().Arrange(ulaz, sP.Skup);

        naZahtjev.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        naZahtjev.Placements.Select(p => p.Id).ShouldBe(ulaz.Placements.Select(p => p.Id), "samo kandidati, ulaznim poretkom");
        Mapa(naZahtjev).ShouldBe(Mapa(pripremljeno), ignoreOrder: true);

        var fiksni = new Aabb(0.0, 0.0, 100.0, 60.0);
        foreach (var o in naZahtjev.Placements.Select(p => p.BoundingBox))
        {
            var gapX = Math.Max(o.MinX - fiksni.MaxX, fiksni.MinX - o.MaxX);
            var gapY = Math.Max(o.MinY - fiksni.MaxY, fiksni.MinY - o.MaxY);
            Math.Max(gapX, gapY).ShouldBeGreaterThanOrEqualTo(Razmak - 1e-6);
        }
    }

    /// <summary>N5.11: oko fiksnog nema mjesta → CannotArrangeAll.</summary>
    [Fact]
    public void Fiksni_NemaMjesta_CannotArrangeAll()
    {
        var dijelovi = new Dictionary<Guid, (double, double)> { [P] = (100.0, 60.0), [Q] = (40.0, 90.0) };
        var s = PripremiLijeno(new Aabb(0.0, 0.0, 110.0, 70.0), dijelovi, [(Id(1), Q), (Id(9), P)], [0.0, 90.0]);
        var ulaz = SFiksnim(s.Ulaz with { Placements = [s.Ulaz.Placements[0]] }, P, (100.0, 60.0), new Point2(0.0, 0.0));

        new NfpSheetArrangeStrategy().Arrange(ulaz, s.Izvor, null, CancellationToken.None)
            .Outcome.ShouldBe(SheetArrangeOutcome.CannotArrangeAll);
    }

    /// <summary>
    /// N5.11: fiksni bez varijante u izvoru — greška ugovora bez izračuna. M2: zrcaljen fiksni je sam po sebi valjan, ali
    /// ovdje izvor nema njegovu zrcaljenu varijantu (nije zatražena u <c>AdditionalVariants</c>), pa i on baca.
    /// </summary>
    [Fact]
    public void Fiksni_IzvanUgovora_Baca()
    {
        var dijelovi = new Dictionary<Guid, (double, double)> { [P] = (100.0, 60.0), [Q] = (40.0, 90.0) };
        var s = PripremiLijeno(new Aabb(0.0, 0.0, 400.0, 300.0), dijelovi, [(Id(1), Q)], [0.0, 90.0]);   // P nije u izvoru
        var bezVarijante = SFiksnim(s.Ulaz, P, (100.0, 60.0), new Point2(200.0, 0.0));
        var zrcaljen = SFiksnim(s.Ulaz, Q, (40.0, 90.0), new Point2(200.0, 0.0));
        zrcaljen = zrcaljen with { Fixed = [zrcaljen.Fixed[0] with { Mirror = MirrorMode.Horizontal }] };

        Should.Throw<InvalidOperationException>(() => new NfpSheetArrangeStrategy().Arrange(bezVarijante, s.Izvor, null, CancellationToken.None));
        Should.Throw<InvalidOperationException>(() => new NfpSheetArrangeStrategy().Arrange(zrcaljen, s.Izvor, null, CancellationToken.None));
        s.Kolizija.Poziva.ShouldBe(0);
    }

    /// <summary>
    /// N5.11 M2: fiksni pod 180° i zrcaljen (stvarna orijentacija, izvan dopuštenih kutova kandidata) kao prepreka:
    /// kandidati ga obilaze, a pripremljeni skup i izvor na zahtjev daju ISTI rezultat.
    /// </summary>
    [Fact]
    public void Fiksni_Zrcaljen180_IstoZaSkupIIzvor()
    {
        var dijelovi = new Dictionary<Guid, (double, double)> { [P] = (100.0, 60.0), [Q] = (40.0, 90.0) };
        var osnova = Pripremi(new Aabb(0.0, 0.0, 400.0, 300.0), dijelovi, [(Id(1), Q), (Id(2), Q), (Id(3), Q)], [0.0, 90.0]);
        var kolizija = new BrojecaKolizija(new PravokutnaKolizija());
        var producent = new PreparedNfpSetBuilder(new PravokutnaGeometrija(dijelovi), kolizija);
        var razrjesenje = producent.ResolveVariants(
            new NfpPreparationInput
            {
                Parts = [new NfpPartContours { PartId = P, Contours = [] }, new NfpPartContours { PartId = Q, Contours = [] }],
                RotationsDegrees = [0.0, 90.0],
                Options = new NestingGeometryOptions
                {
                    SpacingBetweenPartsMm = Razmak,
                    TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
                },
                AdditionalVariants = [new NfpVariantKey(P, 180.0) { Mirror = MirrorMode.Horizontal }],
            },
            CancellationToken.None);

        var fiksni = new Placement { Id = Guid.NewGuid(), PartId = P, SheetId = Lim, Position = new Point2(0.0, 0.0), RotationDegrees = 180.0, Mirror = MirrorMode.Horizontal };
        var ulaz = osnova.Ulaz with
        {
            Fixed = [fiksni],
            OrientedBounds = new Dictionary<SheetArrangeOrientationKey, Aabb>(osnova.Ulaz.OrientedBounds)
            {
                [new SheetArrangeOrientationKey(fiksni.Id, 180.0)] = new Aabb(0.0, 0.0, 100.0, 60.0),
            },
        };

        var naZahtjev = new NfpSheetArrangeStrategy().Arrange(ulaz, producent.CreateLazyProvider(razrjesenje), null, CancellationToken.None);
        var pripremljeno = new NfpSheetArrangeStrategy().Arrange(ulaz, producent.PreparePairs(razrjesenje, null, CancellationToken.None));

        naZahtjev.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        Mapa(naZahtjev).ShouldBe(Mapa(pripremljeno), ignoreOrder: true);
        foreach (var o in naZahtjev.Placements.Select(p => p.BoundingBox))
        {
            var gapX = Math.Max(o.MinX - 100.0, 0.0 - o.MaxX);
            var gapY = Math.Max(o.MinY - 60.0, 0.0 - o.MaxY);
            Math.Max(gapX, gapY).ShouldBeGreaterThanOrEqualTo(Razmak - 1e-6);
        }
    }

    // ---- N5.11 M3: zrcaljeni kandidati i napredak s fiksnim -----------------------------------------------

    /// <summary>Kolizijski servis koji pamti ključeve pomičnog obrisa (koje je varijante pretraga stvarno tražila).</summary>
    private sealed class ZapisnaKolizija(INestingCollisionService unutarnja) : INestingCollisionService
    {
        public List<NestingGeometryKey> Pomicni { get; } = [];

        public NfpRegion GetForbiddenTranslations(NestingPolygon stationary, NestingPolygon moving)
        {
            Pomicni.Add(moving.Key);
            return unutarnja.GetForbiddenTranslations(stationary, moving);
        }
    }

    /// <summary>Ulaz s jednim ZRCALJENIM kandidatom (prvi komad) i razrješenje s njegovim zrcaljenim varijantama.</summary>
    private static (SheetArrangeInput Ulaz, PreparedNfpSetBuilder Producent, NfpVariantResolution Razrjesenje, ZapisnaKolizija Kolizija)
        SaZrcaljenimKandidatom(bool sDodatnimVarijantama)
    {
        // P je MANJI od Q, pa ga FFD slaže zadnjeg — tada je pomični obris u NFP parovima.
        var dijelovi = new Dictionary<Guid, (double, double)> { [P] = (30.0, 20.0), [Q] = (40.0, 90.0) };
        double[] kutovi = [0.0, 180.0];   // lažna geometrija ne zna zrcaliti dimenzije pod 90°, pa samo 0/180
        var osnova = Pripremi(new Aabb(0.0, 0.0, 400.0, 300.0), dijelovi, [(Id(1), P), (Id(2), Q), (Id(3), Q)], kutovi);
        var placementi = osnova.Ulaz.Placements.ToList();
        placementi[0] = placementi[0] with { Mirror = MirrorMode.Horizontal };

        var kolizija = new ZapisnaKolizija(new PravokutnaKolizija());
        var producent = new PreparedNfpSetBuilder(new PravokutnaGeometrija(dijelovi), kolizija);
        var razrjesenje = producent.ResolveVariants(
            new NfpPreparationInput
            {
                Parts = [new NfpPartContours { PartId = P, Contours = [] }, new NfpPartContours { PartId = Q, Contours = [] }],
                RotationsDegrees = kutovi,
                Options = new NestingGeometryOptions
                {
                    SpacingBetweenPartsMm = Razmak,
                    TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
                },
                AdditionalVariants = sDodatnimVarijantama
                    ? [.. kutovi.Select(k => new NfpVariantKey(P, k) { Mirror = MirrorMode.Horizontal })]
                    : [],
            },
            CancellationToken.None);

        return (osnova.Ulaz with { Placements = placementi }, producent, razrjesenje, kolizija);
    }

    /// <summary>
    /// N5.11 M3 (odluka a): zrcaljeni kandidat zadržava zrcaljenje i traži ZRCALJENU varijantu. Bez nje je to greška
    /// ugovora prije ijednog izračuna (prije M3 bi tiho uzeo nezrcaljeni obris).
    /// </summary>
    [Fact]
    public void ZrcaljeniKandidat_BezZrcaljeneVarijante_Baca()
    {
        var s = SaZrcaljenimKandidatom(sDodatnimVarijantama: false);

        Should.Throw<InvalidOperationException>(
            () => new NfpSheetArrangeStrategy().Arrange(s.Ulaz, s.Producent.CreateLazyProvider(s.Razrjesenje), null, CancellationToken.None));
        s.Kolizija.Pomicni.ShouldBeEmpty();
    }

    /// <summary>
    /// N5.11 M3: zrcaljeni kandidat se slaže nad zrcaljenom varijantom — pretraga je traži (ključ nosi zrcaljenje),
    /// rezultat zadržava zrcaljenje, a pripremljeni skup i izvor na zahtjev daju ISTI rezultat.
    /// </summary>
    [Fact]
    public void ZrcaljeniKandidat_ZrcaljenaVarijanta_IstoZaSkupIIzvor()
    {
        var s = SaZrcaljenimKandidatom(sDodatnimVarijantama: true);

        var naZahtjev = new NfpSheetArrangeStrategy().Arrange(s.Ulaz, s.Producent.CreateLazyProvider(s.Razrjesenje), null, CancellationToken.None);
        var trazeni = s.Kolizija.Pomicni.ToList();   // prije pripreme svih parova, koja traži i nezrcaljene
        var pripremljeno = new NfpSheetArrangeStrategy().Arrange(s.Ulaz, s.Producent.PreparePairs(s.Razrjesenje, null, CancellationToken.None));

        naZahtjev.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        Mapa(naZahtjev).ShouldBe(Mapa(pripremljeno), ignoreOrder: true);
        naZahtjev.Placements.Single(p => p.Id == Id(1)).Mirror.ShouldBe(MirrorMode.Horizontal);
        naZahtjev.Placements.Where(p => p.Id != Id(1)).ShouldAllBe(p => p.Mirror == MirrorMode.None);

        // Zrcaljeni dio P tražen je SAMO kao zrcaljen; nezrcaljeni P nikad nije pomični obris.
        var trazeniP = trazeni.Where(k => k.Geometry.Value == FormattableString.Invariant($"{P}")).ToList();
        trazeniP.ShouldNotBeEmpty();
        trazeniP.ShouldAllBe(k => k.Mirror == MirrorMode.Horizontal);
    }

    /// <summary>N5.11 M3: napredak broji samo KANDIDATE — fiksni komadi ne ulaze ni u k ni u N.</summary>
    [Fact]
    public void Napredak_SFiksnim_BrojiSamoKandidate()
    {
        var dijelovi = new Dictionary<Guid, (double, double)> { [P] = (100.0, 60.0), [Q] = (40.0, 90.0) };
        var s = PripremiLijeno(new Aabb(0.0, 0.0, 400.0, 300.0), dijelovi, [(Id(1), Q), (Id(2), Q), (Id(9), P)], [0.0, 90.0]);
        var ulaz = SFiksnim(s.Ulaz with { Placements = [.. s.Ulaz.Placements.Take(2)] }, P, (100.0, 60.0), new Point2(0.0, 0.0));
        var napredak = new ListaNapretka();

        new NfpSheetArrangeStrategy().Arrange(ulaz, s.Izvor, napredak, CancellationToken.None)
            .Outcome.ShouldBe(SheetArrangeOutcome.Success);

        napredak.Stavke.ShouldBe(new SheetArrangeProgress[] { new(0, 2), new(1, 2), new(2, 2) });
    }

    // ---- Hladni preslagivanje: skupni dohvat i paralelni izvor -------------------------------------------

    /// <summary>
    /// Dretveno siguran brojač poziva; po želji nešto napravi na POČETKU n-tog poziva (prije izračuna). Brojanje je
    /// izvan <c>?.Invoke(...)</c> — inače se uz <c>null</c> akciju argument (pa ni brojanje) uopće ne izvrši.
    /// </summary>
    private sealed class SigurnaBrojecaKolizija(INestingCollisionService unutarnja, Action<int>? naPocetkuPoziva = null) : INestingCollisionService
    {
        private int _poziva;

        public int Poziva => Volatile.Read(ref _poziva);

        public NfpRegion GetForbiddenTranslations(NestingPolygon stationary, NestingPolygon moving)
        {
            var n = Interlocked.Increment(ref _poziva);
            naPocetkuPoziva?.Invoke(n);
            return unutarnja.GetForbiddenTranslations(stationary, moving);
        }
    }

    /// <summary><paramref name="n"/> različitih pravokutnih dijelova (različitih dimenzija), pa njihovo razrješenje.</summary>
    private static (Dictionary<Guid, (double W, double H)> Dijelovi, PreparedNfpSetBuilder Producent, NfpVariantResolution Razrjesenje)
        MnogoDijelova(int n, double[] kutovi, INestingCollisionService kolizija)
    {
        var dijelovi = new Dictionary<Guid, (double W, double H)>();
        for (var i = 0; i < n; i++)
        {
            dijelovi[Id(500 + i)] = (20.0 + (7 * i % 53), 15.0 + (11 * i % 41));
        }

        var producent = new PreparedNfpSetBuilder(new PravokutnaGeometrija(dijelovi), kolizija);
        var razrjesenje = producent.ResolveVariants(
            new NfpPreparationInput
            {
                Parts = [.. dijelovi.Keys.Select(id => new NfpPartContours { PartId = id, Contours = [] })],
                RotationsDegrees = kutovi,
                Options = new NestingGeometryOptions
                {
                    SpacingBetweenPartsMm = Razmak,
                    TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
                },
            },
            CancellationToken.None);

        return (dijelovi, producent, razrjesenje);
    }

    /// <summary>Skupni dohvat paralelnog izvora = pojedinačni dohvati slijednog izvora, element po element i istim poretkom.</summary>
    [Fact]
    public void Paralelno_SkupniDohvat_IstiKaoPojedinacni()
    {
        var a = MnogoDijelova(24, [0.0, 90.0], new PravokutnaKolizija());
        var kolizijaB = new SigurnaBrojecaKolizija(new PravokutnaKolizija());
        var b = MnogoDijelova(24, [0.0, 90.0], kolizijaB);
        var slijedni = a.Producent.CreateLazyProvider(a.Razrjesenje);
        var paralelni = b.Producent.CreateLazyProvider(b.Razrjesenje, paralelno: true);

        var pomicni = slijedni.Variants[5];
        var nepomicni = slijedni.Variants.Where((_, i) => i % 3 != 1).ToList();

        var pojedinacno = nepomicni.Select(s => slijedni.GetForbiddenTranslations(s, pomicni, CancellationToken.None)).ToList();
        var skupno = paralelni.GetForbiddenTranslations(nepomicni, pomicni, CancellationToken.None);

        skupno.Count.ShouldBe(pojedinacno.Count);
        for (var i = 0; i < skupno.Count; i++)
        {
            skupno[i].Stationary.ShouldBe(pojedinacno[i].Stationary);
            skupno[i].Moving.ShouldBe(pojedinacno[i].Moving);
            skupno[i].Outline.ShouldBe(pojedinacno[i].Outline);
        }

        kolizijaB.Poziva.ShouldBe(nepomicni.Count, "svaki par točno jednom");
        paralelni.DistinctPairs.ShouldBe(nepomicni.Count);
        paralelni.Requests.ShouldBe(nepomicni.Count);
    }

    /// <summary>Ponovljeni par u skupu i ponovljeni skup: jedan izračun po paru, ista instanca.</summary>
    [Fact]
    public void Paralelno_PonovljeniPar_JedanIzracun()
    {
        var kolizija = new SigurnaBrojecaKolizija(new PravokutnaKolizija());
        var s = MnogoDijelova(6, [0.0], kolizija);
        var izvor = s.Producent.CreateLazyProvider(s.Razrjesenje, paralelno: true);
        var v = izvor.Variants;

        var prvi = izvor.GetForbiddenTranslations([v[0], v[1], v[0], v[2]], v[3], CancellationToken.None);
        var drugi = izvor.GetForbiddenTranslations([v[2], v[0]], v[3], CancellationToken.None);

        kolizija.Poziva.ShouldBe(3);
        prvi[2].ShouldBeSameAs(prvi[0]);
        drugi[0].ShouldBeSameAs(prvi[3]);
        drugi[1].ShouldBeSameAs(prvi[0]);
    }

    /// <summary>
    /// GATE (hladni preslagivanje): pretraga nad paralelnim izvorom daje ISTI raspored kao nad slijednim — ishod,
    /// položaj, kut i okvir svakog komada; isti skup izračunatih parova, svaki točno jednom.
    /// </summary>
    [Fact]
    public void Paralelno_IstiRasporedKaoSlijedno()
    {
        double[] kutovi = [0.0, 90.0];
        var kolizijaA = new SigurnaBrojecaKolizija(new PravokutnaKolizija());
        var kolizijaB = new SigurnaBrojecaKolizija(new PravokutnaKolizija());
        var a = MnogoDijelova(30, kutovi, kolizijaA);
        var b = MnogoDijelova(30, kutovi, kolizijaB);

        var placements = a.Dijelovi.Keys.Select((id, i) => new Placement { Id = Id(900 + i), PartId = id, SheetId = Lim }).ToList();
        var okviri = new Dictionary<SheetArrangeOrientationKey, Aabb>();
        foreach (var p in placements)
        {
            foreach (var kut in kutovi)
            {
                var (w, h) = Dimenzije(a.Dijelovi[p.PartId], kut);
                okviri[new SheetArrangeOrientationKey(p.Id, kut)] = new Aabb(0.0, 0.0, w, h);
            }
        }

        var ulaz = new SheetArrangeInput
        {
            UsableSheetBounds = new Aabb(0.0, 0.0, 600.0, 400.0),
            SpacingBetweenPartsMm = Razmak,
            AllowedRotationsDegrees = kutovi,
            Placements = placements,
            OrientedBounds = okviri,
        };

        var slijedni = a.Producent.CreateLazyProvider(a.Razrjesenje);
        var paralelni = b.Producent.CreateLazyProvider(b.Razrjesenje, paralelno: true);
        var rs = new NfpSheetArrangeStrategy().Arrange(ulaz, slijedni, null, CancellationToken.None);
        var rp = new NfpSheetArrangeStrategy().Arrange(ulaz, paralelni, null, CancellationToken.None);

        rs.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        rp.Outcome.ShouldBe(rs.Outcome);
        rp.Placements.Select(p => (p.Id, p.Position, p.RotationDegrees, p.BoundingBox))
            .ShouldBe(rs.Placements.Select(p => (p.Id, p.Position, p.RotationDegrees, p.BoundingBox)));
        paralelni.DistinctPairs.ShouldBe(slijedni.DistinctPairs);
        paralelni.Requests.ShouldBe(slijedni.Requests);
        kolizijaB.Poziva.ShouldBe(kolizijaA.Poziva);
    }

    /// <summary>Prekid prije skupnog dohvata: greška prekida, nijedan par se ne računa.</summary>
    [Fact]
    public void Paralelno_PrekidPrijeSkupa_BezIzracuna()
    {
        var kolizija = new SigurnaBrojecaKolizija(new PravokutnaKolizija());
        var s = MnogoDijelova(10, [0.0], kolizija);
        var izvor = s.Producent.CreateLazyProvider(s.Razrjesenje, paralelno: true);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Should.Throw<OperationCanceledException>(
            () => izvor.GetForbiddenTranslations([.. izvor.Variants.Skip(1)], izvor.Variants[0], cts.Token));
        kolizija.Poziva.ShouldBe(0);
    }

    /// <summary>
    /// Prekid TIJEKOM skupnog dohvata: greška prekida; parovi koji su počeli se dovrše, novi se ne pokreću — pa nije
    /// izračunat cijeli skup (99 parova). Svaki par traje 20 ms (kao stvaran par, ne mikrosekunde), pa istodobno
    /// radi najviše onoliko parova koliko ima radnih dretvi — inače bi brzi lažni parovi završili prije nego što
    /// prekid stigne do petlje (viđeno: 99 od 99).
    /// </summary>
    [Fact]
    public void Paralelno_PrekidTijekomSkupa_NovoSeNePokrece()
    {
        using var cts = new CancellationTokenSource();
        var kolizija = new SigurnaBrojecaKolizija(new PravokutnaKolizija(), n =>
        {
            if (n == 1)
            {
                cts.Cancel();
            }

            Thread.Sleep(20);
        });
        var s = MnogoDijelova(100, [0.0], kolizija);
        var izvor = s.Producent.CreateLazyProvider(s.Razrjesenje, paralelno: true);

        Should.Throw<OperationCanceledException>(
            () => izvor.GetForbiddenTranslations([.. izvor.Variants.Skip(1)], izvor.Variants[0], cts.Token));
        kolizija.Poziva.ShouldBeLessThan(99);
        izvor.DistinctPairs.ShouldBe(0, "prekinuti skup se ne zapisuje");
    }

    // ---- N5.12: NFP na primjerima P1/P2 — SAMO MJERENJE (NFP se ne mijenja) --------------------------------------

    /// <summary>
    /// N5.12 mjerenje: što postojeći NFP put napravi na P1 (prečka preko cijele visine) i P2 (blok usred lima) — isti
    /// primjeri kao Row testovi. Ne tvrdi očekivanje; zapisuje izvještaj za odluku o R2.
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void N512_NfpNaPrimjerimaPrepreka_Mjerenje()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("# N5.12 — NFP na primjerima prepreka (mjerenje, NFP nepromijenjen)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Lažna pravokutna geometrija i egzaktan pravokutni NFP (kao u `NfpSheetArrangeStrategyTests`); razmak {Razmak:0} (konstanta ovog testnog razreda), kutovi [0°, 90°]."));
        sb.AppendLine();

        // P1: korisna ploha 980 × 580, prečka 100 × 580 na x = 390, 10 kvadrata 150.
        var (p1, p1Fiksni) = Prepreka(new Aabb(0.0, 0.0, 980.0, 580.0), (150.0, 150.0), 10, (100.0, 580.0), new Point2(390.0, 0.0));
        var r1 = new NfpSheetArrangeStrategy().Arrange(p1.Ulaz, p1.Izvor, null, CancellationToken.None);
        sb.AppendLine("## P1 — prečka 100 × 580 preko cijele visine, 10 × 150 × 150");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant($"- ishod: **{r1.Outcome}**"));
        if (r1.Outcome == SheetArrangeOutcome.Success)
        {
            var o = r1.Placements.Select(p => p.BoundingBox).ToList();
            sb.AppendLine(FormattableString.Invariant($"- lijevo od prečke: {o.Count(b => b.MaxX <= p1Fiksni.MinX)}, desno: {o.Count(b => b.MinX >= p1Fiksni.MaxX)}"));
            sb.AppendLine(FormattableString.Invariant($"- razine MinY: {string.Join(", ", o.Select(b => b.MinY).Distinct().Order().Select(y => y.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)))}"));
            sb.AppendLine(FormattableString.Invariant($"- najmanja udaljenost do prečke: {o.Min(b => Razmak2(b, p1Fiksni)):0.###}"));
        }

        sb.AppendLine();

        // P2: ploha 1000 × 1000, blok 300 × 300 na (350, 350), 40 kvadrata 100.
        var (p2, p2Fiksni) = Prepreka(new Aabb(0.0, 0.0, 1000.0, 1000.0), (100.0, 100.0), 40, (300.0, 300.0), new Point2(350.0, 350.0));
        var r2 = new NfpSheetArrangeStrategy().Arrange(p2.Ulaz, p2.Izvor, null, CancellationToken.None);
        sb.AppendLine("## P2 — blok 300 × 300 usred lima, 40 × 100 × 100");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant($"- ishod: **{r2.Outcome}**"));
        if (r2.Outcome == SheetArrangeOutcome.Success)
        {
            var o = r2.Placements.Select(p => p.BoundingBox).ToList();
            var traka = o.Count(b => b.MinY >= p2Fiksni.MinY && b.MaxY <= p2Fiksni.MaxY && (b.MaxX <= p2Fiksni.MinX || b.MinX >= p2Fiksni.MaxX));
            sb.AppendLine(FormattableString.Invariant($"- komada u traci pokraj bloka (cijela visina unutar bloka): {traka}"));
            sb.AppendLine(FormattableString.Invariant($"- komada iznad bloka (MinY ≥ vrh bloka): {o.Count(b => b.MinY >= p2Fiksni.MaxY)}"));
            sb.AppendLine(FormattableString.Invariant($"- najviši MaxY: {o.Max(b => b.MaxY):0.#}; najmanja udaljenost do bloka: {o.Min(b => Razmak2(b, p2Fiksni)):0.###}"));
        }

        var korijen = new DirectoryInfo(AppContext.BaseDirectory);
        while (korijen is not null && !File.Exists(Path.Combine(korijen.FullName, "Inostvor.sln")))
        {
            korijen = korijen.Parent;
        }

        korijen.ShouldNotBeNull("korijen repozitorija nije pronađen");
        var dir = Path.Combine(korijen.FullName, "artifacts", "nfp-spike");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "N5-12-NFP-PREPREKE.md"), sb.ToString());
    }

    /// <summary>Ploha, N jednakih kandidata i jedan fiksni pravokutnik (dio fiksnog je u izvoru preko pomoćnog komada).</summary>
    private static (LijenaPostava Postava, Aabb Fiksni) Prepreka(
        Aabb ploha, (double W, double H) kandidat, int n, (double W, double H) prepreka, Point2 kut)
    {
        var dijelovi = new Dictionary<Guid, (double, double)> { [P] = kandidat, [Q] = prepreka };
        var placementi = Enumerable.Range(0, n).Select(i => (Id(1000 + i), P)).Append((Id(9999), Q)).ToArray();
        var s = PripremiLijeno(ploha, dijelovi, placementi, [0.0, 90.0]);
        var ulaz = SFiksnim(s.Ulaz with { Placements = [.. s.Ulaz.Placements.Where(p => p.PartId == P)] }, Q, prepreka, kut);
        return (s with { Ulaz = ulaz }, new Aabb(kut.X, kut.Y, kut.X + prepreka.W, kut.Y + prepreka.H));
    }

    private static double Razmak2(Aabb a, Aabb b)
        => Math.Max(Math.Max(a.MinX - b.MaxX, b.MinX - a.MaxX), Math.Max(a.MinY - b.MaxY, b.MinY - a.MaxY));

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
