using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel;
using Inostvor.Kernel.Intersections;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// N5.4 4.4d: raspored jednog lima nad PRIPREMLJENIM NFP skupom (<see cref="INfpSheetArrangeStrategy"/>).
///
/// <para><b>Zaključana pravila</b> (<c>N5-4-MINIPLAN-4-4.md</c>, odluke A, S3, S7):</para>
/// <list type="bullet">
///   <item><b>redoslijed obrade</b> komada: FFD, isti ključ kao Row (<see cref="NestingPlacementOrder"/>) —
///     to NIJE kriterij položaja;</item>
///   <item><b>kriterij položaja</b>: najmanji (Y, X) valjani kandidat; izjednačenje → raniji kut u
///     preferenciji profila;</item>
///   <item><b>IFP</b> iz SIROVOG orijentiranog okvira i korisne plohe — prema rubu nema razmaka (odluka A);
///     razmak je isključivo u NFP-u među komadima;</item>
///   <item><b>kandidati</b>: vrhovi IFP-a ∪ vrhovi NFP-ova ∪ presjeci NFP × NFP ∪ presjeci NFP × rub IFP-a.
///     Zadnja skupina je dio prvog produkcijskog skupa, ne optimizacija: bez nje nema položaja koji
///     istodobno dodiruje rub plohe i susjedni komad;</item>
///   <item><b>valjanost</b>: kandidat je u IFP-u (± ε) i nije u UNUTRAŠNJOSTI ni jednog NFP-a. Unutrašnjost =
///     <c>PointInPolygon</c> I udaljenost do prstena STROGO veća od ε. Kandidat na granici (udaljenost ≤ ε)
///     je dopušten kontakt. <c>NfpRegion.Forbids</c> se ne koristi (nedefiniran na granici);</item>
///   <item><b>AABB predfiltar</b> (margina 1e-3) samo odbacuje nemoguće parove i NFP-ove — nije
///     geometrijska tolerancija. Rezultat s filtrom i bez njega je isti (test).</item>
///   <item><b>Filtar bridova u NFP × NFP</b> (N5.7 P1b): za par čiji se okviri sijeku testiraju se samo bridovi
///     čiji okvir siječe PREKLAPANJE okvira para (ista margina). Točka presjeka leži na oba brida, dakle i u
///     preklapanju — skup kandidata je isti, istim redom (dokazano sondom: identični kandidati i raspored na
///     tri skupa; 2,4×–5,6× brži <c>Arrange</c>). Rezultat s filtrom i bez njega je isti (test).</item>
///   <item><b>Predikat „brid unutar ε"</b> (N5.7 P2b): odluka o unutrašnjosti traži samo postoji li brid NFP-a na
///     udaljenosti ≤ ε, ne točan minimum. Brid čiji okvir proširen za ε ne sadrži točku je sigurno dalje od ε i
///     preskače se bez <c>DistanceTo</c>; prvi brid unutar ε završava provjeru. Ista odluka (dokazano sondom: isti
///     pobjednik i isti redni broj za svaki komad i kut na tri skupa; faza 4 na K 5,5× brža). Rezultat s
///     predikatom i bez njega je isti (test).</item>
///   <item><b>Indeks bridova po Y</b> (N5.7 P3): svaki NFP lijeno gradi trake po Y nad svojim bridovima. PIP čita
///     samo traku točke, predikat ε samo trake u ±ε; nad vraćenim bridovima ide ISTI točan test kao bez indeksa
///     (isti izraz križanja kao <c>MathUtil.PointInPolygon</c>, isti <c>LineSeg</c> i isti test bliskosti kao
///     predikat). Indeks samo sužava skup kandidata — odluka je ista (dokazano sondom: 0 neslaganja po upitu,
///     identičan raspored na tri skupa; faza 4 na K ~7× brža). Rezultat s indeksom i bez njega je isti (test).</item>
/// </list>
///
/// <para><b>Ishodi</b> kao Row: prazan IFP pod svim kutovima → <c>PieceDoesNotFit(id)</c> PRIJE slaganja;
/// nema valjanog kandidata ni pod jednim kutom → <c>CannotArrangeAll</c>; isti raspored → <c>NoChange</c>.
/// Izlaz u ORIGINALNOM poretku; <c>BoundingBox</c> je sirovi okvir na limu.</para>
///
/// <para>Naslijeđena <see cref="Arrange(SheetArrangeInput)"/> je nedopušten poziv (S3).</para>
/// </summary>
public sealed class NfpSheetArrangeStrategy : INfpSheetArrangeStrategy, INfpSheetFillStrategy
{
    /// <summary>Koliko sljedećih komada (FFD) ulazi u istu paralelnu seriju parova (samo brzina; skup parova ostaje isti).</summary>
    private const int PrefetchKomada = 0;

    /// <summary>Stabilan id (ADR-006).</summary>
    public const string StrategyId = "inostvor.arrange.nfp";

    /// <summary>Tolerancija dodira na granici NFP-a i IFP-a. [mm] Izmjereno ≈ 0,01, izabrano 0,02 (N5-EPSILON).</summary>
    private const double Epsilon = 0.02;

    /// <summary>
    /// Margina AABB predfiltra. [mm] Tisuću puta veća od tolerancije dodira u <c>LineLineIntersection</c>
    /// (1e-6), pa filtar ostaje nadskup. NIJE geometrijska tolerancija.
    /// </summary>
    private const double PrefilterMargin = 1e-3;

    /// <summary>Rešetka deduplikacije i usporedbe kandidata. [mm]</summary>
    private const double Grid = 1e-4;

    /// <summary>Tolerancija za prazan IFP i <c>NoChange</c> — ista kao Row.</summary>
    private const double Eps = 1e-9;

    private readonly bool _prefilter;

    private readonly bool _edgeFilter;

    private readonly bool _epsilonPredicate;

    private readonly bool _edgeIndex;

    public NfpSheetArrangeStrategy()
        : this(prefilter: true, edgeFilter: true, epsilonPredicate: true, edgeIndex: true)
    {
    }

    /// <summary>SAMO za testove: isključen predfiltar, radi dokaza da ne mijenja rezultat.</summary>
    internal NfpSheetArrangeStrategy(bool prefilter)
        : this(prefilter, edgeFilter: true, epsilonPredicate: true)
    {
    }

    /// <summary>SAMO za testove: isključen predfiltar i/ili filtar bridova, radi dokaza da ne mijenjaju rezultat.</summary>
    internal NfpSheetArrangeStrategy(bool prefilter, bool edgeFilter)
        : this(prefilter, edgeFilter, epsilonPredicate: true)
    {
    }

    /// <summary>
    /// SAMO za testove: isključen predfiltar, filtar bridova i/ili predikat „brid unutar ε", radi dokaza da ne
    /// mijenjaju rezultat.
    /// </summary>
    internal NfpSheetArrangeStrategy(bool prefilter, bool edgeFilter, bool epsilonPredicate)
        : this(prefilter, edgeFilter, epsilonPredicate, edgeIndex: true)
    {
    }

    /// <summary>
    /// SAMO za testove: uz prethodne prekidače i indeks bridova po Y (N5.7 P3), radi dokaza da ne mijenja rezultat.
    /// Indeks djeluje na PIP uvijek, a na predikat ε samo kad je predikat uključen (isključen predikat je stari put
    /// točne minimalne udaljenosti preko svih bridova).
    /// </summary>
    internal NfpSheetArrangeStrategy(bool prefilter, bool edgeFilter, bool epsilonPredicate, bool edgeIndex)
    {
        _prefilter = prefilter;
        _edgeFilter = edgeFilter;
        _epsilonPredicate = epsilonPredicate;
        _edgeIndex = edgeIndex;
    }

    public string Id => StrategyId;

    public string DisplayName => "Po obrisu (NFP)";

    /// <summary>S3: NFP raspoređivač se NIKAD ne izvršava bez pripremljenog skupa.</summary>
    public SheetArrangeResult Arrange(SheetArrangeInput input)
        => throw new InvalidOperationException(
            "NFP raspoređivač traži pripremljeni NFP skup: Arrange(input, prepared).");

    /// <summary>
    /// Pretraga nad potpunim pripremljenim skupom (eager izvor, N5.4) — INTERNO: referenca za testove i sonde (P4d:
    /// pripremljeno ≡ na zahtjev). Produkcijski put je isključivo izvor NFP-ova (<c>INfpProvider</c>).
    /// </summary>
    internal SheetArrangeResult Arrange(SheetArrangeInput input, PreparedNfpSet prepared)
    {
        NfpArrangeContract.EnsureValid(input, prepared);
        return Slozi(input, prepared, null, CancellationToken.None);
    }

    /// <summary>
    /// N5.10: ISTA pretraga nad izvorom NFP-ova (produkcijski put: parovi na zahtjev). Token putuje do izvora i
    /// provjerava se prije svakog kuta svakog komada, pa je prekid tijekom pretrage stvaran prekid rada. Napredak:
    /// komad k / N.
    /// </summary>
    public SheetArrangeResult Arrange(
        SheetArrangeInput input,
        INfpProvider provider,
        IProgress<SheetArrangeProgress>? progress,
        CancellationToken cancellationToken)
    {
        NfpArrangeContract.EnsureValid(input, provider);
        return Slozi(input, provider, progress, cancellationToken);
    }

    /// <summary>Jedina pretraga — zajednička za pripremljeni skup i izvor na zahtjev (N5.10).</summary>
    private SheetArrangeResult Slozi(
        SheetArrangeInput input,
        INfpProvider nfp,
        IProgress<SheetArrangeProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (input.Placements.Count == 0)
        {
            return SheetArrangeResult.NoChange();
        }

        // N6.1 (F1): ista petlja kao Fill, uz pravilo „na neuspjeh STANI" — ishodi točno kao prije izdvajanja.
        var slaganje = Pretrazi(input, nfp, progress, preskoci: false, cancellationToken);
        if (slaganje.NeStaneSam is { } neStane)
        {
            return SheetArrangeResult.PieceDoesNotFit(neStane);
        }

        if (slaganje.Kolektivno)
        {
            return SheetArrangeResult.CannotArrangeAll();
        }

        var smjesteni = slaganje.Smjesteni;

        // 3. Rezultat u ORIGINALNOM poretku liste.
        var rezultat = new List<Placement>(input.Placements.Count);
        var promijenjeno = false;
        foreach (var izvorni in input.Placements)
        {
            var s = smjesteni[izvorni.Id];
            if (Math.Abs(izvorni.Position.X - s.Polozaj.X) > Eps
                || Math.Abs(izvorni.Position.Y - s.Polozaj.Y) > Eps
                || !izvorni.RotationDegrees.Equals(s.Kut))
            {
                promijenjeno = true;
            }

            rezultat.Add(izvorni with { Position = s.Polozaj, RotationDegrees = s.Kut, BoundingBox = s.Okvir });
        }

        return promijenjeno ? SheetArrangeResult.Success(rezultat) : SheetArrangeResult.NoChange();
    }

    /// <summary>S3: NFP popunjavanje se NIKAD ne izvršava bez izvora NFP-ova.</summary>
    public SheetFillResult Fill(SheetArrangeInput input)
        => throw new InvalidOperationException(
            "NFP raspoređivač traži izvor NFP-ova: Fill(input, izvor, napredak, token).");

    /// <summary>
    /// N6.1 (D2, F1): POPUNI nad izvorom NFP-ova — ista pretraga kao <c>Arrange</c>, ali komad bez praznog IFP-a ili
    /// bez valjanog kandidata ide u preostale, a pretraga nastavlja. Token i napredak kao <c>Arrange</c>.
    /// </summary>
    public SheetFillResult Fill(
        SheetArrangeInput input,
        INfpProvider provider,
        IProgress<SheetArrangeProgress>? progress,
        CancellationToken cancellationToken)
    {
        NfpArrangeContract.EnsureValid(input, provider);
        var slaganje = Pretrazi(input, provider, progress, preskoci: true, cancellationToken);
        return SheetFillResults.Iz(input, slaganje.Smjesteni);
    }

    /// <summary>SAMO za testove: Fill nad potpunim pripremljenim skupom (referenca, kao interni <c>Arrange</c>).</summary>
    internal SheetFillResult Fill(SheetArrangeInput input, PreparedNfpSet prepared)
    {
        NfpArrangeContract.EnsureValid(input, prepared);
        return SheetFillResults.Iz(input, Pretrazi(input, prepared, null, preskoci: true, CancellationToken.None).Smjesteni);
    }

    /// <summary>Ishod jedne pretrage: smješteni, te (samo kad se ne preskače) prvi uzrok zaustavljanja.</summary>
    private sealed record Slaganje(
        Dictionary<Guid, (Point2 Polozaj, double Kut, Aabb Okvir)> Smjesteni,
        Guid? NeStaneSam,
        bool Kolektivno);

    /// <summary>
    /// JEDINA pretraga (izdvojena u N6.1 bez promjene koraka): (1) stane li svaki sam, (2) FFD obrada s kandidatima po
    /// kutu. <paramref name="preskoci"/> = false: prvi neuspjeh zaustavlja (Arrange); true: neuspjeli se preskače (Fill).
    /// </summary>
    private Slaganje Pretrazi(
        SheetArrangeInput input,
        INfpProvider nfp,
        IProgress<SheetArrangeProgress>? progress,
        bool preskoci,
        CancellationToken cancellationToken)
    {
        var stats = new NfpArrangeStats();
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            var slaganje = PretraziJezgra(input, nfp, progress, preskoci, stats, cancellationToken);
            NfpLayoutDump.Write(input, slaganje.Smjesteni, preskoci);
            return slaganje;
        }
        finally
        {
            stats.TotalTicks = System.Diagnostics.Stopwatch.GetTimestamp() - start;
            NfpArrangeStats.Add(stats);
        }
    }

    private Slaganje PretraziJezgra(
        SheetArrangeInput input,
        INfpProvider nfp,
        IProgress<SheetArrangeProgress>? progress,
        bool preskoci,
        NfpArrangeStats stats,
        CancellationToken cancellationToken)
    {
        var usable = input.UsableSheetBounds;
        var smjesteni = new Dictionary<Guid, (Point2 Polozaj, double Kut, Aabb Okvir)>(input.Placements.Count);

        // 1. STANE LI SVAKI SAM — trajni uzrok, prije slaganja (isti redoslijed kao Row).
        var neStaju = new HashSet<Guid>();
        foreach (var placement in input.Placements)
        {
            var staneSam = input.AllowedRotationsDegrees
                .Any(r => Ifp(usable, NestingPlacementOrder.Bounds(input, placement.Id, r)) is not null);
            if (!staneSam)
            {
                if (!preskoci)
                {
                    return new Slaganje(smjesteni, placement.Id, false);
                }

                neStaju.Add(placement.Id);
            }
        }

        // 2. Slaganje u FFD redoslijedu obrade. Napredak: komad k / N (N5.10).
        var ukupno = input.Placements.Count;
        progress?.Report(new SheetArrangeProgress(0, ukupno));

        // N5.11: fiksni komadi su od početka „postavljeni" — kandidati se slažu oko njih istom pretragom; njihovi
        // NFP parovi s kandidatima dolaze iz izvora kao i svi ostali (na zahtjev).
        var postavljeni = new List<(NfpVariantKey Kljuc, Point2 Polozaj)>(input.Placements.Count + input.Fixed.Count);
        postavljeni.AddRange(input.Fixed.Select(f => (new NfpVariantKey(f.PartId, f.RotationDegrees) { Mirror = f.Mirror }, f.Position)));

        // Ključevi postavljenih, u istom poretku — za skupni dohvat parova jednog koraka.
        var kljucevi = postavljeni.Select(q => q.Kljuc).ToList();

        var redoslijedKomada = NestingPlacementOrder.Ffd(input).ToList();
        for (var indeksKomada = 0; indeksKomada < redoslijedKomada.Count; indeksKomada++)
        {
            var placement = redoslijedKomada[indeksKomada];
            if (neStaju.Contains(placement.Id))
            {
                continue;   // samo u Fill: komad koji ne stane sam ide u preostale bez pokušaja
            }

            (Point2 Polozaj, double Kut, Aabb Sirovi)? najbolji = null;

            if (nfp is LazyNfpProvider lazy)
            {
                // Isti skup parova kao u petlji niže, ali u jednoj paralelnoj seriji preko svih kutova.
                // Uz trenutni komad i sljedećih nekoliko: oni će tražiti ISTE parove prema već postavljenima (skup postavljenih samo raste).
                var pomicniSvi = new List<NfpVariantKey>();
                for (var sljedeci = indeksKomada; sljedeci < redoslijedKomada.Count && sljedeci <= indeksKomada + PrefetchKomada; sljedeci++)
                {
                    var pl = redoslijedKomada[sljedeci];
                    if (neStaju.Contains(pl.Id))
                    {
                        continue;
                    }

                    foreach (var kutP in input.AllowedRotationsDegrees)
                    {
                        if (Ifp(usable, NestingPlacementOrder.Bounds(input, pl.Id, kutP)) is not null)
                        {
                            pomicniSvi.Add(new NfpVariantKey(pl.PartId, kutP) { Mirror = pl.Mirror });
                        }
                    }
                }

                lazy.Prefetch(kljucevi, pomicniSvi, cancellationToken);
            }

            var izduzen = FlatPreference && JeIzduzen(input, placement.Id);

            foreach (var kut in input.AllowedRotationsDegrees)   // poredak preferencije
            {
                cancellationToken.ThrowIfCancellationRequested();

                var sirovi = NestingPlacementOrder.Bounds(input, placement.Id, kut);
                if (Ifp(usable, sirovi) is not { } ifp)
                {
                    continue;
                }

                // N5.11 M3: kandidat zadržava svoje zrcaljenje — NFP mora biti nad ISTIM obrisom koji gabarit opisuje.
                var pomicni = new NfpVariantKey(placement.PartId, kut) { Mirror = placement.Mirror };
                // Skupni dohvat (izvor na zahtjev nedostajuće računa paralelno); poredak = poredak postavljenih.
                var nfpStart = System.Diagnostics.Stopwatch.GetTimestamp();
                var regije = nfp.GetForbiddenTranslations(kljucevi, pomicni, cancellationToken);
                var nfpovi = new List<Nfp>(postavljeni.Count);
                for (var i = 0; i < postavljeni.Count; i++)
                {
                    nfpovi.Add(Nfp.Pomaknut(regije[i], postavljeni[i].Polozaj));
                }

                // Ostatak lima: prepreke su nepomične u koordinatama lima, pa im je NFP već na mjestu (bez pomaka).
                if (input.Obstacles.Count > 0)
                {
                    foreach (var regija in nfp.GetObstacleForbiddenTranslations(pomicni, input.Obstacles, cancellationToken))
                    {
                        nfpovi.Add(Nfp.Pomaknut(regija, new Point2(0.0, 0.0)));
                    }
                }

                stats.NfpTicks += System.Diagnostics.Stopwatch.GetTimestamp() - nfpStart;
                stats.Evaluations++;
                stats.Nfps += nfpovi.Count;
                stats.Vertices += nfpovi.Sum(n => (long)n.Tocke.Count);

                var profGen = stats.GenerateTicks;
                var profCheck = stats.CheckTicks;
                var profCand = stats.Candidates;
                var profChecked = stats.Checked;
                var profBands = stats.ProfBands;
                var profRaw = stats.ProfRaw;
                stats.ProfLastBlocker = -1;
                var najboljiKandidat = NajboljiKandidat(ifp, nfpovi, stats);
                if (NfpArrangeStats.ProfileEnabled)
                {
                    stats.ProfEvals.Add(new NfpArrangeStats.EvalRecord(
                        stats.GenerateTicks - profGen, stats.CheckTicks - profCheck, stats.Candidates - profCand, stats.Checked - profChecked,
                        nfpovi.Count, (int)(stats.ProfBands - profBands), stats.ProfRaw - profRaw));
                }

                if (najboljiKandidat is not { } t)
                {
                    continue;
                }

                // Strogo manji (Y, X) — izjednačenje zadržava raniji kut u preferenciji.
                // Iza zastavice (zadano isključeno) i SAMO za izdužene komade (omjer ≥ 3:1): niža GORNJA stranica ima prednost,
                // pa komad leži uz X umjesto da uspravan strši; kod izjednačenja gornje stranice odlučuje isti (Y, X).
                // Rotacije se uspoređuju po STVARNOM položaju okvira na limu (donji lijevi kut = t + sirovi.Min), ne po translaciji
                // lokalnog okvira: okviri različitih rotacija nemaju isto ishodište pa je usporedba translacija pristrana
                // (npr. 180° par uz hipotenuzu trokuta gubio je od 0° iako mu okvir počinje lijevo).
                var bolji = najbolji is null
                    || (izduzen
                        ? ManjiRavno(t, sirovi, najbolji.Value.Polozaj, najbolji.Value.Sirovi)
                        : Manji(DonjiLijevi(t, sirovi), DonjiLijevi(najbolji.Value.Polozaj, najbolji.Value.Sirovi)));
                if (bolji)
                {
                    najbolji = (t, kut, sirovi);
                }
            }

            if (najbolji is not { } izbor)
            {
                // Pojedinačno svi stanu (korak 1), dakle je uzrok KOLEKTIVAN. Fill: komad u preostale, pretraga dalje.
                if (!preskoci)
                {
                    return new Slaganje(smjesteni, null, true);
                }

                continue;
            }

            postavljeni.Add((new NfpVariantKey(placement.PartId, izbor.Kut) { Mirror = placement.Mirror }, izbor.Polozaj));
            kljucevi.Add(postavljeni[^1].Kljuc);
            smjesteni[placement.Id] = (izbor.Polozaj, izbor.Kut, Pomakni(izbor.Sirovi, izbor.Polozaj));

            // Napredak broji KANDIDATE (smještene), ne „postavljene" — ovi uključuju i fiksne.
            progress?.Report(new SheetArrangeProgress(smjesteni.Count, ukupno));
        }

        return new Slaganje(smjesteni, null, false);
    }

    /// <summary>
    /// Inner Fit za pravokutnu korisnu plohu: translacije pri kojima sirovi okvir leži u plohi.
    /// <c>null</c> kad okvir ne stane ni u jednoj osi.
    /// </summary>
    private static Aabb? Ifp(Aabb usable, Aabb sirovi)
    {
        var minX = usable.MinX - sirovi.MinX;
        var minY = usable.MinY - sirovi.MinY;
        var maxX = usable.MaxX - sirovi.MaxX;
        var maxY = usable.MaxY - sirovi.MaxY;

        if (maxX < minX - Eps || maxY < minY - Eps)
        {
            return null;
        }

        return new Aabb(minX, minY, Math.Max(minX, maxX), Math.Max(minY, maxY));
    }

    /// <summary>
    /// Kandidati se generiraju po vodoravnim TRAKAMA od dna prema gore i staje se na prvoj traci s valjanim kandidatom (egzaktno isti
    /// rezultat kao generiranje svih: najmanji (Y, X) leži u prvoj traci koja ima valjanog). <c>false</c> = stari put (SAMO za testove).
    /// </summary>
    internal bool UseBands { get; init; } = true;

    /// <summary>Prvi valjani kandidat po (Y, X); <c>null</c> kad nema nijednog.</summary>
    private Point2? NajboljiKandidat(Aabb ifp, List<Nfp> nfpovi, NfpArrangeStats stats)
    {
        var prvi = UseBands ? NajboljiKandidatPoTrakama(ifp, nfpovi, stats) : NajboljiKandidatSvi(ifp, nfpovi, stats);
        return prvi is { } t ? PoravnajUPojasu(t, ifp, nfpovi) : null;
    }

    /// <summary>
    /// Širina Y-pojasa u kojem je Y „isti red". [mm] Zaobljeni kutovi NFP-a (razmak) dopuštaju položaj u zarezu između dva susjeda
    /// nekoliko mikrometara ISPOD reda (izmjereno 0,006–0,016 mm), pa čisto (Y, X) pravilo bira taj položaj ispred početka reda
    /// i ostavlja rupu veličine komada. Unutar pojasa pobjeđuje najmanji X.
    /// </summary>
    private const double RedPojas = 0.1;

    /// <summary>
    /// Među VALJANIM kandidatima s Y u [t.Y, t.Y + <see cref="RedPojas"/>] bira najmanji X (uz manji Y kod izjednačenja);
    /// ako nijedan nije lijevo od <paramref name="t"/>, vraća <paramref name="t"/>.
    /// </summary>
    private Point2 PoravnajUPojasu(Point2 t, Aabb ifp, List<Nfp> nfpovi)
    {
        var rubTocke = new List<Point2>
        {
            new(ifp.MinX, ifp.MinY),
            new(ifp.MaxX, ifp.MinY),
            new(ifp.MaxX, ifp.MaxY),
            new(ifp.MinX, ifp.MaxY),
        };
        var kLo = Kvant(t.Y);
        var kHi = Kvant(t.Y + RedPojas) + 1;
        var kandidati = KandidatiTraka(ifp, nfpovi, rubTocke, Bridovi(rubTocke), kLo, kHi);
        var blokator = -1;
        var najbolji = t;
        foreach (var c in kandidati)
        {
            if (Kvant(c.X) >= Kvant(najbolji.X) || !Valjan(c, ifp, nfpovi, ref blokator, null))
            {
                continue;
            }

            najbolji = new Point2(Math.Clamp(c.X, ifp.MinX, ifp.MaxX), Math.Clamp(c.Y, ifp.MinY, ifp.MaxY));
        }

        return najbolji;
    }

    private Point2? NajboljiKandidatPoTrakama(Aabb ifp, List<Nfp> nfpovi, NfpArrangeStats stats)
    {
        var rubTocke = new List<Point2>
        {
            new(ifp.MinX, ifp.MinY),
            new(ifp.MaxX, ifp.MinY),
            new(ifp.MaxX, ifp.MaxY),
            new(ifp.MinX, ifp.MaxY),
        };
        var rubIfp = Bridovi(rubTocke);

        // Kandidati izvan [MinY − ε, MaxY + ε] nisu valjani (Valjan: ifp.Contains uz ε) — granice s rezervom od nekoliko ćelija rešetke.
        var donja = Kvant(ifp.MinY - Epsilon) - 2;
        var gornja = Kvant(ifp.MaxY + Epsilon) + 2;
        var korak = Math.Max((ifp.MaxY - ifp.MinY) / 16.0, 5.0);
        var visina = korak;
        var kLo = donja;
        var blokator = -1;   // NFP koji je odbio prethodni kandidat — preživljava trake iste orijentacije

        while (kLo < gornja)
        {
            var kHi = Math.Min(gornja, kLo + Math.Max(1, (long)Math.Round(visina / Grid)));

            var generateStart = System.Diagnostics.Stopwatch.GetTimestamp();
            var prof = NfpArrangeStats.ProfileEnabled ? stats : null;
            var kandidati = KandidatiTraka(ifp, nfpovi, rubTocke, rubIfp, kLo, kHi, prof);
            var checkStart = System.Diagnostics.Stopwatch.GetTimestamp();
            stats.GenerateTicks += checkStart - generateStart;
            stats.Candidates += kandidati.Count;
            if (prof is not null)
            {
                prof.ProfBands++;
            }

            try
            {
                foreach (var t in kandidati)
                {
                    stats.Checked++;
                    if (Valjan(t, ifp, nfpovi, ref blokator, prof))
                    {
                        return new Point2(Math.Clamp(t.X, ifp.MinX, ifp.MaxX), Math.Clamp(t.Y, ifp.MinY, ifp.MaxY));
                    }
                }
            }
            finally
            {
                stats.CheckTicks += System.Diagnostics.Stopwatch.GetTimestamp() - checkStart;
            }

            kLo = kHi;
            visina *= 2.0;   // geometrijski rast: ukupan posao ostaje istog reda kao jedno generiranje
        }

        return null;
    }

    /// <summary>
    /// Kandidati s Kvant(Y) u [<paramref name="kLo"/>, <paramref name="kHi"/>) — ISTI podskup, istim redoslijedom nailaska, kao
    /// <see cref="Kandidati"/>; samo se bridovi i parovi koji ne mogu dati točku u traci preskaču (točka presjeka leži unutar Y-raspona oba brida).
    /// </summary>
    private List<Point2> KandidatiTraka(
        Aabb ifp, List<Nfp> nfpovi, List<Point2> rubTocke, List<LineSeg> rubIfp, long kLo, long kHi, NfpArrangeStats? prof = null)
    {
        var yLo = (kLo * Grid) - PrefilterMargin - (2 * Grid);
        var yHi = (kHi * Grid) + PrefilterMargin + (2 * Grid);

        bool UTraci(double y)
        {
            var k = Kvant(y);
            return k >= kLo && k < kHi;
        }

        bool BridUTraci(LineSeg b)
            => Math.Max(b.StartPoint.Y, b.EndPoint.Y) >= yLo && Math.Min(b.StartPoint.Y, b.EndPoint.Y) <= yHi;

        bool OkvirUTraci(Aabb o) => o.MaxY >= yLo && o.MinY <= yHi;

        var sirovi = new List<Point2>();
        foreach (var p in rubTocke)
        {
            if (UTraci(p.Y))
            {
                sirovi.Add(p);
            }
        }

        var rubTraka = rubIfp.Where(BridUTraci).ToList();
        if (prof is not null)
        {
            prof.ProfSrcRub += sirovi.Count;
        }

        var tVrhovi = 0L;
        var tRub = 0L;
        var t0 = prof is not null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
        foreach (var nfp in nfpovi)
        {
            foreach (var p in nfp.Tocke)
            {
                if (UTraci(p.Y))
                {
                    sirovi.Add(p);
                    if (prof is not null)
                    {
                        prof.ProfSrcVertices++;
                    }
                }
            }

            if (prof is not null)
            {
                var n = System.Diagnostics.Stopwatch.GetTimestamp();
                tVrhovi += n - t0;
                t0 = n;
            }

            if (OkvirUTraci(nfp.Okvir) && (!_prefilter || nfp.Okvir.Intersects(ifp, PrefilterMargin)))
            {
                var bridovi = nfp.Bridovi.Where(BridUTraci).ToList();
                if (prof is not null)
                {
                    prof.ProfSegPairs += (long)bridovi.Count * rubTraka.Count;
                }

                foreach (var p in Presjeci(bridovi, rubTraka))
                {
                    if (UTraci(p.Y))
                    {
                        sirovi.Add(p);
                        if (prof is not null)
                        {
                            prof.ProfSrcPairs++;
                        }
                    }
                }
            }

            if (prof is not null)
            {
                var n = System.Diagnostics.Stopwatch.GetTimestamp();
                tRub += n - t0;
                t0 = n;
            }
        }

        for (var i = 0; i < nfpovi.Count; i++)
        {
            if (!OkvirUTraci(nfpovi[i].Okvir))
            {
                continue;
            }

            for (var j = i + 1; j < nfpovi.Count; j++)
            {
                if (!OkvirUTraci(nfpovi[j].Okvir)
                    || (_prefilter && !nfpovi[i].Okvir.Intersects(nfpovi[j].Okvir, PrefilterMargin)))
                {
                    continue;
                }

                var preklapanje = Preklapanje(nfpovi[i].Okvir, nfpovi[j].Okvir);
                if (!OkvirUTraci(preklapanje))
                {
                    continue;
                }

                var bi = nfpovi[i].Bridovi.Where(BridUTraci);
                var bj = nfpovi[j].Bridovi.Where(BridUTraci);
                if (_edgeFilter)
                {
                    bi = bi.Where(b => OkvirBrida(b).Intersects(preklapanje, PrefilterMargin));
                    bj = bj.Where(b => OkvirBrida(b).Intersects(preklapanje, PrefilterMargin));
                }

                var listaI = bi.ToList();
                var listaJ = bj.ToList();
                if (prof is not null)
                {
                    prof.ProfPairsTested++;
                    prof.ProfSegPairs += (long)listaI.Count * listaJ.Count;
                }

                foreach (var p in Presjeci(listaI, listaJ))
                {
                    if (UTraci(p.Y))
                    {
                        sirovi.Add(p);
                        if (prof is not null)
                        {
                            prof.ProfSrcPairs++;
                        }
                    }
                }
            }
        }

        var tParovi = prof is not null ? System.Diagnostics.Stopwatch.GetTimestamp() - t0 : 0L;
        var tDedup0 = prof is not null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
        var dedupirani = Dedup(sirovi);
        if (prof is not null)
        {
            prof.ProfRaw += sirovi.Count;
            prof.ProfDedup += dedupirani.Count;
            prof.ProfTicksVertices += tVrhovi;
            prof.ProfTicksIfpEdges += tRub;
            prof.ProfTicksPairs += tParovi;
            prof.ProfTicksDedup += System.Diagnostics.Stopwatch.GetTimestamp() - tDedup0;
        }

        return dedupirani;
    }

    private Point2? NajboljiKandidatSvi(Aabb ifp, List<Nfp> nfpovi, NfpArrangeStats stats)
    {
        var generateStart = System.Diagnostics.Stopwatch.GetTimestamp();
        var kandidati = Kandidati(ifp, nfpovi);
        var checkStart = System.Diagnostics.Stopwatch.GetTimestamp();
        stats.GenerateTicks += checkStart - generateStart;
        stats.Candidates += kandidati.Count;

        var blokator = -1;
        try
        {
            foreach (var t in kandidati)
            {
                stats.Checked++;
                if (Valjan(t, ifp, nfpovi, ref blokator))
                {
                    // Rub plohe je tvrda granica: kandidat prihvaćen uz ε vraća se u IFP.
                    return new Point2(Math.Clamp(t.X, ifp.MinX, ifp.MaxX), Math.Clamp(t.Y, ifp.MinY, ifp.MaxY));
                }
            }

            return null;
        }
        finally
        {
            stats.CheckTicks += System.Diagnostics.Stopwatch.GetTimestamp() - checkStart;
        }
    }

    private List<Point2> Kandidati(Aabb ifp, List<Nfp> nfpovi)
    {
        var sirovi = new List<Point2>
        {
            new(ifp.MinX, ifp.MinY),
            new(ifp.MaxX, ifp.MinY),
            new(ifp.MaxX, ifp.MaxY),
            new(ifp.MinX, ifp.MaxY),
        };

        var rubIfp = Bridovi(sirovi);

        foreach (var nfp in nfpovi)
        {
            sirovi.AddRange(nfp.Tocke);

            // NFP × rub IFP-a — položaji uz rub plohe i uz susjeda istodobno.
            if (!_prefilter || nfp.Okvir.Intersects(ifp, PrefilterMargin))
            {
                sirovi.AddRange(Presjeci(nfp.Bridovi, rubIfp));
            }
        }

        // NFP × NFP — samo parovi čiji se okviri sijeku (margina je predfiltar, ne tolerancija).
        for (var i = 0; i < nfpovi.Count; i++)
        {
            for (var j = i + 1; j < nfpovi.Count; j++)
            {
                if (_prefilter && !nfpovi[i].Okvir.Intersects(nfpovi[j].Okvir, PrefilterMargin))
                {
                    continue;
                }

                var bi = nfpovi[i].Bridovi;
                var bj = nfpovi[j].Bridovi;

                // N5.7 P1b: samo bridovi čiji okvir siječe preklapanje okvira para. Redoslijed bridova se čuva,
                // pa su i točke istim redom — skup kandidata je isti.
                if (_edgeFilter)
                {
                    var preklapanje = Preklapanje(nfpovi[i].Okvir, nfpovi[j].Okvir);
                    bi = [.. bi.Where(b => OkvirBrida(b).Intersects(preklapanje, PrefilterMargin))];
                    bj = [.. bj.Where(b => OkvirBrida(b).Intersects(preklapanje, PrefilterMargin))];
                }

                sirovi.AddRange(Presjeci(bi, bj));
            }
        }

        return Dedup(sirovi);
    }

    /// <summary>
    /// Kandidat je valjan SAMO ako ga nijedan NFP ne odbija (I preko svih NFP-ova) — redoslijed testova ne utječe na ishod.
    /// <paramref name="blokator"/> je indeks NFP-a koji je odbio prethodni kandidat ISTE orijentacije: prvo se testira on
    /// (susjedni kandidati po (Y, X) najčešće padaju na isti NFP). Egzaktno, ništa se ne preskače.
    /// </summary>
    private bool Valjan(Point2 t, Aabb ifp, List<Nfp> nfpovi, ref int blokator, NfpArrangeStats? prof = null)
    {
        if (prof is not null)
        {
            prof.ProfValjan++;
        }

        if (!ifp.Contains(t, Epsilon))
        {
            if (prof is not null)
            {
                prof.ProfRejIfp++;
            }

            return false;
        }

        if ((uint)blokator < (uint)nfpovi.Count && Odbija(nfpovi[blokator], t, prof))
        {
            if (prof is not null)
            {
                prof.ProfRejNfp++;
                prof.ProfSameBlocker++;
            }

            return false;
        }

        for (var i = 0; i < nfpovi.Count; i++)
        {
            if (i == blokator)
            {
                continue;   // već testiran
            }

            if (Odbija(nfpovi[i], t, prof))
            {
                blokator = i;
                if (prof is not null)
                {
                    prof.ProfRejNfp++;
                }

                return false;
            }
        }

        return true;
    }

    /// <summary>Odbija li NFP točku: unutrašnjost, ne granica — udaljenost ≤ ε od ruba je dopušten kontakt.</summary>
    private bool Odbija(Nfp nfp, Point2 t, NfpArrangeStats? prof)
    {
        if (prof is not null)
        {
            prof.ProfNfpTests++;
        }

        if (_prefilter && !nfp.Okvir.Contains(t, PrefilterMargin))
        {
            return false;   // izvan okvira ne može biti unutar poligona — egzaktan preskok
        }

        if (prof is not null)
        {
            prof.ProfPip++;
        }

        if (!Unutra(nfp, t))
        {
            return false;
        }

        if (prof is not null)
        {
            prof.ProfBlizu++;
        }

        return !BlizuRuba(nfp, t);
    }

    private bool Unutra(Nfp nfp, Point2 t)
        => _edgeIndex ? nfp.PipTrake(t) : MathUtil.PointInPolygon(nfp.Tocke, t);

    /// <summary>Je li točka na udaljenosti ≤ ε od prstena (dopušten kontakt).</summary>
    private bool BlizuRuba(Nfp nfp, Point2 t)
    {
        if (!_epsilonPredicate)
        {
            return UdaljenostDoPrstena(nfp.Bridovi, t) <= Epsilon;
        }

        return _edgeIndex ? nfp.BlizuTrake(t) : BridUnutarEpsilon(nfp.Bridovi, t);
    }

    /// <summary>
    /// N5.7 P2b: postoji li brid na udaljenosti ≤ ε. Brid čiji okvir proširen za ε ne sadrži točku je sigurno dalje
    /// od ε — preskače se bez <c>DistanceTo</c>. Ista odluka kao <c>UdaljenostDoPrstena ≤ ε</c>.
    /// </summary>
    private static bool BridUnutarEpsilon(List<LineSeg> bridovi, Point2 t)
    {
        foreach (var brid in bridovi)
        {
            if (BridBlizu(brid, t))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Je li JEDAN brid na udaljenosti ≤ ε. Brid čiji okvir proširen za ε ne sadrži točku preskače se bez
    /// <c>DistanceTo</c>. Zajednički test predikata sa i bez indeksa bridova.
    /// </summary>
    private static bool BridBlizu(LineSeg brid, Point2 t)
    {
        var a = brid.StartPoint;
        var b = brid.EndPoint;
        if (t.X < Math.Min(a.X, b.X) - Epsilon || t.X > Math.Max(a.X, b.X) + Epsilon
            || t.Y < Math.Min(a.Y, b.Y) - Epsilon || t.Y > Math.Max(a.Y, b.Y) + Epsilon)
        {
            return false;
        }

        return brid.DistanceTo(t) <= Epsilon;
    }

    private static double UdaljenostDoPrstena(List<LineSeg> bridovi, Point2 t)
    {
        var najmanja = double.PositiveInfinity;
        foreach (var brid in bridovi)
        {
            najmanja = Math.Min(najmanja, brid.DistanceTo(t));
        }

        return najmanja;
    }

    /// <summary>
    /// Presjeci svih parova bridova — ISTI skup i ISTI redoslijed kao <see cref="PresjeciReferentno"/>. <c>TryIntersect</c> prihvaća presjek
    /// najviše <see cref="Tolerance.Geometric"/> izvan svakog od segmenata, pa par čiji su okviri međusobno udaljeni više od
    /// 2·Geometric (+ pričuva za zaokruživanje) NE MOŽE dati točku i preskače se bez poziva. Egzaktan preskok, ne aproksimacija.
    /// </summary>
    internal static List<Point2> Presjeci(List<LineSeg> a, List<LineSeg> b)
    {
        var rezultat = new List<Point2>();
        if (a.Count == 0 || b.Count == 0)
        {
            return rezultat;
        }

        var margina = (2.0 * Tolerance.Geometric) + 1e-6;
        var bMinX = new double[b.Count];
        var bMaxX = new double[b.Count];
        var bMinY = new double[b.Count];
        var bMaxY = new double[b.Count];
        for (var j = 0; j < b.Count; j++)
        {
            var p = b[j].StartPoint;
            var q = b[j].EndPoint;
            bMinX[j] = Math.Min(p.X, q.X) - margina;
            bMaxX[j] = Math.Max(p.X, q.X) + margina;
            bMinY[j] = Math.Min(p.Y, q.Y) - margina;
            bMaxY[j] = Math.Max(p.Y, q.Y) + margina;
        }

        if (b.Count >= MrezaPragB && (long)a.Count * b.Count >= MrezaPragPar)
        {
            PresjeciMreza(a, b, bMinX, bMaxX, bMinY, bMaxY, rezultat);
            return rezultat;
        }

        foreach (var sa in a)
        {
            var aMinX = Math.Min(sa.StartPoint.X, sa.EndPoint.X);
            var aMaxX = Math.Max(sa.StartPoint.X, sa.EndPoint.X);
            var aMinY = Math.Min(sa.StartPoint.Y, sa.EndPoint.Y);
            var aMaxY = Math.Max(sa.StartPoint.Y, sa.EndPoint.Y);
            for (var j = 0; j < b.Count; j++)
            {
                if (aMaxX < bMinX[j] || aMinX > bMaxX[j] || aMaxY < bMinY[j] || aMinY > bMaxY[j])
                {
                    continue;
                }

                if (LineLineIntersection.TryIntersect(sa, b[j], out var tocka))
                {
                    rezultat.Add(tocka);
                }
            }
        }

        return rezultat;
    }

    private const int MrezaPragB = 32;

    private const long MrezaPragPar = 4096;

    /// <summary>
    /// Isti skup i ISTI redoslijed kao naivna petlja: segmenti od <paramref name="b"/> ulaze u 2D rešetku, za svaki segment od
    /// <paramref name="a"/> skupe se kandidati iz njegovih ćelija, prođu ISTI test okvira, sortiraju se uzlazno po indeksu j i tek tada
    /// idu u <c>TryIntersect</c>. Rešetka samo izbacuje parove čiji se okviri ne dodiruju — egzaktan preskok, ne aproksimacija.
    /// </summary>
    private static void PresjeciMreza(
        List<LineSeg> a, List<LineSeg> b, double[] bMinX, double[] bMaxX, double[] bMinY, double[] bMaxY, List<Point2> rezultat)
    {
        var minX = double.PositiveInfinity;
        var maxX = double.NegativeInfinity;
        var minY = double.PositiveInfinity;
        var maxY = double.NegativeInfinity;
        for (var j = 0; j < b.Count; j++)
        {
            minX = Math.Min(minX, bMinX[j]);
            maxX = Math.Max(maxX, bMaxX[j]);
            minY = Math.Min(minY, bMinY[j]);
            maxY = Math.Max(maxY, bMaxY[j]);
        }

        var n = Math.Clamp((int)Math.Sqrt(b.Count), 2, 128);
        var sirinaX = Math.Max((maxX - minX) / n, 1e-9);
        var sirinaY = Math.Max((maxY - minY) / n, 1e-9);

        int Ix(double x) => Math.Clamp((int)((x - minX) / sirinaX), 0, n - 1);
        int Iy(double y) => Math.Clamp((int)((y - minY) / sirinaY), 0, n - 1);

        // CSR: brojanje, pa punjenje (bez lista po ćeliji).
        var pocetak = new int[(n * n) + 1];
        for (var j = 0; j < b.Count; j++)
        {
            for (var iy = Iy(bMinY[j]); iy <= Iy(bMaxY[j]); iy++)
            {
                for (var ix = Ix(bMinX[j]); ix <= Ix(bMaxX[j]); ix++)
                {
                    pocetak[(iy * n) + ix + 1]++;
                }
            }
        }

        for (var c = 0; c < n * n; c++)
        {
            pocetak[c + 1] += pocetak[c];
        }

        var sadrzaj = new int[pocetak[n * n]];
        var popunjeno = new int[n * n];
        for (var j = 0; j < b.Count; j++)
        {
            for (var iy = Iy(bMinY[j]); iy <= Iy(bMaxY[j]); iy++)
            {
                for (var ix = Ix(bMinX[j]); ix <= Ix(bMaxX[j]); ix++)
                {
                    var c = (iy * n) + ix;
                    sadrzaj[pocetak[c] + popunjeno[c]++] = j;
                }
            }
        }

        var oznaka = new int[b.Count];
        var kandidati = new int[b.Count];
        var trenutna = 0;
        foreach (var sa in a)
        {
            var aMinX = Math.Min(sa.StartPoint.X, sa.EndPoint.X);
            var aMaxX = Math.Max(sa.StartPoint.X, sa.EndPoint.X);
            var aMinY = Math.Min(sa.StartPoint.Y, sa.EndPoint.Y);
            var aMaxY = Math.Max(sa.StartPoint.Y, sa.EndPoint.Y);
            if (aMaxX < minX || aMinX > maxX || aMaxY < minY || aMinY > maxY)
            {
                continue;   // izvan svih okvira od b
            }

            trenutna++;
            var broj = 0;
            for (var iy = Iy(aMinY); iy <= Iy(aMaxY); iy++)
            {
                for (var ix = Ix(aMinX); ix <= Ix(aMaxX); ix++)
                {
                    var c = (iy * n) + ix;
                    for (var k = pocetak[c]; k < pocetak[c + 1]; k++)
                    {
                        var j = sadrzaj[k];
                        if (oznaka[j] == trenutna)
                        {
                            continue;
                        }

                        oznaka[j] = trenutna;
                        if (aMaxX < bMinX[j] || aMinX > bMaxX[j] || aMaxY < bMinY[j] || aMinY > bMaxY[j])
                        {
                            continue;
                        }

                        kandidati[broj++] = j;
                    }
                }
            }

            Array.Sort(kandidati, 0, broj);
            for (var k = 0; k < broj; k++)
            {
                if (LineLineIntersection.TryIntersect(sa, b[kandidati[k]], out var tocka))
                {
                    rezultat.Add(tocka);
                }
            }
        }
    }

    /// <summary>Izvorna naivna verzija — ostaje SAMO kao referenca za test jednakosti.</summary>
    internal static List<Point2> PresjeciReferentno(List<LineSeg> a, List<LineSeg> b)
    {
        var rezultat = new List<Point2>();
        foreach (var sa in a)
        {
            foreach (var sb in b)
            {
                if (LineLineIntersection.TryIntersect(sa, sb, out var tocka))
                {
                    rezultat.Add(tocka);
                }
            }
        }

        return rezultat;
    }

    /// <summary>Bridovi zatvorenog prstena; nul-duljinski se preskaču (<see cref="LineSeg"/> ih odbija).</summary>
    private static List<LineSeg> Bridovi(List<Point2> prsten)
    {
        var bridovi = new List<LineSeg>(prsten.Count);
        for (var i = 0; i < prsten.Count; i++)
        {
            var a = prsten[i];
            var b = prsten[(i + 1) % prsten.Count];
            if (a.DistanceTo(b) >= Tolerance.Geometric)
            {
                bridovi.Add(new LineSeg(a, b));
            }
        }

        return bridovi;
    }

    /// <summary>Deduplikacija na rešetki, pa (Y, X) uzlazno — poredak koji daje bottom-left izbor.</summary>
    internal static List<Point2> Dedup(List<Point2> tocke)
    {
        // Brzi put: (Y, X) ključ rešetke pakira se u JEDAN neoznačeni 64-bitni ključ (Y u višim, X u nižim 32 bita, oba s pomakom
        // 2^31), pa je uzlazni poredak ključa točno (Y, X) uzlazno. Prvi nailazak zadržava svoju točku; ključevi su nakon dedupa
        // jedinstveni, pa je poredak jednoznačan — isti skup i isti redoslijed kao OpciPut/DedupReferentno, ali sortiranje ide po
        // primitivnom ključu (bez delegata usporedbe nad 32-bajtnim n-torkama). Izvan raspona ±2^31 ćelija (ili NaN) → OpciPut.
        const long Granica = 1L << 31;
        var vidjenoKljuc = new HashSet<ulong>(tocke.Count);
        var kljuceviPaket = new ulong[tocke.Count];
        var tockePaket = new Point2[tocke.Count];
        var broj = 0;
        foreach (var p in tocke)
        {
            var yy = Kvant(p.Y);
            var xx = Kvant(p.X);
            if (yy <= -Granica || yy >= Granica || xx <= -Granica || xx >= Granica)
            {
                return DedupOpciPut(tocke);
            }

            var kljuc = ((ulong)(yy + Granica) << 32) | (ulong)(xx + Granica);
            if (vidjenoKljuc.Add(kljuc))
            {
                kljuceviPaket[broj] = kljuc;
                tockePaket[broj] = p;
                broj++;
            }
        }

        Array.Sort(kljuceviPaket, tockePaket, 0, broj);
        var sortirano = new List<Point2>(broj);
        for (var i = 0; i < broj; i++)
        {
            sortirano.Add(tockePaket[i]);
        }

        return sortirano;
    }

    /// <summary>Opći put (ključevi izvan 32-bitnog raspona): ista logika kao brzi put, s n-torkom (Y, X, točka) i usporedbom.</summary>
    private static List<Point2> DedupOpciPut(List<Point2> tocke)
    {
        var vidjeno = new HashSet<(long Y, long X)>(tocke.Count);
        var kljucevi = new List<(long Y, long X, Point2 P)>(tocke.Count);
        foreach (var p in tocke)
        {
            var y = Kvant(p.Y);
            var x = Kvant(p.X);
            if (vidjeno.Add((y, x)))
            {
                kljucevi.Add((y, x, p));
            }
        }

        var polje = kljucevi.ToArray();
        Array.Sort(polje, static (a, b) =>
        {
            var y = a.Y.CompareTo(b.Y);
            return y != 0 ? y : a.X.CompareTo(b.X);
        });

        var rezultat = new List<Point2>(polje.Length);
        foreach (var k in polje)
        {
            rezultat.Add(k.P);
        }

        return rezultat;
    }

    /// <summary>Izvorna verzija — ostaje SAMO kao referenca za test jednakosti.</summary>
    internal static List<Point2> DedupReferentno(List<Point2> tocke)
    {
        var vidjeno = new HashSet<(long X, long Y)>();
        var rezultat = new List<Point2>(tocke.Count);
        foreach (var p in tocke)
        {
            if (vidjeno.Add((Kvant(p.X), Kvant(p.Y))))
            {
                rezultat.Add(p);
            }
        }

        rezultat.Sort((p, q) =>
        {
            var y = Kvant(p.Y).CompareTo(Kvant(q.Y));
            return y != 0 ? y : Kvant(p.X).CompareTo(Kvant(q.X));
        });

        return rezultat;
    }

    /// <summary>Najmanji omjer dulje i kraće stranice okvira da se komad smatra IZDUŽENIM (3:1, odluka Ivana — ne manje).</summary>
    // Pokus s 1,5:1 (27.11.) pogoršao je hollywood-2 (816 → 859 mm); 3:1 zajedno s isključenim pravokutnim blokom daje 791 mm.
    internal const double ElongatedRatio = 3.0;

    /// <summary>
    /// Izduženi komadi (≥ 3:1) preferiraju nižu gornju stranicu, pa leže uz X umjesto da uspravni strše. ZADANO UKLJUČENO
    /// (mjereno na stvarnim poslovima 52kom i veliki: gabarit 53,9 % → 36,5 % odnosno 37,1 %, iskoristivost i broj limova isti);
    /// <c>INOSTVOR_NFP_FLAT=0</c> ručno vraća raniji (Y, X) izbor.
    /// </summary>
    internal static bool FlatPreference => FlatPreferenceOverride ?? FlatFromEnvironment;

    private static readonly bool FlatFromEnvironment = ParseFlat(Environment.GetEnvironmentVariable("INOSTVOR_NFP_FLAT"));

    /// <summary>Vrijednost <c>INOSTVOR_NFP_FLAT</c>: samo točno „0" isključuje; nepostavljeno (null) i sve ostalo = uključeno.</summary>
    internal static bool ParseFlat(string? value) => value != "0";

    /// <summary>SAMO ZA TESTOVE: <c>null</c> = prema <c>INOSTVOR_NFP_FLAT</c>. Globalno stanje — testovi ga mijenjaju samo u kolekciji bez paralelizma.</summary>
    internal static bool? FlatPreferenceOverride { get; set; }

    /// <summary>Izduženost komada: najveći omjer dulje/kraće stranice okvira kroz dopuštene kutove ≥ <see cref="ElongatedRatio"/>.</summary>
    internal static bool JeIzduzen(SheetArrangeInput input, Guid placementId)
    {
        var najveci = 0.0;
        foreach (var kut in input.AllowedRotationsDegrees)
        {
            var b = NestingPlacementOrder.Bounds(input, placementId, kut);
            var kraca = Math.Min(b.Width, b.Height);
            var duza = Math.Max(b.Width, b.Height);
            if (kraca > 1e-9)
            {
                najveci = Math.Max(najveci, duza / kraca);
            }
        }

        return najveci >= ElongatedRatio;
    }

    /// <summary>Kao <see cref="Manji"/>, ali primarni ključ je GORNJA stranica okvira (Y + visina); izjednačenje rješava (Y, X).</summary>
    internal static bool ManjiRavno(Point2 a, Aabb okvirA, Point2 b, Aabb okvirB)
    {
        var ga = Kvant(a.Y + okvirA.MaxY);
        var gb = Kvant(b.Y + okvirB.MaxY);
        return ga != gb ? ga < gb : Manji(DonjiLijevi(a, okvirA), DonjiLijevi(b, okvirB));
    }

    /// <summary>Donji lijevi kut okvira komada postavljenog translacijom <paramref name="t"/>.</summary>
    private static Point2 DonjiLijevi(Point2 t, Aabb sirovi) => new(t.X + sirovi.MinX, t.Y + sirovi.MinY);

    private static bool Manji(Point2 a, Point2 b)
    {
        var y = Kvant(a.Y).CompareTo(Kvant(b.Y));
        return y != 0 ? y < 0 : Kvant(a.X) < Kvant(b.X);
    }

    private static long Kvant(double value) => (long)Math.Round(value / Grid, MidpointRounding.AwayFromZero);

    private static Aabb OkvirBrida(LineSeg brid)
        => new(
            Math.Min(brid.StartPoint.X, brid.EndPoint.X),
            Math.Min(brid.StartPoint.Y, brid.EndPoint.Y),
            Math.Max(brid.StartPoint.X, brid.EndPoint.X),
            Math.Max(brid.StartPoint.Y, brid.EndPoint.Y));

    /// <summary>
    /// Presjek dvaju okvira. Ako se ne sijeku (moguće samo s isključenim predfiltrom), rezultat je okvir procjepa
    /// među njima — tada ionako nema presjeka bridova, pa je svaki podskup bridova jednako dobar.
    /// </summary>
    private static Aabb Preklapanje(Aabb a, Aabb b)
    {
        var minX = Math.Max(a.MinX, b.MinX);
        var minY = Math.Max(a.MinY, b.MinY);
        var maxX = Math.Min(a.MaxX, b.MaxX);
        var maxY = Math.Min(a.MaxY, b.MaxY);
        return new Aabb(Math.Min(minX, maxX), Math.Min(minY, maxY), Math.Max(minX, maxX), Math.Max(minY, maxY));
    }

    private static Aabb Pomakni(Aabb okvir, Point2 t)
        => new(okvir.MinX + t.X, okvir.MinY + t.Y, okvir.MaxX + t.X, okvir.MaxY + t.Y);

    /// <summary>NFP postavljenog komada, pomaknut za njegov položaj: <c>NFP(A na p, B) = NFP(A, B) + p</c>.</summary>
    private sealed class Nfp
    {
        private Nfp(List<Point2> tocke)
        {
            Tocke = tocke;
            Okvir = Aabb.FromPoints(tocke);
            Bridovi = NfpSheetArrangeStrategy.Bridovi(tocke);
        }

        public List<Point2> Tocke { get; }

        public Aabb Okvir { get; }

        public List<LineSeg> Bridovi { get; }

        public static Nfp Pomaknut(NfpRegion region, Point2 p)
            => new([.. region.Outline.Select(v => new Point2(v.X + p.X, v.Y + p.Y))]);

        // ---- N5.7 P3: indeks bridova po Y (lijeno, prvi PIP) ---------------------------------------------------
        //
        // Rub k = brid između vrhova k − 1 i k, u orijentaciji kojom ga obilazi MathUtil.PointInPolygon (a = vrh k,
        // b = vrh k − 1), pa je test križanja isti izraz. Za predikat nosi isti LineSeg kao Bridovi (isti vrhovi, isti
        // smjer, isti uvjet nul-duljine). Rub ide u svaku traku koju njegov y-raspon dira, pa traka točke sadrži
        // sve rubove čiji y-raspon sadrži t.Y — nadskup onih koji mogu promijeniti odluku.

        /// <summary>Rezerva upita u ±ε — upit ostaje nadskup i uz zaokruživanje. NIJE geometrijska tolerancija.</summary>
        private const double Rezerva = 1e-6;

        private Rub[]? _rubovi;

        private List<int>[]? _trake;

        private double _trakaMinY;

        private double _trakaVisina;

        /// <summary>Isto što <c>MathUtil.PointInPolygon(Tocke, t)</c>, uz obilazak samo trake točke.</summary>
        public bool PipTrake(Point2 t)
        {
            var trake = Trake();
            var rubovi = _rubovi!;
            var unutra = false;
            foreach (var k in trake[Traka(t.Y, trake.Length)])
            {
                var a = rubovi[k].A;
                var b = rubovi[k].B;
                if (a.Y > t.Y != b.Y > t.Y && t.X < ((b.X - a.X) * (t.Y - a.Y) / (b.Y - a.Y)) + a.X)
                {
                    unutra = !unutra;
                }
            }

            return unutra;
        }

        /// <summary>Isto što <c>BridUnutarEpsilon(Bridovi, t)</c>, uz obilazak samo traka u ±ε.</summary>
        public bool BlizuTrake(Point2 t)
        {
            var trake = Trake();
            var rubovi = _rubovi!;
            var od = Traka(t.Y - Epsilon - Rezerva, trake.Length);
            var @do = Traka(t.Y + Epsilon + Rezerva, trake.Length);
            for (var i = od; i <= @do; i++)
            {
                foreach (var k in trake[i])
                {
                    if (rubovi[k].Brid is { } brid && BridBlizu(brid, t))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>⌊n/4⌋ (najmanje 1) jednakih traka preko okvira NFP-a (n = broj vrhova).</summary>
        private List<int>[] Trake()
        {
            if (_trake is not null)
            {
                return _trake;
            }

            var n = Tocke.Count;
            var rubovi = new Rub[n];
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                var a = Tocke[i];
                var b = Tocke[j];
                LineSeg? brid = b.DistanceTo(a) >= Tolerance.Geometric ? new LineSeg(b, a) : null;
                rubovi[i] = new Rub(a, b, brid, Math.Min(a.Y, b.Y), Math.Max(a.Y, b.Y));
            }

            var broj = Math.Max(1, n / 4);
            var visina = Okvir.Height / broj;
            if (!(visina > 0.0))
            {
                broj = 1;
                visina = 1.0;
            }

            _trakaMinY = Okvir.MinY;
            _trakaVisina = visina;
            var trake = new List<int>[broj];
            for (var i = 0; i < broj; i++)
            {
                trake[i] = [];
            }

            for (var k = 0; k < n; k++)
            {
                var od = Traka(rubovi[k].MinY, broj);
                var @do = Traka(rubovi[k].MaxY, broj);
                for (var i = od; i <= @do; i++)
                {
                    trake[i].Add(k);
                }
            }

            _rubovi = rubovi;
            _trake = trake;
            return trake;
        }

        private int Traka(double y, int broj)
            => Math.Clamp((int)Math.Floor((y - _trakaMinY) / _trakaVisina), 0, broj - 1);

        private readonly record struct Rub(Point2 A, Point2 B, LineSeg? Brid, double MinY, double MaxY);
    }
}
