using System.Diagnostics;
using System.Globalization;
using System.Text;
using Inostvor.Cam.Nesting;
using Inostvor.Cam.Offset;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Geometry.Contours;
using Inostvor.Geometry.Rules;
using Inostvor.Geometry.Shapes;
using Inostvor.Geometry.Validation;
using Inostvor.Import.NetDxf;
using Inostvor.Kernel;
using Inostvor.Kernel.Intersections;
using Inostvor.Kernel.Primitives;
using Inostvor.Kernel.Spatial;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// N5.7 — INVENTAR PRETRAGE (<c>NfpSheetArrangeStrategy.Arrange</c>). Produkcija se NE mijenja.
///
/// <para><b>M1 — sonda</b>: 1:1 testni prijepis produkcijskog <c>Arrange</c> (FFD ključ, IFP, kandidati 2a/2b/2c,
/// dedup na rešetki 1e-4, (Y, X) sort, valjanost s ε 0,02, predfiltar s marginom 1e-3, clamp, izbor kuta) s
/// brojačima i štopericom po fazi. <b>Gate</b>: sonda mora dati IDENTIČAN raspored kao produkcija — isti kut i
/// isti položaj na rešetki 1e-4 za SVAKI <c>Placement.Id</c>, i isti ishod. Jedan komad odstupa → brojke se
/// ne interpretiraju (test pada nakon upisa izvještaja).</para>
///
/// <para><b>M2 — mjere</b> po komadu i ukupno; <b>M3</b> — predfiltar ON/OFF samo u sondi (sub + fi55, K).</para>
///
/// <para>Sonda je privremeni mjerni alat, NE kandidat za produkciju. <see cref="ProfilerCilj"/> je zaseban cilj za
/// vanjski CPU-sampling profiler nad PRODUKCIJSKIM <c>Arrange</c> (neovisna kontrola vremena).</para>
/// </summary>
public sealed class NfpSearchProbeTests
{
    private const double Razmak = 5.0;
    private const double Margina = 10.0;

    // ---- Konstante produkcije (prepisane; gate dokazuje da su iste) ------------------------------------------
    private const double Epsilon = 0.02;
    private const double PrefilterMargin = 1e-3;
    private const double Grid = 1e-4;
    private const double Eps = 1e-9;

    private static readonly double[] Kutovi = [0.0, 90.0];

    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void IzmjeriPretragu()
    {
        var dir = ArtifactDir();
        var izvjestaj = Path.Combine(dir, "N5-7-PRETRAGA-INVENTAR.md");
        var sb = new StringBuilder();
        var rast = new StringBuilder();
        void Flush() => File.WriteAllText(izvjestaj, sb.ToString() + rast);

        Zaglavlje(sb);
        Flush();

        var gatePao = new List<string>();
        var csv = new StringBuilder();
        csv.AppendLine("skup;nacin;k;komad;nfp;parova;parovaAabb;testovaBridova2c;tocaka2c;tocaka2a;testovaBridova2b;tocaka2b;sirovih;nakonDedupa;provjerenih;provjerenih2c;pip;udaljenosti;msNfp;ms2a;ms2b;ms2c;msDedup;msValjanost;msUkupno");

        foreach (var (naziv, dijelovi, ploha, off) in Skupovi())
        {
            var (ulaz, skup) = Pripremi(dijelovi, ploha);

            // Produkcija (bez instrumentacije).
            var sw = Stopwatch.StartNew();
            var produkcija = new NfpSheetArrangeStrategy().Arrange(ulaz, skup);
            var msProdukcija = sw.Elapsed.TotalMilliseconds;

            var nacini = off ? new[] { true, false } : new[] { true };
            foreach (var prefilter in nacini)
            {
                var sonda = new Sonda(prefilter);
                sw.Restart();
                var ishod = sonda.Arrange(ulaz, skup);
                var msSonda = sw.Elapsed.TotalMilliseconds;

                var gate = Gate(ulaz, produkcija, ishod);
                if (gate is not null)
                {
                    gatePao.Add(FormattableString.Invariant($"{naziv} / {(prefilter ? "ON" : "OFF")}: {gate}"));
                }

                SazetakRed(sb, naziv, prefilter, produkcija, msProdukcija, msSonda, gate, sonda.Komadi);
                foreach (var k in sonda.Komadi)
                {
                    csv.AppendLine(CsvRed(naziv, prefilter, k));
                }

                if (prefilter && naziv.StartsWith('K'))
                {
                    RastTablica(rast, naziv, sonda.Komadi);
                }

                Flush();
                File.WriteAllText(Path.Combine(dir, "N5-7-PRETRAGA-PO-KOMADU.csv"), csv.ToString());
            }
        }

        sb.AppendLine();
        sb.AppendLine(gatePao.Count == 0
            ? "**Gate M1: PROŠAO** — sonda daje identičan raspored kao produkcija (kut i položaj na 1e-4 za svaki `Placement.Id`, isti ishod), u svim skupovima i načinima. Brojke M2/M3 se smiju interpretirati."
            : FormattableString.Invariant($"**Gate M1: PAO** — {string.Join("; ", gatePao)}. Brojke se NE interpretiraju."));
        sb.AppendLine();
        Flush();

        gatePao.ShouldBeEmpty("gate M1: sonda mora dati identičan raspored kao produkcija");
    }

    /// <summary>
    /// N5.7 P2b — predikat „postoji brid unutar ε" umjesto točne minimalne udaljenosti, SAMO U SONDI. Obje varijante
    /// sonde odgovaraju trenutnoj produkciji (predfiltar ON, filtar bridova ON). Gate 1: identičan raspored prema
    /// produkciji. Gate 2: za svaki (komad, kut) isti pobjednik i isti redni broj pobjednika.
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void P2b_PredikatEpsilonVrijeme()
    {
        var dir = ArtifactDir();
        var izvjestaj = Path.Combine(dir, "N5-7-P2B-PREDIKAT-EPSILON.md");
        var sb = new StringBuilder();
        sb.AppendLine("# N5.7 P2b — faza 4: predikat *postoji brid unutar ε* (samo sonda)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} — `NfpSearchProbeTests.P2b_PredikatEpsilonVrijeme` (trait `Mjerenje`). **Produkcija nije mijenjana.** Obje varijante sonde = trenutna produkcija (predfiltar ON, filtar bridova ON)."));
        sb.AppendLine();
        sb.AppendLine("- **prije**: `UdaljenostDoPrstena > ε` — točan minimum preko SVIH bridova (produkcija danas);");
        sb.AppendLine("- **poslije (P2b)**: *postoji brid unutar ε* — brid čiji okvir proširen za ε ne sadrži točku preskače se bez `DistanceTo`; prvi brid unutar ε završava provjeru. Ista odluka: min ≤ ε ⇔ postoji brid ≤ ε, a takav brid uvijek prođe prošireni okvir;");
        sb.AppendLine("- **gate 1**: identičan raspored prema produkciji; **gate 2**: za svaki (komad, kut) isti pobjednik faze 4 i isti redni broj pobjednika (dakle iste odluke o svim kandidatima prije njega);");
        sb.AppendLine("- produkcija zagrijana (jedan prolaz prije mjerenja); obje varijante sonde zagrijane na sub + fi55; jedno pokretanje.");
        sb.AppendLine();
        sb.AppendLine("| skup | gate 1 | gate 2 | produkcija zagrijana [ms] | `Arrange` sonda prije → poslije [ms] | **faza 4 prije → poslije [ms]** | `DistanceTo` prije → poslije | bridova preskočeno samo okvirom (poslije) | ubrzanje faze 4 | ubrzanje `Arrange` (sonda) |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|");
        File.WriteAllText(izvjestaj, sb.ToString());

        var skupovi = Skupovi().Select(x => (x.Naziv, Ulaz: Pripremi(x.Dijelovi, x.Ploha))).ToList();

        _ = new Sonda(prefilter: true, filterA: true).Arrange(skupovi[0].Ulaz.Ulaz, skupovi[0].Ulaz.Skup);
        _ = new Sonda(prefilter: true, filterA: true, predikatP2b: true).Arrange(skupovi[0].Ulaz.Ulaz, skupovi[0].Ulaz.Skup);

        var pali = new List<string>();
        foreach (var (naziv, (ulaz, skup)) in skupovi)
        {
            _ = new NfpSheetArrangeStrategy().Arrange(ulaz, skup);
            var sw = Stopwatch.StartNew();
            var produkcija = new NfpSheetArrangeStrategy().Arrange(ulaz, skup);
            var msProdukcija = sw.Elapsed.TotalMilliseconds;

            var prije = new Sonda(prefilter: true, filterA: true) { Pobjednici = new() };
            sw.Restart();
            var ishodPrije = prije.Arrange(ulaz, skup);
            var msPrije = sw.Elapsed.TotalMilliseconds;

            var poslije = new Sonda(prefilter: true, filterA: true, predikatP2b: true) { Pobjednici = new() };
            sw.Restart();
            var ishodPoslije = poslije.Arrange(ulaz, skup);
            var msPoslije = sw.Elapsed.TotalMilliseconds;

            var gate1 = Gate(ulaz, produkcija, ishodPoslije) ?? Gate(ulaz, produkcija, ishodPrije);
            var gate2 = UsporediPobjednike(prije.Pobjednici!, poslije.Pobjednici!);
            if (gate1 is not null)
            {
                pali.Add(FormattableString.Invariant($"{naziv} gate 1: {gate1}"));
            }

            if (gate2 is not null)
            {
                pali.Add(FormattableString.Invariant($"{naziv} gate 2: {gate2}"));
            }

            var kp = prije.Komadi;
            var kn = poslije.Komadi;
            var f4p = kp.Sum(x => x.MsValjanost);
            var f4n = kn.Sum(x => x.MsValjanost);
            sb.AppendLine(FormattableString.Invariant(
                $"| {naziv} | {(gate1 is null ? "✓" : "✗")} | {(gate2 is null ? "✓" : "✗")} | {msProdukcija:0} | {msPrije:0} → **{msPoslije:0}** | {f4p:0} → **{f4n:0}** | {kp.Sum(x => x.DistanceToPoziva):N0} → {kn.Sum(x => x.DistanceToPoziva):N0} | {kn.Sum(x => x.BridovaPreskocenoOkvirom):N0} | {Omjer(f4p, f4n)} | {Omjer(msPrije, msPoslije)} |"));
            File.WriteAllText(izvjestaj, sb.ToString());
        }

        sb.AppendLine();
        sb.AppendLine(pali.Count == 0
            ? "**Gate 1 i gate 2: PROŠLI** u svim skupovima — predikat daje iste odluke; vremena se smiju tumačiti."
            : FormattableString.Invariant($"**Gate PAO** — {string.Join("; ", pali)}. Vremena se NE tumače."));
        sb.AppendLine();
        sb.AppendLine("> Sonda je mjerni alat. Produkcijska promjena tek nakon zasebnog mini-GO-a s regresijskim testom.");
        File.WriteAllText(izvjestaj, sb.ToString());

        pali.ShouldBeEmpty("gate P2b");
    }

    // ---- P3: prostorni indeks — inventar + mjerna proba (SAMO sonda) ------------------------------------------

    private static readonly IndeksVarijanta[] IndeksVarijante = [IndeksVarijanta.Stablo, IndeksVarijanta.Traka];

    private static readonly (string Oznaka, IndeksVarijanta Indeks, bool Podfaze)[] P3Postave =
    [
        ("danas", IndeksVarijanta.Nema, false),
        ("danas + podfaze", IndeksVarijanta.Nema, true),
        ("stablo (AabbTree po NFP-u)", IndeksVarijanta.Stablo, true),
        ("trake po Y (po NFP-u)", IndeksVarijanta.Traka, true),
    ];

    /// <summary>
    /// N5.7 P3 — je li preostalo vrijeme faze 4 na K koncentrirano u prostornim upitima. Sonda = trenutna produkcija
    /// (predfiltar, filtar bridova, predikat ε). Hipotetski indeksi bridova po NFP-u (Kernel <c>AabbTree</c> i
    /// jednostavne trake po Y) postoje SAMO u sondi; odluka po rubu je ista kao danas, upit vraća nadskup.
    /// Gate: raspored identičan produkciji, isti pobjednik i redni broj kao sonda „danas", 0 neslaganja po upitu.
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void P3_ProstorniIndeks()
    {
        const int Ponavljanja = 9;
        var dir = ArtifactDir();
        var izvjestaj = Path.Combine(dir, "N5-7-P3-PROSTORNI-INDEKS.md");
        var sb = new StringBuilder();
        sb.AppendLine("# N5.7 P3 — faza 4 na K: prostorni indeks (inventar + mjerna proba, samo sonda)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} — `NfpSearchProbeTests.P3_ProstorniIndeks` (trait `Mjerenje`). **Produkcija nije mijenjana.** Sonda = trenutna produkcija (predfiltar ON, filtar bridova ON, predikat ε ON)."));
        sb.AppendLine();
        sb.AppendLine("Faza 4 po kandidatu (redom do prvog valjanog): IFP → za svaki NFP test okvira → `PointInPolygon` (svi vrhovi) → ako je unutra, predikat *brid unutar ε* (bridovi do odluke). Hipotetski indeksi su po NFP-u, nad njegovim bridovima, građeni lijeno (prvi PIP) i bez predmemorije među komadima:");
        sb.AppendLine();
        sb.AppendLine("- **stablo** — postojeći Kernel `AabbTree<T>` (`Build`, uravnoteženo); PIP = upit zrakom desno od točke, predikat = upit kvadratom ±ε;");
        sb.AppendLine("- **trake po Y** — ⌊n/4⌋ (najmanje 1) jednakih traka preko okvira NFP-a; PIP = traka točke, predikat = trake u ±ε;");
        sb.AppendLine("- **idealno** — broj rubova koje bi savršen upit vratio (neovisno o strukturi): za PIP rubovi čiji y-raspon sadrži t.Y i sežu desno od t; za predikat bridovi čiji okvir proširen za ε sadrži t.");
        sb.AppendLine();
        sb.AppendLine("Upit vraća nadskup (rezerva 1e-6), a nad vraćenim rubovima ide isti točan test kao danas — odluka je ista po konstrukciji; brojanje to provjerava po svakom upitu.");
        sb.AppendLine();
        File.WriteAllText(izvjestaj, sb.ToString());

        var skupovi = Skupovi().Select(x => (x.Naziv, Ulaz: Pripremi(x.Dijelovi, x.Ploha))).ToList();
        var pali = new List<string>();

        // 1. Gate na sva tri skupa (ujedno zagrijavanje svih varijanti).
        var produkcije = new List<SheetArrangeResult>();
        var reference = new List<Sonda>();
        foreach (var (naziv, (ulaz, skup)) in skupovi)
        {
            var produkcija = new NfpSheetArrangeStrategy().Arrange(ulaz, skup);
            produkcije.Add(produkcija);

            var danas = P3Sonda(IndeksVarijanta.Nema, false);
            P3Provjeri(pali, naziv + " / danas", ulaz, produkcija, danas.Arrange(ulaz, skup), null, danas);
            reference.Add(danas);

            foreach (var v in IndeksVarijante)
            {
                var sonda = P3Sonda(v, true);
                P3Provjeri(pali, FormattableString.Invariant($"{naziv} / {v}"), ulaz, produkcija, sonda.Arrange(ulaz, skup), danas, sonda);
            }
        }

        // 2. Brojanje na K (jedan prolaz; odluke grubom silom, indeksi samo uspoređeni).
        var (nazivK, (ulazK, skupK)) = skupovi[1];
        var produkcijaK = produkcije[1];
        var referencaK = reference[1];
        var brojac = new P3Brojac();
        var brojna = new Sonda(prefilter: true, filterA: true, predikatP2b: true) { Pobjednici = new(), Brojac = brojac };
        P3Provjeri(pali, nazivK + " / brojanje", ulazK, produkcijaK, brojna.Arrange(ulazK, skupK), referencaK, brojna);
        if (brojac.NeslaganjaPip != 0 || brojac.NeslaganjaPredikat != 0)
        {
            pali.Add(FormattableString.Invariant($"{nazivK}: neslaganja po upitu PIP {brojac.NeslaganjaPip}, predikat {brojac.NeslaganjaPredikat}"));
        }

        var kb = brojna.Komadi;
        sb.AppendLine(FormattableString.Invariant($"## 1. Brojanje — {nazivK} (jedan prolaz)"));
        sb.AppendLine();
        sb.AppendLine("| mjera | vrijednost |");
        sb.AppendLine("|---|---|");
        sb.AppendLine(FormattableString.Invariant($"| kandidata obiđenih u fazi 4 | {kb.Sum(x => x.Provjerenih):N0} |"));
        sb.AppendLine(FormattableString.Invariant($"| testova okvira NFP-a (kandidat u IFP-u × NFP) | {kb.Sum(x => x.NfpOkvirTestova):N0} |"));
        sb.AppendLine(FormattableString.Invariant($"| → prošlo okvir = poziva `PointInPolygon` | {kb.Sum(x => x.Pip):N0} |"));
        sb.AppendLine(FormattableString.Invariant($"| → unutra = poziva predikata ε | {kb.Sum(x => x.Udaljenosti):N0} |"));
        sb.AppendLine(FormattableString.Invariant($"| vrhova obiđenih u PIP (Σ) | {brojac.PipPrije.Sum(x => (long)x):N0} |"));
        sb.AppendLine(FormattableString.Invariant($"| bridova obiđenih u predikatu do odluke (Σ) | {brojac.PredPrije.Sum(x => (long)x):N0} |"));
        sb.AppendLine(FormattableString.Invariant($"| `DistanceTo` | {kb.Sum(x => x.DistanceToPoziva):N0} |"));
        sb.AppendLine(FormattableString.Invariant($"| neslaganja po upitu (stablo / trake prema gruboj sili): PIP / predikat | {brojac.NeslaganjaPip} / {brojac.NeslaganjaPredikat} |"));
        sb.AppendLine();
        sb.AppendLine("## 2. Kandidati (rubovi) po upitu — prije → poslije hipotetskog upita");
        sb.AppendLine();
        sb.AppendLine("*Prije* za PIP = svi vrhovi NFP-a; za predikat = bridova obiđeno do odluke (s ranim izlazom). *Poslije* = rubova koje vrati upit, prije točnog testa.");
        sb.AppendLine();
        sb.AppendLine("| upit | skup rubova | median | p95 | max | Σ |");
        sb.AppendLine("|---|---|---|---|---|---|");
        P3Raspodjela(sb, "PIP", "prije (svi vrhovi)", brojac.PipPrije);
        P3Raspodjela(sb, "PIP", "idealno (zraka)", brojac.PipIdealno);
        P3Raspodjela(sb, "PIP", "stablo", brojac.PipStablo);
        P3Raspodjela(sb, "PIP", "trake po Y", brojac.PipTraka);
        P3Raspodjela(sb, "predikat ε", "prije (do odluke)", brojac.PredPrije);
        P3Raspodjela(sb, "predikat ε", "idealno (±ε)", brojac.PredIdealno);
        P3Raspodjela(sb, "predikat ε", "stablo", brojac.PredStablo);
        P3Raspodjela(sb, "predikat ε", "trake po Y", brojac.PredTraka);
        sb.AppendLine();
        File.WriteAllText(izvjestaj, sb.ToString());

        // 3. Vrijeme na K: Ponavljanja krugova, postave isprepletene unutar kruga.
        var produkcijaMs = new List<double>();
        var mjere = P3Postave.ToDictionary(p => p.Oznaka, _ => new List<(double F4, double Arrange, double Pip, double Pred, double Grad, long Indeksirano)>(), StringComparer.Ordinal);
        for (var r = 0; r < Ponavljanja; r++)
        {
            var sw = Stopwatch.StartNew();
            _ = new NfpSheetArrangeStrategy().Arrange(ulazK, skupK);
            produkcijaMs.Add(sw.Elapsed.TotalMilliseconds);

            foreach (var (oznaka, indeks, podfaze) in P3Postave)
            {
                var sonda = P3Sonda(indeks, podfaze);
                sw.Restart();
                var ishod = sonda.Arrange(ulazK, skupK);
                var ms = sw.Elapsed.TotalMilliseconds;
                P3Provjeri(pali, FormattableString.Invariant($"{nazivK} / {oznaka} / krug {r + 1}"), ulazK, produkcijaK, ishod, referencaK, sonda);

                var k = sonda.Komadi;
                mjere[oznaka].Add((k.Sum(x => x.MsValjanost), ms, k.Sum(x => x.MsPip), k.Sum(x => x.MsPredikat), k.Sum(x => x.MsIndeksGradnja), k.Sum(x => x.NfpIndeksirano)));
            }
        }

        sb.AppendLine(FormattableString.Invariant($"## 3. Vrijeme — {nazivK}, {Ponavljanja} krugova (zagrijano, postave isprepletene u krugu)"));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant($"p95 po najbližem rangu; uz n = {Ponavljanja} jednak je maksimumu. *Podfaze* = štoperica oko PIP-a i predikata (trošak štoperice je razlika *danas + podfaze* − *danas*). *Ostalo* = faza 4 − PIP − predikat − gradnja (obilazak kandidata, IFP, testovi okvira NFP-a). Gradnja indeksa je UKLJUČENA u fazu 4."));
        sb.AppendLine();
        sb.AppendLine("| postava | faza 4 [ms] median / p95 / max | `Arrange` [ms] median / p95 / max | PIP [ms] median | predikat [ms] median | gradnja indeksa [ms] median | ostalo faze 4 [ms] median | NFP-ova indeksirano |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|");
        sb.AppendLine(FormattableString.Invariant($"| produkcija (neinstrumentirana) | — | {P3Mmm(produkcijaMs)} | — | — | — | — | — |"));
        foreach (var (oznaka, _, podfaze) in P3Postave)
        {
            var m = mjere[oznaka];
            var ostalo = m.Select(x => x.F4 - x.Pip - x.Pred - x.Grad).ToList();
            sb.AppendLine(FormattableString.Invariant(
                $"| {oznaka} | {P3Mmm([.. m.Select(x => x.F4)])} | {P3Mmm([.. m.Select(x => x.Arrange)])} | {(podfaze ? P3Med([.. m.Select(x => x.Pip)]) : "—")} | {(podfaze ? P3Med([.. m.Select(x => x.Pred)]) : "—")} | {P3Med([.. m.Select(x => x.Grad)])} | {(podfaze ? P3Med(ostalo) : "—")} | {m[0].Indeksirano:N0} |"));
        }

        sb.AppendLine();
        sb.AppendLine(pali.Count == 0
            ? "**Gate: PROŠAO** — raspored identičan produkciji u svim skupovima i krugovima, isti pobjednik i redni broj kao sonda *danas*, 0 neslaganja po upitu. Brojke se smiju tumačiti."
            : FormattableString.Invariant($"**Gate PAO** — {string.Join("; ", pali)}. Brojke se NE tumače."));
        sb.AppendLine();
        sb.AppendLine("> Mjerna proba. Postave *stablo* i *trake* postoje samo u sondi. Od N5.7 P3 produkcija koristi trake po Y (isti postupak kao postava *trake*), pa redak *produkcija* mjeri NOVU produkciju; *danas* je stari algoritam.");
        File.WriteAllText(izvjestaj, sb.ToString());

        pali.ShouldBeEmpty("gate P3");
    }

    /// <summary>
    /// N5.7 P3 u produkciji — prije → poslije na sva tri skupa, u ISTOM pokretanju. *Prije* = sonda *danas* (1:1 stari
    /// algoritam bez indeksa, bez štoperica podfaza; gate dokazuje istovjetnost), *poslije* = produkcija s indeksom
    /// bridova. Krugovi isprepleteni, zagrijano. Gate u svakom krugu: raspored produkcije identičan sondi.
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void P3b_ProdukcijaPrijePoslije()
    {
        const int Ponavljanja = 9;
        var dir = ArtifactDir();
        var izvjestaj = Path.Combine(dir, "N5-7-P3B-PRODUKCIJA.md");
        var sb = new StringBuilder();
        sb.AppendLine("# N5.7 P3b — indeks bridova po Y u produkciji: prije → poslije");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} — `NfpSearchProbeTests.P3b_ProdukcijaPrijePoslije` (trait `Mjerenje`). *Prije* = sonda *danas* (stari algoritam bez indeksa, 1:1 prijepis; jedini dodatak su brojači), *poslije* = produkcija `Arrange` s indeksom bridova. {Ponavljanja} isprepletenih krugova po skupu, zagrijano, jedno pokretanje. p95 po najbližem rangu (uz n = {Ponavljanja} = maksimum)."));
        sb.AppendLine();
        sb.AppendLine("| skup | gate | prije [ms] median / p95 / max | poslije [ms] median / p95 / max | omjer medijana |");
        sb.AppendLine("|---|---|---|---|---|");
        File.WriteAllText(izvjestaj, sb.ToString());

        var skupovi = Skupovi().Select(x => (x.Naziv, Ulaz: Pripremi(x.Dijelovi, x.Ploha))).ToList();
        var pali = new List<string>();

        foreach (var (naziv, (ulaz, skup)) in skupovi)
        {
            _ = new NfpSheetArrangeStrategy().Arrange(ulaz, skup);
            _ = P3Sonda(IndeksVarijanta.Nema, false).Arrange(ulaz, skup);

            var prije = new List<double>();
            var poslije = new List<double>();
            var gatePao = false;
            for (var r = 0; r < Ponavljanja; r++)
            {
                var sw = Stopwatch.StartNew();
                var ishod = P3Sonda(IndeksVarijanta.Nema, false).Arrange(ulaz, skup);
                prije.Add(sw.Elapsed.TotalMilliseconds);

                sw.Restart();
                var produkcija = new NfpSheetArrangeStrategy().Arrange(ulaz, skup);
                poslije.Add(sw.Elapsed.TotalMilliseconds);

                if (Gate(ulaz, produkcija, ishod) is { } g)
                {
                    gatePao = true;
                    pali.Add(FormattableString.Invariant($"{naziv} / krug {r + 1}: {g}"));
                }
            }

            sb.AppendLine(FormattableString.Invariant(
                $"| {naziv} | {(gatePao ? "✗" : "✓")} | {P3Mmm(prije)} | **{P3Mmm(poslije)}** | {Omjer(P3Pc(prije, 0.5), P3Pc(poslije, 0.5))} |"));
            File.WriteAllText(izvjestaj, sb.ToString());
        }

        sb.AppendLine();
        sb.AppendLine(pali.Count == 0
            ? "**Gate: PROŠAO** — u svakom krugu raspored produkcije s indeksom identičan je starom algoritmu (sonda), na sva tri skupa."
            : FormattableString.Invariant($"**Gate PAO** — {string.Join("; ", pali)}. Vremena se NE tumače."));
        File.WriteAllText(izvjestaj, sb.ToString());

        pali.ShouldBeEmpty("gate P3b");
    }

    // ---- P4b: koliko parova Arrange stvarno traži i koliko se izračun para da paralelizirati ----------------------

    /// <summary>
    /// N5.10 P4b — SAMO MJERENJE na velikom poslu (svih 52 DXF-a iz <c>TestData/ByVendor/DXF</c>, po jedan komad, lim
    /// 8000 × 4000, margina 10, razmak 5, kutovi [0°, 90°]). Produkcija se NE mijenja.
    ///
    /// <list type="number">
    ///   <item>produkcijska priprema (<c>PreparedNfpSetBuilder</c>, slijedno, svih v² parova) — zidno i CPU vrijeme;</item>
    ///   <item>produkcijski <c>Arrange</c>; sonda (1:1 produkcija, uklj. trake po Y) s <see cref="Sonda.Dohvat"/> koji
    ///     BILJEŽI svaki traženi par i vraća ga iz istog skupa — gate: raspored identičan produkciji;</item>
    ///   <item>ponovni izračun parova (<c>ClipperAdapter.MinkowskiDiffBlocks</c> + isti izbor vanjskog prstena kao
    ///     <c>NestingCollisionService</c>) slijedno i <c>Parallel.For</c> — gate: obris bit-identičan pripremljenom.</item>
    /// </list>
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void P4b_TrazeniParoviIParalelizam()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "P4B-PAROVI-I-PARALELIZAM.md");
        var sb = new StringBuilder();
        void Flush() => File.WriteAllText(izvjestaj, sb.ToString());

        var testniOptimiziran = !(typeof(NfpSearchProbeTests).Assembly.GetCustomAttributes(typeof(DebuggableAttribute), false)
            .OfType<DebuggableAttribute>().FirstOrDefault()?.IsJITOptimizerDisabled ?? false);
        var coreOptimiziran = !(typeof(NfpSheetArrangeStrategy).Assembly.GetCustomAttributes(typeof(DebuggableAttribute), false)
            .OfType<DebuggableAttribute>().FirstOrDefault()?.IsJITOptimizerDisabled ?? false);
        var camOptimiziran = !(typeof(NestingGeometryService).Assembly.GetCustomAttributes(typeof(DebuggableAttribute), false)
            .OfType<DebuggableAttribute>().FirstOrDefault()?.IsJITOptimizerDisabled ?? false);

        sb.AppendLine("# P4b — koliko NFP parova `Arrange` stvarno traži i koliko se izračun da paralelizirati");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} — `NfpSearchProbeTests.P4b_TrazeniParoviIParalelizam` (trait `Mjerenje`). **Produkcija nije mijenjana.** 52 DXF-a (`TestData/ByVendor/DXF`), po jedan komad, lim 8000 × 4000, margina {Margina:0}, razmak {Razmak:0}, kutovi [0°, 90°]. Jezgri: {Environment.ProcessorCount}."));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"**Način pokretanja:** debugger priključen: **{(Debugger.IsAttached ? "DA" : "ne")}**; JIT optimizacija — Core: **{(coreOptimiziran ? "da (Release)" : "NE (Debug)")}**, Cam: **{(camOptimiziran ? "da (Release)" : "NE (Debug)")}**, testovi: {(testniOptimiziran ? "da" : "ne")}."));
        sb.AppendLine();
        Flush();

        var proces = Process.GetCurrentProcess();
        double Cpu()
        {
            proces.Refresh();
            return proces.TotalProcessorTime.TotalMilliseconds;
        }

        // ---- 1. Produkcijska priprema (slijedno, svih v²) ---------------------------------------------------------
        var dijelovi = Directory.GetFiles(IntegrationChain.ByVendor("DXF"), "*.dxf", SearchOption.TopDirectoryOnly)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(p => Dxf("DXF/" + Path.GetFileName(p), 1))
            .ToList();

        var ploha = new Aabb(Margina, Margina, 8000.0 - Margina, 4000.0 - Margina);
        var konture = dijelovi.ToDictionary(d => d.Id, d => d.Konture);
        var lim = Guid.NewGuid();
        var placements = dijelovi.Select(d => new Placement { PartId = d.Id, SheetId = lim }).ToList();
        var okviri = new Dictionary<SheetArrangeOrientationKey, Aabb>();
        foreach (var p in placements)
        {
            foreach (var kut in Kutovi)
            {
                okviri[new SheetArrangeOrientationKey(p.Id, kut)] =
                    PlacementOrientation.Bounds(p with { Position = Point2.Origin, RotationDegrees = kut }, konture[p.PartId])!.Value;
            }
        }

        var ulaz = new SheetArrangeInput
        {
            UsableSheetBounds = ploha,
            SpacingBetweenPartsMm = Razmak,
            AllowedRotationsDegrees = Kutovi,
            Placements = placements,
            OrientedBounds = okviri,
        };

        var opcije = new NestingGeometryOptions
        {
            SpacingBetweenPartsMm = Razmak,
            TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
        };
        var geometrija = new NestingGeometryService(Resolver(), Pipeline());
        var producent = new PreparedNfpSetBuilder(geometrija, new NestingCollisionService());

        var cpu0 = Cpu();
        var sw = Stopwatch.StartNew();
        var razrjesenje = producent.ResolveVariants(
            new NfpPreparationInput
            {
                Parts = [.. dijelovi.Select(d => new NfpPartContours { PartId = d.Id, Contours = d.Konture })],
                RotationsDegrees = Kutovi,
                Options = opcije,
            },
            CancellationToken.None);
        razrjesenje.IsComplete.ShouldBeTrue();
        var msVarijante = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        var cpu1 = Cpu();
        var skup = producent.PreparePairs(razrjesenje, null, CancellationToken.None);
        var msParovi = sw.Elapsed.TotalMilliseconds;
        var cpuParovi = Cpu() - cpu1;
        var cpuPriprema = Cpu() - cpu0;

        var varijante = razrjesenje.Variants.ToList();
        var v = varijante.Count;
        var sviParovi = (long)v * v;

        sb.AppendLine("## 1. Produkcijska priprema (slijedno, svih v² parova)");
        sb.AppendLine();
        sb.AppendLine("| mjera | vrijednost |");
        sb.AppendLine("|---|---|");
        sb.AppendLine(FormattableString.Invariant($"| varijanti / parova | {v} / {sviParovi:N0} |"));
        sb.AppendLine(FormattableString.Invariant($"| varijante (`ResolveVariants`) [s] | {msVarijante / 1000.0:0.0} |"));
        sb.AppendLine(FormattableString.Invariant($"| **parovi (`PreparePairs`), zidno [min]** | **{msParovi / 60000.0:0.0}** |"));
        sb.AppendLine(FormattableString.Invariant($"| parovi, CPU [min] → jezgri u prosjeku | {cpuParovi / 60000.0:0.0} → {cpuParovi / msParovi:0.00} |"));
        sb.AppendLine(FormattableString.Invariant($"| cijela priprema, zidno [min] / CPU [min] | {(msVarijante + msParovi) / 60000.0:0.0} / {cpuPriprema / 60000.0:0.0} |"));
        sb.AppendLine();
        Flush();

        // ---- 2. Arrange: koje parove stvarno traži ------------------------------------------------------------------
        sw.Restart();
        var produkcija = new NfpSheetArrangeStrategy().Arrange(ulaz, skup);
        var msArrange = sw.Elapsed.TotalMilliseconds;

        var trazeno = new List<(NfpVariantKey Nepomicni, NfpVariantKey Pomicni)>();
        var sonda = new Sonda(prefilter: true, filterA: true, predikatP2b: true, indeks: IndeksVarijanta.Traka)
        {
            Dohvat = (nepomicni, pomicni) =>
            {
                trazeno.Add((nepomicni, pomicni));
                return skup.Get(nepomicni, pomicni);
            },
        };
        var ishod = sonda.Arrange(ulaz, skup);
        var gate = Gate(ulaz, produkcija, ishod);

        var razliciti = trazeno.Distinct().ToList();
        var naNepomicnom = razliciti.Select(x => x.Nepomicni).Distinct().Count();
        var naPomicnom = razliciti.Select(x => x.Pomicni).Distinct().Count();
        var analiticki = Kutovi.Length * (long)placements.Count * (placements.Count - 1) / 2;

        sb.AppendLine("## 2. Parovi koje `Arrange` stvarno traži");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Produkcijski `Arrange`: {produkcija.Outcome}, {produkcija.Placements.Count} komada, {msArrange / 1000.0:0.0} s. Sonda (1:1, trake po Y) s bilježenjem: gate {(gate is null ? "✓ raspored identičan produkciji" : "✗ " + gate)}."));
        sb.AppendLine();
        sb.AppendLine("| mjera | vrijednost |");
        sb.AppendLine("|---|---|");
        sb.AppendLine(FormattableString.Invariant($"| zahtjeva `Get` (s ponavljanjem) | {trazeno.Count:N0} |"));
        sb.AppendLine(FormattableString.Invariant($"| **različitih (nepomični, pomični) parova** | **{razliciti.Count:N0}** |"));
        sb.AppendLine(FormattableString.Invariant($"| udio od pripremljenih {sviParovi:N0} | **{100.0 * razliciti.Count / sviParovi:0.0} %** |"));
        sb.AppendLine(FormattableString.Invariant($"| analitička procjena 2 · N · (N − 1) / 2 (N = {placements.Count}) | {analiticki:N0} ({(razliciti.Count == analiticki ? "podudara se" : "NE podudara se")}) |"));
        sb.AppendLine(FormattableString.Invariant($"| različitih varijanti kao nepomični / pomični | {naNepomicnom} / {naPomicnom} (od {v}) |"));
        sb.AppendLine(FormattableString.Invariant($"| parova varijante same sa sobom među traženima | {razliciti.Count(x => x.Nepomicni == x.Pomicni)} |"));
        sb.AppendLine();
        Flush();

        // ---- 3. Ponovni izračun: slijedno i paralelno ----------------------------------------------------------------
        var poligoni = new Dictionary<NfpVariantKey, IReadOnlyList<Point2>>();
        foreach (var d in dijelovi)
        {
            foreach (var kut in Kutovi)
            {
                poligoni[new NfpVariantKey(d.Id, kut)] = geometrija.FromContours(d.Id, d.Konture, kut, opcije).Polygon!.Outline;
            }
        }

        List<Point2> Izracunaj((NfpVariantKey Nepomicni, NfpVariantKey Pomicni) par)
            => VanjskiPrsten(ClipperAdapter.MinkowskiDiffBlocks(poligoni[par.Pomicni], poligoni[par.Nepomicni]));

        var svi = new List<(NfpVariantKey, NfpVariantKey)>(v * v);
        foreach (var a in varijante)
        {
            foreach (var b in varijante)
            {
                svi.Add((a, b));
            }
        }

        (double Zidno, double Cpu, int Razlicitih) Slijedno(List<(NfpVariantKey, NfpVariantKey)> parovi)
        {
            var c0 = Cpu();
            var s0 = Stopwatch.StartNew();
            var razlicitih = 0;
            foreach (var par in parovi)
            {
                if (!Izracunaj(par).SequenceEqual(skup.Get(par.Item1, par.Item2).Outline))
                {
                    razlicitih++;
                }
            }

            return (s0.Elapsed.TotalMilliseconds, Cpu() - c0, razlicitih);
        }

        (double Zidno, double Cpu, int Razlicitih) Paralelno(List<(NfpVariantKey, NfpVariantKey)> parovi)
        {
            var rezultati = new List<Point2>[parovi.Count];
            var c0 = Cpu();
            var s0 = Stopwatch.StartNew();
            Parallel.For(0, parovi.Count, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, i =>
            {
                rezultati[i] = Izracunaj(parovi[i]);
            });
            var zidno = s0.Elapsed.TotalMilliseconds;
            var cpu = Cpu() - c0;
            var razlicitih = 0;
            for (var i = 0; i < parovi.Count; i++)
            {
                if (!rezultati[i].SequenceEqual(skup.Get(parovi[i].Item1, parovi[i].Item2).Outline))
                {
                    razlicitih++;
                }
            }

            return (zidno, cpu, razlicitih);
        }

        var trazeniParovi = razliciti.Select(x => (x.Nepomicni, x.Pomicni)).ToList();
        var tSlijedno = Slijedno(trazeniParovi);
        var tParalelno = Paralelno(trazeniParovi);
        var sviParalelno = Paralelno(svi);

        sb.AppendLine(FormattableString.Invariant($"## 3. Izračun parova: slijedno i paralelno (`Parallel.For`, {Environment.ProcessorCount} jezgri; samo sonda)"));
        sb.AppendLine();
        sb.AppendLine("Gate: obris svakog para bit-identičan obrisu iz produkcijskog skupa (`NfpRegion.Outline`, svaki vrh).");
        sb.AppendLine();
        sb.AppendLine("| skup parova | način | n | zidno [s] | CPU [s] | jezgri u prosjeku | ubrzanje prema slijednom | različitih obrisa |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|");
        sb.AppendLine(FormattableString.Invariant(
            $"| svi (produkcijski `PreparePairs`) | slijedno | {sviParovi:N0} | {msParovi / 1000.0:0.0} | {cpuParovi / 1000.0:0.0} | {cpuParovi / msParovi:0.00} | 1,0× | — (referenca) |"));
        sb.AppendLine(FormattableString.Invariant(
            $"| svi | **paralelno** | {svi.Count:N0} | **{sviParalelno.Zidno / 1000.0:0.0}** | {sviParalelno.Cpu / 1000.0:0.0} | {sviParalelno.Cpu / sviParalelno.Zidno:0.00} | **{msParovi / sviParalelno.Zidno:0.0}×** | {sviParalelno.Razlicitih} |"));
        sb.AppendLine(FormattableString.Invariant(
            $"| traženi | slijedno | {trazeniParovi.Count:N0} | {tSlijedno.Zidno / 1000.0:0.0} | {tSlijedno.Cpu / 1000.0:0.0} | {tSlijedno.Cpu / tSlijedno.Zidno:0.00} | 1,0× | {tSlijedno.Razlicitih} |"));
        sb.AppendLine(FormattableString.Invariant(
            $"| traženi | **paralelno** | {trazeniParovi.Count:N0} | **{tParalelno.Zidno / 1000.0:0.0}** | {tParalelno.Cpu / 1000.0:0.0} | {tParalelno.Cpu / tParalelno.Zidno:0.00} | **{tSlijedno.Zidno / tParalelno.Zidno:0.0}×** | {tParalelno.Razlicitih} |"));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Sažetak: danas {msParovi / 60000.0:0.0} min (svi, slijedno) → samo traženi parovi slijedno {tSlijedno.Zidno / 60000.0:0.0} min → traženi paralelno **{tParalelno.Zidno / 1000.0:0} s**. (Hipotetski redoslijed dobitaka; ništa od toga nije u produkciji.)"));
        sb.AppendLine();

        var pali = new List<string>();
        if (gate is not null)
        {
            pali.Add("Arrange: " + gate);
        }

        if (tSlijedno.Razlicitih + tParalelno.Razlicitih + sviParalelno.Razlicitih != 0)
        {
            pali.Add(FormattableString.Invariant($"obrisi različiti: slijedno {tSlijedno.Razlicitih}, paralelno {tParalelno.Razlicitih}, svi paralelno {sviParalelno.Razlicitih}"));
        }

        sb.AppendLine(pali.Count == 0
            ? "**Gate: PROŠAO** — sonda daje raspored identičan produkciji; svi ponovno izračunati obrisi bit-identični pripremljenima (slijedno i paralelno)."
            : FormattableString.Invariant($"**Gate PAO** — {string.Join("; ", pali)}. Brojke se NE tumače."));
        sb.AppendLine();
        sb.AppendLine("> Samo mjerenje. Lijeni NFP i paralelizam su zasebne odluke s GO-om; `NestingCollisionService` i produkcija nisu dirani.");
        Flush();

        pali.ShouldBeEmpty("gate P4b");
    }

    // ---- P4d (N5.10): izvor NFP-ova na zahtjev prema pripremljenom skupu, na stvarnim poslovima -------------

    /// <summary>
    /// N5.10 GATE na stvarnim poslovima (sub + fi55, K, D): ista pretraga nad PRIPREMLJENIM skupom (produkcija danas)
    /// i nad izvorom NA ZAHTJEV (`LazyNfpProvider`, još nije produkcijski put) → identičan ishod i identičan
    /// položaj, kut i okvir svakog komada; uz to broj stvarno izračunatih parova i vrijeme. Zasebni kolizijski
    /// servisi (bez dijeljenog keša).
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void P4d_NaZahtjevProtivPripremljenog()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "P4D-NA-ZAHTJEV.md");
        var sb = P4dZaglavlje("sub + fi55, K, D");
        var pali = new List<string>();
        foreach (var (naziv, dijelovi, ploha, _) in Skupovi())
        {
            P4dUsporedi(sb, pali, naziv, dijelovi, ploha);
            File.WriteAllText(izvjestaj, sb.ToString());
        }

        P4dPodnozje(sb, pali);
        File.WriteAllText(izvjestaj, sb.ToString());
        pali.ShouldBeEmpty("gate P4d");
    }

    /// <summary>Isto na velikom poslu (52 DXF-a, lim 8000 × 4000). Pripremljeni put traje ~18 min (svih v² parova).</summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void P4d_VelikiPosao()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "P4D-NA-ZAHTJEV-VELIKI.md");
        var sb = P4dZaglavlje("52 DXF-a (`TestData/ByVendor/DXF`), po jedan komad, lim 8000 × 4000");
        var pali = new List<string>();
        var dijelovi = Directory.GetFiles(IntegrationChain.ByVendor("DXF"), "*.dxf", SearchOption.TopDirectoryOnly)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(p => Dxf("DXF/" + Path.GetFileName(p), 1))
            .ToList();
        P4dUsporedi(sb, pali, "52 DXF-a", dijelovi, new Aabb(Margina, Margina, 8000.0 - Margina, 4000.0 - Margina));
        P4dPodnozje(sb, pali);
        File.WriteAllText(izvjestaj, sb.ToString());
        pali.ShouldBeEmpty("gate P4d (veliki posao)");
    }

    // ---- P4e (hladni preslagivanje): paralelni izvor prema slijednom, na stvarnim poslovima -------------------

    /// <summary>
    /// GATE hladnog preslagivanja: ista pretraga nad SLIJEDNIM izvorom na zahtjev i nad PARALELNIM (produkcija,
    /// <c>CreateProvider</c>) — isti ishod, položaj, kut i okvir svakog komada, isti broj izračunatih parova. Zasebni
    /// kolizijski servisi (oba hladna). Skupovi P4d (sub + fi55, K, D) i 52 DXF-a. Vrijeme se BILJEŽI, nije uvjet.
    /// Pokrenuti u Releaseu; za produkcijske uvjete s <c>$env:DOTNET_gcServer="1"</c>.
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void P4e_ParalelnoProtivSlijednog()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "P4E-PARALELNO.md");
        var sb = new StringBuilder();
        sb.AppendLine("# P4e — hladni preslagivanje: paralelni izvor NFP-ova prema slijednom");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}. Server GC: **{(System.Runtime.GCSettings.IsServerGC ? "DA" : "ne")}**, dretvi: {Environment.ProcessorCount}, debugger: {(Debugger.IsAttached ? "DA" : "ne")}. Razmak {Razmak:0}, margina {Margina:0}, kutovi [0°, 90°]."));
        sb.AppendLine();
        sb.AppendLine("| skup | ishod | gate | parova slijedno | parova paralelno | slijedno [s] | paralelno [s] | omjer |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|");
        var pali = new List<string>();

        foreach (var (naziv, dijelovi, ploha, _) in Skupovi())
        {
            P4eUsporedi(sb, pali, naziv, dijelovi, ploha);
            File.WriteAllText(izvjestaj, sb.ToString());
        }

        var veliki = Directory.GetFiles(IntegrationChain.ByVendor("DXF"), "*.dxf", SearchOption.TopDirectoryOnly)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(p => Dxf("DXF/" + Path.GetFileName(p), 1))
            .ToList();
        P4eUsporedi(sb, pali, "52 DXF-a", veliki, new Aabb(Margina, Margina, 8000.0 - Margina, 4000.0 - Margina));

        sb.AppendLine();
        sb.AppendLine(pali.Count == 0
            ? "**Gate: PROŠAO** — za svaki skup isti ishod, položaj, kut i okvir svakog komada, isti broj parova."
            : FormattableString.Invariant($"**Gate PAO** — {string.Join("; ", pali)}."));
        File.WriteAllText(izvjestaj, sb.ToString());
        pali.ShouldBeEmpty("gate P4e");
    }

    private static void P4eUsporedi(StringBuilder sb, List<string> pali, string naziv, List<Dio> dijelovi, Aabb ploha)
    {
        var konture = dijelovi.ToDictionary(d => d.Id, d => d.Konture);
        var lim = Guid.NewGuid();
        var placements = dijelovi
            .SelectMany(d => Enumerable.Repeat(d.Id, d.Komada))
            .Select(id => new Placement { PartId = id, SheetId = lim })
            .ToList();
        var okviri = new Dictionary<SheetArrangeOrientationKey, Aabb>();
        foreach (var p in placements)
        {
            foreach (var kut in Kutovi)
            {
                okviri[new SheetArrangeOrientationKey(p.Id, kut)] =
                    PlacementOrientation.Bounds(p with { Position = Point2.Origin, RotationDegrees = kut }, konture[p.PartId])!.Value;
            }
        }

        var ulaz = new SheetArrangeInput
        {
            UsableSheetBounds = ploha,
            SpacingBetweenPartsMm = Razmak,
            AllowedRotationsDegrees = Kutovi,
            Placements = placements,
            OrientedBounds = okviri,
        };
        var priprema = new NfpPreparationInput
        {
            Parts = [.. dijelovi.Select(d => new NfpPartContours { PartId = d.Id, Contours = d.Konture })],
            RotationsDegrees = Kutovi,
            Options = new NestingGeometryOptions
            {
                SpacingBetweenPartsMm = Razmak,
                TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
            },
        };

        var sw = Stopwatch.StartNew();
        var producentA = new PreparedNfpSetBuilder(new NestingGeometryService(Resolver(), Pipeline()), new NestingCollisionService());
        var slijedni = producentA.CreateLazyProvider(producentA.ResolveVariants(priprema, CancellationToken.None));
        var rs = new NfpSheetArrangeStrategy().Arrange(ulaz, slijedni, null, CancellationToken.None);
        var msS = sw.Elapsed.TotalMilliseconds;

        sw.Restart();
        var producentB = new PreparedNfpSetBuilder(new NestingGeometryService(Resolver(), Pipeline()), new NestingCollisionService());
        var paralelni = producentB.CreateLazyProvider(producentB.ResolveVariants(priprema, CancellationToken.None), paralelno: true);
        var rp = new NfpSheetArrangeStrategy().Arrange(ulaz, paralelni, null, CancellationToken.None);
        var msP = sw.Elapsed.TotalMilliseconds;

        string? razlika = null;
        if (rs.Outcome != rp.Outcome || rs.Placements.Count != rp.Placements.Count)
        {
            razlika = FormattableString.Invariant($"ishod {rs.Outcome}/{rs.Placements.Count} ≠ {rp.Outcome}/{rp.Placements.Count}");
        }
        else if (slijedni.DistinctPairs != paralelni.DistinctPairs)
        {
            razlika = FormattableString.Invariant($"parova {slijedni.DistinctPairs} ≠ {paralelni.DistinctPairs}");
        }
        else
        {
            for (var i = 0; i < rs.Placements.Count; i++)
            {
                var a = rs.Placements[i];
                var x = rp.Placements[i];
                if (x.Id != a.Id || x.Position != a.Position || !x.RotationDegrees.Equals(a.RotationDegrees) || x.BoundingBox != a.BoundingBox)
                {
                    razlika = FormattableString.Invariant($"komad {a.Id} različit");
                    break;
                }
            }
        }

        if (razlika is not null)
        {
            pali.Add(naziv + ": " + razlika);
        }

        sb.AppendLine(FormattableString.Invariant(
            $"| {naziv} | {rs.Outcome}, {rs.Placements.Count} | {(razlika is null ? "✓" : "✗ " + razlika)} | {slijedni.DistinctPairs:N0} | {paralelni.DistinctPairs:N0} | {msS / 1000.0:0.0} | {msP / 1000.0:0.0} | **{msS / msP:0.0}×** |"));
    }

    private static StringBuilder P4dZaglavlje(string skupovi)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# P4d (N5.10) — NFP na zahtjev prema pripremljenom skupu");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}. **Produkcijski put (VM) nije mijenjan**; uspoređuje se ista pretraga (`NfpSheetArrangeStrategy`) nad pripremljenim skupom i nad `LazyNfpProvider`. Skupovi: {skupovi}. Razmak {Razmak:0}, margina {Margina:0}, kutovi [0°, 90°]. Debugger: {(Debugger.IsAttached ? "DA" : "ne")}."));
        sb.AppendLine();
        sb.AppendLine("| skup | ishod | gate | parova pripremljeno (v²) | parova na zahtjev (izračunato) | udio | pripremljeno: priprema + pretraga [s] | na zahtjev: varijante + pretraga [s] | ubrzanje |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|");
        return sb;
    }

    private static void P4dPodnozje(StringBuilder sb, List<string> pali)
    {
        sb.AppendLine();
        sb.AppendLine(pali.Count == 0
            ? "**Gate: PROŠAO** — za svaki skup isti ishod i isti položaj, kut i okvir svakog komada (bitno jednako)."
            : FormattableString.Invariant($"**Gate PAO** — {string.Join("; ", pali)}."));
        sb.AppendLine();
        sb.AppendLine("> Mjerenje dizajna N5.10. Migracija VM-a i revizija N5.4 su zasebni koraci s GO-om.");
    }

    private static void P4dUsporedi(StringBuilder sb, List<string> pali, string naziv, List<Dio> dijelovi, Aabb ploha)
    {
        var konture = dijelovi.ToDictionary(d => d.Id, d => d.Konture);
        var lim = Guid.NewGuid();
        var placements = dijelovi
            .SelectMany(d => Enumerable.Repeat(d.Id, d.Komada))
            .Select(id => new Placement { PartId = id, SheetId = lim })
            .ToList();
        var okviri = new Dictionary<SheetArrangeOrientationKey, Aabb>();
        foreach (var p in placements)
        {
            foreach (var kut in Kutovi)
            {
                okviri[new SheetArrangeOrientationKey(p.Id, kut)] =
                    PlacementOrientation.Bounds(p with { Position = Point2.Origin, RotationDegrees = kut }, konture[p.PartId])!.Value;
            }
        }

        var ulaz = new SheetArrangeInput
        {
            UsableSheetBounds = ploha,
            SpacingBetweenPartsMm = Razmak,
            AllowedRotationsDegrees = Kutovi,
            Placements = placements,
            OrientedBounds = okviri,
        };
        var opcije = new NestingGeometryOptions
        {
            SpacingBetweenPartsMm = Razmak,
            TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
        };
        var priprema = new NfpPreparationInput
        {
            Parts = [.. dijelovi.Select(d => new NfpPartContours { PartId = d.Id, Contours = d.Konture })],
            RotationsDegrees = Kutovi,
            Options = opcije,
        };

        // Pripremljeno (produkcija danas).
        var sw = Stopwatch.StartNew();
        var producentA = new PreparedNfpSetBuilder(new NestingGeometryService(Resolver(), Pipeline()), new NestingCollisionService());
        var skup = producentA.PreparePairs(producentA.ResolveVariants(priprema, CancellationToken.None), null, CancellationToken.None);
        var pripremljeno = new NfpSheetArrangeStrategy().Arrange(ulaz, skup);
        var msA = sw.Elapsed.TotalMilliseconds;

        // Na zahtjev.
        sw.Restart();
        var servisB = new NestingCollisionService();
        var producentB = new PreparedNfpSetBuilder(new NestingGeometryService(Resolver(), Pipeline()), servisB);
        var izvor = producentB.CreateLazyProvider(producentB.ResolveVariants(priprema, CancellationToken.None));
        izvor.EnsureCompatible(opcije);
        var naZahtjev = new NfpSheetArrangeStrategy().Arrange(ulaz, izvor, null, CancellationToken.None);
        var msB = sw.Elapsed.TotalMilliseconds;

        string? razlika = null;
        if (pripremljeno.Outcome != naZahtjev.Outcome || pripremljeno.Placements.Count != naZahtjev.Placements.Count)
        {
            razlika = FormattableString.Invariant($"ishod {pripremljeno.Outcome}/{pripremljeno.Placements.Count} ≠ {naZahtjev.Outcome}/{naZahtjev.Placements.Count}");
        }
        else
        {
            var b = naZahtjev.Placements.ToDictionary(p => p.Id);
            foreach (var a in pripremljeno.Placements)
            {
                if (!b.TryGetValue(a.Id, out var x) || x.Position != a.Position || !x.RotationDegrees.Equals(a.RotationDegrees) || x.BoundingBox != a.BoundingBox)
                {
                    razlika = FormattableString.Invariant($"komad {a.Id} različit");
                    break;
                }
            }
        }

        if (razlika is not null)
        {
            pali.Add(naziv + ": " + razlika);
        }

        sb.AppendLine(FormattableString.Invariant(
            $"| {naziv} | {pripremljeno.Outcome}, {pripremljeno.Placements.Count} | {(razlika is null ? "✓" : "✗ " + razlika)} | {skup.NfpCount:N0} | {izvor.DistinctPairs:N0} ({servisB.CacheMisses:N0}) | {100.0 * izvor.DistinctPairs / skup.NfpCount:0.0} % | {msA / 1000.0:0.0} | {msB / 1000.0:0.0} | **{msA / msB:0.0}×** |"));
    }

    /// <summary>Isti izbor kao <c>NestingCollisionService.Outer</c>: prsten najveće apsolutne površine (prvi kod izjednačenja).</summary>
    private static List<Point2> VanjskiPrsten(List<List<Point2>> prsteni)
    {
        var najbolji = prsteni[0];
        var najvecaPovrsina = double.NegativeInfinity;
        foreach (var prsten in prsteni)
        {
            var zbroj = 0.0;
            for (var i = 0; i < prsten.Count; i++)
            {
                var p = prsten[i];
                var q = prsten[(i + 1) % prsten.Count];
                zbroj += (p.X * q.Y) - (q.X * p.Y);
            }

            var povrsina = Math.Abs(zbroj / 2.0);
            if (povrsina > najvecaPovrsina)
            {
                najvecaPovrsina = povrsina;
                najbolji = prsten;
            }
        }

        return najbolji;
    }

    private static Sonda P3Sonda(IndeksVarijanta indeks, bool podfaze)
        => new(prefilter: true, filterA: true, predikatP2b: true, indeks: indeks, mjeriPodfaze: podfaze) { Pobjednici = new() };

    private static void P3Provjeri(
        List<string> pali, string oznaka, SheetArrangeInput ulaz, SheetArrangeResult produkcija, SondaIshod ishod, Sonda? referenca, Sonda sonda)
    {
        if (Gate(ulaz, produkcija, ishod) is { } g1)
        {
            pali.Add(FormattableString.Invariant($"{oznaka} gate 1: {g1}"));
        }

        if (referenca is not null && UsporediPobjednike(referenca.Pobjednici!, sonda.Pobjednici!) is { } g2)
        {
            pali.Add(FormattableString.Invariant($"{oznaka} gate 2: {g2}"));
        }
    }

    private static void P3Raspodjela(StringBuilder sb, string upit, string skup, List<int> vrijednosti)
    {
        var d = vrijednosti.Select(x => (double)x).ToList();
        sb.AppendLine(FormattableString.Invariant(
            $"| {upit} | {skup} | {P3Pc(d, 0.5):N0} | {P3Pc(d, 0.95):N0} | {(d.Count == 0 ? 0 : d.Max()):N0} | {vrijednosti.Sum(x => (long)x):N0} |"));
    }

    /// <summary>Percentil po najbližem rangu.</summary>
    private static double P3Pc(List<double> vrijednosti, double p)
    {
        if (vrijednosti.Count == 0)
        {
            return 0.0;
        }

        var s = vrijednosti.Order().ToList();
        var rang = (int)Math.Ceiling(p * s.Count);
        return s[Math.Clamp(rang - 1, 0, s.Count - 1)];
    }

    private static string P3Med(List<double> v) => FormattableString.Invariant($"{P3Pc(v, 0.5):0}");

    private static string P3Mmm(List<double> v)
        => FormattableString.Invariant($"{P3Pc(v, 0.5):0} / {P3Pc(v, 0.95):0} / {(v.Count == 0 ? 0.0 : v.Max()):0}");

    private static string? UsporediPobjednike(
        Dictionary<(Guid Id, double Kut), (Point2? Pobjednik, long Redni)> a,
        Dictionary<(Guid Id, double Kut), (Point2? Pobjednik, long Redni)> b)
    {
        if (a.Count != b.Count)
        {
            return FormattableString.Invariant($"broj (komad, kut) {a.Count} ≠ {b.Count}");
        }

        foreach (var (kljuc, pa) in a)
        {
            if (!b.TryGetValue(kljuc, out var pb))
            {
                return FormattableString.Invariant($"{kljuc.Id}@{kljuc.Kut:0}: nedostaje");
            }

            if (pa.Pobjednik != pb.Pobjednik || pa.Redni != pb.Redni)
            {
                return FormattableString.Invariant($"{kljuc.Id}@{kljuc.Kut:0}: pobjednik/redni {pa.Pobjednik}/{pa.Redni} ≠ {pb.Pobjednik}/{pb.Redni}");
            }
        }

        return null;
    }

    /// <summary>
    /// N5.7 P2 — faza 4 (valjanost), SAMO BROJANJE. Sonda odgovara TRENUTNOJ produkciji (predfiltar ON, filtar
    /// bridova ON); gate prema produkciji. Vrijeme faze 4 mjeri se u zasebnom prolazu BEZ P2 brojača (kontrola), a
    /// brojevi u prolazu s brojačima. Ništa se ne optimizira.
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void P2_Faza4Brojanje()
    {
        var dir = ArtifactDir();
        var izvjestaj = Path.Combine(dir, "N5-7-P2-FAZA-4.md");
        var sb = new StringBuilder();
        sb.AppendLine("# N5.7 P2 — faza 4 (valjanost kandidata): samo brojanje");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} — `NfpSearchProbeTests.P2_Faza4Brojanje` (trait `Mjerenje`). **Produkcija nije mijenjana** (stanje nakon filtra bridova). Sonda = trenutna produkcija (predfiltar ON, filtar bridova ON), gate prema produkciji."));
        sb.AppendLine();
        sb.AppendLine("Faza 4 obilazi kandidate po (Y, X) do prvog valjanog. Za kandidata unutar IFP-a: za svaki NFP čiji okvir sadrži točku → `PointInPolygon`; ako je točka unutra → udaljenost do prstena (SVI bridovi); udaljenost > ε odbacuje kandidata, ≤ ε je dopušten kontakt.");
        sb.AppendLine();
        sb.AppendLine("- **ušlo u fazu 4** = obiđenih kandidata; **redni pobjednika** = na kojem je mjestu u obilasku pronađen izabrani kandidat (izabrani kut);");
        sb.AppendLine("- **udaljenosti: odbacile / kontakt** — prve su odlučile (kandidat odbačen), druge nisu promijenile odluku (kandidat ostaje);");
        sb.AppendLine("- **bridova blizu** = bridovi čiji okvir proširen za ε sadrži točku — samo za njih udaljenost uopće može biti ≤ ε; ostali sigurno daju > ε;");
        sb.AppendLine("- **redni odbacujućeg NFP-a** = prosječno koji po redu (među NFP-ovima koji prođu okvir) je NFP koji je odbacio kandidata;");
        sb.AppendLine("- vrijeme faze 4 iz zasebnog prolaza bez P2 brojača.");
        sb.AppendLine();
        sb.AppendLine("| skup | gate | faza 4 [ms] | `Arrange` sonda [ms] | udio faze 4 | ušlo u fazu 4 | redni pobjednika (Σ / prosjek po komadu) | odbačeno: IFP / NFP | `PointInPolygon` | → unutra (udaljenosti) | udaljenosti: odbacile / kontakt | bridova u udaljenostima | od toga blizu (≤ ε moguće) | prosj. redni odbacujućeg NFP-a | PIP po odbačenom (NFP) kandidatu |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
        File.WriteAllText(izvjestaj, sb.ToString());

        var skupovi = Skupovi().Select(x => (x.Naziv, Ulaz: Pripremi(x.Dijelovi, x.Ploha))).ToList();

        // Zagrijavanje obje varijante sonde.
        _ = new Sonda(prefilter: true, filterA: true).Arrange(skupovi[0].Ulaz.Ulaz, skupovi[0].Ulaz.Skup);
        _ = new Sonda(prefilter: true, filterA: true, brojiP2: true).Arrange(skupovi[0].Ulaz.Ulaz, skupovi[0].Ulaz.Skup);

        var pali = new List<string>();
        foreach (var (naziv, (ulaz, skup)) in skupovi)
        {
            var produkcija = new NfpSheetArrangeStrategy().Arrange(ulaz, skup);

            var vrijeme = new Sonda(prefilter: true, filterA: true);
            var sw = Stopwatch.StartNew();
            var ishodV = vrijeme.Arrange(ulaz, skup);
            var msSonda = sw.Elapsed.TotalMilliseconds;

            var brojac = new Sonda(prefilter: true, filterA: true, brojiP2: true);
            var ishodB = brojac.Arrange(ulaz, skup);

            var gate = Gate(ulaz, produkcija, ishodV) ?? Gate(ulaz, produkcija, ishodB);
            if (gate is not null)
            {
                pali.Add(FormattableString.Invariant($"{naziv}: {gate}"));
            }

            var kv = vrijeme.Komadi;
            var k = brojac.Komadi;
            var ms4 = kv.Sum(x => x.MsValjanost);
            var odbaceniIfp = k.Sum(x => x.OdbacenihKandidata) - k.Sum(x => x.UdaljenostiOdbacile);
            var odbaceniNfp = k.Sum(x => x.UdaljenostiOdbacile);
            sb.AppendLine(FormattableString.Invariant(
                $"| {naziv} | {(gate is null ? "✓" : "✗")} | **{ms4:0}** | {msSonda:0} | {Udio(ms4, msSonda)} | {k.Sum(x => x.Provjerenih):N0} | {k.Sum(x => x.RedniPobjednika):N0} / {(double)k.Sum(x => x.RedniPobjednika) / Math.Max(1, k.Count):0} | {odbaceniIfp:N0} / {odbaceniNfp:N0} | {k.Sum(x => x.Pip):N0} | {k.Sum(x => x.Udaljenosti):N0} | {k.Sum(x => x.UdaljenostiOdbacile):N0} / {k.Sum(x => x.UdaljenostiKontakt):N0} | {k.Sum(x => x.BridovaUUdaljenosti):N0} | {k.Sum(x => x.BridovaBlizu):N0} ({Udio(k.Sum(x => x.BridovaBlizu), k.Sum(x => x.BridovaUUdaljenosti))}) | {(double)k.Sum(x => x.RedniOdbacujucegNfp) / Math.Max(1, odbaceniNfp):0.0} | {(double)k.Sum(x => x.Pip) / Math.Max(1, odbaceniNfp):0.0} |"));
            File.WriteAllText(izvjestaj, sb.ToString());
        }

        sb.AppendLine();
        sb.AppendLine(pali.Count == 0
            ? "**Gate: PROŠAO** — obje varijante sonde daju identičan raspored kao produkcija; brojke se smiju tumačiti."
            : FormattableString.Invariant($"**Gate PAO** — {string.Join("; ", pali)}. Brojke se NE tumače."));
        sb.AppendLine();
        sb.AppendLine("> Samo brojanje. Iz ovoga se ne izvodi optimizacija bez zasebne odluke (P2b).");
        File.WriteAllText(izvjestaj, sb.ToString());

        pali.ShouldBeEmpty("gate P2");
    }

    /// <summary>
    /// N5.7 P1b — IZMJERENA vremenska korist filtra (a) u fazi 2c, SAMO U SONDI (produkcija se ne dira).
    /// Gate 1: sonda s filtrom daje identičan raspored kao produkcija. Gate 2: skup kandidata nakon dedupa po
    /// (komad, kut) identičan je sondi bez filtra — filtar ne mijenja semantiku. Produkcija se zagrijava prije
    /// mjerenja; obje varijante sonde zagrijavaju se na sub + fi55.
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void P1b_Filtar2cVrijeme()
    {
        var dir = ArtifactDir();
        var izvjestaj = Path.Combine(dir, "N5-7-P1B-FILTAR-2C.md");
        var sb = new StringBuilder();
        sb.AppendLine("# N5.7 P1b — izmjerena vremenska korist filtra (a) u fazi 2c (samo sonda)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} — `NfpSearchProbeTests.P1b_Filtar2cVrijeme` (trait `Mjerenje`). **Produkcija nije mijenjana.** Predfiltar ON u obje varijante sonde."));
        sb.AppendLine();
        sb.AppendLine("- **filtar (a)**: za par NFP-ova u 2c testiraju se samo bridovi čiji okvir siječe preklapanje okvira para (margina 1e-3); bez nove strukture podataka;");
        sb.AppendLine("- **gate 1**: identičan raspored prema produkciji (kut + položaj na 1e-4 za svaki `Placement.Id`); **gate 2**: identičan skup kandidata nakon dedupa po (komad, kut), točka po točka, istim redom, prema sondi bez filtra;");
        sb.AppendLine("- vremena: produkcija zagrijana (jedan prolaz prije mjerenja); obje varijante sonde zagrijane na sub + fi55 prije mjerenja; **vrijeme filtra izdvojeno iz vremena 2c**; jedno pokretanje.");
        sb.AppendLine();
        sb.AppendLine("| skup | gate 1 | gate 2 | produkcija zagrijana [ms] | sonda bez filtra [ms] | **sonda s filtrom (a) [ms]** | 2c bez filtra [ms] | **2c s filtrom [ms]** | filtar [ms] | 4 bez / s filtrom [ms] | testova bridova bez → s filtrom | ubrzanje 2c (+ filtar) | ubrzanje `Arrange` (sonda) |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|");
        File.WriteAllText(izvjestaj, sb.ToString());

        var skupovi = Skupovi().Select(x => (x.Naziv, Ulaz: Pripremi(x.Dijelovi, x.Ploha))).ToList();

        // Zagrijavanje obje varijante sonde (JIT) na najmanjem skupu.
        _ = new Sonda(prefilter: true).Arrange(skupovi[0].Ulaz.Ulaz, skupovi[0].Ulaz.Skup);
        _ = new Sonda(prefilter: true, filterA: true).Arrange(skupovi[0].Ulaz.Ulaz, skupovi[0].Ulaz.Skup);

        var pali = new List<string>();
        foreach (var (naziv, (ulaz, skup)) in skupovi)
        {
            _ = new NfpSheetArrangeStrategy().Arrange(ulaz, skup);   // zagrijavanje produkcije
            var sw = Stopwatch.StartNew();
            var produkcija = new NfpSheetArrangeStrategy().Arrange(ulaz, skup);
            var msProdukcija = sw.Elapsed.TotalMilliseconds;

            var bez = new Sonda(prefilter: true) { Snimka = new() };
            sw.Restart();
            var ishodBez = bez.Arrange(ulaz, skup);
            var msBez = sw.Elapsed.TotalMilliseconds;

            var sa = new Sonda(prefilter: true, filterA: true) { Snimka = new() };
            sw.Restart();
            var ishodSa = sa.Arrange(ulaz, skup);
            var msSa = sw.Elapsed.TotalMilliseconds;

            var gate1 = Gate(ulaz, produkcija, ishodSa) ?? Gate(ulaz, produkcija, ishodBez);
            var gate2 = UsporediKandidate(bez.Snimka!, sa.Snimka!);
            if (gate1 is not null)
            {
                pali.Add(FormattableString.Invariant($"{naziv} gate 1: {gate1}"));
            }

            if (gate2 is not null)
            {
                pali.Add(FormattableString.Invariant($"{naziv} gate 2: {gate2}"));
            }

            var kb = bez.Komadi;
            var ks = sa.Komadi;
            var c2Bez = kb.Sum(x => x.Ms2c);
            var c2Sa = ks.Sum(x => x.Ms2c);
            var filtar = ks.Sum(x => x.MsFiltar);
            sb.AppendLine(FormattableString.Invariant(
                $"| {naziv} | {(gate1 is null ? "✓" : "✗")} | {(gate2 is null ? "✓" : "✗")} | {msProdukcija:0} | {msBez:0} | **{msSa:0}** | {c2Bez:0} | **{c2Sa:0}** | {filtar:0} | {kb.Sum(x => x.MsValjanost):0} / {ks.Sum(x => x.MsValjanost):0} | {kb.Sum(x => x.TestovaBridova2c):N0} → {ks.Sum(x => x.TestovaBridova2c):N0} | {Omjer(c2Bez, c2Sa + filtar)} | {Omjer(msBez, msSa)} |"));
            File.WriteAllText(izvjestaj, sb.ToString());
        }

        sb.AppendLine();
        sb.AppendLine(pali.Count == 0
            ? "**Gate 1 i gate 2: PROŠLI** u svim skupovima — filtar (a) ne mijenja ni kandidate ni raspored; vremena se smiju tumačiti."
            : FormattableString.Invariant($"**Gate PAO** — {string.Join("; ", pali)}. Vremena se NE tumače."));
        sb.AppendLine();
        sb.AppendLine("> Sonda je mjerni alat. Produkcijska promjena tek nakon zasebnog mini-GO-a s regresijskim testom.");
        File.WriteAllText(izvjestaj, sb.ToString());

        pali.ShouldBeEmpty("gate P1b");
    }

    /// <summary><c>null</c> = isti ključevi i isti kandidati (bitno jednake točke, istim redom); inače prvo odstupanje.</summary>
    private static string? UsporediKandidate(Dictionary<(Guid Id, double Kut), List<Point2>> a, Dictionary<(Guid Id, double Kut), List<Point2>> b)
    {
        if (a.Count != b.Count)
        {
            return FormattableString.Invariant($"broj (komad, kut) {a.Count} ≠ {b.Count}");
        }

        foreach (var (kljuc, la) in a)
        {
            if (!b.TryGetValue(kljuc, out var lb))
            {
                return FormattableString.Invariant($"{kljuc.Id}@{kljuc.Kut:0}: nedostaje");
            }

            if (!la.SequenceEqual(lb))
            {
                return FormattableString.Invariant($"{kljuc.Id}@{kljuc.Kut:0}: kandidata {la.Count} ≠ {lb.Count} ili drukčiji redoslijed/točke");
            }
        }

        return null;
    }

    private static string Omjer(double prije, double poslije)
        => poslije <= 0.0 ? "—" : FormattableString.Invariant($"{prije / poslije:0.0}×");

    /// <summary>
    /// N5.7 P1 — najmanji eksperiment za HIPOTEZU o fazi 2c. Algoritam se NE mijenja: sonda radi isto kao u M2
    /// (gate prema produkciji), a UZ to u zasebnoj petlji, izvan štoperice 2c, broji koliko bi testova bridova
    /// ostalo (a) kad bi se testirali samo bridovi čiji okvir siječe preklapanje okvira para i (b) koliko parova
    /// bridova ima okvire koji se sijeku — nužan uvjet presjeka, dakle donja granica potrebnih testova.
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void P1_Faza2c()
    {
        var dir = ArtifactDir();
        var sb = new StringBuilder();
        sb.AppendLine("# N5.7 P1 — hipoteza o fazi 2c (samo brojanje, algoritam nepromijenjen)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} — `NfpSearchProbeTests.P1_Faza2c` (trait `Mjerenje`). Produkcija nije mijenjana; sonda s predfiltrom ON, gate prema produkciji kao u M2."));
        sb.AppendLine();
        sb.AppendLine("- **testova bridova (danas)** = Σ |bridovi A| · |bridovi B| po paru koji prođe AABB — ono što 2c stvarno radi;");
        sb.AppendLine("- **(a) u preklapanju** = isti umnožak, ali samo za bridove čiji okvir siječe preklapanje okvira para (margina 1e-3). Točka presjeka mora ležati na oba brida, dakle i u tom preklapanju — skup kandidata bio bi isti;");
        sb.AppendLine("- **(b) parovi bridova s okvirima koji se sijeku** = nužan uvjet presjeka → donja granica potrebnih testova;");
        sb.AppendLine("- brojanje (a)/(b) ide u zasebnoj petlji, izvan štoperice 2c; **vrijeme 2c je ono današnjeg algoritma**.");
        sb.AppendLine();
        sb.AppendLine("| skup | gate | produkcija `Arrange` [ms] | sonda [ms] | 2c [ms] | udio 2c u sondi | NFP × NFP parova | kroz AABB | testova bridova (danas) | (a) u preklapanju | (b) okviri bridova se sijeku | točaka 2c | (a) / danas | (b) / danas |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");

        var gatePao = new List<string>();
        foreach (var (naziv, dijelovi, ploha, _) in Skupovi())
        {
            var (ulaz, skup) = Pripremi(dijelovi, ploha);

            // Zagrijavanje (JIT) prije mjerenja produkcije — N5.7 §4: prvo pokretanje je bilo hladno.
            _ = new NfpSheetArrangeStrategy().Arrange(ulaz, skup);

            var sw = Stopwatch.StartNew();
            var produkcija = new NfpSheetArrangeStrategy().Arrange(ulaz, skup);
            var msProdukcija = sw.Elapsed.TotalMilliseconds;

            var sonda = new Sonda(prefilter: true, brojiP1: true);
            sw.Restart();
            var ishod = sonda.Arrange(ulaz, skup);
            var msSonda = sw.Elapsed.TotalMilliseconds - sonda.Komadi.Sum(x => x.MsP1Brojanje);

            var gate = Gate(ulaz, produkcija, ishod);
            if (gate is not null)
            {
                gatePao.Add(FormattableString.Invariant($"{naziv}: {gate}"));
            }

            var k = sonda.Komadi;
            var danas = k.Sum(x => x.TestovaBridova2c);
            sb.AppendLine(FormattableString.Invariant(
                $"| {naziv} | {(gate is null ? "✓" : "✗")} | {msProdukcija:0} | {msSonda:0} | **{k.Sum(x => x.Ms2c):0}** | {Udio(k.Sum(x => x.Ms2c), msSonda)} | {k.Sum(x => x.Parova):N0} | {k.Sum(x => x.ParovaAabb):N0} | {danas:N0} | {k.Sum(x => x.TestovaPreklapanje):N0} | {k.Sum(x => x.ParovaBridovaAabb):N0} | {k.Sum(x => x.Tocaka2c):N0} | {Udio(k.Sum(x => x.TestovaPreklapanje), danas)} | {Udio(k.Sum(x => x.ParovaBridovaAabb), danas)} |"));
            File.WriteAllText(Path.Combine(dir, "N5-7-P1-FAZA-2C.md"), sb.ToString());
        }

        sb.AppendLine();
        sb.AppendLine(gatePao.Count == 0
            ? "**Gate: PROŠAO** — sonda daje identičan raspored kao produkcija u svim skupovima; brojke se smiju tumačiti."
            : FormattableString.Invariant($"**Gate: PAO** — {string.Join("; ", gatePao)}. Brojke se NE tumače."));
        sb.AppendLine();
        sb.AppendLine("> Mjerenje, ne optimizacija. (a) i (b) su brojevi testova koje bi drukčiji 2c mogao preskočiti uz isti skup kandidata — koliko bi to UŠTEDJELO VREMENA nije izmjereno (hipoteza).");
        File.WriteAllText(Path.Combine(dir, "N5-7-P1-FAZA-2C.md"), sb.ToString());

        gatePao.ShouldBeEmpty("gate P1: sonda mora dati identičan raspored kao produkcija");
    }

    /// <summary>
    /// Cilj za VANJSKI CPU-sampling profiler (<c>dotnet-trace</c>). Priprema NFP skupa ide PRIJE upisa PID-a (nije u
    /// tragu); zatim pauza za spajanje profilera, pa samo PRODUKCIJSKI <c>Arrange</c> (K i sub + fi55, po 3 puta).
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void ProfilerCilj()
    {
        var skupovi = Skupovi().Where(s => !s.Naziv.StartsWith('D')).Select(s => (s.Naziv, Ulaz: Pripremi(s.Dijelovi, s.Ploha))).ToList();

        var pidDatoteka = Path.Combine(ArtifactDir(), "N5-7-PROFILER-PID.txt");
        File.WriteAllText(pidDatoteka, Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        Thread.Sleep(TimeSpan.FromSeconds(15));   // vrijeme da se dotnet-trace spoji

        foreach (var (_, (ulaz, skup)) in skupovi)
        {
            for (var i = 0; i < 3; i++)
            {
                new NfpSheetArrangeStrategy().Arrange(ulaz, skup).Outcome.ShouldBe(SheetArrangeOutcome.Success);
            }
        }

        File.Delete(pidDatoteka);
    }

    // ---- Gate ------------------------------------------------------------------------------------------------

    /// <summary><c>null</c> = identično; inače opis prvog odstupanja.</summary>
    private static string? Gate(SheetArrangeInput ulaz, SheetArrangeResult produkcija, SondaIshod sonda)
    {
        if (produkcija.Outcome != sonda.Outcome)
        {
            return FormattableString.Invariant($"ishod {produkcija.Outcome} ≠ {sonda.Outcome}");
        }

        if (produkcija.Outcome != SheetArrangeOutcome.Success)
        {
            return null;
        }

        var poId = produkcija.Placements.ToDictionary(p => p.Id);
        foreach (var izvorni in ulaz.Placements)
        {
            var p = poId[izvorni.Id];
            if (!sonda.Smjesteni.TryGetValue(izvorni.Id, out var s))
            {
                return FormattableString.Invariant($"{izvorni.Id}: sonda ga nije smjestila");
            }

            if (!p.RotationDegrees.Equals(s.Kut)
                || Kvant(p.Position.X) != Kvant(s.Polozaj.X)
                || Kvant(p.Position.Y) != Kvant(s.Polozaj.Y))
            {
                return FormattableString.Invariant(
                    $"{izvorni.Id}: produkcija ({p.Position.X:0.####}, {p.Position.Y:0.####}) @{p.RotationDegrees:0}, sonda ({s.Polozaj.X:0.####}, {s.Polozaj.Y:0.####}) @{s.Kut:0}");
            }
        }

        return null;
    }

    // ---- Sonda (1:1 prijepis NfpSheetArrangeStrategy.Arrange + brojači) --------------------------------------

    private sealed record SondaIshod(SheetArrangeOutcome Outcome, Dictionary<Guid, (Point2 Polozaj, double Kut)> Smjesteni);

    /// <summary>Brojači jednog komada (zbroj preko kutova).</summary>
    private sealed class Komad
    {
        public int K { get; init; }

        public Guid Id { get; init; }

        public long Nfp { get; set; }

        public long Parova { get; set; }

        public long ParovaAabb { get; set; }

        public long TestovaBridova2c { get; set; }

        public long Tocaka2c { get; set; }

        public long Tocaka2a { get; set; }

        public long TestovaBridova2b { get; set; }

        public long Tocaka2b { get; set; }

        public long Sirovih { get; set; }

        public long NakonDedupa { get; set; }

        public long Provjerenih { get; set; }

        public long Provjerenih2c { get; set; }

        public long Pip { get; set; }

        public long Udaljenosti { get; set; }

        public double MsNfp { get; set; }

        public double Ms2a { get; set; }

        public double Ms2b { get; set; }

        public double Ms2c { get; set; }

        public double MsDedup { get; set; }

        public double MsValjanost { get; set; }

        public double MsUkupno { get; set; }

        /// <summary>P1: testovi bridova kad bi se testirali samo bridovi čiji okvir siječe preklapanje okvira para.</summary>
        public long TestovaPreklapanje { get; set; }

        /// <summary>P1: parovi bridova čiji se OKVIRI sijeku — nužan uvjet presjeka (donja granica potrebnih testova).</summary>
        public long ParovaBridovaAabb { get; set; }

        public double MsP1Brojanje { get; set; }

        /// <summary>P1b: vrijeme filtra (a) — izdvojeno iz vremena 2c.</summary>
        public double MsFiltar { get; set; }

        // ---- P2 (faza 4) — samo brojanje -------------------------------------------------------------------

        /// <summary>P2: izračuni udaljenosti koji su ODBACILI kandidata (udaljenost &gt; ε — unutrašnjost).</summary>
        public long UdaljenostiOdbacile { get; set; }

        /// <summary>P2: izračuni udaljenosti koji su završili kontaktom (≤ ε) — kandidat ostaje u igri.</summary>
        public long UdaljenostiKontakt { get; set; }

        /// <summary>P2: ukupno bridova obiđenih u izračunima udaljenosti (svaki izračun obilazi SVE bridove).</summary>
        public long BridovaUUdaljenosti { get; set; }

        /// <summary>P2: od toga bridova čiji okvir proširen za ε sadrži točku — samo za njih udaljenost može biti ≤ ε.</summary>
        public long BridovaBlizu { get; set; }

        /// <summary>P2: odbačenih kandidata (IFP ili NFP).</summary>
        public long OdbacenihKandidata { get; set; }

        /// <summary>P2: zbroj rednih brojeva (1-based, među NFP-ovima koji prođu okvir) NFP-a koji je odbacio kandidata.</summary>
        public long RedniOdbacujucegNfp { get; set; }

        /// <summary>P2: redni broj (1-based) pobjedničkog kandidata u obilasku faze 4, za IZABRANI kut.</summary>
        public long RedniPobjednika { get; set; }

        // ---- P2b ---------------------------------------------------------------------------------------------

        /// <summary>P2b: pozivi <c>LineSeg.DistanceTo</c> u fazi 4 (u oba načina).</summary>
        public long DistanceToPoziva { get; set; }

        /// <summary>P2b: bridovi preskočeni SAMO provjerom okvira proširenog za ε (bez <c>DistanceTo</c>).</summary>
        public long BridovaPreskocenoOkvirom { get; set; }

        // ---- P3 (prostorni indeks) — podfaze faze 4 ----------------------------------------------------------

        /// <summary>P3: testova okvira NFP-a u fazi 4 (kandidat unutar IFP-a × NFP).</summary>
        public long NfpOkvirTestova { get; set; }

        /// <summary>P3: vrijeme <c>PointInPolygon</c> (ili njegove indeksirane zamjene).</summary>
        public double MsPip { get; set; }

        /// <summary>P3: vrijeme predikata „brid unutar ε" (ili njegove indeksirane zamjene).</summary>
        public double MsPredikat { get; set; }

        /// <summary>P3: vrijeme gradnje hipotetskog indeksa (lijeno, prvi put kad NFP zatreba PIP).</summary>
        public double MsIndeksGradnja { get; set; }

        /// <summary>P3: broj NFP-ova za koje je indeks izgrađen.</summary>
        public long NfpIndeksirano { get; set; }
    }

    private enum Izvor
    {
        Ifp,
        NfpVrh,
        NfpIfp,
        NfpNfp,
    }

    private sealed class Sonda(
        bool prefilter,
        bool brojiP1 = false,
        bool filterA = false,
        bool brojiP2 = false,
        bool predikatP2b = false,
        IndeksVarijanta indeks = IndeksVarijanta.Nema,
        bool mjeriPodfaze = false)
    {
        /// <summary>P3: brojač upita (samo brojanje; odluke idu grubom silom kao danas).</summary>
        public P3Brojac? Brojac { get; init; }

        /// <summary>P4b: zamjena za <c>prepared.Get</c> (bilježenje traženih parova). <c>null</c> = izravno iz skupa.</summary>
        public Func<NfpVariantKey, NfpVariantKey, NfpRegion>? Dohvat { get; init; }

        private (Guid Id, double Kut) _kljuc;

        /// <summary>P2b gate 2: po (komad, kut) pobjednik faze 4 (prije clampa) i njegov redni broj; null = nema valjanog.</summary>
        public Dictionary<(Guid Id, double Kut), (Point2? Pobjednik, long Redni)>? Pobjednici { get; init; }

        private long _redniPobjednikaKuta;

        public List<Komad> Komadi { get; } = [];

        /// <summary>P1b gate 2: skup kandidata NAKON dedupa po (komad, kut), redom kojim ih faza 4 obilazi.</summary>
        public Dictionary<(Guid Id, double Kut), List<Point2>>? Snimka { get; init; }

        public SondaIshod Arrange(SheetArrangeInput input, PreparedNfpSet prepared)
        {
            var prazno = new Dictionary<Guid, (Point2, double)>();
            if (input.Placements.Count == 0)
            {
                return new SondaIshod(SheetArrangeOutcome.NoChange, prazno);
            }

            var usable = input.UsableSheetBounds;

            foreach (var placement in input.Placements)
            {
                var staneSam = input.AllowedRotationsDegrees.Any(r => Ifp(usable, Bounds(input, placement.Id, r)) is not null);
                if (!staneSam)
                {
                    return new SondaIshod(SheetArrangeOutcome.PieceDoesNotFit, prazno);
                }
            }

            var postavljeni = new List<(NfpVariantKey Kljuc, Point2 Polozaj)>(input.Placements.Count);
            var smjesteni = new Dictionary<Guid, (Point2 Polozaj, double Kut)>(input.Placements.Count);

            foreach (var placement in Ffd(input))
            {
                var komad = new Komad { K = postavljeni.Count, Id = placement.Id };
                var ukupno = Stopwatch.GetTimestamp();
                (Point2 Polozaj, double Kut)? najbolji = null;

                foreach (var kut in input.AllowedRotationsDegrees)
                {
                    if (Ifp(usable, Bounds(input, placement.Id, kut)) is not { } ifp)
                    {
                        continue;
                    }

                    var t0 = Stopwatch.GetTimestamp();
                    var pomicni = new NfpVariantKey(placement.PartId, kut);
                    var nfpovi = postavljeni.Select(q => Nfp.Pomaknut(Dohvat is null ? prepared.Get(q.Kljuc, pomicni) : Dohvat(q.Kljuc, pomicni), q.Polozaj)).ToList();
                    komad.MsNfp += Ms(t0);
                    komad.Nfp += nfpovi.Count;

                    _kljuc = (placement.Id, kut);
                    if (NajboljiKandidat(ifp, nfpovi, komad) is not { } t)
                    {
                        continue;
                    }

                    if (najbolji is null || Manji(t, najbolji.Value.Polozaj))
                    {
                        komad.RedniPobjednika = _redniPobjednikaKuta;
                        najbolji = (t, kut);
                    }
                }

                komad.MsUkupno = Ms(ukupno);
                Komadi.Add(komad);

                if (najbolji is not { } izbor)
                {
                    return new SondaIshod(SheetArrangeOutcome.CannotArrangeAll, smjesteni);
                }

                postavljeni.Add((new NfpVariantKey(placement.PartId, izbor.Kut), izbor.Polozaj));
                smjesteni[placement.Id] = izbor;
            }

            var promijenjeno = input.Placements.Any(izvorni =>
            {
                var s = smjesteni[izvorni.Id];
                return Math.Abs(izvorni.Position.X - s.Polozaj.X) > Eps
                    || Math.Abs(izvorni.Position.Y - s.Polozaj.Y) > Eps
                    || !izvorni.RotationDegrees.Equals(s.Kut);
            });

            return new SondaIshod(promijenjeno ? SheetArrangeOutcome.Success : SheetArrangeOutcome.NoChange, smjesteni);
        }

        private Point2? NajboljiKandidat(Aabb ifp, List<Nfp> nfpovi, Komad komad)
        {
            var kandidati = Kandidati(ifp, nfpovi, komad);
            if (Snimka is not null)
            {
                Snimka[_kljuc] = [.. kandidati.Select(c => c.Tocka)];
            }

            var t0 = Stopwatch.GetTimestamp();
            var redni = 0L;
            try
            {
                foreach (var (t, izvor) in kandidati)
                {
                    komad.Provjerenih++;
                    redni++;
                    _redniPobjednikaKuta = redni;
                    if (izvor == Izvor.NfpNfp)
                    {
                        komad.Provjerenih2c++;
                    }

                    if (Valjan(t, ifp, nfpovi, komad))
                    {
                        if (Pobjednici is not null)
                        {
                            Pobjednici[_kljuc] = (t, redni);
                        }

                        return new Point2(Math.Clamp(t.X, ifp.MinX, ifp.MaxX), Math.Clamp(t.Y, ifp.MinY, ifp.MaxY));
                    }
                }

                if (Pobjednici is not null)
                {
                    Pobjednici[_kljuc] = (null, redni);
                }

                return null;
            }
            finally
            {
                komad.MsValjanost += Ms(t0);
            }
        }

        private List<(Point2 Tocka, Izvor Izvor)> Kandidati(Aabb ifp, List<Nfp> nfpovi, Komad komad)
        {
            var kutovi = new List<Point2>
            {
                new(ifp.MinX, ifp.MinY),
                new(ifp.MaxX, ifp.MinY),
                new(ifp.MaxX, ifp.MaxY),
                new(ifp.MinX, ifp.MaxY),
            };
            var sirovi = new List<(Point2 Tocka, Izvor Izvor)>();
            foreach (var p in kutovi)
            {
                sirovi.Add((p, Izvor.Ifp));
            }

            var rubIfp = Bridovi(kutovi);

            double ms2a = 0.0, ms2b = 0.0;
            foreach (var nfp in nfpovi)
            {
                var ta = Stopwatch.GetTimestamp();
                sirovi.AddRange(nfp.Tocke.Select(p => (p, Izvor.NfpVrh)));
                komad.Tocaka2a += nfp.Tocke.Count;
                ms2a += Ms(ta);

                var tb = Stopwatch.GetTimestamp();
                if (!prefilter || nfp.Okvir.Intersects(ifp, PrefilterMargin))
                {
                    komad.TestovaBridova2b += (long)nfp.Bridovi.Count * rubIfp.Count;
                    var presjeci = Presjeci(nfp.Bridovi, rubIfp);
                    komad.Tocaka2b += presjeci.Count;
                    sirovi.AddRange(presjeci.Select(p => (p, Izvor.NfpIfp)));
                }

                ms2b += Ms(tb);
            }

            komad.Ms2a += ms2a;
            komad.Ms2b += ms2b;

            var tc = Stopwatch.GetTimestamp();
            var msFiltar = 0.0;
            for (var i = 0; i < nfpovi.Count; i++)
            {
                for (var j = i + 1; j < nfpovi.Count; j++)
                {
                    komad.Parova++;
                    if (prefilter && !nfpovi[i].Okvir.Intersects(nfpovi[j].Okvir, PrefilterMargin))
                    {
                        continue;
                    }

                    komad.ParovaAabb++;
                    var bi = nfpovi[i].Bridovi;
                    var bj = nfpovi[j].Bridovi;

                    // P1b — filtar (a): samo bridovi čiji okvir siječe preklapanje okvira para. Redoslijed bridova se
                    // čuva, pa su i pronađene točke istim redom (gate 2 to provjerava).
                    if (filterA)
                    {
                        var tf = Stopwatch.GetTimestamp();
                        var preklapanje = Preklapanje(nfpovi[i].Okvir, nfpovi[j].Okvir);
                        bi = [.. bi.Where(e => OkvirBrida(e).Intersects(preklapanje, PrefilterMargin))];
                        bj = [.. bj.Where(e => OkvirBrida(e).Intersects(preklapanje, PrefilterMargin))];
                        msFiltar += Ms(tf);
                    }

                    komad.TestovaBridova2c += (long)bi.Count * bj.Count;
                    var presjeci = Presjeci(bi, bj);
                    komad.Tocaka2c += presjeci.Count;
                    sirovi.AddRange(presjeci.Select(p => (p, Izvor.NfpNfp)));
                }
            }

            komad.Ms2c += Ms(tc) - msFiltar;
            komad.MsFiltar += msFiltar;

            // P1 — SAMO BROJANJE, nakon 2c i izvan njegove štoperice: kandidati i algoritam se ne mijenjaju.
            if (brojiP1)
            {
                var tp = Stopwatch.GetTimestamp();
                for (var i = 0; i < nfpovi.Count; i++)
                {
                    for (var j = i + 1; j < nfpovi.Count; j++)
                    {
                        if (prefilter && !nfpovi[i].Okvir.Intersects(nfpovi[j].Okvir, PrefilterMargin))
                        {
                            continue;
                        }

                        var preklapanje = Preklapanje(nfpovi[i].Okvir, nfpovi[j].Okvir);
                        var bi = nfpovi[i].Bridovi.Where(e => OkvirBrida(e).Intersects(preklapanje, PrefilterMargin)).ToList();
                        var bj = nfpovi[j].Bridovi.Where(e => OkvirBrida(e).Intersects(preklapanje, PrefilterMargin)).ToList();
                        komad.TestovaPreklapanje += (long)bi.Count * bj.Count;

                        foreach (var a in bi)
                        {
                            var oa = OkvirBrida(a);
                            foreach (var b in bj)
                            {
                                if (oa.Intersects(OkvirBrida(b), PrefilterMargin))
                                {
                                    komad.ParovaBridovaAabb++;
                                }
                            }
                        }
                    }
                }

                komad.MsP1Brojanje += Ms(tp);
            }
            komad.Sirovih += sirovi.Count;

            var td = Stopwatch.GetTimestamp();
            var rezultat = Dedup(sirovi);
            komad.MsDedup += Ms(td);
            komad.NakonDedupa += rezultat.Count;
            return rezultat;
        }

        private static bool BridUnutarEpsilon(List<LineSeg> bridovi, Point2 t, Komad komad)
        {
            foreach (var brid in bridovi)
            {
                var a = brid.StartPoint;
                var b = brid.EndPoint;
                if (t.X < Math.Min(a.X, b.X) - Epsilon || t.X > Math.Max(a.X, b.X) + Epsilon
                    || t.Y < Math.Min(a.Y, b.Y) - Epsilon || t.Y > Math.Max(a.Y, b.Y) + Epsilon)
                {
                    komad.BridovaPreskocenoOkvirom++;
                    continue;
                }

                komad.DistanceToPoziva++;
                if (brid.DistanceTo(t) <= Epsilon)
                {
                    return true;
                }
            }

            return false;
        }

        private bool Valjan(Point2 t, Aabb ifp, List<Nfp> nfpovi, Komad komad)
        {
            if (!ifp.Contains(t, Epsilon))
            {
                komad.OdbacenihKandidata += brojiP2 ? 1 : 0;
                return false;
            }

            var rednoNfp = 0L;
            foreach (var nfp in nfpovi)
            {
                komad.NfpOkvirTestova++;
                if (prefilter && !nfp.Okvir.Contains(t, PrefilterMargin))
                {
                    continue;
                }

                rednoNfp++;
                komad.Pip++;

                // P3 — samo brojanje i usporedba s indeksima; odluka ispod ide istim putem kao danas.
                Brojac?.Pip(nfp, t);

                var tp = mjeriPodfaze ? Stopwatch.GetTimestamp() : 0L;
                var unutra = indeks switch
                {
                    IndeksVarijanta.Stablo => nfp.PipStablo(t, komad),
                    IndeksVarijanta.Traka => nfp.PipTraka(t, komad),
                    _ => MathUtil.PointInPolygon(nfp.Tocke, t),
                };
                if (mjeriPodfaze)
                {
                    komad.MsPip += Ms(tp);
                }

                if (unutra)
                {
                    komad.Udaljenosti++;

                    // P2b — predikat „postoji brid unutar ε" (ista odluka kao min udaljenost ≤ ε): brid čiji okvir
                    // proširen za ε ne sadrži točku je sigurno dalje od ε i preskače se bez DistanceTo; prvi brid
                    // unutar ε završava provjeru.
                    if (predikatP2b)
                    {
                        Brojac?.Predikat(nfp, t);

                        var te = mjeriPodfaze ? Stopwatch.GetTimestamp() : 0L;
                        var blizu = indeks switch
                        {
                            IndeksVarijanta.Stablo => nfp.BlizuStablo(t, komad),
                            IndeksVarijanta.Traka => nfp.BlizuTraka(t, komad),
                            _ => BridUnutarEpsilon(nfp.Bridovi, t, komad),
                        };
                        if (mjeriPodfaze)
                        {
                            komad.MsPredikat += Ms(te);
                        }

                        if (!blizu)
                        {
                            return false;
                        }

                        continue;
                    }

                    komad.DistanceToPoziva += nfp.Bridovi.Count;
                    var udaljenost = UdaljenostDoPrstena(nfp.Bridovi, t);

                    // P2 — samo brojanje (odluka i redoslijed se ne mijenjaju).
                    if (brojiP2)
                    {
                        komad.BridovaUUdaljenosti += nfp.Bridovi.Count;
                        komad.BridovaBlizu += nfp.Bridovi.Count(b => OkvirBrida(b).Contains(t, Epsilon));
                    }

                    if (udaljenost > Epsilon)
                    {
                        if (brojiP2)
                        {
                            komad.UdaljenostiOdbacile++;
                            komad.OdbacenihKandidata++;
                            komad.RedniOdbacujucegNfp += rednoNfp;
                        }

                        return false;
                    }

                    komad.UdaljenostiKontakt += brojiP2 ? 1 : 0;
                }
            }

            return true;
        }
    }

    private static double Ms(long od) => Stopwatch.GetElapsedTime(od).TotalMilliseconds;

    private static Aabb OkvirBrida(LineSeg b)
        => new(
            Math.Min(b.StartPoint.X, b.EndPoint.X),
            Math.Min(b.StartPoint.Y, b.EndPoint.Y),
            Math.Max(b.StartPoint.X, b.EndPoint.X),
            Math.Max(b.StartPoint.Y, b.EndPoint.Y));

    /// <summary>Presjek dvaju okvira (pozivatelj jamči da se sijeku uz marginu; degenerirani presjek se proširi na točku).</summary>
    private static Aabb Preklapanje(Aabb a, Aabb b)
    {
        var minX = Math.Max(a.MinX, b.MinX);
        var minY = Math.Max(a.MinY, b.MinY);
        var maxX = Math.Min(a.MaxX, b.MaxX);
        var maxY = Math.Min(a.MaxY, b.MaxY);
        return new Aabb(Math.Min(minX, maxX), Math.Min(minY, maxY), Math.Max(minX, maxX), Math.Max(minY, maxY));
    }

    private static List<Placement> Ffd(SheetArrangeInput input)
        => [.. input.Placements
            .Select(p => (Placement: p, Max: MaxStranica(input, p.Id), Min: MinStranica(input, p.Id)))
            .OrderByDescending(k => k.Max)
            .ThenByDescending(k => k.Min)
            .ThenBy(k => k.Placement.Id)
            .Select(k => k.Placement)];

    private static Aabb Bounds(SheetArrangeInput input, Guid placementId, double rotacija)
        => input.OrientedBounds[new SheetArrangeOrientationKey(placementId, rotacija)];

    private static double MaxStranica(SheetArrangeInput input, Guid id)
        => input.AllowedRotationsDegrees.Max(r => Math.Max(Bounds(input, id, r).Width, Bounds(input, id, r).Height));

    private static double MinStranica(SheetArrangeInput input, Guid id)
        => input.AllowedRotationsDegrees.Min(r => Math.Min(Bounds(input, id, r).Width, Bounds(input, id, r).Height));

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

    private static double UdaljenostDoPrstena(List<LineSeg> bridovi, Point2 t)
    {
        var najmanja = double.PositiveInfinity;
        foreach (var brid in bridovi)
        {
            najmanja = Math.Min(najmanja, brid.DistanceTo(t));
        }

        return najmanja;
    }

    private static List<Point2> Presjeci(List<LineSeg> a, List<LineSeg> b)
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

    /// <summary>Kao produkcija: prvi upis po ćeliji rešetke ostaje; (Y, X) uzlazno. Izvor putuje uz točku.</summary>
    private static List<(Point2 Tocka, Izvor Izvor)> Dedup(List<(Point2 Tocka, Izvor Izvor)> tocke)
    {
        var vidjeno = new HashSet<(long X, long Y)>();
        var rezultat = new List<(Point2 Tocka, Izvor Izvor)>(tocke.Count);
        foreach (var p in tocke)
        {
            if (vidjeno.Add((Kvant(p.Tocka.X), Kvant(p.Tocka.Y))))
            {
                rezultat.Add(p);
            }
        }

        rezultat.Sort((p, q) =>
        {
            var y = Kvant(p.Tocka.Y).CompareTo(Kvant(q.Tocka.Y));
            return y != 0 ? y : Kvant(p.Tocka.X).CompareTo(Kvant(q.Tocka.X));
        });

        return rezultat;
    }

    private static bool Manji(Point2 a, Point2 b)
    {
        var y = Kvant(a.Y).CompareTo(Kvant(b.Y));
        return y != 0 ? y < 0 : Kvant(a.X) < Kvant(b.X);
    }

    private static long Kvant(double value) => (long)Math.Round(value / Grid, MidpointRounding.AwayFromZero);

    private sealed class Nfp
    {
        private Nfp(List<Point2> tocke)
        {
            Tocke = tocke;
            Okvir = Aabb.FromPoints(tocke);
            Bridovi = NfpSearchProbeTests.Bridovi(tocke);
        }

        public List<Point2> Tocke { get; }

        public Aabb Okvir { get; }

        public List<LineSeg> Bridovi { get; }

        public static Nfp Pomaknut(NfpRegion region, Point2 p)
            => new([.. region.Outline.Select(v => new Point2(v.X + p.X, v.Y + p.Y))]);

        // ---- P3: hipotetski indeksi bridova (SAMO sonda) ------------------------------------------------------
        //
        // Rub k = brid između vrhova k-1 i k, u orijentaciji kojom ga obilazi MathUtil.PointInPolygon (a = vrh k,
        // b = vrh k-1), pa je test križanja bit-identičan. Za predikat ε nosi isti LineSeg kao Bridovi (isti vrhovi,
        // isti smjer, isti uvjet nul-duljine), pa je i DistanceTo bit-identičan. Upiti vraćaju NADSKUP (rezerva
        // 1e-6), a točan test po rubu je isti kao danas — odluka je ista po konstrukciji; brojač to i provjerava.

        private const double Rezerva = 1e-6;

        private readonly List<int> _rezultat = [];

        private Rub[]? _rubovi;

        private AabbTree<int>? _stablo;

        private List<int>[]? _trake;

        private double _trakaMinY;

        private double _trakaVisina;

        /// <summary>Broj rubova koje je vratio zadnji indeksirani upit (prije točnog testa).</summary>
        public int ZadnjiUpit { get; private set; }

        public bool PipStablo(Point2 t, Komad? komad)
        {
            var stablo = Stablo(komad);
            _rezultat.Clear();
            stablo.Query(new Aabb(t.X - Rezerva, t.Y - Rezerva, Math.Max(t.X, Okvir.MaxX) + 1.0, t.Y + Rezerva), _rezultat);
            ZadnjiUpit = _rezultat.Count;

            var rubovi = _rubovi!;
            var unutra = false;
            foreach (var k in _rezultat)
            {
                if (Krizanje(rubovi[k], t))
                {
                    unutra = !unutra;
                }
            }

            return unutra;
        }

        public bool PipTraka(Point2 t, Komad? komad)
        {
            var trake = Trake(komad);
            var lista = trake[Traka(t.Y, trake.Length)];
            ZadnjiUpit = lista.Count;

            var rubovi = _rubovi!;
            var unutra = false;
            foreach (var k in lista)
            {
                if (Krizanje(rubovi[k], t))
                {
                    unutra = !unutra;
                }
            }

            return unutra;
        }

        public bool BlizuStablo(Point2 t, Komad? komad)
        {
            var stablo = Stablo(komad);
            _rezultat.Clear();
            var r = Epsilon + Rezerva;
            stablo.Query(new Aabb(t.X - r, t.Y - r, t.X + r, t.Y + r), _rezultat);
            ZadnjiUpit = _rezultat.Count;

            var rubovi = _rubovi!;
            foreach (var k in _rezultat)
            {
                if (rubovi[k].Brid is { } brid && Blizu(brid, t, komad))
                {
                    return true;
                }
            }

            return false;
        }

        public bool BlizuTraka(Point2 t, Komad? komad)
        {
            var trake = Trake(komad);
            var od = Traka(t.Y - Epsilon - Rezerva, trake.Length);
            var @do = Traka(t.Y + Epsilon + Rezerva, trake.Length);
            var upit = 0;
            for (var b = od; b <= @do; b++)
            {
                upit += trake[b].Count;
            }

            ZadnjiUpit = upit;

            var rubovi = _rubovi!;
            for (var b = od; b <= @do; b++)
            {
                foreach (var k in trake[b])
                {
                    if (rubovi[k].Brid is { } brid && Blizu(brid, t, komad))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>Idealan upit za PIP: rubovi čiji y-raspon sadrži t.Y i koji sežu desno od t.</summary>
        public int IdealnoZraka(Point2 t)
            => Rubovi().Count(r => r.Okvir.MinY <= t.Y && r.Okvir.MaxY >= t.Y && r.Okvir.MaxX >= t.X);

        /// <summary>Idealan upit za predikat: bridovi čiji okvir proširen za ε sadrži t.</summary>
        public int IdealnoBlizu(Point2 t)
            => Rubovi().Count(r => r.Brid is not null && r.Okvir.Contains(t, Epsilon));

        /// <summary>Isti test kao <c>BridUnutarEpsilon</c> za jedan brid.</summary>
        private static bool Blizu(LineSeg brid, Point2 t, Komad? komad)
        {
            var a = brid.StartPoint;
            var b = brid.EndPoint;
            if (t.X < Math.Min(a.X, b.X) - Epsilon || t.X > Math.Max(a.X, b.X) + Epsilon
                || t.Y < Math.Min(a.Y, b.Y) - Epsilon || t.Y > Math.Max(a.Y, b.Y) + Epsilon)
            {
                return false;
            }

            if (komad is not null)
            {
                komad.DistanceToPoziva++;
            }

            return brid.DistanceTo(t) <= Epsilon;
        }

        /// <summary>Isti izraz kao u <c>MathUtil.PointInPolygon</c> (a = vrh i, b = vrh j = i − 1).</summary>
        private static bool Krizanje(Rub r, Point2 t)
        {
            var a = r.A;
            var b = r.B;
            return a.Y > t.Y != b.Y > t.Y && t.X < ((b.X - a.X) * (t.Y - a.Y) / (b.Y - a.Y)) + a.X;
        }

        private Rub[] Rubovi()
        {
            if (_rubovi is not null)
            {
                return _rubovi;
            }

            var n = Tocke.Count;
            var rubovi = new Rub[n];
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                var a = Tocke[i];
                var b = Tocke[j];
                LineSeg? brid = b.DistanceTo(a) >= Tolerance.Geometric ? new LineSeg(b, a) : null;
                rubovi[i] = new Rub(a, b, brid, Aabb.FromCorners(a, b));
            }

            _rubovi = rubovi;
            return rubovi;
        }

        private AabbTree<int> Stablo(Komad? komad)
        {
            if (_stablo is not null)
            {
                return _stablo;
            }

            var t0 = Stopwatch.GetTimestamp();
            var rubovi = Rubovi();
            var stavke = new List<(Aabb Box, int Item)>(rubovi.Length);
            for (var k = 0; k < rubovi.Length; k++)
            {
                stavke.Add((rubovi[k].Okvir, k));
            }

            var stablo = new AabbTree<int>();
            stablo.Build(stavke);
            _stablo = stablo;
            if (komad is not null)
            {
                komad.MsIndeksGradnja += Ms(t0);
                komad.NfpIndeksirano++;
            }

            return stablo;
        }

        /// <summary>Trake po Y: ⌊n/4⌋ (najmanje 1) jednakih traka preko okvira NFP-a; rub ide u svaku traku koju njegov y-raspon dira.</summary>
        private List<int>[] Trake(Komad? komad)
        {
            if (_trake is not null)
            {
                return _trake;
            }

            var t0 = Stopwatch.GetTimestamp();
            var rubovi = Rubovi();
            var broj = Math.Max(1, rubovi.Length / 4);
            var visina = Okvir.Height / broj;
            if (!(visina > 0.0))
            {
                broj = 1;
                visina = 1.0;
            }

            _trakaMinY = Okvir.MinY;
            _trakaVisina = visina;
            var trake = new List<int>[broj];
            for (var b = 0; b < broj; b++)
            {
                trake[b] = [];
            }

            for (var k = 0; k < rubovi.Length; k++)
            {
                var od = Traka(rubovi[k].Okvir.MinY, broj);
                var @do = Traka(rubovi[k].Okvir.MaxY, broj);
                for (var b = od; b <= @do; b++)
                {
                    trake[b].Add(k);
                }
            }

            _trake = trake;
            if (komad is not null)
            {
                komad.MsIndeksGradnja += Ms(t0);
                komad.NfpIndeksirano++;
            }

            return trake;
        }

        private int Traka(double y, int broj)
            => Math.Clamp((int)Math.Floor((y - _trakaMinY) / _trakaVisina), 0, broj - 1);

        private readonly record struct Rub(Point2 A, Point2 B, LineSeg? Brid, Aabb Okvir);
    }

    // ---- P3: prostorni indeks — varijante i brojač ------------------------------------------------------------

    private enum IndeksVarijanta
    {
        Nema,
        Stablo,
        Traka,
    }

    /// <summary>P3: po upitu broji kandidate prije (gruba sila) i poslije (idealno / stablo / trake) i provjerava odluke.</summary>
    private sealed class P3Brojac
    {
        public List<int> PipPrije { get; } = [];

        public List<int> PipIdealno { get; } = [];

        public List<int> PipStablo { get; } = [];

        public List<int> PipTraka { get; } = [];

        public List<int> PredPrije { get; } = [];

        public List<int> PredIdealno { get; } = [];

        public List<int> PredStablo { get; } = [];

        public List<int> PredTraka { get; } = [];

        public long NeslaganjaPip { get; private set; }

        public long NeslaganjaPredikat { get; private set; }

        public void Pip(Nfp nfp, Point2 t)
        {
            var gruba = MathUtil.PointInPolygon(nfp.Tocke, t);
            PipPrije.Add(nfp.Tocke.Count);
            PipIdealno.Add(nfp.IdealnoZraka(t));

            var stablo = nfp.PipStablo(t, null);
            PipStablo.Add(nfp.ZadnjiUpit);
            var traka = nfp.PipTraka(t, null);
            PipTraka.Add(nfp.ZadnjiUpit);

            if (stablo != gruba || traka != gruba)
            {
                NeslaganjaPip++;
            }
        }

        public void Predikat(Nfp nfp, Point2 t)
        {
            var gruba = BridUnutarEpsilonObidjeno(nfp.Bridovi, t, out var obidjeno);
            PredPrije.Add(obidjeno);
            PredIdealno.Add(nfp.IdealnoBlizu(t));

            var stablo = nfp.BlizuStablo(t, null);
            PredStablo.Add(nfp.ZadnjiUpit);
            var traka = nfp.BlizuTraka(t, null);
            PredTraka.Add(nfp.ZadnjiUpit);

            if (stablo != gruba || traka != gruba)
            {
                NeslaganjaPredikat++;
            }
        }
    }

    /// <summary>Isto kao <c>BridUnutarEpsilon</c>, uz broj obiđenih bridova do odluke.</summary>
    private static bool BridUnutarEpsilonObidjeno(List<LineSeg> bridovi, Point2 t, out int obidjeno)
    {
        obidjeno = 0;
        foreach (var brid in bridovi)
        {
            obidjeno++;
            var a = brid.StartPoint;
            var b = brid.EndPoint;
            if (t.X < Math.Min(a.X, b.X) - Epsilon || t.X > Math.Max(a.X, b.X) + Epsilon
                || t.Y < Math.Min(a.Y, b.Y) - Epsilon || t.Y > Math.Max(a.Y, b.Y) + Epsilon)
            {
                continue;
            }

            if (brid.DistanceTo(t) <= Epsilon)
            {
                return true;
            }
        }

        return false;
    }

    // ---- Izvještaj -------------------------------------------------------------------------------------------

    private static void Zaglavlje(StringBuilder sb)
    {
        sb.AppendLine("# N5.7 — Inventar pretrage NFP raspoređivača (sonda + predfiltar ON/OFF)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} — `NfpSearchProbeTests` (trait `Mjerenje`). Produkcija nije mijenjana; NFP parovi C1. Razmak {Razmak:0} mm, margina {Margina:0} mm, kutovi [0°, 90°]. Jedno pokretanje."));
        sb.AppendLine();
        sb.AppendLine("Faze po komadu i kutu: **1** NFP-ovi (dohvat + pomak + bridovi) · **2a** vrhovi NFP-ova · **2b** NFP × rub IFP-a · **2c** NFP × NFP · **3** dedup + sort · **4** valjanost (redom do prvog valjanog).");
        sb.AppendLine();
        sb.AppendLine("Sonda je privremeni mjerni alat (1:1 prijepis produkcije + brojači) i vrijedi samo uz prolaz gatea M1 (dno dokumenta). *Sonda ms* uključuje trošak brojača; *produkcija ms* je neinstrumentirani `Arrange`.");
        sb.AppendLine();
        sb.AppendLine("| skup | predfiltar | ishod | gate | produkcija [ms] | sonda [ms] | 1 NFP [ms] | 2a [ms] | 2b [ms] | **2c [ms]** | 3 [ms] | **4 [ms]** | NFP × NFP: parova → AABB → testova bridova → točaka | kandidata: sirovih (2a / 2b / 2c) → nakon dedupa | faza 4: provjerenih (od toga 2c) → PIP → udaljenosti | udio provjerenih među kandidatima |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
    }

    private static void SazetakRed(StringBuilder sb, string naziv, bool prefilter, SheetArrangeResult produkcija, double msProdukcija, double msSonda, string? gate, List<Komad> k)
    {
        sb.AppendLine(FormattableString.Invariant(
            $"| {naziv} | {(prefilter ? "ON" : "OFF")} | {produkcija.Outcome}, {produkcija.Placements.Count} | {(gate is null ? "✓" : "✗")} | {msProdukcija:0} | {msSonda:0} | {k.Sum(x => x.MsNfp):0} | {k.Sum(x => x.Ms2a):0} | {k.Sum(x => x.Ms2b):0} | **{k.Sum(x => x.Ms2c):0}** | {k.Sum(x => x.MsDedup):0} | **{k.Sum(x => x.MsValjanost):0}** | {k.Sum(x => x.Parova)} → {k.Sum(x => x.ParovaAabb)} → {k.Sum(x => x.TestovaBridova2c):N0} → {k.Sum(x => x.Tocaka2c):N0} | {k.Sum(x => x.Sirovih):N0} ({k.Sum(x => x.Tocaka2a):N0} / {k.Sum(x => x.Tocaka2b):N0} / {k.Sum(x => x.Tocaka2c):N0}) → {k.Sum(x => x.NakonDedupa):N0} | {k.Sum(x => x.Provjerenih):N0} ({k.Sum(x => x.Provjerenih2c):N0}) → {k.Sum(x => x.Pip):N0} → {k.Sum(x => x.Udaljenosti):N0} | {Udio(k.Sum(x => x.Provjerenih), k.Sum(x => x.NakonDedupa))} |"));
    }

    private static void RastTablica(StringBuilder sb, string naziv, List<Komad> komadi)
    {
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant($"## Rast s brojem postavljenih komada — {naziv}, predfiltar ON"));
        sb.AppendLine();
        sb.AppendLine("| k | NFP | parova → AABB | testova bridova 2c | točaka 2c | nakon dedupa | provjerenih (2c) | PIP | 2c [ms] | 4 [ms] | ukupno komad [ms] |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|");
        foreach (var k in komadi)
        {
            sb.AppendLine(FormattableString.Invariant(
                $"| {k.K} | {k.Nfp} | {k.Parova} → {k.ParovaAabb} | {k.TestovaBridova2c:N0} | {k.Tocaka2c:N0} | {k.NakonDedupa:N0} | {k.Provjerenih:N0} ({k.Provjerenih2c:N0}) | {k.Pip:N0} | {k.Ms2c:0.#} | {k.MsValjanost:0.#} | {k.MsUkupno:0.#} |"));
        }
    }

    private static string CsvRed(string naziv, bool prefilter, Komad k)
        => FormattableString.Invariant(
            $"{naziv};{(prefilter ? "ON" : "OFF")};{k.K};{k.Id};{k.Nfp};{k.Parova};{k.ParovaAabb};{k.TestovaBridova2c};{k.Tocaka2c};{k.Tocaka2a};{k.TestovaBridova2b};{k.Tocaka2b};{k.Sirovih};{k.NakonDedupa};{k.Provjerenih};{k.Provjerenih2c};{k.Pip};{k.Udaljenosti};{k.MsNfp:0.###};{k.Ms2a:0.###};{k.Ms2b:0.###};{k.Ms2c:0.###};{k.MsDedup:0.###};{k.MsValjanost:0.###};{k.MsUkupno:0.###}");

    private static string Udio(double dio, double ukupno)
        => ukupno <= 0.0 ? "—" : FormattableString.Invariant($"{100.0 * dio / ukupno:0.##} %");

    // ---- Ulazi -----------------------------------------------------------------------------------------------

    private sealed record Dio(Guid Id, IReadOnlyList<Contour> Konture, int Komada);

    /// <summary>Isti skupovi kao N5.6; ON/OFF (M3) samo za sub + fi55 i K.</summary>
    // ---- P3 — kvaliteta NFP rasporeda (opisno mjerenje; algoritmi se NE mijenjaju) ---------------------------------

    private const double P3Celija = 5.0;
    private const double P3Tetiva = 0.05;

    /// <summary>
    /// P3: NFP (lijeni paralelni izvor, produkcijski put) i Row (referenca) na istim skupovima. Mjere: smješteno,
    /// površina metala, gabarit rasporeda (unija okvira svih postavljenih, uključujući fiksne), iskorištenje gabarita,
    /// najviši MaxY, i prazne zone na rasteru 5 mm — ODVOJENO unutar gabarita i izvan njega (ostatak korisne plohe).
    /// Bez praga; test samo zapisuje izvještaj.
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void KvalitetaP3_NfpIRow_Mjerenje()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "P3-KVALITETA-NFP.md");

        var skupovi = new List<(string Naziv, List<Dio> Dijelovi, Aabb Ploha, Dio? Prepreka, Point2 KutPrepreke)>();
        foreach (var (naziv, dijelovi, ploha, _) in Skupovi())
        {
            skupovi.Add((naziv, dijelovi, ploha, null, Point2.Origin));
        }

        skupovi.Add((
            "LUBANJA — 3 + 12 utora + 2 sub",
            [Dxf("LUBANJA_VW_200x190.dxf", 3), Oblik("std.slot", 12, ("length", 60.0), ("width", 15.0)), Dxf("sub_93x51.dxf", 2)],
            Ploha(1500.0, 500.0),
            null,
            Point2.Origin));
        skupovi.Add((
            "K + fiksni blok 300 × 300 usred lima",
            KatalogKomadi(),
            Ploha(1000.0, 1000.0),
            Oblik("std.rectangle", 0, ("width", 300.0), ("height", 300.0), ("corner", 0.0)),
            new Point2(350.0, 350.0)));
        skupovi.Add((
            "52 DXF-a",
            [.. Directory.GetFiles(IntegrationChain.ByVendor("DXF"), "*.dxf", SearchOption.TopDirectoryOnly)
                .Order(StringComparer.OrdinalIgnoreCase)
                .Select(p => Dxf("DXF/" + Path.GetFileName(p), 1))],
            new Aabb(Margina, Margina, 8000.0 - Margina, 4000.0 - Margina),
            null,
            Point2.Origin));

        var tablice = new P3Tablice();
        foreach (var (naziv, dijelovi, ploha, prepreka, kutPrepreke) in skupovi)
        {
            var (ulaz, priprema, konture) = P3Ulaz(dijelovi, ploha, prepreka, kutPrepreke);

            var sw = Stopwatch.StartNew();
            var producent = new PreparedNfpSetBuilder(new NestingGeometryService(Resolver(), Pipeline()), new NestingCollisionService());
            var izvor = producent.CreateLazyProvider(producent.ResolveVariants(priprema, CancellationToken.None), paralelno: true);
            var nfp = new NfpSheetArrangeStrategy().Arrange(ulaz, izvor, null, CancellationToken.None);
            var msNfp = sw.Elapsed.TotalMilliseconds;

            sw.Restart();
            var row = new RowSheetArrangeStrategy().Arrange(ulaz);
            var msRow = sw.Elapsed.TotalMilliseconds;

            P3Redak(tablice, naziv, "NFP", ulaz, konture, nfp, msNfp);
            P3Redak(tablice, naziv, "Row", ulaz, konture, row, msRow);
            File.WriteAllText(izvjestaj, P3Izvjestaj(tablice));
        }

        File.WriteAllText(izvjestaj, P3Izvjestaj(tablice));
        File.Exists(izvjestaj).ShouldBeTrue();
    }

    private sealed class P3Tablice
    {
        public StringBuilder Osnovno { get; } = new();

        public StringBuilder Rupe { get; } = new();

        public StringBuilder Sazetak { get; } = new();

        public StringBuilder Zatvorene { get; } = new();

        public StringBuilder Spustanje { get; } = new();
    }

    /// <summary>Zatvorena zona s prefiks-sumom svojih ćelija (test punog pravokutnika).</summary>
    private sealed class P3Zona
    {
        private readonly int[] _ps;
        private readonly int _w;
        private readonly int _h;
        private readonly double _c;

        public P3Zona(double povrsina, Aabb okvir, double kvadrat, int[] ps, int w, int h, double c)
        {
            Povrsina = povrsina;
            Okvir = okvir;
            Kvadrat = kvadrat;
            _ps = ps;
            _w = w;
            _h = h;
            _c = c;
        }

        public double Povrsina { get; }

        public Aabb Okvir { get; }

        public double Kvadrat { get; }

        public bool StaneNajmanji { get; set; }

        /// <summary>
        /// Najniži mogući gornji rub (Y, mm) punog pravokutnika ćelija <paramref name="sirina"/> × <paramref name="visina"/>
        /// (već uključuje S) u ovoj zoni, u orijentaciji 0° ili 90°; <c>null</c> ako ne stane.
        /// </summary>
        public double? NajnizaGornja(double sirina, double visina)
        {
            var a = (int)Math.Ceiling(sirina / _c);
            var b = (int)Math.Ceiling(visina / _c);
            var prvi = Najniza(a, b);
            var drugi = Najniza(b, a);
            return prvi is null ? drugi : drugi is null ? prvi : Math.Min(prvi.Value, drugi.Value);
        }

        private double? Najniza(int sw, int sh)
        {
            if (sw > _w || sh > _h)
            {
                return null;
            }

            for (var j = 0; j + sh <= _h; j++)
            {
                for (var i = 0; i + sw <= _w; i++)
                {
                    var zbroj = _ps[((j + sh) * (_w + 1)) + i + sw] - _ps[(j * (_w + 1)) + i + sw] - _ps[((j + sh) * (_w + 1)) + i] + _ps[(j * (_w + 1)) + i];
                    if (zbroj == sw * sh)
                    {
                        return Okvir.MinY + ((j + sh) * _c);
                    }
                }
            }

            return null;
        }
    }


    /// <summary>
    /// P3 (treći prolaz): gornja granica spuštanja vrha BEZ lančanja. Za k = 1, 2, … gornjih komada (po MaxY) traži
    /// se raspodjela na RAZLIČITE postojeće zatvorene zone (svaka zona najviše jedan komad; zone se ne mijenjaju
    /// premještajem) tako da svaki premješteni komad u zoni ima gornji rub ≤ MaxY najvišeg preostalog komada.
    /// Fiksni se ne premještaju. Vraća najniži tako dokazivi MaxY.
    /// </summary>
    private static (double NoviMaxY, int Premjesteno, string Blokira) P3Spustanje(List<(Aabb Okvir, bool Fiksni)> komadi, List<P3Zona> zone)
    {
        var poVrhu = komadi.OrderByDescending(x => x.Okvir.MaxY).ToList();
        var najbolji = poVrhu[0].Okvir.MaxY;
        var najboljiK = 0;
        var granica = Math.Min(zone.Count, poVrhu.Count - 1);

        // Najniži gornji rub komada p u zoni z (okvir + S; komad je S/2 ispod gornjeg ruba pravokutnika).
        var vrh = new double?[granica][];
        for (var p = 0; p < granica; p++)
        {
            vrh[p] = new double?[zone.Count];
            for (var z = 0; z < zone.Count; z++)
            {
                var gornja = zone[z].NajnizaGornja(poVrhu[p].Okvir.Width + Razmak, poVrhu[p].Okvir.Height + Razmak);
                vrh[p][z] = gornja is null ? null : gornja.Value - (Razmak / 2.0);
            }
        }

        for (var k = 1; k <= granica; k++)
        {
            if (poVrhu[k - 1].Fiksni)
            {
                break;
            }

            var prag = poVrhu[k].Okvir.MaxY;
            var par = new int[zone.Count];
            Array.Fill(par, -1);
            var upareno = 0;
            for (var p = 0; p < k; p++)
            {
                if (Upari(p, new bool[zone.Count]))
                {
                    upareno++;
                }
            }

            if (upareno == k && prag < najbolji)
            {
                najbolji = prag;
                najboljiK = k;
            }

            bool Upari(int p, bool[] vidjeno)
            {
                for (var z = 0; z < zone.Count; z++)
                {
                    if (vidjeno[z] || vrh[p][z] is not { } v || v > prag + 1e-9)
                    {
                        continue;
                    }

                    vidjeno[z] = true;
                    if (par[z] < 0 || Upari(par[z], vidjeno))
                    {
                        par[z] = p;
                        return true;
                    }
                }

                return false;
            }
        }

        var sljedeci = poVrhu[najboljiK];
        var blokira = FormattableString.Invariant(
            $"{najboljiK + 1}. odozgo: {sljedeci.Okvir.Width:0} × {sljedeci.Okvir.Height:0}, MaxY {sljedeci.Okvir.MaxY:0.#}{(sljedeci.Fiksni ? " (fiksni)" : string.Empty)}");
        return (najbolji, najboljiK, blokira);
    }


    private static string P3Izvjestaj(P3Tablice tablice)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# P3 — kvaliteta NFP rasporeda (opisno, bez praga; algoritmi nepromijenjeni)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}. Razmak {Razmak:0}, margina {Margina:0}, kutovi [0°, 90°]. NFP = lijeni paralelni izvor (produkcijski put), Row = referenca. Debugger: {(Debugger.IsAttached ? "DA" : "ne")}, Server GC: {(System.Runtime.GCSettings.IsServerGC ? "DA" : "ne")}."));
        sb.AppendLine();
        sb.AppendLine("**Definicije.**");
        sb.AppendLine();
        sb.AppendLine("- *Gabarit rasporeda* = unija okvira metala SVIH postavljenih komada (kandidati + fiksni), u koordinatama lima.");
        sb.AppendLine("- *Metal* = površina vanjskih obrisa minus rupe (lukovi tesselirani 0,05 mm). *Iskorištenje gabarita* = metal svih postavljenih / površina gabarita.");
        sb.AppendLine(FormattableString.Invariant(
            $"- *Raster* {P3Celija:0} mm preko korisne plohe; ćelija je ZAUZETA ako joj je središte unutar vanjskog obrisa nekog komada ili najviše S/2 = {Razmak / 2.0:0.#} mm od njega (svaki komad posjeduje pola obveznog razmaka, pa razmak nije rupa). Rupe UNUTAR komada broje se kao zauzete."));
        sb.AppendLine("- *Unutar gabarita* = slobodne ćelije sa središtem u gabaritu; *izvan* = ostatak korisne plohe. Zone = 4-povezane komponente slobodnih ćelija, svaka unutar svog područja (zona ne prelazi granicu gabarita).");
        sb.AppendLine("- *Najveći prazni kvadrat* = stranica najvećeg kvadrata slobodnih ćelija u području (donja granica na rasteru).");
        sb.AppendLine("- *Otvoreno / zatvoreno* (drugi prolaz): slobodne ćelije povezuju se 4-susjedstvom preko CIJELE korisne plohe (granica gabarita ih ne dijeli). Komponenta s barem jednom ćelijom izvan gabarita je OTVORENA (spojena s ostatkom lima; broji se samo njezin dio unutar gabarita); komponenta potpuno unutar gabarita je ZATVORENA (omeđena komadima i/ili rubom plohe).");
        sb.AppendLine("- *Najmanji komad skupa* = kandidat s najmanjim okvirom pod 0°. *Stane* = u zatvorenoj zoni postoji pun pravokutnik ćelija veličine (okvir + S) u jednoj od orijentacija 0°/90° (gabaritno, na rasteru ±1 ćelija; stvarni oblik komada se ne provjerava).");
        sb.AppendLine();
        sb.AppendLine("## Osnovno");
        sb.AppendLine();
        sb.AppendLine("| skup | strategija | ishod | smješteno | vrijeme [s] | metal kand. [cm²] | gabarit [mm] | iskorištenje gabarita | najviši MaxY | najveći MaxX |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|");
        sb.Append(tablice.Osnovno);
        sb.AppendLine();
        sb.AppendLine("## Prazne zone (raster 5 mm)");
        sb.AppendLine();
        sb.AppendLine("| skup | strategija | područje | površina područja [cm²] | slobodno [cm²] | slobodno udio | zona | 3 najveće zone [cm² (š × v mm)] | najveći prazni kvadrat [mm] |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|");
        sb.Append(tablice.Rupe);
        sb.AppendLine();
        sb.AppendLine("## Otvoreno i zatvoreno unutar gabarita (drugi prolaz)");
        sb.AppendLine();
        sb.AppendLine("| skup | strategija | najmanji komad (okvir) [mm] | slobodno unutar gabarita [cm²] | otvoreno [cm²] | zatvoreno [cm²] | zatvorenih zona | zatvorenih gdje stane najmanji: broj / cm² |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|");
        sb.Append(tablice.Sazetak);
        sb.AppendLine();
        sb.AppendLine("## Zatvorene zone — 5 najvećih po rasporedu");
        sb.AppendLine();
        sb.AppendLine("| skup | strategija | # | površina [cm²] | okvir š × v [mm] | najveća dimenzija [mm] | najveći prazni kvadrat [mm] | stane najmanji |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|");
        sb.Append(tablice.Zatvorene);
        sb.AppendLine();
        sb.AppendLine("## Spuštanje vrha u postojeće zatvorene zone (treći prolaz, gornja granica bez lančanja)");
        sb.AppendLine();
        sb.AppendLine("Za k = 1, 2, … gornjih komada (po MaxY) traži se raspodjela na RAZLIČITE postojeće zatvorene zone u koje stane najmanji komad (svaka zona najviše jedan komad; zona se ne mijenja premještajem; ispražnjeni prostor se ne koristi). Premješteni komad mora u zoni imati gornji rub ≤ MaxY najvišeg preostalog komada (okvir + S, 0° ili 90°, raster ±1 ćelija). Fiksni se ne premještaju. *Novi MaxY* = najniži tako dokazivi; *blokira* = najviši komad koji u toj granici ostaje.");
        sb.AppendLine();
        sb.AppendLine("| skup | strategija | iskoristivih zatvorenih zona | stari MaxY | najbolji novi MaxY | premješteno komada | smanjenje [mm] | visina gabarita [mm] | smanjenje visine | blokira |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|");
        sb.Append(tablice.Spustanje);
        return sb.ToString();
    }

    private static (SheetArrangeInput Ulaz, NfpPreparationInput Priprema, Dictionary<Guid, IReadOnlyList<Contour>> Konture) P3Ulaz(
        List<Dio> dijelovi, Aabb ploha, Dio? prepreka, Point2 kutPrepreke)
    {
        List<Dio> svi = prepreka is null ? dijelovi : [.. dijelovi, prepreka];
        var konture = svi.ToDictionary(d => d.Id, d => d.Konture);
        var lim = Guid.NewGuid();
        var placements = dijelovi
            .SelectMany(d => Enumerable.Repeat(d.Id, d.Komada))
            .Select(id => new Placement { PartId = id, SheetId = lim })
            .ToList();
        var okviri = new Dictionary<SheetArrangeOrientationKey, Aabb>();
        foreach (var p in placements)
        {
            foreach (var kut in Kutovi)
            {
                okviri[new SheetArrangeOrientationKey(p.Id, kut)] =
                    PlacementOrientation.Bounds(p with { Position = Point2.Origin, RotationDegrees = kut }, konture[p.PartId])!.Value;
            }
        }

        var fiksni = new List<Placement>();
        if (prepreka is not null)
        {
            var f = PlacementOrientation.MoveTo(new Placement { PartId = prepreka.Id, SheetId = lim }, prepreka.Konture, kutPrepreke);
            okviri[new SheetArrangeOrientationKey(f.Id, 0.0)] =
                PlacementOrientation.Bounds(f with { Position = Point2.Origin }, prepreka.Konture)!.Value;
            fiksni.Add(f);
        }

        var ulaz = new SheetArrangeInput
        {
            UsableSheetBounds = ploha,
            SpacingBetweenPartsMm = Razmak,
            AllowedRotationsDegrees = Kutovi,
            Placements = placements,
            OrientedBounds = okviri,
            Fixed = fiksni,
        };
        var priprema = new NfpPreparationInput
        {
            Parts = [.. svi.Select(d => new NfpPartContours { PartId = d.Id, Contours = d.Konture })],
            RotationsDegrees = Kutovi,
            Options = new NestingGeometryOptions
            {
                SpacingBetweenPartsMm = Razmak,
                TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
            },
        };
        return (ulaz, priprema, konture);
    }

    private static void P3Redak(
        P3Tablice tablice,
        string naziv,
        string strategija,
        SheetArrangeInput ulaz,
        Dictionary<Guid, IReadOnlyList<Contour>> konture,
        SheetArrangeResult rezultat,
        double ms)
    {
        if (rezultat.Outcome != SheetArrangeOutcome.Success)
        {
            tablice.Osnovno.AppendLine(FormattableString.Invariant(
                $"| {naziv} | {strategija} | {rezultat.Outcome} | {rezultat.Placements.Count} / {ulaz.Placements.Count} | {ms / 1000.0:0.0} | — | — | — | — | — |"));
            tablice.Rupe.AppendLine(FormattableString.Invariant($"| {naziv} | {strategija} | — | — | — | — | — | — | — |"));
            tablice.Sazetak.AppendLine(FormattableString.Invariant($"| {naziv} | {strategija} | — | — | — | — | — | — |"));
            tablice.Spustanje.AppendLine(FormattableString.Invariant($"| {naziv} | {strategija} | — | — | — | — | — | — | — | — |"));
            return;
        }

        var postavljeni = rezultat.Placements.Concat(ulaz.Fixed).ToList();
        var kandidati = rezultat.Placements.Select(p => p.Id).ToHashSet();
        var metalKandidata = 0.0;
        var metalSvih = 0.0;
        var prsteni = new List<List<Point2>>();
        var komadi = new List<(Aabb Okvir, bool Fiksni)>();
        Aabb? gabarit = null;
        foreach (var p in postavljeni)
        {
            var t = new PlacementTransform(p);
            var metal = 0.0;
            Aabb? okvirKomada = null;
            foreach (var c in konture[p.PartId])
            {
                if (c.Kind is not (ContourKind.Outer or ContourKind.Hole))
                {
                    continue;
                }

                var prsten = P3Prsten(c, t);
                var a = Math.Abs(MathUtil.SignedArea(prsten));
                metal += c.Kind == ContourKind.Outer ? a : -a;
                if (c.Kind == ContourKind.Outer)
                {
                    prsteni.Add(prsten);
                    var okvir = Aabb.FromPoints(prsten);
                    gabarit = gabarit is { } g ? g.Union(okvir) : okvir;
                    okvirKomada = okvirKomada is { } ok ? ok.Union(okvir) : okvir;
                }
            }

            komadi.Add((okvirKomada!.Value, !kandidati.Contains(p.Id)));
            metalSvih += metal;
            if (kandidati.Contains(p.Id))
            {
                metalKandidata += metal;
            }
        }

        var gab = gabarit!.Value;
        var fiksnih = ulaz.Fixed.Count > 0 ? FormattableString.Invariant($" (+{ulaz.Fixed.Count} fiksni)") : string.Empty;
        tablice.Osnovno.AppendLine(FormattableString.Invariant(
            $"| {naziv} | {strategija} | {rezultat.Outcome} | {rezultat.Placements.Count} / {ulaz.Placements.Count}{fiksnih} | {ms / 1000.0:0.0} | {metalKandidata / 100.0:N0} | {gab.Width:0} × {gab.Height:0} | {metalSvih / (gab.Width * gab.Height):P1} | {gab.MaxY:0.#} | {gab.MaxX:0.#} |"));

        var raster = new P3Raster(ulaz.UsableSheetBounds, P3Celija);
        foreach (var prsten in prsteni)
        {
            raster.Ispuni(prsten);
            raster.Obrub(prsten, Razmak / 2.0);
        }

        for (var podrucje = 0; podrucje < 2; podrucje++)
        {
            var unutra = podrucje == 0;
            var (povrsina, slobodno, zone, kvadrat) = raster.Zone(gab, unutra);
            var najvece = string.Join("; ", zone.Take(3).Select(z => FormattableString.Invariant($"{z.Povrsina / 100.0:N0} ({z.Okvir.Width:0} × {z.Okvir.Height:0})")));
            tablice.Rupe.AppendLine(FormattableString.Invariant(
                $"| {naziv} | {strategija} | {(unutra ? "unutar gabarita" : "izvan gabarita")} | {povrsina / 100.0:N0} | {slobodno / 100.0:N0} | {(povrsina > 0.0 ? slobodno / povrsina : 0.0):P1} | {zone.Count} | {(najvece.Length == 0 ? "—" : najvece)} | {kvadrat:0} |"));
        }

        var najmanji = ulaz.Placements
            .Select(p => ulaz.OrientedBounds[new SheetArrangeOrientationKey(p.Id, 0.0)])
            .MinBy(o => o.Width * o.Height);
        var (otvoreno, zatvoreno, zatvorene) = raster.OtvorenoZatvoreno(gab, najmanji.Width + Razmak, najmanji.Height + Razmak);
        var iskoristive = zatvorene.Where(zona => zona.StaneNajmanji).ToList();
        tablice.Sazetak.AppendLine(FormattableString.Invariant(
            $"| {naziv} | {strategija} | {najmanji.Width:0.#} × {najmanji.Height:0.#} | {(otvoreno + zatvoreno) / 100.0:N0} | {otvoreno / 100.0:N0} ({(otvoreno + zatvoreno > 0.0 ? otvoreno / (otvoreno + zatvoreno) : 0.0):P1}) | {zatvoreno / 100.0:N0} ({(otvoreno + zatvoreno > 0.0 ? zatvoreno / (otvoreno + zatvoreno) : 0.0):P1}) | {zatvorene.Count} | {iskoristive.Count} / {iskoristive.Sum(zona => zona.Povrsina) / 100.0:N1} |"));
        for (var n = 0; n < Math.Min(5, zatvorene.Count); n++)
        {
            var z = zatvorene[n];
            tablice.Zatvorene.AppendLine(FormattableString.Invariant(
                $"| {naziv} | {strategija} | {n + 1} | {z.Povrsina / 100.0:N1} | {z.Okvir.Width:0} × {z.Okvir.Height:0} | {Math.Max(z.Okvir.Width, z.Okvir.Height):0} | {z.Kvadrat:0} | {(z.StaneNajmanji ? "da" : "ne")} |"));
        }

        if (iskoristive.Count == 0)
        {
            tablice.Spustanje.AppendLine(FormattableString.Invariant(
                $"| {naziv} | {strategija} | 0 | {gab.MaxY:0.#} | {gab.MaxY:0.#} | 0 | 0 | {gab.Height:0} → {gab.Height:0} | 0,0 % | nema iskoristivih zatvorenih zona |"));
            return;
        }

        var (noviMaxY, premjesteno, blokira) = P3Spustanje(komadi, iskoristive);
        var novaVisina = noviMaxY - gab.MinY;
        tablice.Spustanje.AppendLine(FormattableString.Invariant(
            $"| {naziv} | {strategija} | {iskoristive.Count} | {gab.MaxY:0.#} | {noviMaxY:0.#} | {premjesteno} | {gab.MaxY - noviMaxY:0.#} | {gab.Height:0} → {novaVisina:0} | {(gab.Height - novaVisina) / gab.Height:P1} | {blokira} |"));
    }

    private static List<Point2> P3Prsten(Contour c, PlacementTransform t)
    {
        var tocke = new List<Point2>();
        foreach (var izvorni in c.Polyline)
        {
            var s = t.Apply(izvorni);
            if (s is ArcSeg luk)
            {
                var p = Tessellation.TessellateArc(luk, P3Tetiva);
                for (var i = 0; i + 1 < p.Count; i++)
                {
                    tocke.Add(p[i]);
                }
            }
            else
            {
                tocke.Add(s.StartPoint);
            }
        }

        return tocke;
    }

    /// <summary>Raster zauzetosti korisne plohe (samo za P3 mjerenje).</summary>
    private sealed class P3Raster
    {
        private readonly double _x0;
        private readonly double _y0;
        private readonly double _c;
        private readonly int _nx;
        private readonly int _ny;
        private readonly bool[] _zauzeto;

        public P3Raster(Aabb ploha, double celija)
        {
            _x0 = ploha.MinX;
            _y0 = ploha.MinY;
            _c = celija;
            _nx = (int)Math.Floor(ploha.Width / celija);
            _ny = (int)Math.Floor(ploha.Height / celija);
            _zauzeto = new bool[_nx * _ny];
        }

        private double Cx(int i) => _x0 + ((i + 0.5) * _c);

        private double Cy(int j) => _y0 + ((j + 0.5) * _c);

        /// <summary>Unutrašnjost prstena (scanline kroz središta ćelija, pravilo parnosti).</summary>
        public void Ispuni(List<Point2> prsten)
        {
            var okvir = Aabb.FromPoints(prsten);
            var j0 = Math.Max(0, (int)Math.Floor(((okvir.MinY - _y0) / _c) - 0.5));
            var j1 = Math.Min(_ny - 1, (int)Math.Ceiling(((okvir.MaxY - _y0) / _c) - 0.5));
            var xs = new List<double>();
            for (var j = j0; j <= j1; j++)
            {
                var y = Cy(j);
                xs.Clear();
                for (var k = 0; k < prsten.Count; k++)
                {
                    var a = prsten[k];
                    var b = prsten[(k + 1) % prsten.Count];
                    if ((a.Y <= y) != (b.Y <= y))
                    {
                        xs.Add(a.X + ((y - a.Y) / (b.Y - a.Y) * (b.X - a.X)));
                    }
                }

                xs.Sort();
                for (var k = 0; k + 1 < xs.Count; k += 2)
                {
                    var i0 = Math.Max(0, (int)Math.Ceiling(((xs[k] - _x0) / _c) - 0.5));
                    var i1 = Math.Min(_nx - 1, (int)Math.Floor(((xs[k + 1] - _x0) / _c) - 0.5));
                    for (var i = i0; i <= i1; i++)
                    {
                        _zauzeto[(j * _nx) + i] = true;
                    }
                }
            }
        }

        /// <summary>Pojas širine <paramref name="d"/> oko granice prstena (pola obveznog razmaka).</summary>
        public void Obrub(List<Point2> prsten, double d)
        {
            for (var k = 0; k < prsten.Count; k++)
            {
                var a = prsten[k];
                var b = prsten[(k + 1) % prsten.Count];
                var i0 = Math.Max(0, (int)Math.Floor(((Math.Min(a.X, b.X) - d - _x0) / _c) - 0.5));
                var i1 = Math.Min(_nx - 1, (int)Math.Ceiling(((Math.Max(a.X, b.X) + d - _x0) / _c) - 0.5));
                var j0 = Math.Max(0, (int)Math.Floor(((Math.Min(a.Y, b.Y) - d - _y0) / _c) - 0.5));
                var j1 = Math.Min(_ny - 1, (int)Math.Ceiling(((Math.Max(a.Y, b.Y) + d - _y0) / _c) - 0.5));
                for (var j = j0; j <= j1; j++)
                {
                    for (var i = i0; i <= i1; i++)
                    {
                        if (!_zauzeto[(j * _nx) + i] && MjernaGeometrija.DoDuzine(new Point2(Cx(i), Cy(j)), a, b) <= d)
                        {
                            _zauzeto[(j * _nx) + i] = true;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Slobodne ćelije UNUTAR gabarita podijeljene na otvorene (4-povezane, preko cijele plohe, s barem jednom
        /// slobodnom ćelijom izvan gabarita) i zatvorene (komponenta potpuno unutar gabarita). Za zatvorene: površina,
        /// okvir, najveći prazni kvadrat i stane li pravokutnik <paramref name="sirina"/> × <paramref name="visina"/>
        /// (okvir komada + S, u obje orijentacije).
        /// </summary>
        public (double Otvoreno, double Zatvoreno, List<P3Zona> Zatvorene) OtvorenoZatvoreno(Aabb gabarit, double sirina, double visina)
        {
            var unutra = new bool[_zauzeto.Length];
            for (var j = 0; j < _ny; j++)
            {
                for (var i = 0; i < _nx; i++)
                {
                    unutra[(j * _nx) + i] = gabarit.Contains(new Point2(Cx(i), Cy(j)));
                }
            }

            var otvoreno = 0.0;
            var zatvoreno = 0.0;
            var zatvorene = new List<P3Zona>();
            var posjeceno = new bool[_zauzeto.Length];
            var red = new Queue<int>();
            var celije = new List<int>();
            for (var start = 0; start < _zauzeto.Length; start++)
            {
                if (_zauzeto[start] || posjeceno[start])
                {
                    continue;
                }

                posjeceno[start] = true;
                red.Enqueue(start);
                celije.Clear();
                var izvan = false;
                while (red.Count > 0)
                {
                    var k = red.Dequeue();
                    celije.Add(k);
                    izvan |= !unutra[k];
                    var i = k % _nx;
                    var j = k / _nx;
                    if (i > 0) { Posjeti(k - 1); }
                    if (i + 1 < _nx) { Posjeti(k + 1); }
                    if (j > 0) { Posjeti(k - _nx); }
                    if (j + 1 < _ny) { Posjeti(k + _nx); }
                }

                if (izvan)
                {
                    otvoreno += celije.Count(x => unutra[x]) * _c * _c;
                    continue;
                }

                zatvoreno += celije.Count * _c * _c;
                var zona = Zatvorena(celije);
                zona.StaneNajmanji = zona.NajnizaGornja(sirina, visina) is not null;
                zatvorene.Add(zona);
            }

            zatvorene.Sort((x, y) => y.Povrsina.CompareTo(x.Povrsina));
            return (otvoreno, zatvoreno, zatvorene);

            void Posjeti(int k)
            {
                if (!_zauzeto[k] && !posjeceno[k])
                {
                    posjeceno[k] = true;
                    red.Enqueue(k);
                }
            }
        }

        private P3Zona Zatvorena(List<int> celije)
        {
            int minI = int.MaxValue, minJ = int.MaxValue, maxI = int.MinValue, maxJ = int.MinValue;
            foreach (var k in celije)
            {
                minI = Math.Min(minI, k % _nx);
                maxI = Math.Max(maxI, k % _nx);
                minJ = Math.Min(minJ, k / _nx);
                maxJ = Math.Max(maxJ, k / _nx);
            }

            var w = maxI - minI + 1;
            var h = maxJ - minJ + 1;
            var maska = new bool[w * h];
            foreach (var k in celije)
            {
                maska[(((k / _nx) - minJ) * w) + ((k % _nx) - minI)] = true;
            }

            // Prefiks-suma za test punog pravokutnika; DP za najveći kvadrat.
            var ps = new int[(w + 1) * (h + 1)];
            var dp = new int[w * h];
            var kvadrat = 0;
            for (var j = 0; j < h; j++)
            {
                for (var i = 0; i < w; i++)
                {
                    var m = maska[(j * w) + i] ? 1 : 0;
                    ps[((j + 1) * (w + 1)) + i + 1] = m + ps[(j * (w + 1)) + i + 1] + ps[((j + 1) * (w + 1)) + i] - ps[(j * (w + 1)) + i];
                    if (m == 1)
                    {
                        dp[(j * w) + i] = i == 0 || j == 0 ? 1 : 1 + Math.Min(dp[(j * w) + i - 1], Math.Min(dp[((j - 1) * w) + i], dp[((j - 1) * w) + i - 1]));
                        kvadrat = Math.Max(kvadrat, dp[(j * w) + i]);
                    }
                }
            }

            return new P3Zona(
                celije.Count * _c * _c,
                new Aabb(_x0 + (minI * _c), _y0 + (minJ * _c), _x0 + ((maxI + 1) * _c), _y0 + ((maxJ + 1) * _c)),
                kvadrat * _c,
                ps,
                w,
                h,
                _c);
        }

        /// <summary>Područje (unutar ili izvan gabarita): površina, slobodno, zone silazno po površini, najveći prazni kvadrat [mm].</summary>
        public (double Povrsina, double Slobodno, List<(double Povrsina, Aabb Okvir)> Zone, double Kvadrat) Zone(Aabb gabarit, bool unutra)
        {
            var uPodrucju = new bool[_zauzeto.Length];
            var povrsina = 0.0;
            var slobodno = 0.0;
            for (var j = 0; j < _ny; j++)
            {
                for (var i = 0; i < _nx; i++)
                {
                    if (gabarit.Contains(new Point2(Cx(i), Cy(j))) != unutra)
                    {
                        continue;
                    }

                    povrsina += _c * _c;
                    if (!_zauzeto[(j * _nx) + i])
                    {
                        uPodrucju[(j * _nx) + i] = true;
                        slobodno += _c * _c;
                    }
                }
            }

            var zone = new List<(double Povrsina, Aabb Okvir)>();
            var posjeceno = new bool[_zauzeto.Length];
            var red = new Queue<int>();
            for (var start = 0; start < uPodrucju.Length; start++)
            {
                if (!uPodrucju[start] || posjeceno[start])
                {
                    continue;
                }

                posjeceno[start] = true;
                red.Enqueue(start);
                int n = 0, minI = int.MaxValue, minJ = int.MaxValue, maxI = int.MinValue, maxJ = int.MinValue;
                while (red.Count > 0)
                {
                    var k = red.Dequeue();
                    var i = k % _nx;
                    var j = k / _nx;
                    n++;
                    minI = Math.Min(minI, i);
                    maxI = Math.Max(maxI, i);
                    minJ = Math.Min(minJ, j);
                    maxJ = Math.Max(maxJ, j);
                    if (i > 0) { Posjeti(k - 1); }
                    if (i + 1 < _nx) { Posjeti(k + 1); }
                    if (j > 0) { Posjeti(k - _nx); }
                    if (j + 1 < _ny) { Posjeti(k + _nx); }
                }

                zone.Add((n * _c * _c, new Aabb(_x0 + (minI * _c), _y0 + (minJ * _c), _x0 + ((maxI + 1) * _c), _y0 + ((maxJ + 1) * _c))));
            }

            zone.Sort((a, b) => b.Povrsina.CompareTo(a.Povrsina));

            var dp = new int[_zauzeto.Length];
            var najveci = 0;
            for (var j = 0; j < _ny; j++)
            {
                for (var i = 0; i < _nx; i++)
                {
                    var k = (j * _nx) + i;
                    if (!uPodrucju[k])
                    {
                        continue;
                    }

                    dp[k] = i == 0 || j == 0 ? 1 : 1 + Math.Min(dp[k - 1], Math.Min(dp[k - _nx], dp[k - _nx - 1]));
                    najveci = Math.Max(najveci, dp[k]);
                }
            }

            return (povrsina, slobodno, zone, najveci * _c);

            void Posjeti(int k)
            {
                if (uPodrucju[k] && !posjeceno[k])
                {
                    posjeceno[k] = true;
                    red.Enqueue(k);
                }
            }
        }
    }

    // ---- O1 — orijentacija: poredak preferencije kutova (opisno mjerenje; algoritam se NE mijenja) -----------------

    private static readonly double[] KutoviObrnuto = [90.0, 0.0];

    /// <summary>
    /// O1: isti NFP (lijeni paralelni izvor, produkcijski put), isti ulaz, samo drugi POREDAK
    /// <c>AllowedRotationsDegrees</c> — <c>[0, 90]</c> (danas) prema <c>[90, 0]</c>. Poredak je preferencija: pri
    /// izjednačenom (Y, X) pobjeđuje raniji kut. Skupovi D i 52 DXF-a. Iste P3 metrike + vrh, kutovi i razlika prema
    /// <c>[0, 90]</c>. Bez praga; vremena se samo bilježe.
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void OrijentacijaO1_PoredakKutova_Mjerenje()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "O1-ORIJENTACIJA.md");
        var skupovi = new List<(string Naziv, List<Dio> Dijelovi, Aabb Ploha)>
        {
            ("D — DXFPAR", [Dxf("DXF/DXFPAR0101.dxf", 1), Dxf("DXF/DXFPAR0102.dxf", 2), Dxf("DXF/DXFPAR0103.dxf", 2), Dxf("DXF/DXFPAR0104.dxf", 2), Dxf("DXF/DXFPAR0105.dxf", 2)], Ploha(2000.0, 500.0)),
            ("52 DXF-a",
                [.. Directory.GetFiles(IntegrationChain.ByVendor("DXF"), "*.dxf", SearchOption.TopDirectoryOnly)
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .Select(p => Dxf("DXF/" + Path.GetFileName(p), 1))],
                new Aabb(Margina, Margina, 8000.0 - Margina, 4000.0 - Margina)),
        };
        var varijante = new List<(string Oznaka, double[] Kutovi)> { ("[0, 90]", Kutovi), ("[90, 0]", KutoviObrnuto) };

        var o1 = new StringBuilder();
        var tablice = new P3Tablice();
        foreach (var (naziv, dijelovi, ploha) in skupovi)
        {
            var (ulazOsnovni, priprema, konture) = P3Ulaz(dijelovi, ploha, null, Point2.Origin);
            SheetArrangeResult? osnovni = null;
            foreach (var (oznaka, kutovi) in varijante)
            {
                var ulaz = ulazOsnovni with { AllowedRotationsDegrees = kutovi };
                var sw = Stopwatch.StartNew();
                var producent = new PreparedNfpSetBuilder(new NestingGeometryService(Resolver(), Pipeline()), new NestingCollisionService());
                var izvor = producent.CreateLazyProvider(producent.ResolveVariants(priprema, CancellationToken.None), paralelno: true);
                var rezultat = new NfpSheetArrangeStrategy().Arrange(ulaz, izvor, null, CancellationToken.None);
                var ms = sw.Elapsed.TotalMilliseconds;

                P3Redak(tablice, naziv, "NFP " + oznaka, ulaz, konture, rezultat, ms);
                O1Redak(o1, naziv, oznaka, ulaz, konture, rezultat, ms, osnovni);
                osnovni ??= rezultat;
                File.WriteAllText(izvjestaj, O1Izvjestaj(o1, tablice));
            }
        }

        File.WriteAllText(izvjestaj, O1Izvjestaj(o1, tablice));
        File.Exists(izvjestaj).ShouldBeTrue();
    }

    private static string O1Izvjestaj(StringBuilder o1, P3Tablice tablice)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# O1 — NFP: poredak preferencije kutova [0, 90] prema [90, 0] (mjerenje, algoritam nepromijenjen)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}. Razmak {Razmak:0}, margina {Margina:0}. Mijenja se SAMO poredak `AllowedRotationsDegrees` (pri izjednačenom (Y, X) pobjeđuje raniji kut). Svaka varijanta s hladnim izvorom. Vremena se samo bilježe (Server GC: {(System.Runtime.GCSettings.IsServerGC ? "DA" : "ne")}). Okviri = okvir metala (vanjski obrisi)."));
        sb.AppendLine();
        sb.AppendLine("| skup | poredak | ishod | smješteno | vrijeme [s] | MaxY | gabarit [mm] | vrh drži (okvir, kut) | komada pod 90° | drugačiji kut nego [0, 90] | ΔMaxY [mm] | Δ visine gabarita |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|");
        sb.Append(o1);
        sb.AppendLine();
        sb.Append(P3Izvjestaj(tablice).Replace(
            "# P3 — kvaliteta NFP rasporeda (opisno, bez praga; algoritmi nepromijenjeni)",
            "# P3 metrike po varijanti",
            StringComparison.Ordinal));
        return sb.ToString();
    }

    private static void O1Redak(
        StringBuilder sb,
        string naziv,
        string oznaka,
        SheetArrangeInput ulaz,
        Dictionary<Guid, IReadOnlyList<Contour>> konture,
        SheetArrangeResult rezultat,
        double ms,
        SheetArrangeResult? osnovni)
    {
        if (rezultat.Outcome != SheetArrangeOutcome.Success)
        {
            sb.AppendLine(FormattableString.Invariant(
                $"| {naziv} | {oznaka} | {rezultat.Outcome} | {rezultat.Placements.Count} / {ulaz.Placements.Count} | {ms / 1000.0:0.0} | — | — | — | — | — | — | — |"));
            return;
        }

        var okviri = rezultat.Placements.Select(p => (Placement: p, Okvir: PlacedMetal.From(p, konture[p.PartId]).Bounds)).ToList();
        var gab = okviri.Select(x => x.Okvir).Aggregate((a, b) => a.Union(b));
        var vrh = okviri.MaxBy(x => x.Okvir.MaxY);
        var pod90 = rezultat.Placements.Count(p => p.RotationDegrees.Equals(90.0));

        var razlicito = "—";
        var dMaxY = "—";
        var dVisina = "—";
        if (osnovni is { Outcome: SheetArrangeOutcome.Success } o)
        {
            var kutovi = o.Placements.ToDictionary(p => p.Id, p => p.RotationDegrees);
            razlicito = rezultat.Placements.Count(p => !kutovi[p.Id].Equals(p.RotationDegrees)).ToString(CultureInfo.InvariantCulture);
            var gab0 = o.Placements.Select(p => PlacedMetal.From(p, konture[p.PartId]).Bounds).Aggregate((a, b) => a.Union(b));
            dMaxY = FormattableString.Invariant($"{gab.MaxY - gab0.MaxY:+0.#;-0.#;0}");
            dVisina = FormattableString.Invariant($"{(gab.Height - gab0.Height) / gab0.Height * 100.0:+0.0;-0.0;0.0} %");
        }

        sb.AppendLine(FormattableString.Invariant(
            $"| {naziv} | {oznaka} | {rezultat.Outcome} | {rezultat.Placements.Count} / {ulaz.Placements.Count} | {ms / 1000.0:0.0} | {gab.MaxY:0.#} | {gab.Width:0} × {gab.Height:0} | {vrh.Okvir.Width:0} × {vrh.Okvir.Height:0}, {vrh.Placement.RotationDegrees:0}° | {pod90} / {rezultat.Placements.Count} | {razlicito} | {dMaxY} | {dVisina} |"));
    }

    // ---- O2a — ovisi li izbor orijentacije o ishodištu crteža (opisno mjerenje; algoritam se NE mijenja) ---------

    private static readonly (string Ime, int Komada)[] O2aSkupD =
        [("DXFPAR0101", 1), ("DXFPAR0102", 2), ("DXFPAR0103", 2), ("DXFPAR0104", 2), ("DXFPAR0105", 2)];

    /// <summary>
    /// O2a: isti NFP (lijeni paralelni izvor, produkcijski put) nad istim oblicima u dvije varijante — <b>raw</b>
    /// (geometrija kako je uvezena) i <b>normalized</b> (ISTA geometrija ČISTO translatirana tako da je minimum okvira
    /// svih kontura (0, 0); bez skaliranja, rotacije, promjene redoslijeda segmenata, tolerancije ili kutova). Pitanje:
    /// ovisi li izbor orijentacije o apsolutnom položaju crteža u izvornom koordinatnom sustavu. Bez praga; vremena se
    /// samo bilježe. Test pada samo ako normalizacija NIJE čista translacija (zaštita sonde).
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void OrijentacijaO2a_IshodisteCrteza_Mjerenje()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "O2A-ISHODISTE.md");
        var skupovi = new List<(string Naziv, List<(string Ime, Dio Dio)> Dijelovi, Aabb Ploha)>
        {
            ("D — DXFPAR",
                [.. O2aSkupD.Select(x => (x.Ime, Dxf("DXF/" + x.Ime + ".dxf", x.Komada)))],
                Ploha(2000.0, 500.0)),
            ("52 DXF-a",
                [.. Directory.GetFiles(IntegrationChain.ByVendor("DXF"), "*.dxf", SearchOption.TopDirectoryOnly)
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .Select(p => (Path.GetFileNameWithoutExtension(p), Dxf("DXF/" + Path.GetFileName(p), 1)))],
                new Aabb(Margina, Margina, 8000.0 - Margina, 4000.0 - Margina)),
        };

        var osnovno = new StringBuilder();
        var usporedba = new StringBuilder();
        var pomaci = new StringBuilder();
        var promjene = new StringBuilder();
        var zastita = new List<string>();

        foreach (var (naziv, dijelovi, ploha) in skupovi)
        {
            var imena = dijelovi.ToDictionary(x => x.Dio.Id, x => x.Ime);
            var raw = dijelovi.Select(x => x.Dio).ToList();
            var norm = raw.Select(d => O2aNormaliziraj(d, zastita, imena[d.Id])).ToList();

            var r = O2aRasporedi(raw, ploha);
            var n = O2aRasporedi(norm, ploha);
            O2aOsnovno(osnovno, naziv, "raw", r, imena);
            O2aOsnovno(osnovno, naziv, "normalized", n, imena);

            // Isti poredak placementa u oba ulaza (isti dijelovi, isti redoslijed) → usporedba po indeksu.
            var drugiKut = 0;
            var drugiPolozaj = 0;
            if (r.Rezultat.Outcome == SheetArrangeOutcome.Success && n.Rezultat.Outcome == SheetArrangeOutcome.Success)
            {
                var gr = O2aOkviri(r);
                var gn = O2aOkviri(n);
                for (var i = 0; i < gr.Count; i++)
                {
                    var (pr, okr) = gr[i];
                    var (pn, okn) = gn[i];
                    var kutDrugi = !pr.RotationDegrees.Equals(pn.RotationDegrees);
                    var polozajDrugi = Math.Abs(okr.MinX - okn.MinX) > 1e-6 || Math.Abs(okr.MinY - okn.MinY) > 1e-6;
                    drugiKut += kutDrugi ? 1 : 0;
                    drugiPolozaj += polozajDrugi ? 1 : 0;
                    if (kutDrugi)
                    {
                        promjene.AppendLine(FormattableString.Invariant(
                            $"| {naziv} | {i + 1} | {imena[pr.PartId]} | {pr.RotationDegrees:0}° → {pn.RotationDegrees:0}° | {okr.Width:0} × {okr.Height:0} → {okn.Width:0} × {okn.Height:0} | {okr.MaxY:0.#} → {okn.MaxY:0.#} |"));
                    }
                }

                var gabR = gr.Select(x => x.Okvir).Aggregate((a, b) => a.Union(b));
                var gabN = gn.Select(x => x.Okvir).Aggregate((a, b) => a.Union(b));
                usporedba.AppendLine(FormattableString.Invariant(
                    $"| {naziv} | {(drugiKut > 0 || drugiPolozaj > 0 ? "**raw ≠ normalized**" : "raw = normalized")} | {drugiKut} / {gr.Count} | {drugiPolozaj} / {gr.Count} | {gabR.MaxY:0.#} → {gabN.MaxY:0.#} | {gabN.MaxY - gabR.MaxY:+0.#;-0.#;0} | {gabR.Height:0} → {gabN.Height:0} ({(gabN.Height - gabR.Height) / gabR.Height * 100.0:+0.0;-0.0;0.0} %) |"));
            }
            else
            {
                usporedba.AppendLine(FormattableString.Invariant(
                    $"| {naziv} | ishodi {r.Rezultat.Outcome} / {n.Rezultat.Outcome} | — | — | — | — | — |"));
            }

            // Mehanizam: dijelovi čiji okvir NE počinje u ishodištu po objema osima jednako (x0 ≠ y0).
            foreach (var d in raw)
            {
                var o = O2aOkvir(d.Konture);
                if (Math.Abs(o.MinX - o.MinY) <= 1e-6)
                {
                    continue;
                }

                pomaci.AppendLine(FormattableString.Invariant(
                    $"| {naziv} | {imena[d.Id]} | ({o.MinX:0.#}, {o.MinY:0.#}) | {o.MinX - o.MinY:+0.#;-0.#;0} | {o.Width:0} × {o.Height:0} | {O2aKutovi(r, d.Id)} | {O2aKutovi(n, d.Id)} |"));
            }

            File.WriteAllText(izvjestaj, O2aIzvjestaj(osnovno, usporedba, pomaci, promjene, zastita));
        }

        File.WriteAllText(izvjestaj, O2aIzvjestaj(osnovno, usporedba, pomaci, promjene, zastita));
        zastita.ShouldBeEmpty("normalizacija mora biti čista translacija");
    }

    private static string O2aIzvjestaj(StringBuilder osnovno, StringBuilder usporedba, StringBuilder pomaci, StringBuilder promjene, List<string> zastita)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# O2a — NFP: ovisi li izbor orijentacije o ishodištu crteža (mjerenje, algoritam nepromijenjen)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}. Razmak {Razmak:0}, margina {Margina:0}, kutovi [0°, 90°]. **raw** = geometrija kako je uvezena; **normalized** = ista geometrija čisto translatirana na minimum okvira (0, 0) (segmenti istim redom, lukovi s istim polumjerom i kutovima). Isti NFP put (lijeni paralelni izvor). Vremena se samo bilježe (Server GC: {(System.Runtime.GCSettings.IsServerGC ? "DA" : "ne")}). Okviri = okvir metala."));
        sb.AppendLine();
        sb.AppendLine(zastita.Count == 0
            ? "**Zaštita sonde: PROŠLA** — svaka normalizirana geometrija ima minimum okvira (0, 0), iste dimenzije, isti broj kontura i segmenata."
            : FormattableString.Invariant($"**Zaštita sonde PALA** — {string.Join("; ", zastita)}. Rezultati se ne interpretiraju."));
        sb.AppendLine();
        sb.AppendLine("## Usporedba raw prema normalized");
        sb.AppendLine();
        sb.AppendLine("| skup | ishod usporedbe | komada s drugim kutom | komada s drugim položajem gabarita | MaxY raw → norm | ΔMaxY [mm] | visina gabarita raw → norm |");
        sb.AppendLine("|---|---|---|---|---|---|---|");
        sb.Append(usporedba);
        sb.AppendLine();
        sb.AppendLine("## Rasporedi");
        sb.AppendLine();
        sb.AppendLine("| skup | varijanta | ishod | smješteno | vrijeme [s] | MaxY | gabarit [mm] | vrh drži (dio, okvir, kut) | komada pod 90° |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|");
        sb.Append(osnovno);
        sb.AppendLine();
        sb.AppendLine("## Dijelovi kojima okvir ne počinje jednako po objema osima (x0 ≠ y0, raw)");
        sb.AppendLine();
        sb.AppendLine("| skup | dio | min okvira raw (x0, y0) | x0 − y0 [mm] | okvir pod 0° | kut raw | kut normalized |");
        sb.AppendLine("|---|---|---|---|---|---|---|");
        sb.Append(pomaci);
        sb.AppendLine();
        sb.AppendLine("## Komadi s drugim kutom");
        sb.AppendLine();
        sb.AppendLine("| skup | # | dio | kut raw → norm | okvir raw → norm | MaxY komada raw → norm |");
        sb.AppendLine("|---|---|---|---|---|---|");
        sb.Append(promjene);
        return sb.ToString();
    }

    private static (SheetArrangeResult Rezultat, Dictionary<Guid, IReadOnlyList<Contour>> Konture, int Ukupno, double Ms) O2aRasporedi(List<Dio> dijelovi, Aabb ploha)
    {
        var (ulaz, priprema, konture) = P3Ulaz(dijelovi, ploha, null, Point2.Origin);
        var sw = Stopwatch.StartNew();
        var producent = new PreparedNfpSetBuilder(new NestingGeometryService(Resolver(), Pipeline()), new NestingCollisionService());
        var izvor = producent.CreateLazyProvider(producent.ResolveVariants(priprema, CancellationToken.None), paralelno: true);
        var rezultat = new NfpSheetArrangeStrategy().Arrange(ulaz, izvor, null, CancellationToken.None);
        return (rezultat, konture, ulaz.Placements.Count, sw.Elapsed.TotalMilliseconds);
    }

    private static List<(Placement Placement, Aabb Okvir)> O2aOkviri(
        (SheetArrangeResult Rezultat, Dictionary<Guid, IReadOnlyList<Contour>> Konture, int Ukupno, double Ms) r)
        => [.. r.Rezultat.Placements.Select(p => (p, PlacedMetal.From(p, r.Konture[p.PartId]).Bounds))];

    private static void O2aOsnovno(
        StringBuilder sb,
        string naziv,
        string varijanta,
        (SheetArrangeResult Rezultat, Dictionary<Guid, IReadOnlyList<Contour>> Konture, int Ukupno, double Ms) r,
        Dictionary<Guid, string> imena)
    {
        if (r.Rezultat.Outcome != SheetArrangeOutcome.Success)
        {
            sb.AppendLine(FormattableString.Invariant(
                $"| {naziv} | {varijanta} | {r.Rezultat.Outcome} | {r.Rezultat.Placements.Count} / {r.Ukupno} | {r.Ms / 1000.0:0.0} | — | — | — | — |"));
            return;
        }

        var okviri = O2aOkviri(r);
        var gab = okviri.Select(x => x.Okvir).Aggregate((a, b) => a.Union(b));
        var vrh = okviri.MaxBy(x => x.Okvir.MaxY);
        sb.AppendLine(FormattableString.Invariant(
            $"| {naziv} | {varijanta} | {r.Rezultat.Outcome} | {r.Rezultat.Placements.Count} / {r.Ukupno} | {r.Ms / 1000.0:0.0} | {gab.MaxY:0.#} | {gab.Width:0} × {gab.Height:0} | {imena[vrh.Placement.PartId]}, {vrh.Okvir.Width:0} × {vrh.Okvir.Height:0}, {vrh.Placement.RotationDegrees:0}° | {r.Rezultat.Placements.Count(p => p.RotationDegrees.Equals(90.0))} / {r.Rezultat.Placements.Count} |"));
    }

    private static string O2aKutovi(
        (SheetArrangeResult Rezultat, Dictionary<Guid, IReadOnlyList<Contour>> Konture, int Ukupno, double Ms) r,
        Guid partId)
        => r.Rezultat.Outcome != SheetArrangeOutcome.Success
            ? "—"
            : string.Join(", ", r.Rezultat.Placements.Where(p => p.PartId == partId).Select(p => FormattableString.Invariant($"{p.RotationDegrees:0}°")));

    private static Aabb O2aOkvir(IReadOnlyList<Contour> konture) => konture.Select(c => c.Bounds).Aggregate((a, b) => a.Union(b));

    /// <summary>ČISTA translacija svih kontura dijela tako da je minimum okvira (0, 0). Lukovi: isto središte + pomak, isti polumjer i kutovi.</summary>
    private static Dio O2aNormaliziraj(Dio dio, List<string> zastita, string ime)
    {
        var okvir = O2aOkvir(dio.Konture);
        var pomak = new Vector2(-okvir.MinX, -okvir.MinY);
        IReadOnlyList<Contour> konture =
        [
            .. dio.Konture.Select(c => new Contour(c.Id, new Polyline2([.. c.Polyline.Select(s => O2aPomakni(s, pomak))]), c.Layer, c.Kind, c.ClosedByTolerance)),
        ];

        var novi = O2aOkvir(konture);
        if (Math.Abs(novi.MinX) > 1e-9 || Math.Abs(novi.MinY) > 1e-9
            || Math.Abs(novi.Width - okvir.Width) > 1e-9 || Math.Abs(novi.Height - okvir.Height) > 1e-9
            || konture.Count != dio.Konture.Count
            || konture.Where((c, i) => c.Polyline.Count != dio.Konture[i].Polyline.Count || c.Kind != dio.Konture[i].Kind).Any())
        {
            zastita.Add(FormattableString.Invariant($"{ime}: okvir ({novi.MinX:0.######}, {novi.MinY:0.######}) {novi.Width:0.######} × {novi.Height:0.######}"));
        }

        return dio with { Konture = konture };
    }

    private static ISegment O2aPomakni(ISegment s, Vector2 pomak) => s switch
    {
        LineSeg l => new LineSeg(l.StartPoint + pomak, l.EndPoint + pomak),
        ArcSeg a => new ArcSeg(a.Center + pomak, a.Radius, a.StartAngle, a.SweepAngle),
        _ => throw new NotSupportedException(s.GetType().Name),
    };

    // ---- V1 — veliki lim (stvarno_veliki_file.ino): dijagnostika zastoja NFP-a korak po korak -------------------

    private static readonly string[] V1Ostali =
        ["1.dxf", "100x100_20xHF.dxf", "LUBANJA_VW_200x190.dxf", "fi55.dxf", "grunf_hajduk_800x1000_greske_popravljeno_2.dxf", "hajduk_210x210_plasma.dxf", "sub_93x51.dxf"];

    /// <summary>Zaključani komadi projekta (ime, Position) — kut 0°, bez zrcaljenja.</summary>
    private static readonly (string Ime, double X, double Y)[] V1Fiksni =
        [("DXFSHEA1", 2172.0, 10.0), ("DXFSHEA2", 4140.0, 10.0), ("DXFSHEA3", -60.0, 10.0)];

    private const double V1LimitMinuta = 10.0;
    private const double V1LimitMemorijeGb = 4.0;
    private const double V1GracijaMinuta = 3.0;

    /// <summary>
    /// V1: ulaz projekta <c>stvarno_veliki_file.ino</c> (59 dijelova po 1 kom, lim 8000 × 4000, 3 zaključana na svojim
    /// pozicijama, razmak 5, margina 10, [0°, 90°]) kroz PRODUKCIJSKI NFP put. Produkcija se ne mijenja: izvor je omotan
    /// testnim dekoratorom koji samo mjeri pozive. A) broj segmenata i vrhova nesting obrisa po dijelu; B) raspored korak
    /// po korak (vrijeme u izvoru / u pretrazi, novi parovi, najveći NFP, memorija). TVRDI LIMIT: 10 min ili 4 GB radne
    /// memorije → prekid tokenom; ako se raspoređivač ne odazove u 3 min, izvještaj se zapiše i proces testa se gasi.
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public async Task V1_VelikiLim_KorakPoKorak_Mjerenje()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "V1-VELIKI-LIM.md");
        var dijelovi = Directory.GetFiles(IntegrationChain.ByVendor("DXF"), "*.dxf", SearchOption.TopDirectoryOnly)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(p => (Ime: Path.GetFileNameWithoutExtension(p), Dio: Dxf("DXF/" + Path.GetFileName(p), 1)))
            .Concat(V1Ostali.Select(f => (Ime: Path.GetFileNameWithoutExtension(f), Dio: Dxf(f, 1))))
            .ToList();
        var imena = dijelovi.ToDictionary(x => x.Dio.Id, x => x.Ime);
        var konture = dijelovi.ToDictionary(x => x.Dio.Id, x => x.Dio.Konture);
        var fiksnaImena = V1Fiksni.Select(f => f.Ime).ToHashSet(StringComparer.Ordinal);

        var opcije = new NestingGeometryOptions
        {
            SpacingBetweenPartsMm = Razmak,
            TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
        };

        // ---- A) obrisi po dijelu ----
        var a = new StringBuilder();
        var geometrija = new NestingGeometryService(Resolver(), Pipeline());
        foreach (var (ime, dio) in dijelovi
            .Select(x => (x.Ime, x.Dio, Seg: x.Dio.Konture.Sum(c => c.Polyline.Count)))
            .OrderByDescending(x => x.Seg)
            .Select(x => (x.Ime, x.Dio)))
        {
            var zatvorenih = dio.Konture.Count(c => c.Kind is ContourKind.Outer or ContourKind.Hole);
            var segmenata = dio.Konture.Sum(c => c.Polyline.Count);
            var sw = Stopwatch.StartNew();
            var o0 = geometrija.FromContours(dio.Id, dio.Konture, 0.0, opcije);
            var o90 = geometrija.FromContours(dio.Id, dio.Konture, 90.0, opcije);
            var ms = sw.Elapsed.TotalMilliseconds;
            var okvir = O2aOkvir(dio.Konture);
            a.AppendLine(FormattableString.Invariant(
                $"| {ime}{(fiksnaImena.Contains(ime) ? " (zaključan)" : string.Empty)} | {okvir.Width:0} × {okvir.Height:0} | {dio.Konture.Count} / {zatvorenih} | {segmenata:N0} | {o0.Status} | {o0.Polygon?.Outline.Count ?? 0:N0} | {o90.Polygon?.Outline.Count ?? 0:N0} | {ms:0} |"));
        }

        // ---- B) ulaz projekta ----
        var lim = Guid.NewGuid();
        var placements = new List<Placement>();
        var fiksni = new List<Placement>();
        var okviri = new Dictionary<SheetArrangeOrientationKey, Aabb>();
        foreach (var (ime, dio) in dijelovi)
        {
            if (V1Fiksni.FirstOrDefault(x => x.Ime == ime) is { Ime: not null } f)
            {
                var p = new Placement { PartId = dio.Id, SheetId = lim, Position = new Point2(f.X, f.Y) };
                okviri[new SheetArrangeOrientationKey(p.Id, 0.0)] = PlacementOrientation.Bounds(p with { Position = Point2.Origin }, dio.Konture)!.Value;
                fiksni.Add(p);
                continue;
            }

            var k = new Placement { PartId = dio.Id, SheetId = lim };
            foreach (var kut in Kutovi)
            {
                okviri[new SheetArrangeOrientationKey(k.Id, kut)] =
                    PlacementOrientation.Bounds(k with { Position = Point2.Origin, RotationDegrees = kut }, dio.Konture)!.Value;
            }

            placements.Add(k);
        }

        var ulaz = new SheetArrangeInput
        {
            UsableSheetBounds = new Aabb(Margina, Margina, 8000.0 - Margina, 4000.0 - Margina),
            SpacingBetweenPartsMm = Razmak,
            AllowedRotationsDegrees = Kutovi,
            Placements = placements,
            OrientedBounds = okviri,
            Fixed = fiksni,
        };
        var ffd = NestingPlacementOrder.Ffd(ulaz).Select(p => imena[p.PartId]).ToList();
        var priprema = new NfpPreparationInput
        {
            Parts = [.. dijelovi.Select(x => new NfpPartContours { PartId = x.Dio.Id, Contours = x.Dio.Konture })],
            RotationsDegrees = Kutovi,
            Options = opcije,
        };

        var mjerac = new V1Mjerac(imena);
        using var cts = new CancellationTokenSource();
        var pocetak = Stopwatch.StartNew();
        string? razlogPrekida = null;
        double? prekidMs = null;
        var producent = new PreparedNfpSetBuilder(new NestingGeometryService(Resolver(), Pipeline()), new NestingCollisionService());
        var izvor = producent.CreateLazyProvider(producent.ResolveVariants(priprema, CancellationToken.None), paralelno: true);
        var omotan = new V1Izvor(izvor, mjerac);

        string Izvjestaj(string stanje) => V1Izvjestaj(a, ffd, mjerac, stanje, pocetak.Elapsed.TotalMinutes, razlogPrekida);

        var napredak = new V1Napredak(d =>
        {
            mjerac.ZavrsiKorak(d.Done, ffd[d.Done - 1], izvor.DistinctPairs);
            File.WriteAllText(izvjestaj, Izvjestaj("u tijeku"));
        });

        File.WriteAllText(izvjestaj, Izvjestaj("počinje"));
        var zadatak = Task.Run(() => new NfpSheetArrangeStrategy().Arrange(ulaz, omotan, napredak, cts.Token));

        while (await Task.WhenAny(zadatak, Task.Delay(500)) != zadatak)
        {
            if (razlogPrekida is null)
            {
                using var proces = Process.GetCurrentProcess();
                var gb = proces.WorkingSet64 / (1024.0 * 1024.0 * 1024.0);
                mjerac.ZabiljeziVrh(gb);
                if (pocetak.Elapsed.TotalMinutes > V1LimitMinuta)
                {
                    razlogPrekida = FormattableString.Invariant($"vremenski limit {V1LimitMinuta:0} min");
                }
                else if (gb > V1LimitMemorijeGb)
                {
                    razlogPrekida = FormattableString.Invariant($"limit memorije {V1LimitMemorijeGb:0} GB (radna memorija {gb:0.0} GB)");
                }

                if (razlogPrekida is not null)
                {
                    prekidMs = pocetak.Elapsed.TotalMilliseconds;
                    cts.Cancel();
                    File.WriteAllText(izvjestaj, Izvjestaj("prekid zatražen"));
                }
            }
            else if (pocetak.Elapsed.TotalMilliseconds - prekidMs!.Value > V1GracijaMinuta * 60_000.0)
            {
                File.WriteAllText(izvjestaj, Izvjestaj(FormattableString.Invariant(
                    $"**raspoređivač se nije odazvao na prekid u {V1GracijaMinuta:0} min — proces testa se gasi**")));
                Environment.Exit(3);
            }
        }

        string kraj;
        try
        {
            var r = await zadatak;
            kraj = FormattableString.Invariant($"završeno: {r.Outcome}, {r.Placements.Count} / {placements.Count}");
        }
        catch (OperationCanceledException)
        {
            kraj = FormattableString.Invariant(
                $"prekinuto ({razlogPrekida}); odaziv na prekid {(pocetak.Elapsed.TotalMilliseconds - (prekidMs ?? 0.0)) / 1000.0:0} s");
        }

        File.WriteAllText(izvjestaj, Izvjestaj(kraj));
        File.Exists(izvjestaj).ShouldBeTrue();
    }

    private static string V1Izvjestaj(StringBuilder a, List<string> ffd, V1Mjerac mjerac, string stanje, double minuta, string? razlogPrekida)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# V1 — veliki lim (stvarno_veliki_file.ino): NFP korak po korak (dijagnostika, produkcija nepromijenjena)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}. Stanje: **{stanje}** nakon {minuta:0.0} min. Limit: {V1LimitMinuta:0} min / {V1LimitMemorijeGb:0} GB radne memorije{(razlogPrekida is null ? string.Empty : " — dosegnut: " + razlogPrekida)}. Server GC: {(System.Runtime.GCSettings.IsServerGC ? "DA" : "ne")}, dretvi: {Environment.ProcessorCount}. Najveća izmjerena radna memorija: {mjerac.VrhGb:0.00} GB."));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Lim 8000 × 4000, margina {Margina:0}, razmak {Razmak:0}, kutovi [0°, 90°]; 56 kandidata + 3 zaključana (DXFSHEA1/2/3 na pozicijama iz projekta)."));
        sb.AppendLine();
        sb.AppendLine(mjerac.TrenutniPoziv is { } t
            ? FormattableString.Invariant($"**Poziv izvora u tijeku:** pomični {t.Pomicni}, nepomičnih {t.Nepomicnih}, traje {t.Trajanje:0} s.")
            : FormattableString.Invariant($"Poziv izvora u tijeku: nema (ako korak traje, vrijeme ide na pretragu kandidata). Zadnji poziv završio prije {mjerac.OdZadnjegPoziva:0} s."));
        sb.AppendLine();
        sb.AppendLine("## B) Raspored korak po korak (FFD redoslijed kandidata)");
        sb.AppendLine();
        sb.AppendLine("| korak | komad | ukupno [s] | u izvoru NFP [s] | pretraga [s] | novih parova | najveći NFP [vrhova] | ukupno vrhova vraćenih NFP-ova | radna memorija [GB] | GC heap [GB] |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|");
        sb.Append(mjerac.Koraci);
        var sljedeci = mjerac.Zavrseno < ffd.Count ? ffd[mjerac.Zavrseno] : "—";
        sb.AppendLine(FormattableString.Invariant($"| **{mjerac.Zavrseno + 1}** | **{sljedeci}** (u tijeku) | {mjerac.TekuciKorakS:0.0} | {mjerac.TekuciIzvorS:0.0} | | | {mjerac.TekuciMaxVrhova:N0} | {mjerac.TekuciVrhova:N0} | | |"));
        sb.AppendLine();
        sb.AppendLine("FFD redoslijed: " + string.Join(", ", ffd.Select((x, i) => FormattableString.Invariant($"{i + 1}. {x}"))));
        sb.AppendLine();
        sb.AppendLine("## A) Obrisi po dijelu (silazno po broju segmenata)");
        sb.AppendLine();
        sb.AppendLine("| dio | okvir [mm] | kontura / zatvorenih | segmenata | status obrisa | vrhova obrisa 0° | vrhova obrisa 90° | obris 0°+90° [ms] |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|");
        sb.Append(a);
        return sb.ToString();
    }

    private sealed class V1Napredak(Action<SheetArrangeProgress> akcija) : IProgress<SheetArrangeProgress>
    {
        public void Report(SheetArrangeProgress value)
        {
            if (value.Done > 0)
            {
                akcija(value);
            }
        }
    }

    /// <summary>Mjerni dekorator izvora: delegira sve, bilježi trajanje poziva i veličinu vraćenih NFP-ova.</summary>
    private sealed class V1Izvor(INfpProvider unutarnji, V1Mjerac mjerac) : INfpProvider
    {
        public double SpacingMm => unutarnji.SpacingMm;

        public System.Collections.ObjectModel.ReadOnlyCollection<double> Rotations => unutarnji.Rotations;

        public System.Collections.ObjectModel.ReadOnlyCollection<NfpVariantKey> Variants => unutarnji.Variants;

        public NfpRegion GetForbiddenTranslations(NfpVariantKey stationary, NfpVariantKey moving, CancellationToken cancellationToken)
            => GetForbiddenTranslations([stationary], moving, cancellationToken)[0];

        public IReadOnlyList<NfpRegion> GetForbiddenTranslations(IReadOnlyList<NfpVariantKey> stationary, NfpVariantKey moving, CancellationToken cancellationToken)
        {
            mjerac.PocniPoziv(moving, stationary.Count);
            var sw = Stopwatch.StartNew();
            try
            {
                var r = unutarnji.GetForbiddenTranslations(stationary, moving, cancellationToken);
                mjerac.ZavrsiPoziv(sw.Elapsed.TotalSeconds, r.Count == 0 ? 0 : r.Max(x => x.Outline.Count), r.Sum(x => (long)x.Outline.Count));
                return r;
            }
            catch
            {
                mjerac.ZavrsiPoziv(sw.Elapsed.TotalSeconds, 0, 0);
                throw;
            }
        }
    }

    private sealed class V1Mjerac(Dictionary<Guid, string> imena)
    {
        private readonly object _brava = new();
        private readonly Stopwatch _korak = Stopwatch.StartNew();
        private readonly Stopwatch _odZadnjeg = Stopwatch.StartNew();
        private readonly Stopwatch _poziv = new();
        private (string Pomicni, int Nepomicnih)? _trenutni;
        private int _parovaPrije;

        public StringBuilder Koraci { get; } = new();

        public int Zavrseno { get; private set; }

        public double VrhGb { get; private set; }

        public double TekuciIzvorS { get; private set; }

        public int TekuciMaxVrhova { get; private set; }

        public long TekuciVrhova { get; private set; }

        public double TekuciKorakS => _korak.Elapsed.TotalSeconds;

        public double OdZadnjegPoziva => _odZadnjeg.Elapsed.TotalSeconds;

        public (string Pomicni, int Nepomicnih, double Trajanje)? TrenutniPoziv
        {
            get
            {
                lock (_brava)
                {
                    return _trenutni is { } t ? (t.Pomicni, t.Nepomicnih, _poziv.Elapsed.TotalSeconds) : null;
                }
            }
        }

        public void PocniPoziv(NfpVariantKey moving, int nepomicnih)
        {
            lock (_brava)
            {
                _trenutni = (FormattableString.Invariant($"{imena.GetValueOrDefault(moving.PartId, "?")} {moving.RotationDegrees:0}°"), nepomicnih);
                _poziv.Restart();
            }
        }

        public void ZavrsiPoziv(double s, int maxVrhova, long vrhova)
        {
            lock (_brava)
            {
                _trenutni = null;
                TekuciIzvorS += s;
                TekuciMaxVrhova = Math.Max(TekuciMaxVrhova, maxVrhova);
                TekuciVrhova += vrhova;
                _odZadnjeg.Restart();
            }
        }

        public void ZabiljeziVrh(double gb) => VrhGb = Math.Max(VrhGb, gb);

        public void ZavrsiKorak(int done, string komad, int parova)
        {
            using var proces = Process.GetCurrentProcess();
            var gb = proces.WorkingSet64 / (1024.0 * 1024.0 * 1024.0);
            ZabiljeziVrh(gb);
            var ukupno = _korak.Elapsed.TotalSeconds;
            Koraci.AppendLine(FormattableString.Invariant(
                $"| {done} | {komad} | {ukupno:0.0} | {TekuciIzvorS:0.0} | {ukupno - TekuciIzvorS:0.0} | {parova - _parovaPrije} | {TekuciMaxVrhova:N0} | {TekuciVrhova:N0} | {gb:0.00} | {GC.GetTotalMemory(false) / (1024.0 * 1024.0 * 1024.0):0.00} |"));
            _parovaPrije = parova;
            Zavrseno = done;
            TekuciIzvorS = 0.0;
            TekuciMaxVrhova = 0;
            TekuciVrhova = 0;
            _korak.Restart();
        }
    }

    // ---- V2 — složenost nesting obrisa: koliko pomaže konzervativno pojednostavljenje (samo mjerenje) -----------

    private static readonly double[] V2Tolerancije = [0.1, 0.5, 1.0];

    private static readonly string[] V2Partneri = ["DXF/DXFPART5.dxf", "DXF/DXFPAR0111.dxf", "DXF/DXFSHEA1.dxf", "LUBANJA_VW_200x190.dxf"];

    private static readonly string[] V2Uzorci = ["LUBANJA_VW_200x190.dxf", "DXF/DXFPAR0101.dxf", "DXF/DXFPAR0103.dxf", "DXF/DXFSHEA1.dxf", "hajduk_210x210_plasma.dxf"];

    private const double V2LimitParaMinuta = 5.0;

    /// <summary>
    /// V2: nesting obris (produkcijski <c>FromContours</c>, razmak 5, 0°) pojednostavljen Douglas–Peuckerom uz toleranciju
    /// t (svaka izvorna točka je unutar t od pojednostavljenog), zatim napuhan za t + 0,01 (zaobljeno, arc tolerance 0,01)
    /// → KONZERVATIVAN nadskup izvornog. Mjeri: vrhove, odstupanje, nadskup (površina izvornog izvan rezultata) i jedan
    /// NFP par grunfa (svježi kolizijski servis, bez keša) — vrijeme, vrhove NFP-a, alokacije i vrh radne memorije.
    /// Produkcija se ne mijenja; ovo NIJE odluka o toleranciji. Izvorni grunf par ide zadnji, s limitom 5 min (inače se
    /// izvještaj zapiše i proces testa gasi).
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public async Task V2_SlozenostObrisa_Pojednostavljenje_Mjerenje()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "V2-SLOZENOST-OBRISA.md");
        var opcije = new NestingGeometryOptions
        {
            SpacingBetweenPartsMm = Razmak,
            TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
        };
        var geometrija = new NestingGeometryService(Resolver(), Pipeline());

        NestingPolygon Obris(string datoteka)
        {
            var dio = Dxf(datoteka, 1);
            return geometrija.FromContours(dio.Id, dio.Konture, 0.0, opcije).Polygon!;
        }

        var grunf = Obris("grunf_hajduk_800x1000_greske_popravljeno_2.dxf");
        var tablicaA = new StringBuilder();
        var tablicaB = new StringBuilder();
        var zastita = new List<string>();

        string Izvjestaj(string stanje) => V2Izvjestaj(tablicaA, tablicaB, zastita, stanje);

        // ---- A) pojednostavljenje: grunf + reprezentativni obrisi ----
        var varijanteGrunfa = new List<(string Oznaka, NestingPolygon Obris)>();
        foreach (var (ime, obris) in V2Uzorci.Select(f => (Path.GetFileNameWithoutExtension(f), Obris(f))).Prepend(("grunf", grunf)))
        {
            foreach (var t in V2Tolerancije)
            {
                var sw = Stopwatch.StartNew();
                var pojednostavljen = V2DouglasPeucker(obris.Outline, t);
                var napuhani = ClipperAdapter.InflateClosed(pojednostavljen, t + 0.01, 0.01);
                var rezultat = napuhani.MaxBy(r => Math.Abs(MathUtil.SignedArea(r)))!;
                var ms = sw.Elapsed.TotalMilliseconds;

                var izvorni = obris.Outline.ToList();
                var odstupanjeDp = izvorni.Max(p => MjernaGeometrija.DoPrstena(pojednostavljen, p));
                var vanjskiPomak = rezultat.Max(p => MjernaGeometrija.DoPrstena(izvorni, p));
                var povrsinaIzvorne = Math.Abs(MathUtil.SignedArea(izvorni));
                var izvan = povrsinaIzvorne - ClipperAdapter.IntersectionArea(izvorni, rezultat);
                if (izvan > 1e-2)
                {
                    zastita.Add(FormattableString.Invariant($"{ime} t = {t}: {izvan:0.####} mm² izvornog izvan rezultata"));
                }

                tablicaA.AppendLine(FormattableString.Invariant(
                    $"| {ime} | {t:0.0} | {izvorni.Count:N0} | {pojednostavljen.Count:N0} | {rezultat.Count:N0} | {(double)rezultat.Count / izvorni.Count:P1} | {odstupanjeDp:0.###} | {vanjskiPomak:0.###} | {izvan:0.####} | {(Math.Abs(MathUtil.SignedArea(rezultat)) - povrsinaIzvorne) / povrsinaIzvorne:P2} | {ms:0} |"));

                if (ReferenceEquals(obris, grunf))
                {
                    varijanteGrunfa.Add((FormattableString.Invariant($"t = {t:0.0}"), obris with
                    {
                        Key = obris.Key with { ToleranceMm = t },
                        Outline = rezultat,
                        Bounds = Aabb.FromPoints(rezultat),
                    }));
                }
            }

            File.WriteAllText(izvjestaj, Izvjestaj("A u tijeku"));
        }

        // ---- B) jedan NFP par: nepomični partner, pomični grunf (kao u zastoju) ----
        var partneri = V2Partneri.Select(f => (Ime: Path.GetFileNameWithoutExtension(f), Obris: Obris(f))).ToList();
        foreach (var (ime, partner) in partneri)
        {
            foreach (var (oznaka, pomicni) in varijanteGrunfa)
            {
                var m = await V2Par(partner, pomicni, TimeSpan.FromMinutes(V2LimitParaMinuta));
                tablicaB.AppendLine(V2Redak(ime, partner, oznaka, pomicni, m));
                File.WriteAllText(izvjestaj, Izvjestaj("B u tijeku"));
            }
        }

        // Izvorni grunf — samo s najmanjim partnerom, zadnji i pod limitom.
        var (najmanjiIme, najmanji) = partneri.MinBy(p => p.Obris.Outline.Count);
        File.WriteAllText(izvjestaj, Izvjestaj(FormattableString.Invariant($"izvorni grunf × {najmanjiIme} u tijeku (limit {V2LimitParaMinuta:0} min)")));
        var izvorniPar = await V2Par(najmanji, grunf, TimeSpan.FromMinutes(V2LimitParaMinuta));
        tablicaB.AppendLine(V2Redak(najmanjiIme, najmanji, "izvorni", grunf, izvorniPar));
        if (izvorniPar.Isteklo)
        {
            File.WriteAllText(izvjestaj, Izvjestaj(FormattableString.Invariant(
                $"**izvorni par nije završio u {V2LimitParaMinuta:0} min — proces testa se gasi**")));
            Environment.Exit(4);
        }

        File.WriteAllText(izvjestaj, Izvjestaj("završeno"));
        zastita.ShouldBeEmpty("simplify + inflate mora biti nadskup izvornog obrisa");
    }

    private sealed record V2Mjera(bool Isteklo, double Sekundi, int VrhovaNfp, double AlociranoGb, double VrhRadneGb, double PocetnaRadnaGb);

    private static async Task<V2Mjera> V2Par(NestingPolygon nepomicni, NestingPolygon pomicni, TimeSpan limit)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using var proces = Process.GetCurrentProcess();
        proces.Refresh();
        var pocetna = proces.WorkingSet64;
        var vrh = pocetna;
        var alocirano = GC.GetTotalAllocatedBytes(true);
        var sw = Stopwatch.StartNew();

        var zadatak = Task.Run(() => new NestingCollisionService().GetForbiddenTranslations(nepomicni, pomicni));
        while (await Task.WhenAny(zadatak, Task.Delay(50)) != zadatak)
        {
            proces.Refresh();
            vrh = Math.Max(vrh, proces.WorkingSet64);
            if (sw.Elapsed > limit)
            {
                return new V2Mjera(true, sw.Elapsed.TotalSeconds, 0, (GC.GetTotalAllocatedBytes(true) - alocirano) / 1e9, vrh / 1e9, pocetna / 1e9);
            }
        }

        var nfp = await zadatak;
        var sekundi = sw.Elapsed.TotalSeconds;
        proces.Refresh();
        vrh = Math.Max(vrh, proces.WorkingSet64);
        return new V2Mjera(false, sekundi, nfp.Outline.Count, (GC.GetTotalAllocatedBytes(true) - alocirano) / 1e9, vrh / 1e9, pocetna / 1e9);
    }

    private static string V2Redak(string partner, NestingPolygon nepomicni, string varijanta, NestingPolygon pomicni, V2Mjera m)
        => FormattableString.Invariant(
            $"| {partner} ({nepomicni.Outline.Count:N0}) | grunf {varijanta} ({pomicni.Outline.Count:N0}) | {(m.Isteklo ? FormattableString.Invariant($"**> {m.Sekundi:0} (prekinuto)**") : FormattableString.Invariant($"{m.Sekundi:0.00}"))} | {(m.Isteklo ? "—" : m.VrhovaNfp.ToString("N0", CultureInfo.InvariantCulture))} | {m.AlociranoGb:0.00} | {m.PocetnaRadnaGb:0.00} → {m.VrhRadneGb:0.00} |");

    private static string V2Izvjestaj(StringBuilder a, StringBuilder b, List<string> zastita, string stanje)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# V2 — složenost nesting obrisa: konzervativno pojednostavljenje (mjerenje, produkcija nepromijenjena)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}. Stanje: **{stanje}**. Razmak {Razmak:0}, kut 0°, produkcijski `FromContours`. Server GC: {(System.Runtime.GCSettings.IsServerGC ? "DA" : "ne")}."));
        sb.AppendLine();
        sb.AppendLine("Postupak (samo u testu): Douglas–Peucker uz t (svaka izvorna točka unutar t od pojednostavljenog prstena) → napuhavanje za t + 0,01 mm (zaobljeno, arc tolerance 0,01; tetive leže unutar luka do 0,01) → nadskup izvornog obrisa. t = 0,1 je mjerna točka (vrijednost iz S1), **ne odluka**.");
        sb.AppendLine();
        sb.AppendLine(zastita.Count == 0
            ? "**Nadskup: potvrđen** za sve obrise i tolerancije (površina izvornog izvan rezultata ≤ 0,01 mm², granica cjelobrojne rešetke Clippera)."
            : FormattableString.Invariant($"**Nadskup PAO** — {string.Join("; ", zastita)}."));
        sb.AppendLine();
        sb.AppendLine("## A) Pojednostavljenje obrisa");
        sb.AppendLine();
        sb.AppendLine("| obris | t [mm] | vrhova izvorno | vrhova nakon DP | vrhova nakon DP + napuhavanja | udio | max odstupanje DP [mm] | max vanjski pomak rezultata [mm] | izvorno izvan rezultata [mm²] | prirast površine | [ms] |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|");
        sb.Append(a);
        sb.AppendLine();
        sb.AppendLine("## B) Jedan NFP par (nepomični partner, pomični grunf; svježi servis, bez keša; jedna dretva)");
        sb.AppendLine();
        sb.AppendLine("| nepomični (vrhova) | pomični (vrhova) | vrijeme [s] | vrhova NFP-a | alocirano [GB] | radna memorija prije → vrh [GB] |");
        sb.AppendLine("|---|---|---|---|---|---|");
        sb.Append(b);
        return sb.ToString();
    }

    /// <summary>Douglas–Peucker za ZATVOREN prsten: dijeli se na dvije polovice (vrh 0 i njemu najdalji vrh), iterativno.</summary>
    private static List<Point2> V2DouglasPeucker(IReadOnlyList<Point2> prsten, double t)
    {
        var n = prsten.Count;
        if (n < 4)
        {
            return [.. prsten];
        }

        var dalji = 0;
        for (var i = 1; i < n; i++)
        {
            if (prsten[i].DistanceTo(prsten[0]) > prsten[dalji].DistanceTo(prsten[0]))
            {
                dalji = i;
            }
        }

        var zadrzi = new bool[n + 1];
        zadrzi[0] = zadrzi[dalji] = zadrzi[n] = true;
        var stog = new Stack<(int Od, int Do)>();
        stog.Push((0, dalji));
        stog.Push((dalji, n));
        while (stog.Count > 0)
        {
            var (od, @do) = stog.Pop();
            var a = prsten[od % n];
            var b = prsten[@do % n];
            var najveca = -1.0;
            var indeks = -1;
            for (var i = od + 1; i < @do; i++)
            {
                var d = MjernaGeometrija.DoDuzine(prsten[i], a, b);
                if (d > najveca)
                {
                    najveca = d;
                    indeks = i;
                }
            }

            if (indeks >= 0 && najveca > t)
            {
                zadrzi[indeks] = true;
                stog.Push((od, indeks));
                stog.Push((indeks, @do));
            }
        }

        var rezultat = new List<Point2>();
        for (var i = 0; i < n; i++)
        {
            if (zadrzi[i])
            {
                rezultat.Add(prsten[i]);
            }
        }

        return rezultat;
    }

    // ---- V3 — A semantika (DP prije napuhavanja) na velikom limu i 52 DXF (samo mjerenje) ----------------------

    private const double V3T = 0.1;

    /// <summary>
    /// V3: A semantika iz <c>docs/design/A-POJEDNOSTAVLJENJE-OBRISA.md</c> — nesting obris =
    /// Normalize(Inflate(DP(Tessellate(Orient(Outer)), t), S/2 + t)), t = 0,1, UVIJEK, Round spoj — gradi se U TESTU i
    /// predaje produkcijskom kolizijskom servisu i produkcijskom <c>NfpSheetArrangeStrategy</c> kroz testni lijeni
    /// paralelni izvor. Produkcija se ne mijenja. Redoslijed: 59 / 3 zaključana A (glavni slučaj), 52 DXF baseline,
    /// 52 DXF A — isti protokol: izvor i rezultat žive samo unutar jednog mjerenja, kompaktni GC prije svakog, limit
    /// 10 min ili PORAST radne memorije za 4 GB od početka tog rasporeda. Rasporedi se neovisno provjeravaju stvarnom
    /// geometrijom (H3 kolizija, S1 razmak).
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public async Task V3_PojednostavljeniObris_Mjerenje()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "V3-POJEDNOSTAVLJENI-OBRIS.md");
        var opcije = new NestingGeometryOptions
        {
            SpacingBetweenPartsMm = Razmak,
            TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
        };
        var sviDijelovi = Directory.GetFiles(IntegrationChain.ByVendor("DXF"), "*.dxf", SearchOption.TopDirectoryOnly)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(p => (Ime: Path.GetFileNameWithoutExtension(p), Dio: Dxf("DXF/" + Path.GetFileName(p), 1)))
            .Concat(V1Ostali.Select(f => (Ime: Path.GetFileNameWithoutExtension(f), Dio: Dxf(f, 1))))
            .ToList();
        var konture = sviDijelovi.ToDictionary(x => x.Dio.Id, x => x.Dio.Konture);

        // ---- A-obrisi (svi dijelovi, oba kuta) + provjera nadskupa prema produkcijskom obrisu ----
        var poligoniA = new Dictionary<NfpVariantKey, NestingPolygon>();
        var vrhovi = new List<(string Ime, int Prod, int Dp, int A, double Izvan)>();
        var zastita = new List<string>();
        {
            var geometrija = new NestingGeometryService(Resolver(), Pipeline());
            foreach (var (ime, dio) in sviDijelovi)
            {
                foreach (var kut in Kutovi)
                {
                    var prod = geometrija.FromContours(dio.Id, dio.Konture, kut, opcije).Polygon!;
                    var (a, dp) = V3Obris(dio.Id, dio.Konture, kut, opcije, geometrija);
                    poligoniA[new NfpVariantKey(dio.Id, kut)] = a;
                    if (kut == 0.0)
                    {
                        var izvan = Math.Abs(MathUtil.SignedArea(prod.Outline)) - ClipperAdapter.IntersectionArea(prod.Outline, a.Outline);
                        vrhovi.Add((ime, prod.Outline.Count, dp, a.Outline.Count, izvan));
                        if (izvan > 0.05)
                        {
                            zastita.Add(FormattableString.Invariant($"{ime}: {izvan:0.###} mm² produkcijskog obrisa izvan A"));
                        }
                    }
                }
            }
        }

        var redovi = new List<string>();
        string Izvjestaj(string stanje) => V3Izvjestaj(stanje, vrhovi, zastita, redovi);
        File.WriteAllText(izvjestaj, Izvjestaj("obrisi gotovi"));
        var oznakaA = FormattableString.Invariant($"A (t = {V3T})");

        // ---- 1) veliki lim 59 / 3 zaključana: A (glavni slučaj) ----
        var (ulaz59, _) = V3Ulaz(sviDijelovi, V1Fiksni);
        var a59 = await V3Raspored(ulaz59, konture, () => new V3Izvor(poligoniA, Razmak, Kutovi), izvjestaj, s => Izvjestaj("59 / 3 A u tijeku: " + s));
        redovi.Add(V3Redak("59 / 3 zaključana", oznakaA, a59, null));
        File.WriteAllText(izvjestaj, Izvjestaj("59 / 3 A gotov"));

        // ---- 2) 52 DXF baseline (produkcijski izvor) ----
        var dxf52 = sviDijelovi.Take(52).ToList();
        var (ulaz52, priprema52) = V3Ulaz(dxf52, []);
        var baseline = await V3Raspored(
            ulaz52,
            konture,
            () =>
            {
                var producent = new PreparedNfpSetBuilder(new NestingGeometryService(Resolver(), Pipeline()), new NestingCollisionService());
                return producent.CreateLazyProvider(producent.ResolveVariants(priprema52, CancellationToken.None), paralelno: true);
            },
            izvjestaj,
            s => Izvjestaj("52 DXF baseline u tijeku: " + s));
        redovi.Add(V3Redak("52 DXF", "baseline (produkcija)", baseline, null));
        File.WriteAllText(izvjestaj, Izvjestaj("52 DXF baseline gotov"));

        // ---- 3) 52 DXF A ----
        var a52 = await V3Raspored(ulaz52, konture, () => new V3Izvor(poligoniA, Razmak, Kutovi), izvjestaj, s => Izvjestaj("52 DXF A u tijeku: " + s));
        redovi.Add(V3Redak("52 DXF", oznakaA, a52, baseline));

        File.WriteAllText(izvjestaj, Izvjestaj("završeno"));
        zastita.ShouldBeEmpty("A obris mora biti nadskup produkcijskog");
    }

    /// <summary>Sažetak jednog rasporeda — rezultat i izvor NE preživljavaju mjerenje.</summary>
    private sealed record V3Sazetak(
        string Ishod,
        bool Uspjeh,
        int Smjesteno,
        int Ukupno,
        double Sekundi,
        double StartGb,
        double VrhGb,
        double VrhHeapGb,
        int Parova,
        int Poziva,
        double NajskupljiPozivS,
        string NajskupljiPoziv,
        List<(double Kut, Aabb Okvir)> Komadi,
        Aabb? Gabarit,
        int Kolizija,
        int PovredaRazmaka);

    private static async Task<V3Sazetak> V3Raspored(
        SheetArrangeInput ulaz,
        Dictionary<Guid, IReadOnlyList<Contour>> konture,
        Func<INfpProvider> stvoriIzvor,
        string izvjestaj,
        Func<string, string> pisi)
    {
        V3KompaktniGc();
        using var proces = Process.GetCurrentProcess();
        proces.Refresh();
        var start = proces.WorkingSet64;
        var limit = start + (long)(V1LimitMemorijeGb * 1024 * 1024 * 1024);
        var vrh = start;
        var vrhHeap = GC.GetTotalMemory(false);

        var sat = new V3Sat(stvoriIzvor());
        using var cts = new CancellationTokenSource();
        string? prekid = null;
        double? prekidMs = null;
        var sw = Stopwatch.StartNew();
        var zadatak = Task.Run(() => new NfpSheetArrangeStrategy().Arrange(ulaz, sat, null, cts.Token));
        while (await Task.WhenAny(zadatak, Task.Delay(500)) != zadatak)
        {
            proces.Refresh();
            vrh = Math.Max(vrh, proces.WorkingSet64);
            vrhHeap = Math.Max(vrhHeap, GC.GetTotalMemory(false));
            if (prekid is null && (sw.Elapsed > TimeSpan.FromMinutes(V1LimitMinuta) || proces.WorkingSet64 > limit))
            {
                prekid = sw.Elapsed > TimeSpan.FromMinutes(V1LimitMinuta)
                    ? FormattableString.Invariant($"vremenski limit {V1LimitMinuta:0} min")
                    : FormattableString.Invariant($"porast radne memorije > {V1LimitMemorijeGb:0} GB");
                prekidMs = sw.Elapsed.TotalMilliseconds;
                cts.Cancel();
                File.WriteAllText(izvjestaj, pisi(prekid + ", prekid zatražen"));
            }
            else if (prekidMs is { } p && sw.Elapsed.TotalMilliseconds - p > V1GracijaMinuta * 60_000.0)
            {
                File.WriteAllText(izvjestaj, pisi(FormattableString.Invariant(
                    $"**{prekid}: raspoređivač se nije odazvao na prekid u {V1GracijaMinuta:0} min — proces testa se gasi** (parova {sat.Parova}, najskuplji poziv {sat.NajskupljiS:0.0} s: {sat.Najskupljiji})")));
                Environment.Exit(5);
            }
        }

        var sekundi = sw.Elapsed.TotalSeconds;
        proces.Refresh();
        vrh = Math.Max(vrh, proces.WorkingSet64);
        vrhHeap = Math.Max(vrhHeap, GC.GetTotalMemory(false));

        SheetArrangeResult? rezultat;
        try
        {
            rezultat = await zadatak;
        }
        catch (OperationCanceledException)
        {
            rezultat = null;
        }

        var komadi = new List<(double Kut, Aabb Okvir)>();
        Aabb? gabarit = null;
        int kolizija = 0, povreda = 0;
        if (rezultat is { Outcome: SheetArrangeOutcome.Success })
        {
            var svi = rezultat.Placements.Concat(ulaz.Fixed).ToList();
            var metal = svi.Select(p => PlacedMetal.From(p, konture[p.PartId])).ToList();
            komadi.AddRange(rezultat.Placements.Select((p, i) => (p.RotationDegrees, metal[i].Bounds)));
            gabarit = metal.Select(m => m.Bounds).Aggregate((x, y) => x.Union(y));
            for (var i = 0; i < metal.Count; i++)
            {
                for (var j = i + 1; j < metal.Count; j++)
                {
                    if (!metal[i].Bounds.Intersects(metal[j].Bounds, Razmak))
                    {
                        continue;
                    }

                    if (metal[i].Overlaps(metal[j]))
                    {
                        kolizija++;
                    }
                    else if (metal[i].MinimumDistance(metal[j], Razmak) < Razmak - 0.1)
                    {
                        povreda++;
                    }
                }
            }
        }

        var ishod = rezultat is null ? "**" + (prekid ?? "prekinuto") + "**" : rezultat.Outcome.ToString();
        return new V3Sazetak(
            ishod,
            rezultat is { Outcome: SheetArrangeOutcome.Success },
            rezultat?.Placements.Count ?? 0,
            ulaz.Placements.Count,
            sekundi,
            start / 1e9,
            vrh / 1e9,
            vrhHeap / 1e9,
            sat.Parova,
            sat.Poziva,
            sat.NajskupljiS,
            sat.Najskupljiji,
            komadi,
            gabarit,
            kolizija,
            povreda);
    }

    private static void V3KompaktniGc()
    {
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
    }

    /// <summary>Mjerni omotač izvora: broj poziva, broj različitih traženih parova i najskuplji skupni poziv.</summary>
    private sealed class V3Sat(INfpProvider unutarnji) : INfpProvider
    {
        private readonly HashSet<(NfpVariantKey, NfpVariantKey)> _parovi = [];
        private readonly object _brava = new();

        public double SpacingMm => unutarnji.SpacingMm;

        public System.Collections.ObjectModel.ReadOnlyCollection<double> Rotations => unutarnji.Rotations;

        public System.Collections.ObjectModel.ReadOnlyCollection<NfpVariantKey> Variants => unutarnji.Variants;

        public int Parova
        {
            get
            {
                lock (_brava)
                {
                    return _parovi.Count;
                }
            }
        }

        public int Poziva { get; private set; }

        public double NajskupljiS { get; private set; }

        public string Najskupljiji { get; private set; } = "—";

        public NfpRegion GetForbiddenTranslations(NfpVariantKey stationary, NfpVariantKey moving, CancellationToken cancellationToken)
            => GetForbiddenTranslations([stationary], moving, cancellationToken)[0];

        public IReadOnlyList<NfpRegion> GetForbiddenTranslations(IReadOnlyList<NfpVariantKey> stationary, NfpVariantKey moving, CancellationToken cancellationToken)
        {
            var sw = Stopwatch.StartNew();
            var r = unutarnji.GetForbiddenTranslations(stationary, moving, cancellationToken);
            var s = sw.Elapsed.TotalSeconds;
            lock (_brava)
            {
                Poziva++;
                foreach (var st in stationary)
                {
                    _parovi.Add((st, moving));
                }

                if (s > NajskupljiS)
                {
                    NajskupljiS = s;
                    Najskupljiji = FormattableString.Invariant(
                        $"pomični {moving.PartId.ToString()[..8]} {moving.RotationDegrees:0}°, nepomičnih {stationary.Count}, najveći NFP {(r.Count == 0 ? 0 : r.Max(x => x.Outline.Count)):N0} vrhova");
                }
            }

            return r;
        }
    }

    private static (SheetArrangeInput Ulaz, NfpPreparationInput Priprema) V3Ulaz(
        List<(string Ime, Dio Dio)> dijelovi, IReadOnlyCollection<(string Ime, double X, double Y)> fiksniPopis)
    {
        var lim = Guid.NewGuid();
        var placements = new List<Placement>();
        var fiksni = new List<Placement>();
        var okviri = new Dictionary<SheetArrangeOrientationKey, Aabb>();
        foreach (var (ime, dio) in dijelovi)
        {
            if (fiksniPopis.FirstOrDefault(x => x.Ime == ime) is { Ime: not null } f)
            {
                var p = new Placement { PartId = dio.Id, SheetId = lim, Position = new Point2(f.X, f.Y) };
                okviri[new SheetArrangeOrientationKey(p.Id, 0.0)] = PlacementOrientation.Bounds(p with { Position = Point2.Origin }, dio.Konture)!.Value;
                fiksni.Add(p);
                continue;
            }

            var k = new Placement { PartId = dio.Id, SheetId = lim };
            foreach (var kut in Kutovi)
            {
                okviri[new SheetArrangeOrientationKey(k.Id, kut)] =
                    PlacementOrientation.Bounds(k with { Position = Point2.Origin, RotationDegrees = kut }, dio.Konture)!.Value;
            }

            placements.Add(k);
        }

        var ulaz = new SheetArrangeInput
        {
            UsableSheetBounds = new Aabb(Margina, Margina, 8000.0 - Margina, 4000.0 - Margina),
            SpacingBetweenPartsMm = Razmak,
            AllowedRotationsDegrees = Kutovi,
            Placements = placements,
            OrientedBounds = okviri,
            Fixed = fiksni,
        };
        var priprema = new NfpPreparationInput
        {
            Parts = [.. dijelovi.Select(x => new NfpPartContours { PartId = x.Dio.Id, Contours = x.Dio.Konture })],
            RotationsDegrees = Kutovi,
            Options = new NestingGeometryOptions
            {
                SpacingBetweenPartsMm = Razmak,
                TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
            },
        };
        return (ulaz, priprema);
    }

    /// <summary>A obris: isti lanac kao <c>NestingGeometryService.Build</c>, uz DP(t) prije napuhavanja za S/2 + t. Više tijela → produkcijski okvir.</summary>
    private static (NestingPolygon Obris, int DpVrhova) V3Obris(
        Guid partId, IReadOnlyList<Contour> konture, double kut, NestingGeometryOptions opcije, NestingGeometryService geometrija)
    {
        var vanjske = konture.Where(c => c.Kind == ContourKind.Outer).ToList();
        if (vanjske.Count != 1)
        {
            var okvir = geometrija.FromContours(partId, konture, kut, opcije).Polygon!;
            return (okvir, okvir.Outline.Count);
        }

        var stupnjevi = NestingGeometryService.NormalizeDegrees(kut);
        var orijentirana = NestingGeometryService.Orient(vanjske[0], stupnjevi);
        var tesselirano = V3Tesseliraj(orijentirana.Polyline, opcije.TessellationToleranceMm);
        var dp = V2DouglasPeucker(tesselirano, V3T);
        var prsteni = ClipperAdapter.InflateClosed(dp, (opcije.SpacingBetweenPartsMm / 2.0) + V3T);
        var najveci = prsteni.MaxBy(r => Math.Abs(MathUtil.SignedArea(r)))!;
        var obris = V3Normaliziraj(najveci);
        return (new NestingPolygon
        {
            PartId = partId,
            Outline = obris,
            Bounds = Aabb.FromPoints(obris),
            Key = new NestingGeometryKey(
                NestingGeometryFingerprinter.Of(vanjske[0]),
                RotationDegrees: stupnjevi,
                opcije.SpacingBetweenPartsMm,
                opcije.TessellationToleranceMm),
        }, dp.Count);
    }

    /// <summary>Prijepis produkcijskog <c>Tessellate</c> (lukovi u tetive, bez ponovljene zadnje točke).</summary>
    private static List<Point2> V3Tesseliraj(Polyline2 polyline, double tolerancija)
    {
        var tocke = new List<Point2>(polyline.Count * 2);
        foreach (var segment in polyline)
        {
            if (segment is ArcSeg luk)
            {
                var t = Tessellation.TessellateArc(luk, tolerancija);
                for (var i = 0; i < t.Count - 1; i++)
                {
                    tocke.Add(t[i]);
                }
            }
            else
            {
                tocke.Add(segment.StartPoint);
            }
        }

        if (tocke.Count > 1 && tocke[0].AlmostEquals(tocke[^1], tolerancija))
        {
            tocke.RemoveAt(tocke.Count - 1);
        }

        return tocke;
    }

    /// <summary>Prijepis produkcijskog <c>Normalize</c>: CCW, početak u leksikografski najmanjoj točki.</summary>
    private static List<Point2> V3Normaliziraj(List<Point2> prsten)
    {
        if (MathUtil.SignedArea(prsten) < 0.0)
        {
            prsten.Reverse();
        }

        var pocetak = 0;
        for (var i = 1; i < prsten.Count; i++)
        {
            if (prsten[i].X < prsten[pocetak].X || (prsten[i].X.Equals(prsten[pocetak].X) && prsten[i].Y < prsten[pocetak].Y))
            {
                pocetak = i;
            }
        }

        return [.. Enumerable.Range(0, prsten.Count).Select(i => prsten[(pocetak + i) % prsten.Count])];
    }

    /// <summary>Testni lijeni paralelni izvor nad A-obrisima (isti obrazac kao produkcijski <c>LazyNfpProvider</c>; vlastiti keš).</summary>
    private sealed class V3Izvor : INfpProvider
    {
        private readonly Dictionary<NfpVariantKey, NestingPolygon> _poligoni;
        private readonly Dictionary<(NfpVariantKey, NfpVariantKey), NfpRegion> _dohvaceni = [];
        private readonly NestingCollisionService _kolizija = new();

        public V3Izvor(Dictionary<NfpVariantKey, NestingPolygon> poligoni, double razmak, double[] kutovi)
        {
            _poligoni = poligoni;
            SpacingMm = razmak;
            Rotations = new System.Collections.ObjectModel.ReadOnlyCollection<double>([.. kutovi.Order()]);
            Variants = new System.Collections.ObjectModel.ReadOnlyCollection<NfpVariantKey>(
                [.. poligoni.Keys.OrderBy(k => k.PartId).ThenBy(k => k.RotationDegrees)]);
        }

        public double SpacingMm { get; }

        public System.Collections.ObjectModel.ReadOnlyCollection<double> Rotations { get; }

        public System.Collections.ObjectModel.ReadOnlyCollection<NfpVariantKey> Variants { get; }

        public int DistinctPairs => _dohvaceni.Count;

        public NfpRegion GetForbiddenTranslations(NfpVariantKey stationary, NfpVariantKey moving, CancellationToken cancellationToken)
            => GetForbiddenTranslations([stationary], moving, cancellationToken)[0];

        public IReadOnlyList<NfpRegion> GetForbiddenTranslations(IReadOnlyList<NfpVariantKey> stationary, NfpVariantKey moving, CancellationToken cancellationToken)
        {
            var nedostaju = stationary.Where(s => !_dohvaceni.ContainsKey((s, moving))).Distinct().ToList();
            if (nedostaju.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var pomicni = _poligoni[moving];
                var izracunati = new NfpRegion[nedostaju.Count];
                Parallel.For(
                    0,
                    nedostaju.Count,
                    new ParallelOptions { CancellationToken = cancellationToken },
                    j => izracunati[j] = _kolizija.GetForbiddenTranslations(_poligoni[nedostaju[j]], pomicni));
                for (var j = 0; j < nedostaju.Count; j++)
                {
                    _dohvaceni.Add((nedostaju[j], moving), izracunati[j]);
                }
            }

            return [.. stationary.Select(s => _dohvaceni[(s, moving)])];
        }
    }

    private static string V3Redak(string skup, string varijanta, V3Sazetak m, V3Sazetak? baseline)
    {
        var osnova = FormattableString.Invariant(
            $"| {skup} | {varijanta} | {m.Sekundi:0.0} | {m.StartGb:0.00} → {m.VrhGb:0.00} (+{m.VrhGb - m.StartGb:0.00}) | {m.VrhHeapGb:0.00} | {m.Parova:N0} / {m.Poziva:N0} | {m.NajskupljiPozivS:0.00} | {m.Ishod}, {m.Smjesteno} / {m.Ukupno} |");
        if (!m.Uspjeh || m.Gabarit is not { } gab)
        {
            return osnova + " — | — | — | — | — |";
        }

        var promjene = "—";
        if (baseline is { Uspjeh: true, Gabarit: { } gabB })
        {
            var kutova = 0;
            var polozaja = 0;
            for (var i = 0; i < m.Komadi.Count; i++)
            {
                var (ka, oa) = m.Komadi[i];
                var (kb, ob) = baseline.Komadi[i];
                kutova += ka.Equals(kb) ? 0 : 1;
                polozaja += Math.Abs(oa.MinX - ob.MinX) > 1e-6 || Math.Abs(oa.MinY - ob.MinY) > 1e-6 ? 1 : 0;
            }

            promjene = FormattableString.Invariant(
                $"kut {kutova}, položaj {polozaja} / {m.Komadi.Count}; MaxY {gabB.MaxY:0.#} → {gab.MaxY:0.#} ({gab.MaxY - gabB.MaxY:+0.#;-0.#;0}); visina {(gab.Height - gabB.Height) / gabB.Height * 100.0:+0.0;-0.0;0.0} %");
        }

        return osnova + FormattableString.Invariant(
            $" {gab.MaxY:0.#} | {gab.Width:0} × {gab.Height:0} | {m.Kolizija} | {m.PovredaRazmaka} | {promjene} |");
    }

    private static string V3Izvjestaj(string stanje, List<(string Ime, int Prod, int Dp, int A, double Izvan)> vrhovi, List<string> zastita, List<string> redovi)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# V3 — A semantika: DP prije napuhavanja, t = 0,1, uvijek (mjerenje, produkcija nepromijenjena)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}. Stanje: **{stanje}**. Obris A = Normalize(Inflate(DP(Tessellate(Orient(Outer)), {V3T}), S/2 + {V3T})), Round spoj; razmak {Razmak:0}, margina {Margina:0}, [0°, 90°], lim 8000 × 4000. Server GC: {(System.Runtime.GCSettings.IsServerGC ? "DA" : "ne")}. t = 0,1 je mjerna točka, NE proizvodna odluka."));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Protokol (isti za sve): kompaktni GC prije rasporeda; izvor i rezultat žive samo unutar mjerenja; limit {V1LimitMinuta:0} min ili porast radne memorije > {V1LimitMemorijeGb:0} GB od početka tog rasporeda; {V1GracijaMinuta:0} min čekanja na prekid. Redoslijed: 59 / 3 A → 52 DXF baseline → 52 DXF A."));
        sb.AppendLine();
        sb.AppendLine(zastita.Count == 0
            ? "**Nadskup: potvrđen** — za svaki dio (0°) površina produkcijskog obrisa izvan A obrisa ≤ 0,05 mm²."
            : FormattableString.Invariant($"**Nadskup PAO** — {string.Join("; ", zastita)}."));
        sb.AppendLine();
        sb.AppendLine("## Rasporedi");
        sb.AppendLine();
        sb.AppendLine("Kolizija i razmak: NEOVISNA provjera stvarnom geometrijom (H3 `Overlaps`; S1 d < S − 0,1). Promjene: po komadu prema baselineu (okvir metala). Parova = različiti traženi parovi; poziva = skupni pozivi izvora.");
        sb.AppendLine();
        sb.AppendLine("| skup | varijanta | vrijeme [s] | radna memorija start → vrh (+porast) [GB] | vrh GC heapa [GB] | parova / poziva | najskuplji poziv [s] | ishod | MaxY | gabarit [mm] | kolizija | povreda razmaka | promjene prema baselineu |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|");
        sb.AppendLine("| 59 / 3 zaključana | baseline (produkcija) | — | — | — | — | — | **V1: zastoj na grunfu (10. komad)** | — | — | — | — | — |");
        foreach (var r in redovi)
        {
            sb.AppendLine(r);
        }

        sb.AppendLine();
        sb.AppendLine("## Vrhovi obrisa (0°), produkcija prema A — silazno po produkcijskom");
        sb.AppendLine();
        sb.AppendLine("| dio | produkcija | DP (prije napuhavanja) | A (nakon napuhavanja) | udio | produkcijskog izvan A [mm²] |");
        sb.AppendLine("|---|---|---|---|---|---|");
        foreach (var v in vrhovi.OrderByDescending(v => v.Prod))
        {
            sb.AppendLine(FormattableString.Invariant($"| {v.Ime} | {v.Prod:N0} | {v.Dp:N0} | {v.A:N0} | {(double)v.A / v.Prod:P1} | {v.Izvan:0.####} |"));
        }

        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Ukupno vrhova (0°, svi dijelovi): produkcija {vrhovi.Sum(v => v.Prod):N0}, A {vrhovi.Sum(v => v.A):N0}."));
        return sb.ToString();
    }

    // ---- V4 — razdioba broja vrhova tesseliranog obrisa (za prag A; samo mjerenje) -----------------------------

    private static readonly (int Od, int Do)[] V4Razredi =
        [(0, 100), (100, 300), (300, 600), (600, 1000), (1000, 1500), (1500, 5000), (5000, int.MaxValue)];

    /// <summary>Vrijednost <c>$ACADVER</c> iz HEADER sekcije (npr. AC1015); <c>null</c> ako je nema.</summary>
    private static string? V4Verzija(string putanja)
    {
        var retci = File.ReadAllLines(putanja);
        for (var i = 0; i + 2 < retci.Length; i++)
        {
            if (retci[i].Trim() == "$ACADVER")
            {
                return retci[i + 2].Trim();
            }
        }

        return null;
    }

    /// <summary>
    /// V4: za SVE DXF-ove u <c>tests/TestData</c> (osim mape <c>Invalid</c>; uključujući inch inačice) i katalog
    /// oblika — broj vrhova tesseliranog vanjskog obrisa (0°, tolerancija 0,05), nakon DP(0,1), A obrisa (Inflate S/2 + t)
    /// i produkcijskog obrisa (Inflate S/2). Podloga za prag A; ništa se ne odlučuje. Produkcija se ne mijenja.
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void V4_RazdiobaVrhova_Mjerenje()
    {
        var korijen = Path.GetFullPath(Path.Combine(IntegrationChain.ByVendor("."), ".."));
        var opcije = new NestingGeometryOptions
        {
            SpacingBetweenPartsMm = Razmak,
            TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
        };
        var geometrija = new NestingGeometryService(Resolver(), Pipeline());

        // Uvoz namjerno odbija (jasnom porukom) stari „entities-only" DXF bez $ACADVER i verzije starije od AutoCAD 2000
        // (AC1015) — nisu predmet ove sonde; takvi se samo popisuju.
        var datoteke = Directory.GetFiles(korijen, "*.dxf", SearchOption.AllDirectories)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Where(p => !Path.GetRelativePath(korijen, p).Replace('\\', '/').StartsWith("Invalid/", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var bezZaglavlja = datoteke.Where(p => V4Verzija(p) is not { } v || string.CompareOrdinal(v, "AC1015") < 0).ToList();
        var ulazi = datoteke
            .Except(bezZaglavlja)
            .Select(p => (Ime: Path.GetRelativePath(korijen, p).Replace('\\', '/'), Stvori: (Func<Dio>)(() => Dxf(Path.GetRelativePath(IntegrationChain.ByVendor("."), p), 1))))
            .Concat(KatalogKomadi().Select((d, i) => (Ime: FormattableString.Invariant($"katalog #{i + 1}"), Stvori: (Func<Dio>)(() => d))))
            .ToList();

        var redovi = new List<(string Ime, string Status, int Tess, int Dp, int A, int Prod)>();
        foreach (var (ime, stvori) in ulazi)
        {
            var dio = stvori();
            var vanjskih = dio.Konture.Count(c => c.Kind == ContourKind.Outer);
            if (vanjskih != 1)
            {
                redovi.Add((ime, vanjskih == 0 ? "bez vanjske konture (Unresolved)" : FormattableString.Invariant($"{vanjskih} tijela (okvir)"), 0, 0, 0, 0));
                continue;
            }

            var vanjska = dio.Konture.First(c => c.Kind == ContourKind.Outer);
            var tess = V3Tesseliraj(vanjska.Polyline, opcije.TessellationToleranceMm);
            var dp = V2DouglasPeucker(tess, V3T);
            var a = V3Obris(dio.Id, dio.Konture, 0.0, opcije, geometrija).Obris.Outline.Count;
            var prod = geometrija.FromContours(dio.Id, dio.Konture, 0.0, opcije).Polygon?.Outline.Count ?? 0;
            redovi.Add((ime, "obris", tess.Count, dp.Count, a, prod));
        }

        var obrisi = redovi.Where(r => r.Status == "obris").ToList();
        var sb = new StringBuilder();
        sb.AppendLine("# V4 — razdioba broja vrhova tesseliranog obrisa (podloga za prag A; mjerenje)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}. DXF-ovi u `tests/TestData` osim `Invalid/` ({redovi.Count - KatalogKomadi().Count}) + katalog oblika ({KatalogKomadi().Count}). Vanjski obris pod 0°, tesselacija 0,05; DP t = {V3T}; A = Inflate(DP, S/2 + t); produkcija = Inflate(tess, S/2); razmak {Razmak:0}. Prag se računa na **tesseliranom** broju vrhova. Ništa se ne odlučuje."));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Obrisa: {obrisi.Count}; okvirnih / bez obrisa: {redovi.Count - obrisi.Count}."));
        sb.AppendLine();
        sb.AppendLine("## Razdioba (tesselirani vrhovi)");
        sb.AppendLine();
        sb.AppendLine("| razred | dijelova | A / produkcija (medijan) | najmanji udio u razredu |");
        sb.AppendLine("|---|---|---|---|");
        foreach (var (od, @do) in V4Razredi)
        {
            var u = obrisi.Where(r => r.Tess >= od && r.Tess < @do).Select(r => (double)r.A / r.Prod).Order().ToList();
            var gornja = @do == int.MaxValue ? "∞" : @do.ToString(CultureInfo.InvariantCulture);
            sb.AppendLine(u.Count == 0
                ? FormattableString.Invariant($"| {od}–{gornja} | 0 | — | — |")
                : FormattableString.Invariant($"| {od}–{gornja} | {u.Count} | {u[u.Count / 2]:P1} | {u[0]:P1} |"));
        }

        sb.AppendLine();
        sb.AppendLine("## Svi obrisi, silazno po tesseliranim vrhovima");
        sb.AppendLine();
        sb.AppendLine("| dio | tesselirano | DP (t = 0,1) | A | produkcija | A / produkcija | DP / tesselirano |");
        sb.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var r in obrisi.OrderByDescending(r => r.Tess))
        {
            var oznaka = r.Tess is >= 600 and < 1500 ? "**" : string.Empty;
            sb.AppendLine(FormattableString.Invariant(
                $"| {oznaka}{r.Ime}{oznaka} | {r.Tess:N0} | {r.Dp:N0} | {r.A:N0} | {r.Prod:N0} | {(double)r.A / r.Prod:P1} | {(double)r.Dp / r.Tess:P1} |"));
        }

        sb.AppendLine();
        sb.AppendLine("Podebljano: razred 600–1500 tesseliranih vrhova (rupa u dosadašnjim podacima).");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Preskočeno (DXF bez $ACADVER ili stariji od AC1015 — uvoz ga namjerno odbija): {bezZaglavlja.Count} — {string.Join(", ", bezZaglavlja.Select(p => Path.GetRelativePath(korijen, p).Replace('\\', '/')).GroupBy(x => x.Contains('/', StringComparison.Ordinal) ? x[..x.LastIndexOf('/')] : ".").Select(g => FormattableString.Invariant($"{g.Key}: {g.Count()}")))}."));
        sb.AppendLine();
        sb.AppendLine("## Bez obrisa (okvir / Unresolved)");
        sb.AppendLine();
        foreach (var r in redovi.Where(r => r.Status != "obris"))
        {
            sb.AppendLine(FormattableString.Invariant($"- {r.Ime}: {r.Status}"));
        }

        File.WriteAllText(Path.Combine(ArtifactDir(), "V4-RAZDIOBA-VRHOVA.md"), sb.ToString());
        obrisi.Count.ShouldBeGreaterThan(0);
    }

    // ---- C0 — odziv prekida PRIJE implementacije C (samo mjerenje; produkcija nepromijenjena) --------------------

    private static readonly double[] C0VelikiLimPrekidi = [10.0, 30.0, 60.0];

    private static readonly double[] C0GrunfPrekidi = [1.0, 5.0];

    private const double C0VelikiLimCekanjeMinuta = 5.0;

    private const double C0GrunfCekanjeSekundi = 60.0;

    /// <summary>
    /// C0 (<c>docs/design/C-PREKID-NFP-PARA.md</c> §2.9): koliko se čeka nakon prekida DANAS. (b) veliki lim 59 / 3 s A
    /// (produkcijski lijeni paralelni izvor + <c>NfpSheetArrangeStrategy</c>), prekid u 10 / 30 / 60 s, svaki put hladno;
    /// (a) izvorni grunf (A isključen, 22 778 vrhova) × DXFPART5 kroz produkcijski izvor, prekid u 1 / 5 s, tvrdi limit
    /// 60 s. Bilježi: cancel_at, cancel_requested_at, cancel_observed_at, elapsed_after_cancel, ishod (prekinuto /
    /// završeno / greška s tipom / timeout). (a) ide ZADNJI: nedovršeni par nastavlja računati u pozadini do kraja procesa.
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public async Task C0_OdzivPrekida_Mjerenje()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "C0-ODZIV-PREKIDA.md");
        var redovi = new List<string>();
        void Pisi(string stanje) => File.WriteAllText(izvjestaj, C0Izvjestaj(stanje, redovi));

        var sviDijelovi = Directory.GetFiles(IntegrationChain.ByVendor("DXF"), "*.dxf", SearchOption.TopDirectoryOnly)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(p => (Ime: Path.GetFileNameWithoutExtension(p), Dio: Dxf("DXF/" + Path.GetFileName(p), 1)))
            .Concat(V1Ostali.Select(f => (Ime: Path.GetFileNameWithoutExtension(f), Dio: Dxf(f, 1))))
            .ToList();
        var imena = sviDijelovi.ToDictionary(x => x.Dio.Id, x => x.Ime);

        // ---- (b) veliki lim 59 / 3, s A (produkcijske zadane opcije) ----
        var (ulaz59, priprema59) = V3Ulaz(sviDijelovi, V1Fiksni);
        foreach (var t in C0VelikiLimPrekidi)
        {
            V3KompaktniGc();
            var producent = new PreparedNfpSetBuilder(new NestingGeometryService(Resolver(), Pipeline()), new NestingCollisionService());
            var izvor = new C0Sat(producent.CreateLazyProvider(producent.ResolveVariants(priprema59, CancellationToken.None), paralelno: true), imena);
            var napredak = new C0Napredak();
            var m = await C0Izmjeri(
                ct => new NfpSheetArrangeStrategy().Arrange(ulaz59, izvor, napredak, ct),
                t,
                TimeSpan.FromMinutes(C0VelikiLimCekanjeMinuta),
                () => FormattableString.Invariant($"smješteno {napredak.Done} / {ulaz59.Placements.Count}; {izvor.UTijeku()}"));
            redovi.Add(C0Redak("59 / 3 s A (raspored)", t, m));
            Pisi("veliki lim u tijeku");
        }

        // ---- (a) izvorni grunf × DXFPART5 (A isključen) — ZADNJI ----
        var grunf = sviDijelovi.Single(x => x.Ime.StartsWith("grunf", StringComparison.Ordinal)).Dio;
        var part5 = sviDijelovi.Single(x => x.Ime == "DXFPART5").Dio;
        foreach (var t in C0GrunfPrekidi)
        {
            var producent = new PreparedNfpSetBuilder(new NestingGeometryService(Resolver(), Pipeline()), new NestingCollisionService());
            var razrjesenje = producent.ResolveVariants(
                new NfpPreparationInput
                {
                    Parts =
                    [
                        new NfpPartContours { PartId = grunf.Id, Contours = grunf.Konture },
                        new NfpPartContours { PartId = part5.Id, Contours = part5.Konture },
                    ],
                    RotationsDegrees = [0.0],
                    Options = new NestingGeometryOptions
                    {
                        SpacingBetweenPartsMm = Razmak,
                        TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
                        SimplificationToleranceMm = 0.0,
                    },
                },
                CancellationToken.None);
            var izvor = producent.CreateLazyProvider(razrjesenje, paralelno: true);
            var m = await C0Izmjeri(
                ct => izvor.GetForbiddenTranslations([new NfpVariantKey(part5.Id, 0.0)], new NfpVariantKey(grunf.Id, 0.0), ct),
                t,
                TimeSpan.FromSeconds(C0GrunfCekanjeSekundi),
                () => "jedan par (pomični grunf 22 778 vrhova, nepomični DXFPART5)");
            redovi.Add(C0Redak("izvorni grunf × DXFPART5 (par)", t, m));
            Pisi("izvorni grunf u tijeku");
        }

        Pisi("završeno");
        redovi.Count.ShouldBe(C0VelikiLimPrekidi.Length + C0GrunfPrekidi.Length);
    }

    private sealed record C0Mjera(double ZatrazenoS, double? OpazenoS, string Ishod, string StanjePriPrekidu);

    /// <summary>Pokreće rad, traži prekid u <paramref name="prekidNakon"/> s i čeka odziv najviše <paramref name="cekanje"/>.</summary>
    private static async Task<C0Mjera> C0Izmjeri(Func<CancellationToken, object> rad, double prekidNakon, TimeSpan cekanje, Func<string> stanje)
    {
        using var cts = new CancellationTokenSource();
        var sw = Stopwatch.StartNew();
        var zadatak = Task.Run(() => rad(cts.Token), cts.Token);

        var preRano = await Task.WhenAny(zadatak, Task.Delay(TimeSpan.FromSeconds(prekidNakon))) == zadatak;
        if (preRano)
        {
            return new C0Mjera(double.NaN, sw.Elapsed.TotalSeconds, "završeno PRIJE prekida — " + C0Ishod(zadatak), stanje());
        }

        var stanjePriPrekidu = stanje();
        cts.Cancel();
        var zatrazeno = sw.Elapsed.TotalSeconds;
        var stigao = await Task.WhenAny(zadatak, Task.Delay(cekanje)) == zadatak;
        return stigao
            ? new C0Mjera(zatrazeno, sw.Elapsed.TotalSeconds, C0Ishod(zadatak), stanjePriPrekidu)
            : new C0Mjera(zatrazeno, null, FormattableString.Invariant($"**timeout — prekid nije opažen u {cekanje.TotalSeconds:0} s**"), stanjePriPrekidu);
    }

    private static string C0Ishod(Task zadatak) => zadatak.Status switch
    {
        TaskStatus.Canceled => "prekinuto (OperationCanceledException)",
        TaskStatus.RanToCompletion => "završeno bez prekida",
        TaskStatus.Faulted => "**greška: " + string.Join(", ", zadatak.Exception!.InnerExceptions.Select(e => e is AggregateException a
            ? FormattableString.Invariant($"AggregateException [{string.Join(", ", a.InnerExceptions.Select(x => x.GetType().Name))}]")
            : e.GetType().Name)) + "**",
        _ => zadatak.Status.ToString(),
    };

    private static string C0Redak(string scenarij, double prekidNakon, C0Mjera m)
    {
        var zatrazeno = double.IsNaN(m.ZatrazenoS) ? "—" : m.ZatrazenoS.ToString("0.00", CultureInfo.InvariantCulture);
        var opazeno = m.OpazenoS is { } o ? o.ToString("0.00", CultureInfo.InvariantCulture) : "—";
        var nakon = m.OpazenoS is { } o2 && !double.IsNaN(m.ZatrazenoS) ? (o2 - m.ZatrazenoS).ToString("0.00", CultureInfo.InvariantCulture) : "—";
        return FormattableString.Invariant(
            $"| {scenarij} | {prekidNakon:0} | {zatrazeno} | {opazeno} | **{nakon}** | {m.Ishod} | {m.StanjePriPrekidu} |");
    }

    private static string C0Izvjestaj(string stanje, List<string> redovi)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# C0 — odziv prekida PRIJE implementacije C (mjerenje, produkcija nepromijenjena)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}. Stanje: **{stanje}**. Server GC: {(System.Runtime.GCSettings.IsServerGC ? "DA" : "ne")}, dretvi: {Environment.ProcessorCount}. Vremena od početka rada; elapsed_after_cancel = cancel_observed_at − cancel_requested_at. Tvrdi limit čekanja: veliki lim {C0VelikiLimCekanjeMinuta:0} min, izvorni grunf {C0GrunfCekanjeSekundi:0} s. Bez kriterija prihvaćanja."));
        sb.AppendLine();
        sb.AppendLine("Veliki lim: 59 dijelova / 3 zaključana, 8000 × 4000, [0°, 90°], s A (produkcija), svaki put hladan izvor. Izvorni grunf: A isključen (t = 0), jedan par kroz produkcijski lijeni izvor; nedovršeni par nakon timeouta računa dalje u pozadini (zato ide zadnji).");
        sb.AppendLine();
        sb.AppendLine("| scenarij | cancel_at [s] | cancel_requested_at [s] | cancel_observed_at [s] | elapsed_after_cancel [s] | ishod | stanje pri prekidu |");
        sb.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var r in redovi)
        {
            sb.AppendLine(r);
        }

        return sb.ToString();
    }

    private sealed class C0Napredak : IProgress<SheetArrangeProgress>
    {
        private int _done;

        public int Done => Volatile.Read(ref _done);

        public void Report(SheetArrangeProgress value) => Volatile.Write(ref _done, value.Done);
    }

    /// <summary>Mjerni omotač: zna je li poziv izvora u tijeku, koji i koliko dugo. Samo delegira.</summary>
    private sealed class C0Sat(INfpProvider unutarnji, Dictionary<Guid, string> imena) : INfpProvider
    {
        private readonly object _brava = new();
        private readonly Stopwatch _poziv = new();
        private string? _trenutni;

        public double SpacingMm => unutarnji.SpacingMm;

        public System.Collections.ObjectModel.ReadOnlyCollection<double> Rotations => unutarnji.Rotations;

        public System.Collections.ObjectModel.ReadOnlyCollection<NfpVariantKey> Variants => unutarnji.Variants;

        public string UTijeku()
        {
            lock (_brava)
            {
                return _trenutni is null
                    ? "poziv izvora: nema (pretraga)"
                    : FormattableString.Invariant($"poziv izvora u tijeku {_poziv.Elapsed.TotalSeconds:0.0} s: {_trenutni}");
            }
        }

        public NfpRegion GetForbiddenTranslations(NfpVariantKey stationary, NfpVariantKey moving, CancellationToken cancellationToken)
            => GetForbiddenTranslations([stationary], moving, cancellationToken)[0];

        public IReadOnlyList<NfpRegion> GetForbiddenTranslations(IReadOnlyList<NfpVariantKey> stationary, NfpVariantKey moving, CancellationToken cancellationToken)
        {
            lock (_brava)
            {
                _trenutni = FormattableString.Invariant($"pomični {imena.GetValueOrDefault(moving.PartId, "?")} {moving.RotationDegrees:0}°, nepomičnih {stationary.Count}");
                _poziv.Restart();
            }

            try
            {
                return unutarnji.GetForbiddenTranslations(stationary, moving, cancellationToken);
            }
            finally
            {
                lock (_brava)
                {
                    _trenutni = null;
                }
            }
        }
    }

    private static List<(string Naziv, List<Dio> Dijelovi, Aabb Ploha, bool Off)> Skupovi() =>
    [
        ("sub + fi55", [Dxf("sub_93x51.dxf", 8), Dxf("fi55.dxf", 8)], Ploha(2000.0, 1000.0), true),
        ("K — katalog 10 × 4", KatalogKomadi(), Ploha(800.0, 800.0), true),
        ("D — DXFPAR", [Dxf("DXF/DXFPAR0101.dxf", 1), Dxf("DXF/DXFPAR0102.dxf", 2), Dxf("DXF/DXFPAR0103.dxf", 2), Dxf("DXF/DXFPAR0104.dxf", 2), Dxf("DXF/DXFPAR0105.dxf", 2)], Ploha(2000.0, 500.0), false),
    ];

    private static Aabb Ploha(double w, double h) => new(Margina, Margina, w - Margina, h - Margina);

    private static (SheetArrangeInput Ulaz, PreparedNfpSet Skup) Pripremi(List<Dio> dijelovi, Aabb ploha)
    {
        var konture = dijelovi.ToDictionary(d => d.Id, d => d.Konture);
        var lim = Guid.NewGuid();
        var placements = dijelovi
            .SelectMany(d => Enumerable.Repeat(d.Id, d.Komada))
            .Select(id => new Placement { PartId = id, SheetId = lim })
            .ToList();

        var okviri = new Dictionary<SheetArrangeOrientationKey, Aabb>();
        foreach (var p in placements)
        {
            foreach (var kut in Kutovi)
            {
                okviri[new SheetArrangeOrientationKey(p.Id, kut)] =
                    PlacementOrientation.Bounds(p with { Position = Point2.Origin, RotationDegrees = kut }, konture[p.PartId])!.Value;
            }
        }

        var ulaz = new SheetArrangeInput
        {
            UsableSheetBounds = ploha,
            SpacingBetweenPartsMm = Razmak,
            AllowedRotationsDegrees = Kutovi,
            Placements = placements,
            OrientedBounds = okviri,
        };

        var opcije = new NestingGeometryOptions
        {
            SpacingBetweenPartsMm = Razmak,
            TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
        };
        var producent = new PreparedNfpSetBuilder(new NestingGeometryService(Resolver(), Pipeline()), new NestingCollisionService());
        var razrjesenje = producent.ResolveVariants(
            new NfpPreparationInput
            {
                Parts = [.. dijelovi.Select(d => new NfpPartContours { PartId = d.Id, Contours = d.Konture })],
                RotationsDegrees = Kutovi,
                Options = opcije,
            },
            CancellationToken.None);
        razrjesenje.IsComplete.ShouldBeTrue();
        return (ulaz, producent.PreparePairs(razrjesenje, null, CancellationToken.None));
    }

    private static List<Dio> KatalogKomadi() =>
    [
        Oblik("std.circle", 4, ("diameter", 50.0)),
        Oblik("std.circle", 4, ("diameter", 80.0)),
        Oblik("inostvor.shape.ring", 4, ("outer", 100.0), ("inner", 60.0)),
        Oblik("std.hexagon", 4, ("acrossFlats", 60.0)),
        Oblik("std.rectangle", 4, ("width", 120.0), ("height", 60.0), ("corner", 0.0)),
        Oblik("std.rectangle", 4, ("width", 80.0), ("height", 40.0), ("corner", 5.0)),
        Oblik("std.rectangle", 4, ("width", 60.0), ("height", 60.0), ("corner", 0.0)),
        Oblik("std.slot", 4, ("length", 100.0), ("width", 20.0)),
        Oblik("std.slot", 4, ("length", 60.0), ("width", 15.0)),
        Oblik("inostvor.shape.plate4holes", 4, ("width", 150.0), ("height", 100.0), ("corner", 10.0), ("hole", 13.0), ("edgeX", 20.0), ("edgeY", 20.0)),
    ];

    private static Dio Oblik(string templateId, int komada, params (string Kljuc, double Vrijednost)[] parametri)
    {
        var part = new Part
        {
            Name = templateId,
            Source = PartSource.FromShape(templateId, parametri.ToDictionary(p => p.Kljuc, p => p.Vrijednost)),
        };

        return new Dio(part.Id, Pipeline().Process(Resolver().Resolve(part.Source, []), ContourBuildSettings.Default).Contours, komada);
    }

    private static Dio Dxf(string relativnaPutanja, int komada)
    {
        var source = ProjectDxfSource.Create(Path.GetFileName(relativnaPutanja), IntegrationChain.ByVendor(relativnaPutanja));
        var part = new Part { Name = Path.GetFileNameWithoutExtension(relativnaPutanja), Source = PartSource.FromDxf(source.Id) };
        return new Dio(part.Id, Pipeline().Process(Resolver().Resolve(part.Source, [source]), ContourBuildSettings.Default).Contours, komada);
    }

    private static PartGeometryResolver Resolver() => new(
        new NetDxfImporter(),
        new ShapeTemplateCatalog(new IShapeTemplate[]
        {
            new CircleTemplate(),
            new RectangleTemplate(),
            new SlotTemplate(),
            new HexagonTemplate(),
            new RingTemplate(),
            new PlateWith4HolesTemplate(),
        }));

    private static GeometryPipeline Pipeline() => new(
        new ContourBuilder(),
        new ContourClassifier(),
        new ToolpathValidator(
        [
            new OpenContourRule(),
            new JoinedGapsRule(),
            new SelfIntersectionRule(),
            new DuplicateGeometryRule(),
        ]));

    private static string ArtifactDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Inostvor.sln")))
        {
            dir = dir.Parent;
        }

        dir.ShouldNotBeNull("korijen repozitorija nije pronađen");
        var path = Path.Combine(dir.FullName, "artifacts", "nfp-spike");
        Directory.CreateDirectory(path);
        return path;
    }
}
