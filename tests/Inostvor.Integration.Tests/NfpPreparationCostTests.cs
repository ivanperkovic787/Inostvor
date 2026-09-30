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
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// N5.5 — MJERENJE troška pripreme NFP skupa. Ne mijenja produkciju: <c>PreparedNfpSet</c>, ključ keša,
/// producent i pretraga se ne dodiruju; varijante dolaze iz produkcijskog <c>FromContours</c>, a par iz
/// produkcijskog <c>NestingCollisionService</c> (nova instanca po mjerenju — keš ne sudjeluje).
///
/// <para>Tri pitanja: (1) trošak po paru i vrhovi po varijanti; (2) dupliciranje — ista geometrija pod
/// drugim kutom istog dijela, ista geometrija različitih <c>PartId</c>-ova, i par koji je zajednička
/// rotacija drugog para (NFP(R·A, R·B) = R·NFP(A, B)) — SAMO se kvantificira; (3) redukcija obrisa po N4
/// (DP ε 0,05 + arc 0,10) — SAMO se mjeri.</para>
///
/// <para><b>Gate metode:</b> N4 lanac bez redukcije mora reproducirati produkcijski obris. Ako ne, redukcija
/// se ne interpretira i test pada NAKON što je izvještaj zapisan.</para>
/// </summary>
public sealed class NfpPreparationCostTests
{
    private const double Razmak = 5.0;
    private const double Delta = Razmak / 2.0;
    private const double Tessellacija = NestingGeometryOptions.DefaultTessellationToleranceMm;

    /// <summary>Geometrijska ekvivalentnost varijanti: 2 × tolerancija tessellacije.</summary>
    private const double EkvivalencijaMm = 2.0 * Tessellacija;

    /// <summary>Egzaktna (vršna) podudarnost: isti broj vrhova, svaki vrh unutar ovog praga.</summary>
    private const double EgzaktnoMm = 1e-9;

    private const double DpEps = 0.05;
    private const double ArcTol = 0.10;

    /// <summary>
    /// Gate kontrole: Clipper radi na cjelobrojnoj rešetki 1 µm (<c>ClipperAdapter</c>). Isti prsten s drugim
    /// početnim vrhom smije se razlikovati za zaokruživanje rešetke, ne više.
    /// </summary>
    private const double KontrolaMm = 0.002;

    /// <summary>Ispod ovog vremena par se mjeri tri puta i uzima se medijan (N4: rasipanje JIT/GC).</summary>
    private const double BrziParMs = 100.0;

    private static readonly double[] Kutovi = [0.0, 90.0];

    private static readonly string[] DxfDatoteke =
    [
        "DXF/DXFPAR0101.dxf",
        "DXF/DXFPAR0102.dxf",
        "DXF/DXFPAR0103.dxf",
        "DXF/DXFPAR0104.dxf",
        "DXF/DXFPAR0105.dxf",
    ];

    /// <summary>Uzorak DXFPAR parova (indeksi dijelova, oba pod 0°): svaki sa sobom + pet križnih.</summary>
    private static readonly (int Stac, int Pom)[] DxfUzorak =
    [
        (0, 0), (1, 1), (2, 2), (3, 3), (4, 4),
        (0, 1), (1, 2), (2, 3), (3, 4), (4, 0),
    ];

    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void IzmjeriTrosakPripreme()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "N5-5-TROSAK-PRIPREME.md");
        var sb = new StringBuilder();
        void Flush() => File.WriteAllText(izvjestaj, sb.ToString());

        sb.AppendLine("# N5.5 — Trošak pripreme NFP skupa (mjerenje)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} — `NfpPreparationCostTests` (trait `Mjerenje`)."));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Razmak {Razmak:0} mm (napuhivanje {Delta:0.0} mm), tessellacija {Tessellacija:0.00} mm, kutovi [0, 90]. Produkcijski `FromContours` i `NestingCollisionService` (nova instanca po paru, keš ne sudjeluje). Produkcija nije mijenjana."));
        sb.AppendLine();
        sb.AppendLine("Kriteriji:");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"- **geometrijska ekvivalentnost** varijanti: nakon poravnanja težišta Hausdorff ≤ {EkvivalencijaMm:0.00} mm (2 × tessellacija);"));
        sb.AppendLine(FormattableString.Invariant(
            $"- **egzaktna podudarnost**: isti broj vrhova i svaki vrh unutar {EgzaktnoMm:0e0} mm — zaseban broj, ne miješa se s geometrijskom;"));
        sb.AppendLine("- **zajednička rotacija para**: par (A′, B′) je duplikat para (A, B) ako postoji k·90° takav da je R·A ≅ A′ i R·B ≅ B′ — samo se broji;");
        sb.AppendLine(FormattableString.Invariant(
            $"- **redukcija (N4)**: sirovi obris → DP ε {DpEps:0.00} → napuhivanje s arc tolerancijom {ArcTol:0.00}. `prodor` = najveća udaljenost vrha produkcijskog obrisa koji ostaje IZVAN reduciranog (ulazak u razmak);"));
        sb.AppendLine(FormattableString.Invariant(
            $"- **gate metode**: N4 lanac BEZ redukcije mora dati produkcijski obris, Hausdorff ≤ {KontrolaMm:0.000} mm (rešetka Clippera 1 µm)."));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Vremena: par ispod {BrziParMs:0} ms mjeri se tri puta (medijan), inače jednom. Jedno pokretanje; N4 je izmjerio ~2× rasipanje između pokretanja."));
        sb.AppendLine();
        Flush();

        var kontrolaPala = new List<string>();

        // ---- Skup K: katalog, svi parovi -------------------------------------------------------------------
        var katalog = Katalog();
        var varK = Varijante(katalog);
        Zagrij(varK[0]);
        var paroviK = new List<Par>();
        foreach (var a in varK)
        {
            foreach (var b in varK)
            {
                paroviK.Add(IzmjeriPar(a, b));
            }
        }

        Skup(sb, "K — katalog (10 oblika, svi parovi)", varK, paroviK, uzorak: false, kontrolaPala);
        Flush();
        Csv(Path.Combine(ArtifactDir(), "N5-5-PAROVI-K.csv"), paroviK);

        // ---- Skup D: DXFPAR0101–0105, UZORAK parova -------------------------------------------------------
        sb.AppendLine("> **Skup D je UZORAK.** Izmjereno je 10 od 100 uređenih parova (svaki dio sa sobom pod 0° i pet");
        sb.AppendLine("> križnih pod 0°). Vremena KARAKTERIZIRAJU odabrane parove; ona **nisu procjena ukupnog DXFPAR");
        sb.AppendLine("> troška**. Brojevi varijanti, vrhova i dupliciranja su potpuni (svih 10 varijanti / 100 parova).");
        sb.AppendLine();
        Flush();

        var dxf = DxfDatoteke.Select(UcitajDxf).ToList();
        var varD = Varijante(dxf);
        var paroviD = new List<Par>();

        // Upis nakon SVAKOG para: skupi parovi traju desetke sekundi, djelomičan rezultat ne smije se izgubiti.
        sb.AppendLine("## D — tijek uzorka (upis po paru)");
        sb.AppendLine();
        sb.AppendLine("| stacionarni | pomični | vrhova | ms prije | vrhova red. | ms poslije |");
        sb.AppendLine("|---|---|---|---|---|---|");
        Flush();
        foreach (var (s, p) in DxfUzorak)
        {
            var a = varD.Single(v => ReferenceEquals(v.Dio, dxf[s]) && v.Kut == 0.0);
            var b = varD.Single(v => ReferenceEquals(v.Dio, dxf[p]) && v.Kut == 0.0);
            var par = IzmjeriPar(a, b);
            paroviD.Add(par);
            sb.AppendLine(FormattableString.Invariant(
                $"| {a.Naziv} | {b.Naziv} | {a.Obris.Outline.Count} + {b.Obris.Outline.Count} | {par.MsPrije:0.#} | {a.Reduciran.Outline.Count} + {b.Reduciran.Outline.Count} | {par.MsPoslije:0.#} |"));
            Flush();
        }

        sb.AppendLine();
        Skup(sb, "D — DXFPAR0101–0105 (uzorak od 10 parova)", varD, paroviD, uzorak: true, kontrolaPala);
        Flush();
        Csv(Path.Combine(ArtifactDir(), "N5-5-PAROVI-D.csv"), paroviD);

        sb.AppendLine("## Doseg");
        sb.AppendLine();
        sb.AppendLine("- Mjerenje, ne odluka. Nijedna optimizacija nije uvedena; `PreparedNfpSet`, ključ, producent i pretraga nepromijenjeni.");
        sb.AppendLine("- Zajednička rotacija para i redukcija su samo kvantificirane.");
        sb.AppendLine("- `prodor` se mjeri na vrhovima produkcijskog obrisa (uzorak granice), ne na cijelim bridovima.");
        sb.AppendLine("- Svi parovi po paru: `N5-5-PAROVI-K.csv`, `N5-5-PAROVI-D.csv`.");
        Flush();

        kontrolaPala.ShouldBeEmpty("gate metode: N4 lanac bez redukcije ne reproducira produkcijski obris — redukcija se ne interpretira");
    }

    /// <summary>
    /// N5.5 — BRZO ponovno brojanje dupliciranja s ispravljenim kriterijem (težište), bez mjerenja parova.
    /// Vrijeme duplikata za K računa se iz VEĆ izmjerenih vremena u <c>N5-5-PAROVI-K.csv</c>.
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void IzmjeriDupliciranje()
    {
        var sb = new StringBuilder();
        sb.AppendLine("# N5.5 — Dupliciranje s ispravljenim kriterijem (poravnanje po težištu)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} — `NfpPreparationCostTests.IzmjeriDupliciranje` (trait `Mjerenje`)."));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Zamjenjuje tablice (2) u `N5-5-TROSAK-PRIPREME.md`, koje su koristile poravnanje po min okviru i zato su **podcijenjene** (`N5-5-KRUG50.md`). Geometrijska ekvivalentnost: Hausdorff ≤ {EkvivalencijaMm:0.00} mm nakon poravnanja težišta; egzaktna: isti vrhovi unutar {EgzaktnoMm:0e0} mm. Ostalo kao u mjerenju."));
        sb.AppendLine();

        var varK = Varijante(Katalog());
        sb.AppendLine("## K — katalog (10 oblika)");
        sb.AppendLine();
        TablicaDupliciranja(sb, varK);
        TablicaKlasa(sb, varK);

        var csv = Path.Combine(ArtifactDir(), "N5-5-PAROVI-K.csv");
        if (File.Exists(csv))
        {
            var poNazivu = varK.ToDictionary(v => v.Naziv, StringComparer.Ordinal);
            var parovi = File.ReadAllLines(csv).Skip(1)
                .Select(l => l.Split(';'))
                .Select(c => new Par(
                    poNazivu[c[0]],
                    poNazivu[c[1]],
                    double.Parse(c[5], CultureInfo.InvariantCulture),
                    int.Parse(c[4], CultureInfo.InvariantCulture),
                    double.Parse(c[9], CultureInfo.InvariantCulture),
                    int.Parse(c[8], CultureInfo.InvariantCulture)))
                .ToList();
            var ukupno = parovi.Sum(p => p.MsPrije);
            var (tMs, rMs) = VrijemeDuplikata(parovi, v => v.OrbitaGeom);
            sb.AppendLine(FormattableString.Invariant(
                $"Vrijeme koje otpada na duplikate (iz izmjerenih vremena, {parovi.Count} parova, ukupno {ukupno / 1000.0:0.0} s): po translaciji **{tMs / 1000.0:0.0} s ({Udio(tMs, ukupno)})**; uz zajedničku rotaciju **{rMs / 1000.0:0.0} s ({Udio(rMs, ukupno)})**."));
            sb.AppendLine();
        }

        var varD = Varijante(DxfDatoteke.Select(UcitajDxf).ToList());
        sb.AppendLine("## D — DXFPAR0101–0105 (sve varijante, svih 100 parova — samo brojanje)");
        sb.AppendLine();
        TablicaDupliciranja(sb, varD);
        TablicaKlasa(sb, varD);

        File.WriteAllText(Path.Combine(ArtifactDir(), "N5-5-DUPLICIRANJE.md"), sb.ToString());
    }

    private static void TablicaKlasa(StringBuilder sb, List<Varijanta> varijante)
    {
        sb.AppendLine("| varijanta | klasa geom. | klasa egz. | orbita geom. (0°, 90°, 180°, 270°) |");
        sb.AppendLine("|---|---|---|---|");
        foreach (var v in varijante)
        {
            sb.AppendLine(FormattableString.Invariant(
                $"| {v.Naziv} | G{v.OrbitaGeom[0]} | E{v.OrbitaEgz[0]} | {string.Join(", ", v.OrbitaGeom.Select(k => FormattableString.Invariant($"G{k}")))} |"));
        }

        sb.AppendLine();
    }

    // ---- Izvještaj po skupu ----------------------------------------------------------------------------------

    private static void Skup(StringBuilder sb, string naslov, List<Varijanta> varijante, List<Par> parovi, bool uzorak, List<string> kontrolaPala)
    {
        sb.AppendLine(FormattableString.Invariant($"## {naslov}"));
        sb.AppendLine();

        // ---- Gate ---------------------------------------------------------------------------------------------
        var outline = varijante.Where(v => v.Status == NestingOutlineStatus.Outline).ToList();
        var najgoraKontrola = outline.Count == 0 ? 0.0 : outline.Max(v => v.KontrolaMm);
        var pala = outline.Where(v => v.KontrolaMm > KontrolaMm).ToList();
        kontrolaPala.AddRange(pala.Select(v => v.Naziv));

        sb.AppendLine("### Gate metode");
        sb.AppendLine();
        sb.AppendLine(pala.Count == 0
            ? FormattableString.Invariant($"**PROŠLO** — najveći Hausdorff N4 lanca bez redukcije prema produkciji: {najgoraKontrola:0.######} mm ({outline.Count} varijanti po obrisu).")
            : FormattableString.Invariant($"**PALO** — {pala.Count} varijanti iznad {KontrolaMm:0.000} mm (najgore {najgoraKontrola:0.######} mm). **Redukcija u ovom skupu se NE interpretira.**"));
        sb.AppendLine();

        // ---- (1) Varijante ------------------------------------------------------------------------------------
        sb.AppendLine("### (1) Varijante");
        sb.AppendLine();
        sb.AppendLine("| varijanta | tip | status | vrhova | klasa geom. | klasa egz. | kontrola [mm] |");
        sb.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var v in varijante)
        {
            sb.AppendLine(FormattableString.Invariant(
                $"| {v.Naziv} | {v.Dio.Tip} | {v.Status} | {v.Obris.Outline.Count} | G{v.OrbitaGeom[0]} | E{v.OrbitaEgz[0]} | {v.KontrolaMm:0.######} |"));
        }

        sb.AppendLine();

        // ---- (1) Parovi ---------------------------------------------------------------------------------------
        var ukupnoPrije = parovi.Sum(p => p.MsPrije);
        sb.AppendLine(FormattableString.Invariant(
            $"### (1) Parovi — {parovi.Count} izmjerenih{(uzorak ? " (UZORAK)" : string.Empty)}, ukupno **{ukupnoPrije / 1000.0:0.0} s** bez redukcije"));
        sb.AppendLine();
        sb.AppendLine("Po tipu para (stacionarni × pomični):");
        sb.AppendLine();
        sb.AppendLine("| tip para | parova | ukupno [ms] | prosjek [ms] | najviše [ms] | udio |");
        sb.AppendLine("|---|---|---|---|---|---|");
        foreach (var g in parovi.GroupBy(p => FormattableString.Invariant($"{p.A.Dio.Tip} × {p.B.Dio.Tip}"))
                     .OrderByDescending(g => g.Sum(p => p.MsPrije)))
        {
            var suma = g.Sum(p => p.MsPrije);
            sb.AppendLine(FormattableString.Invariant(
                $"| {g.Key} | {g.Count()} | {suma:0} | {suma / g.Count():0.0} | {g.Max(p => p.MsPrije):0.0} | {Udio(suma, ukupnoPrije)} |"));
        }

        sb.AppendLine();
        sb.AppendLine("Najskuplji parovi:");
        sb.AppendLine();
        sb.AppendLine("| stacionarni | pomični | vrhova A + B | NFP vrhova | ms |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var p in parovi.OrderByDescending(p => p.MsPrije).Take(10))
        {
            sb.AppendLine(FormattableString.Invariant(
                $"| {p.A.Naziv} | {p.B.Naziv} | {p.A.Obris.Outline.Count} + {p.B.Obris.Outline.Count} | {p.NfpPrije} | {p.MsPrije:0.#} |"));
        }

        sb.AppendLine();

        // ---- (2) Dupliciranje ---------------------------------------------------------------------------------
        sb.AppendLine("### (2) Dupliciranje");
        sb.AppendLine();
        TablicaDupliciranja(sb, varijante);

        if (!uzorak)
        {
            var (tMs, rMs) = VrijemeDuplikata(parovi, v => v.OrbitaGeom);
            sb.AppendLine(FormattableString.Invariant(
                $"Vrijeme koje otpada na duplikate (geometrijska razina, redoslijed producenta): po translaciji **{tMs / 1000.0:0.0} s ({Udio(tMs, ukupnoPrije)})**; uz zajedničku rotaciju **{rMs / 1000.0:0.0} s ({Udio(rMs, ukupnoPrije)})**."));
        }
        else
        {
            sb.AppendLine("Vrijeme duplikata se za uzorak NE računa — uzorak nije reprezentativan za redoslijed svih parova.");
        }

        sb.AppendLine();

        // ---- (3) Redukcija ------------------------------------------------------------------------------------
        sb.AppendLine("### (3) Redukcija obrisa (N4, samo mjerenje)");
        sb.AppendLine();
        if (pala.Count > 0)
        {
            sb.AppendLine("> Gate metode je PAO — brojevi ispod se NE interpretiraju.");
            sb.AppendLine();
        }

        sb.AppendLine("| varijanta | vrhova prije | vrhova poslije | Hausdorff [mm] | prodor unutra [mm] |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var v in varijante)
        {
            sb.AppendLine(v.Status == NestingOutlineStatus.Outline
                ? FormattableString.Invariant(
                    $"| {v.Naziv} | {v.Obris.Outline.Count} | {v.Reduciran.Outline.Count} | {v.HausdorffMm:0.####} | {v.ProdorMm:0.####} |")
                : FormattableString.Invariant($"| {v.Naziv} | {v.Obris.Outline.Count} | — ({v.Status}) | — | — |"));
        }

        sb.AppendLine();

        var ukupnoPoslije = parovi.Sum(p => p.MsPoslije);
        sb.AppendLine(FormattableString.Invariant(
            $"Vrijeme parova: bez redukcije **{ukupnoPrije / 1000.0:0.0} s**, s redukcijom **{ukupnoPoslije / 1000.0:0.0} s** (omjer {(ukupnoPoslije > 0 ? ukupnoPrije / ukupnoPoslije : 0):0.0}×){(uzorak ? " — UZORAK" : string.Empty)}."));
        sb.AppendLine(FormattableString.Invariant(
            $"Najveći Hausdorff: {Najvece(outline, v => v.HausdorffMm):0.####} mm; najveći prodor unutra: **{Najvece(outline, v => v.ProdorMm):0.####} mm**."));
        sb.AppendLine();
    }

    private static void TablicaDupliciranja(StringBuilder sb, List<Varijanta> varijante)
    {
        sb.AppendLine("| razina | ukupno varijanti → efektivno različitih | spojeno: isti dio, drugi kut | spojeno: različit `PartId` | parova V² | različitih po translaciji | + zajednička rotacija |");
        sb.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var (razina, orbita) in new (string, Func<Varijanta, IReadOnlyList<int>>)[]
                 {
                     ("geometrijska (≤ 0,10 mm, težište)", v => v.OrbitaGeom),
                     ("egzaktna (vrhovi)", v => v.OrbitaEgz),
                 })
        {
            var d = Duplikati(varijante, orbita);
            sb.AppendLine(FormattableString.Invariant(
                $"| {razina} | **{varijante.Count} → {d.Razlicitih}** | {d.IstiDio} | {d.RazlicitPartId} | {varijante.Count * varijante.Count} | {d.ParoviTranslacija} | {d.ParoviRotacija} |"));
        }

        sb.AppendLine();
    }

    private static double Najvece(List<Varijanta> varijante, Func<Varijanta, double> f)
        => varijante.Count == 0 ? 0.0 : varijante.Max(f);

    private static string Udio(double dio, double ukupno)
        => ukupno <= 0.0 ? "—" : FormattableString.Invariant($"{100.0 * dio / ukupno:0.#} %");

    private static void Csv(string putanja, List<Par> parovi)
    {
        var sb = new StringBuilder();
        sb.AppendLine("stacionarni;pomicni;vrhovaA;vrhovaB;nfpPrije;msPrije;vrhovaAred;vrhovaBred;nfpPoslije;msPoslije");
        foreach (var p in parovi)
        {
            sb.AppendLine(FormattableString.Invariant(
                $"{p.A.Naziv};{p.B.Naziv};{p.A.Obris.Outline.Count};{p.B.Obris.Outline.Count};{p.NfpPrije};{p.MsPrije:0.###};{p.A.Reduciran.Outline.Count};{p.B.Reduciran.Outline.Count};{p.NfpPoslije};{p.MsPoslije:0.###}"));
        }

        File.WriteAllText(putanja, sb.ToString());
    }

    // ---- Dupliciranje ----------------------------------------------------------------------------------------

    private sealed record Dupli(int Razlicitih, int IstiDio, int RazlicitPartId, int ParoviTranslacija, int ParoviRotacija);

    private static Dupli Duplikati(List<Varijanta> varijante, Func<Varijanta, IReadOnlyList<int>> orbita)
    {
        var razlicitih = varijante.Select(v => orbita(v)[0]).Distinct().Count();
        var poDijelu = varijante.GroupBy(v => v.Dio.Id)
            .Select(g => (Varijanti: g.Count(), Klasa: g.Select(v => orbita(v)[0]).Distinct().Count()))
            .ToList();

        var istiDio = poDijelu.Sum(d => d.Varijanti - d.Klasa);
        var razlicitPartId = poDijelu.Sum(d => d.Klasa) - razlicitih;

        var translacija = new HashSet<(int, int)>();
        var rotacija = new HashSet<(int, int)>();
        foreach (var a in varijante)
        {
            foreach (var b in varijante)
            {
                translacija.Add((orbita(a)[0], orbita(b)[0]));
                rotacija.Add(Kanonski(orbita(a), orbita(b)));
            }
        }

        return new Dupli(razlicitih, istiDio, razlicitPartId, translacija.Count, rotacija.Count);
    }

    /// <summary>Par (A, B) do zajedničke rotacije k·90°: najmanji (klasa R^k·A, klasa R^k·B).</summary>
    private static (int, int) Kanonski(IReadOnlyList<int> a, IReadOnlyList<int> b)
    {
        var best = (a[0], b[0]);
        for (var k = 1; k < 4; k++)
        {
            var c = (a[k], b[k]);
            if (c.CompareTo(best) < 0)
            {
                best = c;
            }
        }

        return best;
    }

    /// <summary>Vrijeme parova čiji je (kanonski) ključ već viđen ranije u redoslijedu producenta.</summary>
    private static (double Translacija, double Rotacija) VrijemeDuplikata(List<Par> parovi, Func<Varijanta, IReadOnlyList<int>> orbita)
    {
        var vidjenoT = new HashSet<(int, int)>();
        var vidjenoR = new HashSet<(int, int)>();
        double t = 0.0, r = 0.0;
        foreach (var p in parovi)
        {
            if (!vidjenoT.Add((orbita(p.A)[0], orbita(p.B)[0])))
            {
                t += p.MsPrije;
            }

            if (!vidjenoR.Add(Kanonski(orbita(p.A), orbita(p.B))))
            {
                r += p.MsPrije;
            }
        }

        return (t, r);
    }

    // ---- Varijante -------------------------------------------------------------------------------------------

    private sealed record Dio(Guid Id, string Naziv, string Tip, IReadOnlyList<Contour> Konture);

    private sealed class Varijanta
    {
        public required Dio Dio { get; init; }

        public required double Kut { get; init; }

        public required NestingOutlineStatus Status { get; init; }

        /// <summary>Produkcijski obris (napuhan) — ulaz u NFP danas.</summary>
        public required NestingPolygon Obris { get; init; }

        /// <summary>N4 redukcija; za okvir isti kao <see cref="Obris"/>.</summary>
        public required NestingPolygon Reduciran { get; init; }

        public required double KontrolaMm { get; init; }

        public required double HausdorffMm { get; init; }

        public required double ProdorMm { get; init; }

        /// <summary>Klasa geometrije pod R^k (k = 0..3), geometrijska razina.</summary>
        public List<int> OrbitaGeom { get; } = [];

        /// <summary>Klasa geometrije pod R^k (k = 0..3), egzaktna razina.</summary>
        public List<int> OrbitaEgz { get; } = [];

        public string Naziv => FormattableString.Invariant($"{Dio.Naziv}@{Kut:0}");
    }

    private sealed record Par(Varijanta A, Varijanta B, double MsPrije, int NfpPrije, double MsPoslije, int NfpPoslije);

    private static List<Varijanta> Varijante(List<Dio> dijelovi)
    {
        var geometrija = new NestingGeometryService(Resolver(), Pipeline());
        var opcije = new NestingGeometryOptions { SpacingBetweenPartsMm = Razmak, TessellationToleranceMm = Tessellacija };
        var bezRazmaka = opcije with { SpacingBetweenPartsMm = 0.0 };

        var varijante = new List<Varijanta>();
        foreach (var dio in dijelovi)
        {
            foreach (var kut in Kutovi)
            {
                var r = geometrija.FromContours(dio.Id, dio.Konture, kut, opcije);
                r.Status.ShouldNotBe(NestingOutlineStatus.Unresolved, FormattableString.Invariant($"{dio.Naziv}@{kut:0}"));
                var obris = r.Polygon!;

                if (r.Status != NestingOutlineStatus.Outline)
                {
                    varijante.Add(new Varijanta
                    {
                        Dio = dio,
                        Kut = kut,
                        Status = r.Status,
                        Obris = obris,
                        Reduciran = obris,
                        KontrolaMm = 0.0,
                        HausdorffMm = 0.0,
                        ProdorMm = 0.0,
                    });
                    continue;
                }

                List<Point2> produkcija = [.. obris.Outline];
                List<Point2> sirovi = [.. geometrija.FromContours(dio.Id, dio.Konture, kut, bezRazmaka).Polygon!.Outline];

                var kontrola = Najveci(ClipperAdapter.InflateClosed(sirovi, Delta));
                var reduciran = Najveci(ClipperAdapter.InflateClosed(MjernaGeometrija.DouglasPeucker(sirovi, DpEps), Delta, ArcTol));

                varijante.Add(new Varijanta
                {
                    Dio = dio,
                    Kut = kut,
                    Status = r.Status,
                    Obris = obris,
                    Reduciran = Poligon(reduciran),
                    KontrolaMm = MjernaGeometrija.Hausdorff(kontrola, produkcija),
                    HausdorffMm = MjernaGeometrija.Hausdorff(produkcija, reduciran),
                    ProdorMm = Prodor(produkcija, reduciran),
                });
            }
        }

        Klasificiraj(varijante);
        return varijante;
    }

    /// <summary>Najveća udaljenost vrha produkcijskog obrisa koji je IZVAN reduciranog — ulazak u razmak.</summary>
    private static double Prodor(List<Point2> produkcija, List<Point2> reduciran)
    {
        var max = 0.0;
        foreach (var p in produkcija)
        {
            if (!MathUtil.PointInPolygon(reduciran, p))
            {
                max = Math.Max(max, MjernaGeometrija.DoPrstena(reduciran, p));
            }
        }

        return max;
    }

    private static List<Point2> Najveci(List<List<Point2>> prstenovi)
    {
        prstenovi.Count.ShouldBeGreaterThan(0);
        return prstenovi.OrderByDescending(p => Math.Abs(MjernaGeometrija.Povrsina(p))).First();
    }

    /// <summary>Klase pod R^k: svaka varijanta i njezine rotacije za k·90° idu u iste dvije kataloge klasa.</summary>
    private static void Klasificiraj(List<Varijanta> varijante)
    {
        var geom = new Klase(GeometrijskiJednaki);
        var egz = new Klase(EgzaktnoJednaki);

        // Prvo k = 0 za sve: numeracija klasa G0, G1, … prati redoslijed varijanti.
        var oblici = varijante.Select(v => UIshodiste([.. v.Obris.Outline])).ToList();
        var g0 = oblici.Select(geom.Klasa).ToList();
        var e0 = oblici.Select(egz.Klasa).ToList();

        for (var i = 0; i < varijante.Count; i++)
        {
            var g = new List<int> { g0[i] };
            var e = new List<int> { e0[i] };
            var oblik = oblici[i];
            for (var k = 1; k < 4; k++)
            {
                oblik = UIshodiste(Rotiraj90(oblik));
                g.Add(geom.Klasa(oblik));
                e.Add(egz.Klasa(oblik));
            }

            varijante[i].OrbitaGeom.AddRange(g);
            varijante[i].OrbitaEgz.AddRange(e);
        }
    }

    private sealed class Klase(Func<List<Point2>, List<Point2>, bool> jednaki)
    {
        private readonly List<List<Point2>> _reprezentanti = [];

        public int Klasa(List<Point2> oblik)
        {
            for (var i = 0; i < _reprezentanti.Count; i++)
            {
                if (jednaki(_reprezentanti[i], oblik))
                {
                    return i;
                }
            }

            _reprezentanti.Add(oblik);
            return _reprezentanti.Count - 1;
        }
    }

    private static bool GeometrijskiJednaki(List<Point2> a, List<Point2> b)
    {
        var ba = Aabb.FromPoints(a);
        var bb = Aabb.FromPoints(b);
        if (Math.Abs(ba.Width - bb.Width) > 2.0 * EkvivalencijaMm || Math.Abs(ba.Height - bb.Height) > 2.0 * EkvivalencijaMm)
        {
            return false;   // predfiltar; Hausdorff je O(n·m)
        }

        // N5.5 ispravak (N5-5-KRUG50.md): poravnanje po TEŽIŠTU, ne po min okviru. Min okvir mnogokuta ovisi
        // o fazi vrhova i unosio je lažni pomak do ~0,06 mm, pa je krug50@0/@90 bio razdvojen.
        return MjernaGeometrija.Hausdorff(PoTezistu(a), PoTezistu(b)) <= EkvivalencijaMm;
    }

    private static List<Point2> PoTezistu(List<Point2> prsten)
    {
        var c = MjernaGeometrija.Teziste(prsten);
        return [.. prsten.Select(p => new Point2(p.X - c.X, p.Y - c.Y))];
    }

    private static bool EgzaktnoJednaki(List<Point2> a, List<Point2> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Count; i++)
        {
            if (Math.Abs(a[i].X - b[i].X) > EgzaktnoMm || Math.Abs(a[i].Y - b[i].Y) > EgzaktnoMm)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Translacija u ishodište (min okvira) + početak u leksikografski najmanjem vrhu (kao <c>Normalize</c>).</summary>
    private static List<Point2> UIshodiste(List<Point2> prsten)
    {
        var b = Aabb.FromPoints(prsten);
        var start = 0;
        for (var i = 1; i < prsten.Count; i++)
        {
            if (prsten[i].X < prsten[start].X
                || (prsten[i].X.Equals(prsten[start].X) && prsten[i].Y < prsten[start].Y))
            {
                start = i;
            }
        }

        var rezultat = new List<Point2>(prsten.Count);
        for (var i = 0; i < prsten.Count; i++)
        {
            var p = prsten[(start + i) % prsten.Count];
            rezultat.Add(new Point2(p.X - b.MinX, p.Y - b.MinY));
        }

        return rezultat;
    }

    /// <summary>Rotacija za +90° oko ishodišta: (x, y) → (−y, x). Egzaktna u pomičnom zarezu.</summary>
    private static List<Point2> Rotiraj90(List<Point2> prsten)
        => [.. prsten.Select(p => new Point2(-p.Y, p.X))];

    // ---- Mjerenje para ---------------------------------------------------------------------------------------

    private static Par IzmjeriPar(Varijanta a, Varijanta b)
    {
        var (msPrije, nfpPrije) = Vrijeme(a.Obris, b.Obris);
        var (msPoslije, nfpPoslije) = Vrijeme(a.Reduciran, b.Reduciran);
        return new Par(a, b, msPrije, nfpPrije, msPoslije, nfpPoslije);
    }

    private static (double Ms, int NfpTocaka) Vrijeme(NestingPolygon stacionarni, NestingPolygon pomicni)
    {
        var sw = Stopwatch.StartNew();
        var nfp = new NestingCollisionService().GetForbiddenTranslations(stacionarni, pomicni);
        var prvi = sw.Elapsed.TotalMilliseconds;
        if (prvi >= BrziParMs)
        {
            return (prvi, nfp.Outline.Count);
        }

        var mjerenja = new List<double> { prvi };
        for (var i = 0; i < 2; i++)
        {
            sw.Restart();
            new NestingCollisionService().GetForbiddenTranslations(stacionarni, pomicni);
            mjerenja.Add(sw.Elapsed.TotalMilliseconds);
        }

        mjerenja.Sort();
        return (mjerenja[1], nfp.Outline.Count);
    }

    private static void Zagrij(Varijanta v)
    {
        new NestingCollisionService().GetForbiddenTranslations(v.Obris, v.Obris);
        new NestingCollisionService().GetForbiddenTranslations(v.Reduciran, v.Reduciran);
    }

    /// <summary>Reducirani obris s JEDINSTVENIM ključem — ne smije se poklopiti ni s čim u kešu.</summary>
    private static NestingPolygon Poligon(List<Point2> obris)
    {
        var id = Guid.NewGuid();
        return new NestingPolygon
        {
            PartId = id,
            Outline = obris,
            Bounds = Aabb.FromPoints(obris),
            Key = new NestingGeometryKey(
                new NestingGeometryFingerprint(FormattableString.Invariant($"redukcija-{id}")),
                RotationDegrees: 0.0,
                SpacingMm: Razmak,
                ToleranceMm: -1.0),
        };
    }

    // ---- Skupovi ---------------------------------------------------------------------------------------------

    private static List<Dio> Katalog() =>
    [
        Oblik("krug50", "std.circle", ("diameter", 50.0)),
        Oblik("krug80", "std.circle", ("diameter", 80.0)),
        Oblik("prsten100", "inostvor.shape.ring", ("outer", 100.0), ("inner", 60.0)),
        Oblik("hex60", "std.hexagon", ("acrossFlats", 60.0)),
        Oblik("prav120x60", "std.rectangle", ("width", 120.0), ("height", 60.0), ("corner", 0.0)),
        Oblik("prav80x40r5", "std.rectangle", ("width", 80.0), ("height", 40.0), ("corner", 5.0)),
        Oblik("kvad60", "std.rectangle", ("width", 60.0), ("height", 60.0), ("corner", 0.0)),
        Oblik("utor100x20", "std.slot", ("length", 100.0), ("width", 20.0)),
        Oblik("utor60x15", "std.slot", ("length", 60.0), ("width", 15.0)),
        Oblik(
            "ploca150x100",
            "inostvor.shape.plate4holes",
            ("width", 150.0), ("height", 100.0), ("corner", 10.0), ("hole", 13.0), ("edgeX", 20.0), ("edgeY", 20.0)),
    ];

    private static Dio Oblik(string naziv, string templateId, params (string Kljuc, double Vrijednost)[] parametri)
    {
        var part = new Part
        {
            Name = naziv,
            Source = PartSource.FromShape(templateId, parametri.ToDictionary(p => p.Kljuc, p => p.Vrijednost)),
        };

        var konture = Pipeline().Process(Resolver().Resolve(part.Source, []), ContourBuildSettings.Default).Contours;
        return new Dio(part.Id, naziv, templateId, konture);
    }

    /// <summary>Stvarne konture iz DXF-a istim lancem kao aplikacija (resolver → cjevovod).</summary>
    private static Dio UcitajDxf(string relativnaPutanja)
    {
        var naziv = Path.GetFileNameWithoutExtension(relativnaPutanja);
        var source = ProjectDxfSource.Create(Path.GetFileName(relativnaPutanja), IntegrationChain.ByVendor(relativnaPutanja));
        var part = new Part { Name = naziv, Source = PartSource.FromDxf(source.Id) };
        var entities = Resolver().Resolve(part.Source, [source]);
        return new Dio(part.Id, naziv, naziv, Pipeline().Process(entities, ContourBuildSettings.Default).Contours);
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
