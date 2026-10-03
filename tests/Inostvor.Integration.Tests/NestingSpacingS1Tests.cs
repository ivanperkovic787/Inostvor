using System.Diagnostics;
using System.Globalization;
using System.Text;
using Inostvor.Cam.Nesting;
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
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// S1 — MJERENJE prije odluke o povredi razmaka. Produkcija se NE mijenja; <c>HasCollision</c> ostaje H3.
///
/// <para><b>Povreda razmaka</b> (prijedlog): metal se ne dodiruje (<see cref="PlacedMetal.Overlaps"/> = false), ali je
/// najmanja udaljenost svih zatvorenih obrisa dvaju komada &lt; S − τ.</para>
///
/// <para><b>Točna udaljenost</b> (referenca, samo ova sonda): segment–segment za pravac–pravac, pravac–luk i luk–luk —
/// krajevi prema drugom segmentu + unutarnje kritične točke (pravac–luk: točka luka u smjeru normale pravca; luk–luk:
/// točke na spojnici središta; koncentrični lukovi: |R1 − R2| ako se kutni rasponi preklapaju). Kontrola: za svaku
/// toleranciju t mora vrijediti |d_tess − d_točno| ≤ 2t (Hausdorffova granica tesselacije) — inače se brojke ne
/// tumače.</para>
///
/// <para><b>Tesselirana udaljenost</b> (kandidat): lukovi u tetive (<c>Tessellation.TessellateArc</c>, t = 0,05 / 0,01 /
/// 0,001 mm), zatim pravac–pravac.</para>
/// </summary>
public sealed class NestingSpacingS1Tests
{
    private const double S = 5.0;
    private const double Margina = 10.0;
    private const double SusjedPojas = 0.5;
    private const double Daleko = 5.0;
    private const int Koraka = 20;
    private const double Korak = 5.0;
    private const double TauVrijeme = 0.1;
    private const double TessVrijeme = 0.05;
    private const double KutEps = 1e-12;

    private static readonly double[] Kutovi = [0.0, 90.0];
    private static readonly double[] Tau = [0.0, 0.02, 0.05, 0.1, 0.15];
    private static readonly double[] Delte = [0.05, 0.1, 0.2, 0.5, 1.0, 2.0];
    private static readonly double[] TessTol = [0.05, 0.01, 0.001];
    private static readonly double[] Znakovi = [1.0, -1.0];
    private static readonly double[] PomaciKruga = [0.0, 0.1, 0.5, 2.0];

    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void S1_PovredaRazmaka()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "S1-POVREDA-RAZMAKA.md");
        var sb = new StringBuilder();
        void Flush() => File.WriteAllText(izvjestaj, sb.ToString());

        sb.AppendLine("# S1 — povreda razmaka: mjerenje prije odluke");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} — `NestingSpacingS1Tests` (trait `Mjerenje`). **Produkcija nije mijenjana.** S = {S:0} mm, margina {Margina:0} mm, kutovi [0°, 90°]. Jedno pokretanje."));
        sb.AppendLine();
        sb.AppendLine("- **d** = najmanja udaljenost svih zatvorenih obrisa (vanjskih i rupa) dvaju komada; parovi u koliziji (H3 `Overlaps`) se ne mjere (kolizija ima prednost);");
        sb.AppendLine(FormattableString.Invariant($"- **susjed** = d_točno < S + {SusjedPojas:0.0} mm (NFP susjedi bi idealno bili točno na S); **nesusjed** = ostali (okviri udaljeni ≥ S + {Daleko:0} mm se ne mjere — d je sigurno veći);"));
        sb.AppendLine("- **točno** = analitička udaljenost segment–segment (referenca); **t = …** = tesselirani lukovi pa pravac–pravac;");
        sb.AppendLine("- **oznaka** pri τ: d_metoda < S − τ;");
        sb.AppendLine("- **kontrola**: |d_t − d_točno| ≤ 2t za svaki izmjereni par i svaki t (inače brojke ne vrijede).");
        sb.AppendLine();
        Flush();

        var kontrolaPala = new List<string>();
        var greske = new List<(string Vrsta, double MinR, double T, double Err)>();

        foreach (var (naziv, dijelovi, sirina, visina, nfp) in Rasporedi())
        {
            var raspored = Rasporedi(dijelovi, sirina, visina, nfp);
            if (raspored is not { } r)
            {
                sb.AppendLine(FormattableString.Invariant($"## {naziv}"));
                sb.AppendLine();
                sb.AppendLine("Raspoređivač nije vratio uspjeh — skup preskočen.");
                sb.AppendLine();
                Flush();
                continue;
            }

            Rezultat(sb, naziv, r.Placements, r.Konture, kontrolaPala, greske);
            Flush();
        }

        KrugUPrstenu(sb, kontrolaPala, greske);
        TablicaGresaka(sb, greske);

        sb.AppendLine(kontrolaPala.Count == 0
            ? "**Kontrola: PROŠLA** — |d_t − d_točno| ≤ 2t za sve izmjerene parove i sve t. Brojke se smiju tumačiti."
            : FormattableString.Invariant($"**Kontrola PALA** ({kontrolaPala.Count}) — prvih 10: {string.Join("; ", kontrolaPala.Take(10))}. Brojke se NE tumače."));
        sb.AppendLine();
        sb.AppendLine("> Samo mjerenje. Prag τ, metoda (točno / tesselirano) i prikaz u UI-ju su zasebne odluke.");
        Flush();

        kontrolaPala.ShouldBeEmpty("kontrola udaljenosti S1");
    }

    // ---- Jedan raspored -----------------------------------------------------------------------------------------

    private sealed class Komad
    {
        public required Placement Placement { get; init; }

        public required List<ISegment> Segmenti { get; init; }

        public required List<Aabb> SegOkviri { get; init; }

        public required Aabb Okvir { get; init; }

        public required PlacedMetal Metal { get; init; }

        /// <summary>Tesselirani segmenti po toleranciji (lijeno; samo za analizu, ne za mjerenje vremena).</summary>
        public Dictionary<double, (List<LineSeg> Seg, List<Aabb> Okv)> TessPoT { get; } = new();

        public (List<LineSeg> Seg, List<Aabb> Okv) TessT(double t)
        {
            if (!TessPoT.TryGetValue(t, out var r))
            {
                var seg = Tess(Segmenti, t);
                r = (seg, seg.Select(x => x.Bounds).ToList());
                TessPoT[t] = r;
            }

            return r;
        }
    }

    private readonly record struct Najbliza(double D, Point2 P, Point2 Q, string Vrsta, double MinR);

    private sealed record Par(int I, int J, Najbliza Tocno, double[] Tess);

    private static void Rezultat(
        StringBuilder sb,
        string naziv,
        List<Placement> placements,
        Dictionary<Guid, IReadOnlyList<Contour>> konture,
        List<string> kontrolaPala,
        List<(string Vrsta, double MinR, double T, double Err)> greske)
    {
        var komadi = placements.Select(p => Napravi(p, konture[p.PartId])).ToList();

        // ---- Miran raspored: svi parovi --------------------------------------------------------------------------
        var kolizija = 0;
        var dalekih = 0;
        var parovi = new List<Par>();
        for (var i = 0; i < komadi.Count; i++)
        {
            for (var j = i + 1; j < komadi.Count; j++)
            {
                if (komadi[i].Metal.Overlaps(komadi[j].Metal))
                {
                    kolizija++;
                    continue;
                }

                if (Razmak(komadi[i].Okvir, komadi[j].Okvir) >= S + Daleko)
                {
                    dalekih++;
                    continue;
                }

                parovi.Add(Izmjeri(komadi[i], komadi[j], i, j, naziv, kontrolaPala, greske));
            }
        }

        var susjedi = parovi.Where(p => p.Tocno.D < S + SusjedPojas).ToList();
        var nesusjedi = parovi.Where(p => p.Tocno.D >= S + SusjedPojas).ToList();

        sb.AppendLine(FormattableString.Invariant($"## {naziv} — {komadi.Count} komada"));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Parova: kolizija (H3) {kolizija}; daleko (okviri ≥ S + {Daleko:0}) {dalekih}; izmjereno {parovi.Count} → susjeda {susjedi.Count}, nesusjeda {nesusjedi.Count}."));
        sb.AppendLine();

        // d − S
        sb.AppendLine("**d − S [mm]** (min / p5 / median):");
        sb.AppendLine();
        sb.AppendLine("| skupina | točno | t = 0,05 | t = 0,01 | t = 0,001 |");
        sb.AppendLine("|---|---|---|---|---|");
        sb.AppendLine(RedDs("susjedi", susjedi));
        sb.AppendLine(RedDs("nesusjedi", nesusjedi));
        sb.AppendLine();

        // Oznake na mirnom rasporedu.
        sb.AppendLine("**Označeno na mirnom rasporedu** — parova / komada (lažne uzbune ako je raspored ispravan):");
        sb.AppendLine();
        sb.AppendLine("| metoda | " + string.Join(" | ", Tau.Select(t => FormattableString.Invariant($"τ = {t:0.###}"))) + " |");
        sb.AppendLine("|---|" + string.Concat(Tau.Select(_ => "---|")));
        sb.AppendLine(RedOznake("točno", parovi, p => p.Tocno.D));
        for (var k = 0; k < TessTol.Length; k++)
        {
            var kk = k;
            sb.AppendLine(RedOznake(FormattableString.Invariant($"t = {TessTol[k]:0.###}"), parovi, p => p.Tess[kk]));
        }

        sb.AppendLine();

        // ---- Namjerno približeni susjedi ---------------------------------------------------------------------------
        Priblizeni(sb, naziv, komadi, konture, susjedi, kontrolaPala, greske);

        // ---- Vrijeme obnove: mirno + povlačenje ---------------------------------------------------------------------
        Vrijeme(sb, komadi, konture);
    }

    private static Par Izmjeri(
        Komad a, Komad b, int i, int j, string oznaka, List<string> kontrolaPala, List<(string Vrsta, double MinR, double T, double Err)> greske)
    {
        var tocno = Udaljenost(a, b, S + Daleko + 10.0);
        var tess = new double[TessTol.Length];
        for (var k = 0; k < TessTol.Length; k++)
        {
            var t = TessTol[k];
            tess[k] = UdaljenostTess(a.TessT(t), a.Okvir, b.TessT(t), b.Okvir, S + Daleko + 10.0);
            var err = tess[k] - tocno.D;
            greske.Add((tocno.Vrsta, tocno.MinR, t, err));
            if (Math.Abs(err) > (2.0 * t) + 1e-9)
            {
                kontrolaPala.Add(FormattableString.Invariant($"{oznaka} par ({i},{j}) t={t}: d_t − d = {err:0.######}"));
            }
        }

        return new Par(i, j, tocno, tess);
    }

    private static string RedDs(string naziv, List<Par> parovi)
    {
        if (parovi.Count == 0)
        {
            return FormattableString.Invariant($"| {naziv} | — | — | — | — |");
        }

        string Stat(Func<Par, double> f)
        {
            var v = parovi.Select(p => f(p) - S).ToList();
            return FormattableString.Invariant($"{v.Min():+0.0000;-0.0000} / {Pc(v, 0.05):+0.0000;-0.0000} / {Pc(v, 0.5):+0.0000;-0.0000}");
        }

        return FormattableString.Invariant(
            $"| {naziv} (n = {parovi.Count}) | {Stat(p => p.Tocno.D)} | {Stat(p => p.Tess[0])} | {Stat(p => p.Tess[1])} | {Stat(p => p.Tess[2])} |");
    }

    private static string RedOznake(string metoda, List<Par> parovi, Func<Par, double> d)
    {
        var celije = Tau.Select(tau =>
        {
            var oznaceni = parovi.Where(p => d(p) < S - tau).ToList();
            var komada = oznaceni.SelectMany(p => new[] { p.I, p.J }).Distinct().Count();
            return FormattableString.Invariant($"{oznaceni.Count} / {komada}");
        });
        return FormattableString.Invariant($"| {metoda} | {string.Join(" | ", celije)} |");
    }

    // ---- Namjerno približeni ----------------------------------------------------------------------------------------

    private static void Priblizeni(
        StringBuilder sb,
        string naziv,
        List<Komad> komadi,
        Dictionary<Guid, IReadOnlyList<Contour>> konture,
        List<Par> susjedi,
        List<string> kontrolaPala,
        List<(string Vrsta, double MinR, double T, double Err)> greske)
    {
        sb.AppendLine("**Namjerno približeni susjedi** — komad j pomaknut za Δ prema najbližoj točki komada i (smjer točne najbliže dužine). Prava povreda = S − d_točno nakon pomaka. Otkriveno = d_metoda < S − τ:");
        sb.AppendLine();
        sb.AppendLine("| Δ [mm] | n (kolizija preskočena) | S − d_točno median | " + string.Join(" | ", Tau.Select(t => FormattableString.Invariant($"τ = {t:0.###}: točno / t 0,05 / t 0,01"))) + " |");
        sb.AppendLine("|---|---|---|" + string.Concat(Tau.Select(_ => "---|")));

        foreach (var delta in Delte)
        {
            var mjerenja = new List<Par>();
            var preskoceno = 0;
            foreach (var par in susjedi)
            {
                var smjer = par.Tocno.P - par.Tocno.Q;
                if (smjer.Length < 1e-9)
                {
                    continue;
                }

                var v = smjer / smjer.Length;
                var pj = komadi[par.J].Placement;
                var pomaknut = pj with { Position = new Point2(pj.Position.X + (v.X * delta), pj.Position.Y + (v.Y * delta)) };
                var kj = Napravi(pomaknut, konture[pomaknut.PartId]);
                if (komadi[par.I].Metal.Overlaps(kj.Metal))
                {
                    preskoceno++;
                    continue;
                }

                mjerenja.Add(Izmjeri(komadi[par.I], kj, par.I, par.J, naziv + FormattableString.Invariant($" Δ={delta}"), kontrolaPala, greske));
            }

            var povreda = mjerenja.Select(m => S - m.Tocno.D).ToList();
            var celije = Tau.Select(tau =>
                FormattableString.Invariant(
                    $"{mjerenja.Count(m => m.Tocno.D < S - tau)} / {mjerenja.Count(m => m.Tess[0] < S - tau)} / {mjerenja.Count(m => m.Tess[1] < S - tau)}"));
            sb.AppendLine(FormattableString.Invariant(
                $"| {delta:0.##} | {mjerenja.Count} ({preskoceno}) | {(povreda.Count == 0 ? 0.0 : Pc(povreda, 0.5)):0.0000} | {string.Join(" | ", celije)} |"));
        }

        sb.AppendLine();
    }

    // ---- Vrijeme ----------------------------------------------------------------------------------------------------

    private static void Vrijeme(StringBuilder sb, List<Komad> komadi, Dictionary<Guid, IReadOnlyList<Contour>> konture)
    {
        _ = Obnovi(komadi, tess: false);
        _ = Obnovi(komadi, tess: true);

        var mirnoT = new List<double>();
        var mirnoS = new List<double>();
        var kandidata = 0;
        for (var r = 0; r < 5; r++)
        {
            var (ms, k, _) = Obnovi(komadi, tess: false);
            mirnoT.Add(ms);
            kandidata = k;
            mirnoS.Add(Obnovi(komadi, tess: true).Ms);
        }

        var povT = new List<double>();
        var povS = new List<double>();
        var povK = new List<double>();
        var povOznaka = 0;
        for (var i = 0; i < komadi.Count; i++)
        {
            var izvorni = komadi[i].Placement;
            for (var korak = 1; korak <= Koraka; korak++)
            {
                var pomaknut = izvorni with { Position = new Point2(izvorni.Position.X + (korak * Korak), izvorni.Position.Y) };
                var lista = new List<Komad>(komadi) { [i] = Napravi(pomaknut, konture[pomaknut.PartId]) };
                var (ms, k, oznaka) = Obnovi(lista, tess: false);
                povT.Add(ms);
                povK.Add(k);
                povOznaka += oznaka > 0 ? 1 : 0;
                povS.Add(Obnovi(lista, tess: true).Ms);
            }
        }

        sb.AppendLine(FormattableString.Invariant(
            $"**Vrijeme provjere razmaka po obnovi** (samo dodatak: odluka d < S − {TauVrijeme:0.0} za parove čiji su okviri bliži od S i nisu u koliziji; transformacija kontura i H3 `Overlaps` su IZVAN štoperice jer ih produkcija već ima; tesselacija svih komada je UNUTAR štoperice):"));
        sb.AppendLine();
        sb.AppendLine("| obnove | n | točno [ms] median / p95 / max | tesselirano t = 0,05 [ms] median / p95 / max | parova-kandidata median / max |");
        sb.AppendLine("|---|---|---|---|---|");
        sb.AppendLine(FormattableString.Invariant($"| mirno | {mirnoT.Count} | {Mmm(mirnoT)} | {Mmm(mirnoS)} | {kandidata} / {kandidata} |"));
        sb.AppendLine(FormattableString.Invariant($"| povlačenje | {povT.Count} | {Mmm(povT)} | {Mmm(povS)} | {Pc(povK, 0.5):0} / {(povK.Count == 0 ? 0 : povK.Max()):0} |"));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Povlačenje ({Koraka} × {Korak:0} mm udesno po komadu): obnova s barem jednom povredom razmaka (točno, τ = {TauVrijeme:0.0}): {povOznaka} / {povT.Count}."));
        sb.AppendLine();
    }

    /// <summary>Jedna obnova: za svaki par (okviri bliži od S, bez kolizije) odluka d &lt; S − τ, s ranim izlazom.</summary>
    private static (double Ms, int Kandidata, int Oznacenih) Obnovi(List<Komad> komadi, bool tess)
    {
        // Kolizija (H3) se računa izvan štoperice — u produkciji je već izračunata.
        var kolizija = new bool[komadi.Count][];
        for (var i = 0; i < komadi.Count; i++)
        {
            kolizija[i] = new bool[komadi.Count];
            for (var j = i + 1; j < komadi.Count; j++)
            {
                kolizija[i][j] = komadi[i].Okvir.Intersects(komadi[j].Okvir, S) && komadi[i].Metal.Overlaps(komadi[j].Metal);
            }
        }

        var prag = S - TauVrijeme;
        var sw = Stopwatch.StartNew();
        List<(List<LineSeg> Seg, List<Aabb> Okv)>? tessirani = null;
        if (tess)
        {
            tessirani = [.. komadi.Select(k =>
            {
                var seg = Tess(k.Segmenti, TessVrijeme);
                return (seg, seg.Select(s => s.Bounds).ToList());
            })];
        }

        var kandidata = 0;
        var oznacenih = 0;
        for (var i = 0; i < komadi.Count; i++)
        {
            for (var j = i + 1; j < komadi.Count; j++)
            {
                if (!komadi[i].Okvir.Intersects(komadi[j].Okvir, S) || kolizija[i][j])
                {
                    continue;
                }

                kandidata++;
                var krsi = tessirani is null
                    ? KrsiTocno(komadi[i], komadi[j], prag)
                    : KrsiTess(tessirani[i].Seg, tessirani[i].Okv, komadi[i].Okvir, tessirani[j].Seg, tessirani[j].Okv, komadi[j].Okvir, prag);
                oznacenih += krsi ? 1 : 0;
            }
        }

        return (sw.Elapsed.TotalMilliseconds, kandidata, oznacenih);
    }

    private static bool KrsiTocno(Komad a, Komad b, double prag)
    {
        var xs = Blizu(a.SegOkviri, b.Okvir, prag);
        var ys = Blizu(b.SegOkviri, a.Okvir, prag);
        foreach (var x in xs)
        {
            foreach (var y in ys)
            {
                if (Razmak(a.SegOkviri[x], b.SegOkviri[y]) >= prag)
                {
                    continue;
                }

                if (SegSeg(a.Segmenti[x], b.Segmenti[y]).D < prag)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool KrsiTess(List<LineSeg> a, List<Aabb> oa, Aabb okvirA, List<LineSeg> b, List<Aabb> ob, Aabb okvirB, double prag)
    {
        var xs = Blizu(oa, okvirB, prag);
        var ys = Blizu(ob, okvirA, prag);
        foreach (var x in xs)
        {
            foreach (var y in ys)
            {
                if (Razmak(oa[x], ob[y]) >= prag)
                {
                    continue;
                }

                if (LinijaLinija(a[x], b[y]).D < prag)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Indeksi segmenata čiji je okvir bliži od <paramref name="granica"/> okviru drugog komada.</summary>
    private static List<int> Blizu(List<Aabb> okviri, Aabb drugi, double granica)
    {
        var rezultat = new List<int>();
        for (var k = 0; k < okviri.Count; k++)
        {
            if (Razmak(okviri[k], drugi) < granica)
            {
                rezultat.Add(k);
            }
        }

        return rezultat;
    }

    // ---- Krug u prstenu (rupa, koncentrični lukovi) ----------------------------------------------------------------

    private static void KrugUPrstenu(StringBuilder sb, List<string> kontrolaPala, List<(string Vrsta, double MinR, double T, double Err)> greske)
    {
        var prsten = Oblik("inostvor.shape.ring", 1, ("outer", 100.0), ("inner", 60.0));
        var krug = Oblik("std.circle", 1, ("diameter", 50.0));
        var lim = Guid.NewGuid();
        var pp = new Placement { PartId = prsten.Id, SheetId = lim, Position = new Point2(500.0, 500.0) };
        var cP = PlacementOrientation.Bounds(pp, prsten.Konture)!.Value.Center;
        var c0 = PlacementOrientation.Bounds(new Placement { PartId = krug.Id, SheetId = lim }, krug.Konture)!.Value.Center;
        var kp = Napravi(pp, prsten.Konture);

        sb.AppendLine("## Krug Ø50 u rupi prstena Ø100/Ø60 (rupa + koncentrični lukovi; točno: d = 5 − pomak)");
        sb.AppendLine();
        sb.AppendLine("| pomak središta [mm] | očekivano d | točno | t = 0,05 | t = 0,01 | t = 0,001 | kolizija |");
        sb.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var pomak in PomaciKruga)
        {
            var pk = new Placement { PartId = krug.Id, SheetId = lim, Position = new Point2(cP.X - c0.X + pomak, cP.Y - c0.Y) };
            var kk = Napravi(pk, krug.Konture);
            if (kp.Metal.Overlaps(kk.Metal))
            {
                sb.AppendLine(FormattableString.Invariant($"| {pomak:0.0} | {S - pomak:0.000} | — | — | — | — | da |"));
                continue;
            }

            var par = Izmjeri(kp, kk, 0, 1, FormattableString.Invariant($"krug u prstenu, pomak {pomak}"), kontrolaPala, greske);
            sb.AppendLine(FormattableString.Invariant(
                $"| {pomak:0.0} | {S - pomak:0.000} | {par.Tocno.D:0.0000} ({par.Tocno.Vrsta}) | {par.Tess[0]:0.0000} | {par.Tess[1]:0.0000} | {par.Tess[2]:0.0000} | ne |"));
        }

        sb.AppendLine();
    }

    private static void TablicaGresaka(StringBuilder sb, List<(string Vrsta, double MinR, double T, double Err)> greske)
    {
        sb.AppendLine("## Greška tesselacije d_t − d_točno po vrsti najbliže dužine i polumjeru (svi izmjereni parovi)");
        sb.AppendLine();
        sb.AppendLine("Pozitivno = tesselacija vidi VEĆU udaljenost (propušta približavanje); negativno = manju (lažna uzbuna). Hausdorffova granica je ±2t.");
        sb.AppendLine();
        sb.AppendLine("| najbliža dužina | polumjer [mm] | t [mm] | n | min | median | max |");
        sb.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var skupina in greske
            .GroupBy(g => (g.Vrsta, Raspon: Raspon(g.MinR), g.T))
            .OrderBy(g => g.Key.Vrsta, StringComparer.Ordinal).ThenBy(g => g.Key.Raspon, StringComparer.Ordinal).ThenByDescending(g => g.Key.T))
        {
            var v = skupina.Select(g => g.Err).ToList();
            sb.AppendLine(FormattableString.Invariant(
                $"| {skupina.Key.Vrsta} | {skupina.Key.Raspon} | {skupina.Key.T:0.###} | {v.Count} | {v.Min():+0.00000;-0.00000} | {Pc(v, 0.5):+0.00000;-0.00000} | {v.Max():+0.00000;-0.00000} |"));
        }

        sb.AppendLine();
    }

    private static string Raspon(double r)
        => double.IsPositiveInfinity(r) ? "— (bez luka)"
            : r < 10.0 ? "R < 10"
            : r < 30.0 ? "10 ≤ R < 30"
            : r < 60.0 ? "30 ≤ R < 60"
            : "R ≥ 60";

    // ---- Komad, tesselacija -------------------------------------------------------------------------------------

    private static Komad Napravi(Placement p, IReadOnlyList<Contour> konture)
    {
        var t = new PlacementTransform(p);
        var segmenti = new List<ISegment>();
        foreach (var c in konture)
        {
            if (c.Kind is ContourKind.Outer or ContourKind.Hole)
            {
                segmenti.AddRange(t.Apply(c).Polyline);
            }
        }

        var metal = PlacedMetal.From(p, konture);
        return new Komad
        {
            Placement = p,
            Segmenti = segmenti,
            SegOkviri = [.. segmenti.Select(s => s.Bounds)],
            Okvir = metal.Bounds,
            Metal = metal,
        };
    }

    private static List<LineSeg> Tess(List<ISegment> segmenti, double t)
    {
        var rezultat = new List<LineSeg>();
        foreach (var s in segmenti)
        {
            if (s is ArcSeg luk)
            {
                var tocke = Tessellation.TessellateArc(luk, t);
                for (var i = 0; i + 1 < tocke.Count; i++)
                {
                    if (tocke[i].DistanceTo(tocke[i + 1]) >= Tolerance.Geometric)
                    {
                        rezultat.Add(new LineSeg(tocke[i], tocke[i + 1]));
                    }
                }
            }
            else if (s.StartPoint.DistanceTo(s.EndPoint) >= Tolerance.Geometric)
            {
                rezultat.Add(new LineSeg(s.StartPoint, s.EndPoint));
            }
        }

        return rezultat;
    }

    // ---- Točna udaljenost ---------------------------------------------------------------------------------------

    private static Najbliza Udaljenost(Komad a, Komad b, double granica)
    {
        var najbolja = new Najbliza(granica, default, default, "—", double.PositiveInfinity);
        var xs = Blizu(a.SegOkviri, b.Okvir, granica);
        var ys = Blizu(b.SegOkviri, a.Okvir, granica);
        foreach (var x in xs)
        {
            foreach (var y in ys)
            {
                if (Razmak(a.SegOkviri[x], b.SegOkviri[y]) >= najbolja.D)
                {
                    continue;
                }

                var (d, p, q) = SegSeg(a.Segmenti[x], b.Segmenti[y]);
                if (d < najbolja.D)
                {
                    najbolja = new Najbliza(d, p, q, Vrsta(a.Segmenti[x], b.Segmenti[y]), Math.Min(Polumjer(a.Segmenti[x]), Polumjer(b.Segmenti[y])));
                }
            }
        }

        return najbolja;
    }

    private static double UdaljenostTess((List<LineSeg> Seg, List<Aabb> Okv) a, Aabb okvirA, (List<LineSeg> Seg, List<Aabb> Okv) b, Aabb okvirB, double granica)
    {
        var najbolja = granica;
        var xs = Blizu(a.Okv, okvirB, granica);
        var ys = Blizu(b.Okv, okvirA, granica);
        foreach (var x in xs)
        {
            foreach (var y in ys)
            {
                if (Razmak(a.Okv[x], b.Okv[y]) >= najbolja)
                {
                    continue;
                }

                najbolja = Math.Min(najbolja, LinijaLinija(a.Seg[x], b.Seg[y]).D);
            }
        }

        return najbolja;
    }

    private static string Vrsta(ISegment a, ISegment b)
        => (a is ArcSeg, b is ArcSeg) switch
        {
            (false, false) => "pravac–pravac",
            (true, true) => "luk–luk",
            _ => "pravac–luk",
        };

    private static double Polumjer(ISegment s) => s is ArcSeg luk ? luk.Radius : double.PositiveInfinity;

    /// <summary>Točna udaljenost dvaju segmenata koji se NE sijeku (komadi nisu u koliziji), s najbližim točkama.</summary>
    private static (double D, Point2 P, Point2 Q) SegSeg(ISegment a, ISegment b)
        => (a, b) switch
        {
            (ArcSeg la, ArcSeg lb) => LukLuk(la, lb),
            (ArcSeg la, _) => Zamijeni(PravacLuk(Pravac(b), la)),
            (_, ArcSeg lb) => PravacLuk(Pravac(a), lb),
            _ => LinijaLinija(Pravac(a), Pravac(b)),
        };

    private static (Point2 A, Point2 B) Pravac(ISegment s) => (s.StartPoint, s.EndPoint);

    private static (double D, Point2 P, Point2 Q) LinijaLinija(LineSeg a, LineSeg b)
        => LinijaLinija((a.StartPoint, a.EndPoint), (b.StartPoint, b.EndPoint));

    private static (double D, Point2 P, Point2 Q) LinijaLinija((Point2 A, Point2 B) a, (Point2 A, Point2 B) b)
    {
        var naj = (D: double.PositiveInfinity, P: default(Point2), Q: default(Point2));
        Kand(ref naj, a.A, NaPravcu(b, a.A));
        Kand(ref naj, a.B, NaPravcu(b, a.B));
        Kand(ref naj, NaPravcu(a, b.A), b.A);
        Kand(ref naj, NaPravcu(a, b.B), b.B);
        return naj;
    }

    /// <summary>Pravac L i luk A: krajevi prema drugom + unutarnja kritična točka (točka luka u smjeru normale pravca).</summary>
    private static (double D, Point2 P, Point2 Q) PravacLuk((Point2 A, Point2 B) l, ArcSeg luk)
    {
        var naj = (D: double.PositiveInfinity, P: default(Point2), Q: default(Point2));
        Kand(ref naj, l.A, NaLuku(luk, l.A));
        Kand(ref naj, l.B, NaLuku(luk, l.B));
        Kand(ref naj, NaPravcu(l, luk.StartPoint), luk.StartPoint);
        Kand(ref naj, NaPravcu(l, luk.EndPoint), luk.EndPoint);

        var smjer = l.B - l.A;
        if (smjer.Length > 1e-12)
        {
            var n = new Vector2(-smjer.Y, smjer.X) / smjer.Length;
            foreach (var s in Znakovi)
            {
                var q = luk.Center + (n * (s * luk.Radius));
                if (UnutarLuka(luk, (q - luk.Center).Angle))
                {
                    Kand(ref naj, NaPravcu(l, q), q);
                }
            }
        }

        return naj;
    }

    /// <summary>Luk–luk: krajevi prema drugom luku + točke na spojnici središta (koncentrično: |R1 − R2|).</summary>
    private static (double D, Point2 P, Point2 Q) LukLuk(ArcSeg a, ArcSeg b)
    {
        var naj = (D: double.PositiveInfinity, P: default(Point2), Q: default(Point2));
        Kand(ref naj, a.StartPoint, NaLuku(b, a.StartPoint));
        Kand(ref naj, a.EndPoint, NaLuku(b, a.EndPoint));
        Kand(ref naj, NaLuku(a, b.StartPoint), b.StartPoint);
        Kand(ref naj, NaLuku(a, b.EndPoint), b.EndPoint);

        var spojnica = b.Center - a.Center;
        if (spojnica.Length > 1e-12)
        {
            var u = spojnica / spojnica.Length;
            foreach (var sa in Znakovi)
            {
                foreach (var sb in Znakovi)
                {
                    var p = a.Center + (u * (sa * a.Radius));
                    var q = b.Center + (u * (sb * b.Radius));
                    if (UnutarLuka(a, (p - a.Center).Angle) && UnutarLuka(b, (q - b.Center).Angle))
                    {
                        Kand(ref naj, p, q);
                    }
                }
            }
        }
        else
        {
            // Koncentrično: svaki radijalni smjer je kritičan — ako se kutni rasponi preklapaju, d = |R1 − R2|.
            foreach (var kut in new[] { a.StartAngle, b.StartAngle, a.StartAngle + (a.SweepAngle / 2.0), b.StartAngle + (b.SweepAngle / 2.0) })
            {
                if (UnutarLuka(a, kut) && UnutarLuka(b, kut))
                {
                    Kand(ref naj, a.PointAtAngle(kut), b.PointAtAngle(kut));
                }
            }
        }

        return naj;
    }

    private static (double D, Point2 P, Point2 Q) Zamijeni((double D, Point2 P, Point2 Q) r) => (r.D, r.Q, r.P);

    private static void Kand(ref (double D, Point2 P, Point2 Q) naj, Point2 p, Point2 q)
    {
        var d = p.DistanceTo(q);
        if (d < naj.D)
        {
            naj = (d, p, q);
        }
    }

    private static Point2 NaPravcu((Point2 A, Point2 B) l, Point2 t)
    {
        var ab = l.B - l.A;
        var dd = ab.LengthSquared;
        if (dd < 1e-24)
        {
            return l.A;
        }

        var s = Math.Clamp((((t.X - l.A.X) * ab.X) + ((t.Y - l.A.Y) * ab.Y)) / dd, 0.0, 1.0);
        return new Point2(l.A.X + (s * ab.X), l.A.Y + (s * ab.Y));
    }

    /// <summary>Najbliža točka luka (strogi kutni raspon, bez kutne tolerancije).</summary>
    private static Point2 NaLuku(ArcSeg luk, Point2 t)
    {
        var v = t - luk.Center;
        if (v.Length < 1e-12)
        {
            return luk.StartPoint;
        }

        if (UnutarLuka(luk, v.Angle))
        {
            return luk.Center + (v * (luk.Radius / v.Length));
        }

        return t.DistanceSquaredTo(luk.StartPoint) <= t.DistanceSquaredTo(luk.EndPoint) ? luk.StartPoint : luk.EndPoint;
    }

    private static bool UnutarLuka(ArcSeg luk, double kut)
    {
        if (luk.IsFullCircle)
        {
            return true;
        }

        var prijedeno = luk.SweepAngle > 0.0
            ? MathUtil.NormalizeAngle(kut - luk.StartAngle)
            : MathUtil.NormalizeAngle(luk.StartAngle - kut);
        return prijedeno <= Math.Abs(luk.SweepAngle) + KutEps || prijedeno >= Math.Tau - KutEps;
    }

    /// <summary>Udaljenost dvaju okvira (0 kad se sijeku).</summary>
    private static double Razmak(Aabb a, Aabb b)
    {
        var dx = Math.Max(0.0, Math.Max(b.MinX - a.MaxX, a.MinX - b.MaxX));
        var dy = Math.Max(0.0, Math.Max(b.MinY - a.MaxY, a.MinY - b.MaxY));
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    private static double Pc(List<double> v, double p)
    {
        if (v.Count == 0)
        {
            return 0.0;
        }

        var s = v.Order().ToList();
        return s[Math.Clamp((int)Math.Ceiling(p * s.Count) - 1, 0, s.Count - 1)];
    }

    private static string Mmm(List<double> v)
        => FormattableString.Invariant($"{Pc(v, 0.5):0.###} / {Pc(v, 0.95):0.###} / {(v.Count == 0 ? 0.0 : v.Max()):0.###}");

    // ---- Rasporedi iz produkcijskih raspoređivača -----------------------------------------------------------------

    private sealed record Dio(Guid Id, IReadOnlyList<Contour> Konture, int Komada);

    // ---- S1 implementacija: paritet produkcijske točne udaljenosti sa sondom ------------------------------------

    /// <summary>
    /// <c>SegmentDistance.Between</c> (Core, produkcija) daje ISTU udaljenost kao <see cref="SegSeg"/> ove sonde na
    /// nasumičnim parovima pravac/luk — algoritam je prenesen 1:1.
    /// </summary>
    [Fact]
    public void S1Implementacija_ParitetSaSondom_Nasumicno()
    {
        var rnd = new Random(31);
        for (var n = 0; n < 5000; n++)
        {
            var a = NasumicniSegment(rnd);
            var b = NasumicniSegment(rnd);
            SegmentDistance.Between(a, b).ShouldBe(SegSeg(a, b).D, 1e-12, FormattableString.Invariant($"par {n}"));
        }
    }

    /// <summary>Mirni NFP raspored (K, S = 5) nema nijednu povredu razmaka po pravilu oznake (d &lt; S − 0,1, bez dodira).</summary>
    [Fact]
    public void S1Implementacija_MirniNfpRasporedK_BezPovrede()
    {
        var raspored = Rasporedi(KatalogKomadi(), 800.0, 800.0, true);
        raspored.ShouldNotBeNull();
        var (placements, konture) = raspored.Value;
        var metal = placements.Select(p => PlacedMetal.From(p, konture[p.PartId])).ToList();

        var povrede = 0;
        for (var i = 0; i < metal.Count; i++)
        {
            for (var j = i + 1; j < metal.Count; j++)
            {
                if (metal[i].Overlaps(metal[j]))
                {
                    continue;
                }

                if (metal[i].MinimumDistance(metal[j], S) < S - 0.1)
                {
                    povrede++;
                }
            }
        }

        povrede.ShouldBe(0);
    }

    private static ISegment NasumicniSegment(Random rnd)
    {
        var p = new Point2(rnd.NextDouble() * 200.0, rnd.NextDouble() * 200.0);
        if (rnd.Next(2) == 0)
        {
            return new LineSeg(p, new Point2(p.X + ((rnd.NextDouble() - 0.5) * 100.0), p.Y + ((rnd.NextDouble() - 0.5) * 100.0)));
        }

        var sweep = (0.05 + (rnd.NextDouble() * ((2.0 * Math.PI) - 0.1))) * (rnd.Next(2) == 0 ? 1.0 : -1.0);
        return new ArcSeg(p, 5.0 + (rnd.NextDouble() * 60.0), rnd.NextDouble() * 2.0 * Math.PI, sweep);
    }

    private static List<(string Naziv, List<Dio> Dijelovi, double Sirina, double Visina, bool Nfp)> Rasporedi() =>
    [
        ("K — katalog 10 × 4, NFP, lim 800 × 800", KatalogKomadi(), 800.0, 800.0, true),
        ("LUBANJA — 3 + 12 utora + 2 sub, NFP, lim 1500 × 500", [Dxf("LUBANJA_VW_200x190.dxf", 3), Oblik("std.slot", 12, ("length", 60.0), ("width", 15.0)), Dxf("sub_93x51.dxf", 2)], 1500.0, 500.0, true),
        ("D — DXFPAR, NFP, lim 2000 × 500", [Dxf("DXF/DXFPAR0101.dxf", 1), Dxf("DXF/DXFPAR0102.dxf", 2), Dxf("DXF/DXFPAR0103.dxf", 2), Dxf("DXF/DXFPAR0104.dxf", 2), Dxf("DXF/DXFPAR0105.dxf", 2)], 2000.0, 500.0, true),
        ("sub + fi55, NFP, lim 2000 × 1000", [Dxf("sub_93x51.dxf", 8), Dxf("fi55.dxf", 8)], 2000.0, 1000.0, true),
        ("K — katalog 10 × 4, Row (gabaritni), lim 1500 × 1500", KatalogKomadi(), 1500.0, 1500.0, false),
    ];

    private static (List<Placement> Placements, Dictionary<Guid, IReadOnlyList<Contour>> Konture)? Rasporedi(
        List<Dio> dijelovi, double sirina, double visina, bool nfp)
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
            UsableSheetBounds = new Aabb(Margina, Margina, sirina - Margina, visina - Margina),
            SpacingBetweenPartsMm = S,
            AllowedRotationsDegrees = Kutovi,
            Placements = placements,
            OrientedBounds = okviri,
        };

        SheetArrangeResult rezultat;
        if (nfp)
        {
            var opcije = new NestingGeometryOptions
            {
                SpacingBetweenPartsMm = S,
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
            rezultat = new NfpSheetArrangeStrategy().Arrange(ulaz, producent.PreparePairs(razrjesenje, null, CancellationToken.None));
        }
        else
        {
            rezultat = new RowSheetArrangeStrategy().Arrange(ulaz);
        }

        return rezultat.Outcome == SheetArrangeOutcome.Success ? ([.. rezultat.Placements], konture) : null;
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
