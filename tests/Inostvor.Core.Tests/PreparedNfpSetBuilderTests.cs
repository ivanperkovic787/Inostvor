using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// N5.4 — producent <see cref="PreparedNfpSet"/> u DVIJE FAZE, nad LAŽNIM servisima (bez Clippera).
///
/// <para>Testovi izlaze iz zaključanih invarijanti (<c>N5-4-ODLUKA-PREDAJA.md</c>,
/// <c>N5-4-PREPARED-NFP-SET.md</c> §3, <c>N5-4-DIZAJN-SPAJANJE.md</c> §1): potpunost (k·r)² uključujući
/// (A,A), promašaj je iznimka, nesklad parametara je iznimka, determinizam, prekid između parova,
/// napredak 0/Total prije prvog para, bez uvoza, kanonski kut, dio bez obrisa u
/// <c>NfpVariantResolution.UnresolvedPartIds</c> i BEZ ijednog NFP izračuna, nepromjenjivost.</para>
///
/// <para><b>N5.4 korak 4.1 — svjesno promijenjeni testovi</b> (dizajn spajanja §1.3):
/// <c>DioBezObrisa_*</c> i <c>Skup_JeNepromjenjiv</c>; pomoćnik <c>Pripremi</c> ide kroz obje faze.</para>
///
/// <para><b>N5.10 — revizija opsega, ne tvrdnji:</b> produkcijska pretraga više ne dobiva pripremljeni skup nego
/// izvor NFP-ova na zahtjev (<c>CreateProvider</c>). Potpunost, „dohvat ne računa" i ostale invarijante ovdje i dalje
/// vrijede, ali sada štite EAGER IZVOR (<see cref="PreparedNfpSet"/>, zadržan tijekom migracije), a ne ugovor
/// pretrage. Ugovor izvora na zahtjev štite <c>IzvorNaZahtjev_*</c> i <c>Napredak_*</c> u
/// <c>NfpSheetArrangeStrategyTests</c>.</para>
/// </summary>
public sealed class PreparedNfpSetBuilderTests
{
    private static readonly Guid A = new("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = new("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid C = new("00000000-0000-0000-0000-00000000000c");

    private static readonly double[] NulaIDevedeset = [0.0, 90.0];

    private static readonly NestingGeometryOptions Opcije = new()
    {
        SpacingBetweenPartsMm = 4.0,
        TessellationToleranceMm = 0.05,
    };

    // ---- Lažni servisi ------------------------------------------------------------------------------

    /// <summary>
    /// Geometrija: kanonizira kut kao Cam ([0, 360)), <c>Resolve</c> BACA — dokaz da producent ne uvozi.
    /// Za zadane (dio, kut) vraća <c>null</c>.
    /// </summary>
    private sealed class LaznaGeometrija : INestingGeometryService
    {
        public HashSet<(Guid PartId, double Rotation)> BezObrisa { get; } = [];

        public HashSet<Guid> DijeloviBezObrisa { get; } = [];

        /// <summary>N5.4 4.4b: dijelovi „s više tijela" — dobivaju okvirnu varijantu.</summary>
        public HashSet<Guid> DijeloviPoOkviru { get; } = [];

        public NestingPolygon? Resolve(Part part, IReadOnlyList<ProjectDxfSource> dxfSources, NestingGeometryOptions options)
            => throw new InvalidOperationException("Producent ne smije ponovno uvoziti geometriju.");

        public NestingOutlineResult FromContours(Guid partId, IReadOnlyList<Contour> contours, double rotationDegrees, NestingGeometryOptions options)
        {
            if (DijeloviBezObrisa.Contains(partId) || BezObrisa.Contains((partId, rotationDegrees)))
            {
                return NestingOutlineResult.Unresolved;
            }

            var kut = ((rotationDegrees % 360.0) + 360.0) % 360.0;
            Point2[] obris = [new(0, 0), new(10, 0), new(10, 10), new(0, 10)];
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

            return DijeloviPoOkviru.Contains(partId)
                ? NestingOutlineResult.BoundingFrame(poligon)
                : NestingOutlineResult.Outline(poligon);
        }
    }

    /// <summary>Kolizija: bilježi redoslijed poziva, može pozvati akciju nakon n-tog poziva ili bacati.</summary>
    private sealed class LaznaKolizija : INestingCollisionService
    {
        public List<(NestingGeometryKey Stationary, NestingGeometryKey Moving)> Pozivi { get; } = [];

        public Action<int>? NakonPoziva { get; set; }

        public bool Baca { get; set; }

        public NfpRegion GetForbiddenTranslations(NestingPolygon stationary, NestingPolygon moving)
        {
            if (Baca)
            {
                throw new InvalidOperationException("Pripremljeni skup ne smije računati.");
            }

            Pozivi.Add((stationary.Key, moving.Key));
            Point2[] obris = [new(-10, -10), new(10, -10), new(10, 10), new(-10, 10)];
            var region = new NfpRegion
            {
                Stationary = stationary.Key,
                Moving = moving.Key,
                Outline = obris,
                Bounds = Aabb.FromPoints(obris),
            };
            NakonPoziva?.Invoke(Pozivi.Count);
            return region;
        }
    }

    private sealed class ListaNapretka : IProgress<NfpPreparationProgress>
    {
        public List<NfpPreparationProgress> Stavke { get; } = [];

        public void Report(NfpPreparationProgress value) => Stavke.Add(value);
    }

    private static NfpPreparationInput Ulaz(IReadOnlyList<Guid> dijelovi, IReadOnlyList<double> kutovi) => new()
    {
        Parts = [.. dijelovi.Select(id => new NfpPartContours { PartId = id, Contours = [] })],
        RotationsDegrees = kutovi,
        Options = Opcije,
    };

    /// <summary>Obje faze redom — za testove u kojima su svi dijelovi riješeni.</summary>
    private static PreparedNfpSet Pripremi(
        NfpPreparationInput ulaz,
        LaznaGeometrija? geometrija = null,
        LaznaKolizija? kolizija = null,
        IProgress<NfpPreparationProgress>? napredak = null,
        CancellationToken token = default)
    {
        var producent = new PreparedNfpSetBuilder(geometrija ?? new LaznaGeometrija(), kolizija ?? new LaznaKolizija());
        return producent.PreparePairs(producent.ResolveVariants(ulaz, token), napredak, token);
    }

    private static NfpVariantResolution Razrijesi(
        NfpPreparationInput ulaz,
        LaznaGeometrija? geometrija = null,
        LaznaKolizija? kolizija = null)
        => new PreparedNfpSetBuilder(geometrija ?? new LaznaGeometrija(), kolizija ?? new LaznaKolizija())
            .ResolveVariants(ulaz, CancellationToken.None);

    // ---- 1. Potpunost -------------------------------------------------------------------------------

    /// <summary>2 dijela × 2 kuta = 4 varijante → 16 uređenih parova, uključujući (A,A) — svaki dohvatljiv.</summary>
    [Fact]
    public void Potpunost_SviUredeniParoviUkljucujuciDioSamSaSobom()
    {
        var skup = Pripremi(Ulaz([A, B], [0.0, 90.0]));

        skup.Variants.Count.ShouldBe(4);
        skup.NfpCount.ShouldBe(16);

        foreach (var s in skup.Variants)
        {
            foreach (var m in skup.Variants)
            {
                var nfp = skup.Get(s, m);
                nfp.Stationary.RotationDegrees.ShouldBe(s.RotationDegrees);
                nfp.Moving.RotationDegrees.ShouldBe(m.RotationDegrees);
            }
        }

        skup.Get(new NfpVariantKey(A, 0.0), new NfpVariantKey(A, 0.0)).ShouldNotBeNull();   // (A,A)
        skup.Variant(new NfpVariantKey(B, 90.0)).PartId.ShouldBe(B);
    }

    // ---- 2. Promašaj --------------------------------------------------------------------------------

    /// <summary>Promašaj je greška ugovora — nepoznat dio, kut koji nije kanonski (360 umjesto 0), nepoznata varijanta.</summary>
    [Fact]
    public void Promasaj_JeInvalidOperationException()
    {
        var skup = Pripremi(Ulaz([A], [0.0, 90.0]));
        var a0 = new NfpVariantKey(A, 0.0);

        Should.Throw<InvalidOperationException>(() => skup.Get(a0, new NfpVariantKey(C, 0.0)));
        Should.Throw<InvalidOperationException>(() => skup.Get(new NfpVariantKey(A, 360.0), a0));
        Should.Throw<InvalidOperationException>(() => skup.Variant(new NfpVariantKey(A, 45.0)));
    }

    /// <summary>Nakon pripreme skup ne računa: servis koji baca ne smeta nijednom dohvatu.</summary>
    [Fact]
    public void Dohvat_NePozivaKolizijskiServis()
    {
        var kolizija = new LaznaKolizija();
        var skup = Pripremi(Ulaz([A, B], [0.0, 90.0]), kolizija: kolizija);
        var poziviNakonPripreme = kolizija.Pozivi.Count;
        kolizija.Baca = true;

        foreach (var s in skup.Variants)
        {
            foreach (var m in skup.Variants)
            {
                skup.Get(s, m).ShouldNotBeNull();
            }
        }

        kolizija.Pozivi.Count.ShouldBe(poziviNakonPripreme);
    }

    // ---- 3. Nesklad parametara ----------------------------------------------------------------------

    [Fact]
    public void EnsureCompatible_DrugiRazmakIliTolerancija_Baca()
    {
        var skup = Pripremi(Ulaz([A], [0.0]));

        skup.SpacingMm.ShouldBe(4.0);
        skup.ToleranceMm.ShouldBe(0.05);
        Should.NotThrow(() => skup.EnsureCompatible(Opcije));
        Should.Throw<InvalidOperationException>(() => skup.EnsureCompatible(Opcije with { SpacingBetweenPartsMm = 10.0 }));
        Should.Throw<InvalidOperationException>(() => skup.EnsureCompatible(Opcije with { TessellationToleranceMm = 0.1 }));
    }

    // ---- 4. Determinizam ----------------------------------------------------------------------------

    /// <summary>Isti ulaz → iste varijante i isti redoslijed izračuna; redoslijed dijelova na ulazu ne mijenja ništa.</summary>
    [Fact]
    public void Determinizam_PoredakNeOvisiOUlazu()
    {
        var k1 = new LaznaKolizija();
        var k2 = new LaznaKolizija();
        var k3 = new LaznaKolizija();

        var s1 = Pripremi(Ulaz([A, B, C], [90.0, 0.0]), kolizija: k1);
        var s2 = Pripremi(Ulaz([A, B, C], [90.0, 0.0]), kolizija: k2);
        var s3 = Pripremi(Ulaz([C, A, B], [0.0, 90.0]), kolizija: k3);

        s2.Variants.ShouldBe(s1.Variants, ignoreOrder: false);
        s3.Variants.ShouldBe(s1.Variants, ignoreOrder: false);
        k2.Pozivi.ShouldBe(k1.Pozivi, ignoreOrder: false);
        k3.Pozivi.ShouldBe(k1.Pozivi, ignoreOrder: false);

        // PartId, pa kut uzlazno.
        s1.Variants.ShouldBe(
            new[]
            {
                new NfpVariantKey(A, 0.0), new NfpVariantKey(A, 90.0),
                new NfpVariantKey(B, 0.0), new NfpVariantKey(B, 90.0),
                new NfpVariantKey(C, 0.0), new NfpVariantKey(C, 90.0),
            },
            ignoreOrder: false);
    }

    // ---- 5. Prekid ----------------------------------------------------------------------------------

    /// <summary>Token poništen nakon n parova → točno n izračuna, iznimka, nikakav skup.</summary>
    [Fact]
    public void Prekid_NakonNParova_TocnoNIzracunaIBezSkupa()
    {
        const int n = 5;
        using var cts = new CancellationTokenSource();
        var kolizija = new LaznaKolizija
        {
            NakonPoziva = broj =>
            {
                if (broj == n)
                {
                    cts.Cancel();
                }
            },
        };

        PreparedNfpSet? skup = null;
        Should.Throw<OperationCanceledException>(
            () => skup = Pripremi(Ulaz([A, B], [0.0, 90.0]), kolizija: kolizija, token: cts.Token));

        kolizija.Pozivi.Count.ShouldBe(n);
        skup.ShouldBeNull();
    }

    [Fact]
    public void Prekid_PrijePocetka_NulaIzracuna()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var kolizija = new LaznaKolizija();

        Should.Throw<OperationCanceledException>(
            () => Pripremi(Ulaz([A, B], [0.0, 90.0]), kolizija: kolizija, token: cts.Token));

        kolizija.Pozivi.ShouldBeEmpty();
    }

    // ---- 6. Napredak --------------------------------------------------------------------------------

    /// <summary>Prvi izvještaj je 0/Total prije prvog para; raste za točno 1; zadnji je Total/Total.</summary>
    [Fact]
    public void Napredak_OdNuleDoUkupnogKorakomJedan()
    {
        var napredak = new ListaNapretka();
        var kolizija = new LaznaKolizija();

        Pripremi(Ulaz([A, B], [0.0, 90.0]), kolizija: kolizija, napredak: napredak);

        napredak.Stavke[0].ShouldBe(new NfpPreparationProgress(0, 16));
        napredak.Stavke.Count.ShouldBe(17);
        for (var i = 0; i < napredak.Stavke.Count; i++)
        {
            napredak.Stavke[i].ShouldBe(new NfpPreparationProgress(i, 16));
        }

        kolizija.Pozivi.Count.ShouldBe(16);
    }

    // ---- 7. Bez uvoza -------------------------------------------------------------------------------

    /// <summary>Lažna geometrija BACA na <c>Resolve</c> u svakom testu; ovdje se to izričito provjerava.</summary>
    [Fact]
    public void BezUvoza_ResolveKojiBacaNeSmeta()
    {
        var geometrija = new LaznaGeometrija();
        Should.Throw<InvalidOperationException>(() => geometrija.Resolve(new Part { Name = "x", Source = PartSource.FromShape("s", new Dictionary<string, double>()) }, [], Opcije));

        Should.NotThrow(() => Pripremi(Ulaz([A, B], [0.0]), geometrija: geometrija));
    }

    // ---- 8. Kanonski kut ----------------------------------------------------------------------------

    /// <summary>[0, 360, 90] → dva kanonska kuta; 360 postaje ista varijanta kao 0, bez dvostrukog para.</summary>
    [Fact]
    public void KanonskiKut_360JeIstaVarijantaKao0()
    {
        var skup = Pripremi(Ulaz([A, B], [0.0, 360.0, 90.0]));

        skup.Rotations.ShouldBe(NulaIDevedeset, ignoreOrder: false);
        skup.Variants.Count.ShouldBe(4);
        skup.NfpCount.ShouldBe(16);
    }

    // ---- 9. Dio bez obrisa --------------------------------------------------------------------------

    /// <summary>
    /// SVJESNO PROMIJENJENO (N5.4 korak 4.1): dio bez obrisa ide u <c>UnresolvedPartIds</c> razrješenja,
    /// razrješenje je nepotpuno, a <c>PreparePairs</c> ga ODBIJA — <b>0</b> NFP izračuna. Prije: 4 NFP-a
    /// za riješeni dio A, što bi platilo predračun operacije koja ionako ne može završiti.
    /// </summary>
    [Fact]
    public void DioBezObrisa_UUnresolvedBezVarijantiINulaNfp()
    {
        var geometrija = new LaznaGeometrija();
        geometrija.DijeloviBezObrisa.Add(B);
        var kolizija = new LaznaKolizija();
        var producent = new PreparedNfpSetBuilder(geometrija, kolizija);

        var razrjesenje = producent.ResolveVariants(Ulaz([A, B], [0.0, 90.0]), CancellationToken.None);

        razrjesenje.UnresolvedPartIds.ShouldBe(new[] { B }, ignoreOrder: false);
        razrjesenje.Variants.ShouldAllBe(v => v.PartId == A);
        razrjesenje.IsComplete.ShouldBeFalse();

        Should.Throw<InvalidOperationException>(() => producent.PreparePairs(razrjesenje, null, CancellationToken.None));
        kolizija.Pozivi.ShouldBeEmpty();
    }

    /// <summary>Odbijanje nepotpunog razrješenja dolazi PRIJE napretka i prije provjere tokena — nema ni izvještaja 0/Total.</summary>
    [Fact]
    public void PreparePairs_NepotpunoRazrjesenje_BezNapretkaIBezIzracuna()
    {
        var geometrija = new LaznaGeometrija();
        geometrija.DijeloviBezObrisa.Add(A);
        var kolizija = new LaznaKolizija();
        var napredak = new ListaNapretka();
        var producent = new PreparedNfpSetBuilder(geometrija, kolizija);
        var razrjesenje = producent.ResolveVariants(Ulaz([A, B], [0.0]), CancellationToken.None);

        Should.Throw<InvalidOperationException>(() => producent.PreparePairs(razrjesenje, napredak, CancellationToken.None));

        napredak.Stavke.ShouldBeEmpty();
        kolizija.Pozivi.ShouldBeEmpty();
    }

    // ---- N5.11 M2: varijante fiksnih komada ----------------------------------------------------------

    /// <summary>N5.11 M2: varijante fiksnih (stvarna orijentacija) se DODAJU; varijante kandidata ostaju iste.</summary>
    [Fact]
    public void FiksneVarijante_NeMijenjajuVarijanteKandidata()
    {
        var bez = Razrijesi(Ulaz([A, B], [0.0, 90.0]));
        var sa = Razrijesi(Ulaz([A, B], [0.0, 90.0]) with
        {
            AdditionalVariants = [new NfpVariantKey(A, 180.0), new NfpVariantKey(A, 90.0) { Mirror = MirrorMode.Horizontal }],
        });

        foreach (var kljuc in bez.Variants)
        {
            sa.Variants.ShouldContain(kljuc);
            sa.Polygons[kljuc].Key.ShouldBe(bez.Polygons[kljuc].Key);
            sa.Polygons[kljuc].Outline.ShouldBe(bez.Polygons[kljuc].Outline);
        }

        sa.Variants.Count.ShouldBe(bez.Variants.Count + 2);
        sa.Variants.ShouldContain(new NfpVariantKey(A, 180.0));
        sa.Variants.ShouldContain(new NfpVariantKey(A, 90.0) { Mirror = MirrorMode.Horizontal });
    }

    /// <summary>
    /// N5.11 M2: zrcaljena i nezrcaljena varijanta pod istim kutom imaju RAZLIČIT ključ varijante i RAZLIČIT ključ keša
    /// (<c>NestingGeometryKey</c>) — i kad je geometrijski otisak isti (lažna geometrija daje isti otisak po dijelu).
    /// </summary>
    [Fact]
    public void FiksnaVarijanta_ZrcaljenaIRavna_RazlicitiKljucevi()
    {
        var sa = Razrijesi(Ulaz([A], [0.0, 90.0]) with
        {
            AdditionalVariants = [new NfpVariantKey(A, 90.0) { Mirror = MirrorMode.Horizontal }],
        });

        var ravna = new NfpVariantKey(A, 90.0);
        var zrcaljena = new NfpVariantKey(A, 90.0) { Mirror = MirrorMode.Horizontal };
        ravna.ShouldNotBe(zrcaljena);

        var kljucRavne = sa.Polygons[ravna].Key;
        var kljucZrcaljene = sa.Polygons[zrcaljena].Key;
        kljucZrcaljene.Geometry.ShouldBe(kljucRavne.Geometry, "preduvjet: isti geometrijski otisak");
        kljucZrcaljene.RotationDegrees.ShouldBe(kljucRavne.RotationDegrees);
        kljucZrcaljene.Mirror.ShouldBe(MirrorMode.Horizontal);
        kljucZrcaljene.ShouldNotBe(kljucRavne, "ključ keša opisuje transformaciju, ne kanonizira geometriju");
    }

    /// <summary>N5.11 M2: varijanta fiksnog za dio koji nije na ulazu — greška ulaza.</summary>
    [Fact]
    public void FiksnaVarijanta_DioNijeNaUlazu_Baca()
        => Should.Throw<ArgumentException>(() => Razrijesi(Ulaz([A], [0.0]) with { AdditionalVariants = [new NfpVariantKey(B, 0.0)] }));

    /// <summary>N5.10: izvor na zahtjev se ne gradi nad nepotpunim razrješenjem — greška ugovora, bez izračuna.</summary>
    [Fact]
    public void CreateProvider_NepotpunoRazrjesenje_BacaBezIzracuna()
    {
        var geometrija = new LaznaGeometrija();
        geometrija.DijeloviBezObrisa.Add(A);
        var kolizija = new LaznaKolizija();
        var producent = new PreparedNfpSetBuilder(geometrija, kolizija);
        var razrjesenje = producent.ResolveVariants(Ulaz([A, B], [0.0]), CancellationToken.None);

        Should.Throw<InvalidOperationException>(() => producent.CreateProvider(razrjesenje, Opcije));
        kolizija.Pozivi.ShouldBeEmpty();
    }

    /// <summary>Obris nedostaje pod SAMO JEDNIM kutom → cijeli dio je neriješen; djelomične varijante ne postoje.</summary>
    [Fact]
    public void DioBezObrisaPodJednimKutom_CijeliDioNerijesen()
    {
        var geometrija = new LaznaGeometrija();
        geometrija.BezObrisa.Add((B, 90.0));

        var razrjesenje = Razrijesi(Ulaz([A, B], [0.0, 90.0]), geometrija);

        razrjesenje.UnresolvedPartIds.ShouldBe(new[] { B }, ignoreOrder: false);
        razrjesenje.Variants.ShouldNotContain(new NfpVariantKey(B, 0.0));
        razrjesenje.IsComplete.ShouldBeFalse();
    }

    // ---- 10. Validacija ulaza -----------------------------------------------------------------------

    [Fact]
    public void DupliDio_Baca()
        => Should.Throw<ArgumentException>(() => Pripremi(Ulaz([A, A], [0.0])));

    [Fact]
    public void BezKutova_Baca()
        => Should.Throw<ArgumentException>(() => Pripremi(Ulaz([A], [])));

    [Fact]
    public void BezDijelova_PrazanSkup()
    {
        var skup = Pripremi(Ulaz([], [0.0]));

        skup.Variants.ShouldBeEmpty();
        skup.NfpCount.ShouldBe(0);
    }

    // ---- 11. Nepromjenjivost ------------------------------------------------------------------------

    /// <summary>Izmjena ulaznih lista nakon pripreme ne dira skup; javne kolekcije nisu promjenjive.</summary>
    [Fact]
    public void Skup_JeNepromjenjiv()
    {
        var dijelovi = new List<NfpPartContours> { new() { PartId = A, Contours = [] } };
        var kutovi = new List<double> { 0.0, 90.0 };
        var skup = Pripremi(new NfpPreparationInput { Parts = dijelovi, RotationsDegrees = kutovi, Options = Opcije });

        dijelovi.Add(new NfpPartContours { PartId = B, Contours = [] });
        kutovi.Add(180.0);

        skup.Variants.Count.ShouldBe(2);
        skup.Rotations.ShouldBe(NulaIDevedeset, ignoreOrder: false);

        Should.Throw<NotSupportedException>(() => ((IList<NfpVariantKey>)skup.Variants).Add(new NfpVariantKey(B, 0.0)));
        Should.Throw<NotSupportedException>(() => ((IList<double>)skup.Rotations).Add(180.0));
    }

    // ---- 12. Okvirna varijanta (N5.4 4.4b, S7) ------------------------------------------------------

    /// <summary>
    /// Dio s više tijela dobiva OKVIRNU varijantu kao i svaku drugu: razrješenje je potpuno, skup ima
    /// sve (k·r)² parove. Okvir nije neuspjeh ni poseban skup dijelova.
    /// </summary>
    [Fact]
    public void DioPoOkviru_DobivaVarijantu_SkupPotpun()
    {
        var geometrija = new LaznaGeometrija();
        geometrija.DijeloviPoOkviru.Add(B);
        var kolizija = new LaznaKolizija();
        var producent = new PreparedNfpSetBuilder(geometrija, kolizija);

        var razrjesenje = producent.ResolveVariants(Ulaz([A, B], [0.0, 90.0]), CancellationToken.None);

        razrjesenje.IsComplete.ShouldBeTrue();
        razrjesenje.UnresolvedPartIds.ShouldBeEmpty();
        razrjesenje.Variants.Count(v => v.PartId == B).ShouldBe(2);

        var skup = producent.PreparePairs(razrjesenje, null, CancellationToken.None);

        skup.NfpCount.ShouldBe(16);
        kolizija.Pozivi.Count.ShouldBe(16);
        skup.Variant(new NfpVariantKey(B, 90.0)).PartId.ShouldBe(B);
    }

    /// <summary>Okvir ne spašava degenerirani dio: okvirni dio ima varijante, neriješeni i dalje blokira parove.</summary>
    [Fact]
    public void OkvirINerijeseno_NerijesenoIDaljeBlokira()
    {
        var geometrija = new LaznaGeometrija();
        geometrija.DijeloviPoOkviru.Add(A);
        geometrija.DijeloviBezObrisa.Add(B);
        var kolizija = new LaznaKolizija();
        var producent = new PreparedNfpSetBuilder(geometrija, kolizija);

        var razrjesenje = producent.ResolveVariants(Ulaz([A, B], [0.0, 90.0]), CancellationToken.None);

        razrjesenje.UnresolvedPartIds.ShouldBe(new[] { B }, ignoreOrder: false);
        razrjesenje.Variants.ShouldAllBe(v => v.PartId == A);
        Should.Throw<InvalidOperationException>(() => producent.PreparePairs(razrjesenje, null, CancellationToken.None));
        kolizija.Pozivi.ShouldBeEmpty();
    }

    // ---- 13. Faza varijanti -------------------------------------------------------------------------

    /// <summary>Faza varijanti je jeftina i NE zove kolizijski servis.</summary>
    [Fact]
    public void ResolveVariants_NePozivaKolizijskiServis()
    {
        var kolizija = new LaznaKolizija { Baca = true };

        var razrjesenje = Razrijesi(Ulaz([A, B], [0.0, 90.0]), kolizija: kolizija);

        razrjesenje.IsComplete.ShouldBeTrue();
        razrjesenje.Variants.Count.ShouldBe(4);
        razrjesenje.SpacingMm.ShouldBe(4.0);
        razrjesenje.ToleranceMm.ShouldBe(0.05);
    }

    /// <summary>Razrješenje je nepromjenjivo: izmjena ulaza ne dira ga, javne kolekcije se ne mogu mijenjati.</summary>
    [Fact]
    public void Razrjesenje_JeNepromjenjivo()
    {
        var geometrija = new LaznaGeometrija();
        geometrija.DijeloviBezObrisa.Add(B);
        var dijelovi = new List<NfpPartContours>
        {
            new() { PartId = A, Contours = [] },
            new() { PartId = B, Contours = [] },
        };
        var razrjesenje = Razrijesi(
            new NfpPreparationInput { Parts = dijelovi, RotationsDegrees = [0.0], Options = Opcije }, geometrija);

        dijelovi.Add(new NfpPartContours { PartId = C, Contours = [] });

        razrjesenje.Variants.Count.ShouldBe(1);
        razrjesenje.UnresolvedPartIds.Count.ShouldBe(1);
        Should.Throw<NotSupportedException>(() => ((IList<NfpVariantKey>)razrjesenje.Variants).Add(new NfpVariantKey(C, 0.0)));
        Should.Throw<NotSupportedException>(() => ((IList<Guid>)razrjesenje.UnresolvedPartIds).Add(C));
    }
}
