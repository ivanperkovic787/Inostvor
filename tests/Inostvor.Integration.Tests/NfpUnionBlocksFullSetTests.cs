using System.Diagnostics;
using System.Globalization;
using System.Text;
using Clipper2Lib;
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
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// N5.5 SPIKE C″ — C1 (unija po blokovima) nad SVIH 100 uređenih parova skupa D (DXFPAR0101–0105 × [0°, 90°]),
/// zadnja mjerna rupa prije odluke o C1. Nastavak C′ (<c>N5-5-SPIKE-C-PRIM.md</c>, commitan, ne prepisuje se —
/// izlaz C″ ide u <c>N5-5-SPIKE-C-SEK.*</c>).
///
/// <para><b>Samo spike, nije kandidat za produkciju.</b> Produkcija se ne mijenja. C1 je PREPISAN iz
/// <c>NfpUnionBlocksSpikeTests</c> (gate C0 prošao).</para>
///
/// <para>Dopune C″ prema C′:</para>
/// <list type="number">
/// <item><b>smjer neslaganja</b>: C1 zabranjuje a istina je slobodno = konzervativno; C1 dopušta a istina je
/// kolizija = OPASNO (isto za ref). Svaka opasna točka se ispisuje pojedinačno;</item>
/// <item><b>ref topologija</b>: ref se OBAVEZNO računa za 0101@0 × 0104@0 (džep) i 0102@0 × 0104@0
/// (sadržavanje); za svaki izračunat ref broje se njegovi prstenovi, velike rupe i mikro-listići;</item>
/// <item><b>otoci</b>: položaj svakog otoka prema vanjskom prstenu i rupama;</item>
/// <item><b>mikro-listići</b> (rupe &lt; <see cref="MikroMm2"/>) izolirano od velikih rupa: broj, najveća i ukupna
/// površina, stabilnost pri pomaku ispod rešetke.</item>
/// </list>
/// </summary>
public sealed class NfpUnionBlocksFullSetTests
{
    private const double Razmak = 5.0;
    private const double Scale = ClipperAdapter.Scale;

    private const int Mreza = 41;
    private const int UzorakRuba = 100;
    private const int UzorakRupe = 20;

    /// <summary>Presjek manji od ovoga je dodir, ne kolizija (mm²).</summary>
    private const double PovrsinaEps = 1e-6;

    /// <summary>Neslaganje unutar ove udaljenosti od ruba C1 broji se kao rubno (mm).</summary>
    private const double RubMm = 0.01;

    /// <summary>
    /// Granica mikro-listić / velika rupa (mm²). C′: najveći listić 0,0007 mm², najmanja velika rupa ~908 mm² —
    /// razmak od šest redova veličine, pa izbor unutar njega ne mijenja razvrstavanje.
    /// </summary>
    private const double MikroMm2 = 1.0;

    /// <summary>
    /// Zadnji mikro-gate: artefakt (otok, mikro-listić) smije izaći izvan vanjskog prstena najviše ovoliko (mm) —
    /// dvije jedinice rešetke Clippera.
    /// </summary>
    private const double IzvanGateMm = 0.002;

    /// <summary>ref se ponovno računa ako je poznato vrijeme ispod ovoga (ms).</summary>
    private const double RefDoMs = 15000.0;

    /// <summary>ref se računa i za NEPOZNATO vrijeme ako oba obrisa imaju najviše ovoliko vrhova.</summary>
    private const int RefNajviseVrhova = 226;

    /// <summary>Pomak ispod rešetke za provjeru stabilnosti rupa (mm) — mijenja zaokruživanje, ne geometriju.</summary>
    private static readonly Point2 Perturbacija = new(0.1234567, 0.0765432);

    private static readonly double[] Kutovi = [0.0, 90.0];

    /// <summary>Udaljenosti uzoraka od ruba, s obje strane (mm).</summary>
    private static readonly double[] OdmaciRuba = [0.005, 0.02, 0.1];

    /// <summary>Koraci traženja unutarnje točke rupe od sredine brida (mm).</summary>
    private static readonly double[] KoraciUnutra = [0.001, 0.003, 0.01, 0.05];

    /// <summary>C″ točka 2: ref OBAVEZNO — džep i sadržavanje.</summary>
    private static readonly HashSet<(string, string)> ObavezniRef =
    [
        ("DXFPAR0101@0", "DXFPAR0104@0"),
        ("DXFPAR0102@0", "DXFPAR0104@0"),
    ];

    private static readonly string[] DxfDatoteke =
    [
        "DXF/DXFPAR0101.dxf",
        "DXF/DXFPAR0102.dxf",
        "DXF/DXFPAR0103.dxf",
        "DXF/DXFPAR0104.dxf",
        "DXF/DXFPAR0105.dxf",
    ];

    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void C1_SviParoviD()
    {
        var dir = ArtifactDir();
        var izvjestaj = Path.Combine(dir, "N5-5-SPIKE-C-SEK.md");
        var sb = new StringBuilder();
        var iz = new Izvjestaj();
        void Flush() => File.WriteAllText(izvjestaj, sb.ToString() + iz.Tijek + iz.Opasna + iz.Ref + iz.Rupe);

        Zaglavlje(sb);
        iz.Pocni();

        // ---- Varijante (produkcijski obrisi) -----------------------------------------------------------------
        var geometrija = new NestingGeometryService(Resolver(), Pipeline());
        var opcije = new NestingGeometryOptions
        {
            SpacingBetweenPartsMm = Razmak,
            TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
        };

        var varijante = new List<(string Naziv, List<Point2> Obris)>();
        foreach (var datoteka in DxfDatoteke)
        {
            var (id, konture) = UcitajDxf(datoteka);
            foreach (var kut in Kutovi)
            {
                var r = geometrija.FromContours(id, konture, kut, opcije);
                r.Status.ShouldBe(NestingOutlineStatus.Outline);
                varijante.Add((FormattableString.Invariant($"{Path.GetFileNameWithoutExtension(datoteka)}@{kut:0}"), [.. r.Polygon!.Outline]));
            }
        }

        var poznatiRef = PoznataRefVremena(Path.Combine(dir, "N5-5-PAROVI-D.csv"));

        // Zagrijavanje.
        _ = C1(ToPath(varijante[6].Obris), ToPath(varijante[6].Obris));
        _ = ClipperAdapter.MinkowskiDiff(varijante[6].Obris, varijante[6].Obris);
        Flush();

        var rezultati = new List<RezPara>();
        var redni = 0;
        foreach (var (nazivA, a) in varijante)
        {
            foreach (var (nazivB, b) in varijante)
            {
                redni++;
                var rez = Par(nazivA, a, nazivB, b, poznatiRef, iz);
                rezultati.Add(rez);
                iz.Tijek.AppendLine(Red(redni, rez));
                Flush();
            }
        }

        Sazetak(sb, rezultati, iz);
        Flush();
        Csv(Path.Combine(dir, "N5-5-SPIKE-C-SEK.csv"), rezultati);
    }

    // ---- Jedan par -------------------------------------------------------------------------------------------

    private sealed class Izvjestaj
    {
        public StringBuilder Tijek { get; } = new();

        public StringBuilder Opasna { get; } = new();

        public StringBuilder Ref { get; } = new();

        public StringBuilder Rupe { get; } = new();

        public int BrojOpasnih { get; set; }

        public void Pocni()
        {
            Tijek.AppendLine("## Tijek po paru (upis po paru)");
            Tijek.AppendLine();
            Tijek.AppendLine("| # | stacionarni | pomični | vrhova | C1 [ms] | ref [ms] | izvor ref | C1 prstenova (vanj./velikih rupa/mikro/otok) | mreža C1 konz./**opasno** | rub (sva 3 odmaka) C1 konz./**opasno** | ref konz./**opasno** (mreža+rub) | mikro: broj / max / ukupno [mm²] | mikro nakon pomaka | velike nakon pomaka (broj / površina) |");
            Tijek.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");

            Opasna.AppendLine();
            Opasna.AppendLine("## Opasna neslaganja (C1 ili ref dopušta, istina je kolizija) — pojedinačno");
            Opasna.AppendLine();
            Opasna.AppendLine("| par | tko | skup točaka | translacija [mm] | udalj. od ruba C1 [mm] | udalj. od ruba ref [mm] |");
            Opasna.AppendLine("|---|---|---|---|---|---|");

            Ref.AppendLine();
            Ref.AppendLine("## Topologija ref prema C1 (parovi s izračunatim ref)");
            Ref.AppendLine();
            Ref.AppendLine("| par | ref prstenova (vanj./velikih rupa/mikro/otok) | C1 prstenova (vanj./velikih rupa/mikro/otok) | velike rupe ref [mm²] | velike rupe C1 [mm²] | Hausdorff najveće rupe C1–ref [mm] | vanjski: vrhova C1/ref, Hausdorff [mm], XOR [mm²] |");
            Ref.AppendLine("|---|---|---|---|---|---|---|");

            Rupe.AppendLine();
            Rupe.AppendLine("## Velike rupe i svi otoci C1 (pojedinačno; mikro-listići samo zbirno u tijeku)");
            Rupe.AppendLine();
            Rupe.AppendLine("| par | vrsta | površina [mm²] | udio vanjskog | težište [mm] | vrhova | najmanja udalj. od vanjskog [mm] | položaj prema vanjskom | unutar rupe | unutarnja točka | istina u točki |");
            Rupe.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|");
        }
    }

    /// <summary>Konz. = zabranjuje a slobodno je; Opasno = dopušta a kolizija je.</summary>
    private sealed record Valid(int Tocaka, int C1Konz, int C1Opasno, int C1Rubno, int RefTocaka, int RefKonz, int RefOpasno);

    private sealed record Topo(int Velikih, double VelikePovrsina, int Mikro, double MikroMax, double MikroPovrsina, int Otoka);

    private sealed record RezPara(
        string A,
        string B,
        int VrhA,
        int VrhB,
        double C1Ms,
        double? RefMs,
        string RefIzvor,
        Topo C1Topo,
        Topo? RefTopo,
        Topo? PomakTopo,
        int OtociIzvan,
        int MikroIzvan,
        double OtociMaxIzvanMm,
        double MikroMaxIzvanMm,
        int VanjskiC1Vrhova,
        int? VanjskiRefVrhova,
        double? Hausdorff,
        double? Xor,
        Valid Mreza,
        IReadOnlyList<Valid> Rub);

    private static RezPara Par(
        string nazivA,
        List<Point2> a,
        string nazivB,
        List<Point2> b,
        Dictionary<(string, string), double> poznatiRef,
        Izvjestaj iz)
    {
        var naziv = FormattableString.Invariant($"{nazivA} × {nazivB}");

        // ---- C1 ----------------------------------------------------------------------------------------------
        var sw = Stopwatch.StartNew();
        var c1 = C1(ToPath(b), ToPath(a));   // pattern = pomični, path = nepomični (NestingCollisionService)
        var c1Ms = sw.Elapsed.TotalMilliseconds;
        var (vanjski, rupe, otoci) = Razvrstaj(FromPaths(c1));
        var povrsinaVanjskog = Math.Abs(MjernaGeometrija.Povrsina(vanjski));
        var velike = rupe.Where(r => Povrsina(r) >= MikroMm2).ToList();
        var mikro = rupe.Where(r => Povrsina(r) < MikroMm2).ToList();

        // ---- ref ---------------------------------------------------------------------------------------------
        List<Point2>? refVanjski = null;
        List<List<Point2>>? refRupe = null;
        Topo? refTopo = null;
        double? refMs = null;
        string refIzvor;
        var poznato = poznatiRef.TryGetValue((nazivA, nazivB), out var poznatoMs);
        var obavezno = ObavezniRef.Contains((nazivA, nazivB));
        var racunaj = obavezno || (poznato ? poznatoMs < RefDoMs : Math.Max(a.Count, b.Count) <= RefNajviseVrhova);
        if (racunaj)
        {
            sw.Restart();
            var refPrstenovi = ClipperAdapter.MinkowskiDiff(b, a);
            refMs = sw.Elapsed.TotalMilliseconds;
            var (rv, rr, ro) = Razvrstaj(refPrstenovi);
            refVanjski = rv;
            refRupe = rr;
            refTopo = Topologija(rr, ro);
            refIzvor = obavezno ? "izračunat (obavezno, C″)" : "izračunat";
        }
        else if (poznato)
        {
            refMs = poznatoMs;
            refIzvor = "N5-5 (geometrija nije ponovljena)";
        }
        else
        {
            refIzvor = "—";
        }

        // ---- Validnost sa smjerom -----------------------------------------------------------------------------
        var istina = new Istina(a, b);
        var c1Vanjski = ToPath(vanjski);
        var refPath = refVanjski is null ? null : ToPath(refVanjski);

        var mreza = Provjeri(naziv, "mreža", MrezaTocaka(vanjski), istina, c1Vanjski, vanjski, refPath, refVanjski, iz);

        var rub = new List<Valid>();
        foreach (var d in OdmaciRuba)
        {
            var tocke = new List<Point2>();
            tocke.AddRange(TockeRuba(vanjski, UzorakRuba, d));
            if (refVanjski is not null)
            {
                tocke.AddRange(TockeRuba(refVanjski, UzorakRuba, d));
            }

            foreach (var r in rupe.Concat(otoci))
            {
                tocke.AddRange(TockeRuba(r, UzorakRupe, d));
            }

            rub.Add(Provjeri(naziv, FormattableString.Invariant($"rub ±{d}"), tocke, istina, c1Vanjski, vanjski, refPath, refVanjski, iz));
        }

        // ---- Položaj otoka i mikro-listića prema vanjskom -----------------------------------------------------
        var rupePath = rupe.Select(ToPath).ToList();
        var otociIzvan = 0;
        foreach (var o in otoci)
        {
            var polozaj = Polozaj(o, c1Vanjski);
            otociIzvan += polozaj == "izvan" || polozaj == "djelomično izvan" ? 1 : 0;
            var uRupi = rupePath.Any(r => o.All(v => Clipper.PointInPolygon(ToPoint(v), r) != PointInPolygonResult.IsOutside));
            ZapisiPrsten(iz, naziv, "otok", o, vanjski, povrsinaVanjskog, polozaj, uRupi ? "da" : "ne", istina);
        }

        var mikroIzvan = mikro.Count(m => Polozaj(m, c1Vanjski) != "unutra");

        // Zadnji mikro-gate: koliko DALEKO artefakt izlazi izvan vanjskog prstena.
        var otociMaxIzvan = otoci.Select(o => NajvecaIzvan(o, c1Vanjski, vanjski)).DefaultIfEmpty(0.0).Max();
        var mikroMaxIzvan = mikro.Select(m => NajvecaIzvan(m, c1Vanjski, vanjski)).DefaultIfEmpty(0.0).Max();

        foreach (var v in velike)
        {
            ZapisiPrsten(iz, naziv, "velika rupa", v, vanjski, povrsinaVanjskog, Polozaj(v, c1Vanjski), "—", istina);
        }

        // ---- ref topologija -----------------------------------------------------------------------------------
        var c1Topo = Topologija(rupe, otoci);
        if (refTopo is not null && refRupe is not null && refVanjski is not null)
        {
            var velikeRef = refRupe.Where(r => Povrsina(r) >= MikroMm2).ToList();
            var hRupa = velike.Count > 0 && velikeRef.Count > 0
                ? FormattableString.Invariant($"{MjernaGeometrija.Hausdorff(velike.OrderByDescending(Povrsina).First(), velikeRef.OrderByDescending(Povrsina).First()):0.######}")
                : "—";
            iz.Ref.AppendLine(FormattableString.Invariant(
                $"| {naziv} | 1 / {refTopo.Velikih} / {refTopo.Mikro} / {refTopo.Otoka} | 1 / {c1Topo.Velikih} / {c1Topo.Mikro} / {c1Topo.Otoka} | {Povrsine(velikeRef)} | {Povrsine(velike)} | {hRupa} | {vanjski.Count} / {refVanjski.Count}, {MjernaGeometrija.Hausdorff(vanjski, refVanjski):0.######}, {XorPovrsina(vanjski, refVanjski):0.######} |"));
        }

        // ---- Stabilnost: pomak nepomičnog ispod rešetke -------------------------------------------------------
        Topo? pomakTopo = null;
        if (rupe.Count + otoci.Count > 0)
        {
            var pomaknut = a.Select(p => new Point2(p.X + Perturbacija.X, p.Y + Perturbacija.Y)).ToList();
            var (_, rupe2, otoci2) = Razvrstaj(FromPaths(C1(ToPath(b), ToPath(pomaknut))));
            pomakTopo = Topologija(rupe2, otoci2);
        }

        return new RezPara(
            nazivA,
            nazivB,
            a.Count,
            b.Count,
            c1Ms,
            refMs,
            refIzvor,
            c1Topo,
            refTopo,
            pomakTopo,
            otociIzvan,
            mikroIzvan,
            otociMaxIzvan,
            mikroMaxIzvan,
            vanjski.Count,
            refVanjski?.Count,
            refVanjski is null ? null : MjernaGeometrija.Hausdorff(vanjski, refVanjski),
            refVanjski is null ? null : XorPovrsina(vanjski, refVanjski),
            mreza,
            rub);
    }

    private static double Povrsina(List<Point2> prsten) => Math.Abs(MjernaGeometrija.Povrsina(prsten));

    /// <summary>Najveća udaljenost od vanjskog prstena među vrhovima koji su IZVAN njega; 0 ako nijedan nije.</summary>
    private static double NajvecaIzvan(List<Point2> prsten, Path64 vanjski, List<Point2> vanjskiTocke)
        => prsten
            .Where(v => Clipper.PointInPolygon(ToPoint(v), vanjski) == PointInPolygonResult.IsOutside)
            .Select(v => MjernaGeometrija.DoPrstena(vanjskiTocke, v))
            .DefaultIfEmpty(0.0)
            .Max();

    private static string Povrsine(List<List<Point2>> prstenovi)
        => prstenovi.Count == 0
            ? "—"
            : string.Join(", ", prstenovi.OrderByDescending(Povrsina).Select(p => FormattableString.Invariant($"{Povrsina(p):0.###}")));

    private static Topo Topologija(List<List<Point2>> rupe, List<List<Point2>> otoci)
    {
        var velike = rupe.Where(r => Povrsina(r) >= MikroMm2).ToList();
        var mikro = rupe.Where(r => Povrsina(r) < MikroMm2).ToList();
        return new Topo(
            velike.Count,
            velike.Sum(r => Povrsina(r)),
            mikro.Count,
            mikro.Count == 0 ? 0.0 : mikro.Max(r => Povrsina(r)),
            mikro.Sum(r => Povrsina(r)),
            otoci.Count);
    }

    /// <summary>„unutra" = svi vrhovi unutar ili na vanjskom prstenu; „izvan" = svi izvan; inače djelomično.</summary>
    private static string Polozaj(List<Point2> prsten, Path64 vanjski)
    {
        var izvan = prsten.Count(v => Clipper.PointInPolygon(ToPoint(v), vanjski) == PointInPolygonResult.IsOutside);
        return izvan == 0 ? "unutra" : izvan == prsten.Count ? "izvan" : "djelomično izvan";
    }

    private static void ZapisiPrsten(
        Izvjestaj iz,
        string naziv,
        string vrsta,
        List<Point2> prsten,
        List<Point2> vanjski,
        double povrsinaVanjskog,
        string polozaj,
        string uRupi,
        Istina istina)
    {
        var p = Povrsina(prsten);
        var c = MjernaGeometrija.Teziste(prsten);
        var udaljenost = prsten.Min(v => MjernaGeometrija.DoPrstena(vanjski, v));
        var tocka = UnutarnjaTocka(prsten);

        var tockaTekst = "nije nađena (listić)";
        var istinaTekst = "—";
        if (tocka is { } t)
        {
            tockaTekst = FormattableString.Invariant($"({t.X:0.####}, {t.Y:0.####})");
            istinaTekst = istina.Sudar(t) ? "kolizija" : "**slobodno**";
        }

        iz.Rupe.AppendLine(FormattableString.Invariant(
            $"| {naziv} | {vrsta} | {p:0.######} | {100.0 * p / povrsinaVanjskog:0.######} % | ({c.X:0.###}, {c.Y:0.###}) | {prsten.Count} | {udaljenost:0.####} | {polozaj} | {uRupi} | {tockaTekst} | {istinaTekst} |"));
    }

    // ---- C1 (prepisano iz spikea C) ----------------------------------------------------------------------------

    /// <summary>Clipper2 <c>Minkowski.Diff</c> četverokuti (pattern = pomični, path = nepomični), unija po retku + stablo.</summary>
    private static Paths64 C1(Path64 pattern, Path64 path)
    {
        var patLen = pattern.Count;
        var pathLen = path.Count;

        var tmp = new List<Path64>(pathLen);
        foreach (var pathPt in path)
        {
            var p2 = new Path64(patLen);
            foreach (var basePt in pattern)
            {
                p2.Add(new Point64(pathPt.X - basePt.X, pathPt.Y - basePt.Y));
            }

            tmp.Add(p2);
        }

        var dijelovi = new List<Paths64>(pathLen);
        var g = pathLen - 1;
        var h = patLen - 1;
        for (var i = 0; i < pathLen; i++)
        {
            var redak = new Paths64(patLen);
            for (var j = 0; j < patLen; j++)
            {
                var quad = new Path64(4) { tmp[g][h], tmp[i][h], tmp[i][j], tmp[g][j] };
                redak.Add(Clipper.IsPositive(quad) ? quad : Clipper.ReversePath(quad));
                h = j;
            }

            dijelovi.Add(Clipper.Union(redak, FillRule.NonZero));
            g = i;
        }

        while (dijelovi.Count > 1)
        {
            var sljedeci = new List<Paths64>((dijelovi.Count + 1) / 2);
            for (var i = 0; i < dijelovi.Count; i += 2)
            {
                sljedeci.Add(i + 1 < dijelovi.Count
                    ? Clipper.Union(dijelovi[i], dijelovi[i + 1], FillRule.NonZero)
                    : dijelovi[i]);
            }

            dijelovi = sljedeci;
        }

        return dijelovi.Count == 0 ? [] : dijelovi[0];
    }

    /// <summary>Vanjski = najveći |površina|; rupe = suprotan predznak od vanjskog; otoci = isti predznak, osim vanjskog.</summary>
    private static (List<Point2> Vanjski, List<List<Point2>> Rupe, List<List<Point2>> Otoci) Razvrstaj(List<List<Point2>> prstenovi)
    {
        prstenovi.Count.ShouldBeGreaterThan(0);
        var vanjski = prstenovi.OrderByDescending(Povrsina).First();
        var predznak = Math.Sign(MjernaGeometrija.Povrsina(vanjski));
        var rupe = prstenovi.Where(p => !ReferenceEquals(p, vanjski) && Math.Sign(MjernaGeometrija.Povrsina(p)) != predznak).ToList();
        var otoci = prstenovi.Where(p => !ReferenceEquals(p, vanjski) && Math.Sign(MjernaGeometrija.Povrsina(p)) == predznak).ToList();
        return (vanjski, rupe, otoci);
    }

    // ---- Validnost -------------------------------------------------------------------------------------------

    /// <summary>Neovisna istina: površina presjeka nepomičnog i pomaknutog pomičnog obrisa.</summary>
    private sealed class Istina
    {
        private readonly Path64 _stac;
        private readonly Aabb _stacB;
        private readonly List<Point2> _pom;
        private readonly Aabb _pomB;

        public Istina(List<Point2> stac, List<Point2> pom)
        {
            _stac = ToPath(stac);
            _stacB = Aabb.FromPoints(stac);
            _pom = pom;
            _pomB = Aabb.FromPoints(pom);
        }

        public bool Sudar(Point2 t)
        {
            if (_pomB.MaxX + t.X < _stacB.MinX || _pomB.MinX + t.X > _stacB.MaxX
                || _pomB.MaxY + t.Y < _stacB.MinY || _pomB.MinY + t.Y > _stacB.MaxY)
            {
                return false;
            }

            var pomaknut = new Path64(_pom.Count);
            foreach (var p in _pom)
            {
                pomaknut.Add(new Point64((long)Math.Round((p.X + t.X) * Scale), (long)Math.Round((p.Y + t.Y) * Scale)));
            }

            var presjek = Clipper.Intersect([_stac], [pomaknut], FillRule.NonZero)
                .Sum(p => Math.Abs(Clipper.Area(p))) / (Scale * Scale);
            return presjek > PovrsinaEps;
        }
    }

    /// <summary>Ugovor danas: zabranjeno = strogo unutar vanjskog prstena (rupe se zanemaruju) — za C1 i za ref.</summary>
    private static Valid Provjeri(
        string naziv,
        string skup,
        List<Point2> tocke,
        Istina istina,
        Path64 c1Vanjski,
        List<Point2> c1VanjskiTocke,
        Path64? refVanjski,
        List<Point2>? refVanjskiTocke,
        Izvjestaj iz)
    {
        int c1Konz = 0, c1Opasno = 0, c1Rubno = 0, refTocaka = 0, refKonz = 0, refOpasno = 0;
        foreach (var t in tocke)
        {
            var tp = ToPoint(t);
            var sudar = istina.Sudar(t);

            var c1Zabrani = Clipper.PointInPolygon(tp, c1Vanjski) == PointInPolygonResult.IsInside;
            if (c1Zabrani && !sudar)
            {
                c1Konz++;
                c1Rubno += MjernaGeometrija.DoPrstena(c1VanjskiTocke, t) < RubMm ? 1 : 0;
            }
            else if (!c1Zabrani && sudar)
            {
                c1Opasno++;
                c1Rubno += MjernaGeometrija.DoPrstena(c1VanjskiTocke, t) < RubMm ? 1 : 0;
                ZapisiOpasno(iz, naziv, "C1", skup, t, c1VanjskiTocke, refVanjskiTocke);
            }

            if (refVanjski is not null)
            {
                refTocaka++;
                var refZabrani = Clipper.PointInPolygon(tp, refVanjski) == PointInPolygonResult.IsInside;
                if (refZabrani && !sudar)
                {
                    refKonz++;
                }
                else if (!refZabrani && sudar)
                {
                    refOpasno++;
                    ZapisiOpasno(iz, naziv, "ref", skup, t, c1VanjskiTocke, refVanjskiTocke);
                }
            }
        }

        return new Valid(tocke.Count, c1Konz, c1Opasno, c1Rubno, refTocaka, refKonz, refOpasno);
    }

    private static void ZapisiOpasno(Izvjestaj iz, string naziv, string tko, string skup, Point2 t, List<Point2> c1, List<Point2>? refV)
    {
        iz.BrojOpasnih++;
        iz.Opasna.AppendLine(FormattableString.Invariant(
            $"| {naziv} | {tko} | {skup} | ({t.X:0.#####}, {t.Y:0.#####}) | {MjernaGeometrija.DoPrstena(c1, t):0.######} | {(refV is null ? "—" : FormattableString.Invariant($"{MjernaGeometrija.DoPrstena(refV, t):0.######}"))} |"));
    }

    private static List<Point2> MrezaTocaka(List<Point2> vanjski)
    {
        var b = Aabb.FromPoints(vanjski);
        var mx = b.Width * 0.05;
        var my = b.Height * 0.05;
        var tocke = new List<Point2>(Mreza * Mreza);
        for (var ix = 0; ix < Mreza; ix++)
        {
            for (var iy = 0; iy < Mreza; iy++)
            {
                tocke.Add(new Point2(
                    b.MinX - mx + ((b.Width + (2 * mx)) * ix / (Mreza - 1)),
                    b.MinY - my + ((b.Height + (2 * my)) * iy / (Mreza - 1))));
            }
        }

        return tocke;
    }

    /// <summary>Sredine ravnomjerno odabranih bridova, pomaknute za ±d po normali brida.</summary>
    private static List<Point2> TockeRuba(List<Point2> prsten, int uzorak, double d)
    {
        var tocke = new List<Point2>();
        var korak = Math.Max(1, prsten.Count / uzorak);
        for (var i = 0; i < prsten.Count; i += korak)
        {
            var p = prsten[i];
            var q = prsten[(i + 1) % prsten.Count];
            var dx = q.X - p.X;
            var dy = q.Y - p.Y;
            var len = Math.Sqrt((dx * dx) + (dy * dy));
            if (len <= 0.0)
            {
                continue;
            }

            var nx = dy / len;
            var ny = -dx / len;
            var mx = (p.X + q.X) / 2.0;
            var my = (p.Y + q.Y) / 2.0;
            tocke.Add(new Point2(mx + (nx * d), my + (ny * d)));
            tocke.Add(new Point2(mx - (nx * d), my - (ny * d)));
        }

        return tocke;
    }

    /// <summary>Točka strogo unutar prstena: težište, inače sredina brida pomaknuta po normali.</summary>
    private static Point2? UnutarnjaTocka(List<Point2> prsten)
    {
        var path = ToPath(prsten);
        bool Unutra(Point2 t) => Clipper.PointInPolygon(ToPoint(t), path) == PointInPolygonResult.IsInside;

        var c = MjernaGeometrija.Teziste(prsten);
        if (!double.IsNaN(c.X) && Unutra(c))
        {
            return c;
        }

        foreach (var e in KoraciUnutra)
        {
            foreach (var t in TockeRuba(prsten, prsten.Count, e))
            {
                if (Unutra(t))
                {
                    return t;
                }
            }
        }

        return null;
    }

    // ---- Izvještaj -------------------------------------------------------------------------------------------

    private static void Zaglavlje(StringBuilder sb)
    {
        sb.AppendLine("# N5.5 — SPIKE C″: C1 nad svih 100 parova skupa D — smjer neslaganja, ref topologija, otoci, mikro-listići");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} — `NfpUnionBlocksFullSetTests` (trait `Mjerenje`). **Samo spike, nije kandidat za produkciju.** Nastavak `N5-5-SPIKE-C-PRIM.md` (C′), koji se ne prepisuje."));
        sb.AppendLine();
        sb.AppendLine("Metoda (razlike prema C′ podebljane):");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"- **ref** (produkcija) se računa kad je jeftin (poznato < {RefDoMs / 1000.0:0} s iz `N5-5-PAROVI-D.csv`, ili nepoznato a oba obrisa ≤ {RefNajviseVrhova} vrhova) **i obavezno za 0101@0 × 0104@0 (džep) i 0102@0 × 0104@0 (sadržavanje)**;"));
        sb.AppendLine(FormattableString.Invariant(
            $"- istina = površina presjeka > {PovrsinaEps:0e0} mm²; mreža {Mreza}×{Mreza} + gušćenje uz rub (±0,005 / 0,02 / 0,1 mm) kao u C′;"));
        sb.AppendLine("- **ugovor danas** za C1 i ref: zabranjeno = strogo unutar vanjskog prstena, rupe zanemarene. **Konzervativno** = zabranjuje a slobodno je; **OPASNO** = dopušta a kolizija je — svaka opasna točka ispisana pojedinačno;");
        sb.AppendLine(FormattableString.Invariant(
            $"- **mikro-listić** = rupa < {MikroMm2:0} mm² (C′: najveći listić 0,0007 mm², najmanja velika rupa ~908 mm²); velike rupe i svi otoci ispisani pojedinačno, listići zbirno;"));
        sb.AppendLine("- **položaj** otoka i listića prema vanjskom prstenu C1: unutra (svi vrhovi unutar ili na rubu) / djelomično izvan / izvan;");
        sb.AppendLine(FormattableString.Invariant(
            $"- **stabilnost**: pomak nepomičnog za ({Perturbacija.X}, {Perturbacija.Y}) mm, **mikro i velike odvojeno**."));
        sb.AppendLine();
    }

    private static string Red(int redni, RezPara r)
    {
        var rubKonz = r.Rub.Sum(v => v.C1Konz);
        var rubOpasno = r.Rub.Sum(v => v.C1Opasno);
        var refDio = r.Mreza.RefTocaka == 0
            ? "—"
            : FormattableString.Invariant($"{r.Mreza.RefKonz + r.Rub.Sum(v => v.RefKonz)} / **{r.Mreza.RefOpasno + r.Rub.Sum(v => v.RefOpasno)}**");
        var t = r.C1Topo;
        var pomakMikro = r.PomakTopo is null ? "—" : FormattableString.Invariant($"{r.PomakTopo.Mikro} / {r.PomakTopo.MikroMax:0.######} / {r.PomakTopo.MikroPovrsina:0.######}");
        var pomakVelike = r.PomakTopo is null ? "—" : FormattableString.Invariant($"{r.PomakTopo.Velikih} / {r.PomakTopo.VelikePovrsina:0.###}");

        return FormattableString.Invariant(
            $"| {redni} | {r.A} | {r.B} | {r.VrhA} + {r.VrhB} | {r.C1Ms:0.#} | {(r.RefMs is null ? "—" : FormattableString.Invariant($"{r.RefMs:0.#}"))} | {r.RefIzvor} | 1 / {t.Velikih} / {t.Mikro} / {t.Otoka} | {r.Mreza.C1Konz} / **{r.Mreza.C1Opasno}** | {rubKonz} / **{rubOpasno}** | {refDio} | {t.Mikro} / {t.MikroMax:0.######} / {t.MikroPovrsina:0.######} | {pomakMikro} | {pomakVelike} |");
    }

    private static void Sazetak(StringBuilder sb, List<RezPara> r, Izvjestaj iz)
    {
        var sRefom = r.Where(x => x.RefMs is not null).ToList();
        var c1Opasno = r.Sum(x => x.Mreza.C1Opasno + x.Rub.Sum(v => v.C1Opasno));
        var refOpasno = r.Sum(x => x.Mreza.RefOpasno + x.Rub.Sum(v => v.RefOpasno));
        var otociIzvan = r.Sum(x => x.OtociIzvan);
        var mikroIzvan = r.Sum(x => x.MikroIzvan);
        var sGeometrijom = r.Where(x => x.Hausdorff is not null).ToList();

        sb.AppendLine("## Sažetak");
        sb.AppendLine();
        sb.AppendLine("### Kriteriji odluke");
        sb.AppendLine();
        sb.AppendLine("| kriterij | rezultat |");
        sb.AppendLine("|---|---|");
        sb.AppendLine(FormattableString.Invariant($"| 0 opasnih neslaganja C1 (svi skupovi točaka, svih 100 parova) | **{c1Opasno}** {(c1Opasno == 0 ? "✓" : "✗")} |"));
        sb.AppendLine(FormattableString.Invariant($"| (usporedba) opasnih neslaganja ref, parovi s izračunatim ref | {refOpasno} |"));
        sb.AppendLine("| ref topologija džepa i sadržavanja | vidi tablicu *Topologija ref prema C1* (obavezni parovi) |");
        sb.AppendLine(FormattableString.Invariant($"| otoci izvan ili djelomično izvan vanjskog C1 | **{otociIzvan}** od {r.Sum(x => x.C1Topo.Otoka)} {(otociIzvan == 0 ? "✓" : "✗")} |"));
        sb.AppendLine(FormattableString.Invariant($"| mikro-listići izvan ili djelomično izvan vanjskog C1 | **{mikroIzvan}** od {r.Sum(x => x.C1Topo.Mikro)} {(mikroIzvan == 0 ? "✓" : "✗")} |"));
        var otociMax = r.Max(x => x.OtociMaxIzvanMm);
        var mikroMax = r.Max(x => x.MikroMaxIzvanMm);
        sb.AppendLine(FormattableString.Invariant($"| **zadnji mikro-gate:** najveća udaljenost vrha OTOKA izvan vanjskog C1 (≤ {IzvanGateMm:0.000} mm) | **{otociMax:0.######} mm** {(otociMax <= IzvanGateMm ? "✓" : "✗")} |"));
        sb.AppendLine(FormattableString.Invariant($"| **zadnji mikro-gate:** najveća udaljenost vrha MIKRO-LISTIĆA izvan vanjskog C1 (≤ {IzvanGateMm:0.000} mm) | **{mikroMax:0.######} mm** {(mikroMax <= IzvanGateMm ? "✓" : "✗")} |"));
        if (sGeometrijom.Count > 0)
        {
            sb.AppendLine(FormattableString.Invariant(
                $"| vanjski prsten prema ref ({sGeometrijom.Count} parova) | Hausdorff ≤ {sGeometrijom.Max(x => x.Hausdorff!.Value):0.######} mm, XOR ≤ {sGeometrijom.Max(x => x.Xor!.Value):0.######} mm² |"));
        }

        sb.AppendLine(FormattableString.Invariant(
            $"| ubrzanje | C1 svih {r.Count} parova **{r.Sum(x => x.C1Ms) / 1000.0:0.0} s**; {sRefom.Count} parova s ref: ref {sRefom.Sum(x => x.RefMs!.Value) / 1000.0:0.0} s → C1 {sRefom.Sum(x => x.C1Ms) / 1000.0:0.0} s ({sRefom.Sum(x => x.RefMs!.Value) / Math.Max(1e-9, sRefom.Sum(x => x.C1Ms)):0.0}×) |"));
        sb.AppendLine();

        sb.AppendLine("### Validnost prema istini, po smjeru (zbroj svih parova)");
        sb.AppendLine();
        sb.AppendLine("| skup točaka | točaka | C1 konzervativno | **C1 opasno** | C1 rubno (< 0,01 mm) | ref točaka | ref konzervativno | **ref opasno** |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|");
        sb.AppendLine(ZbrojRed("mreža 41×41", r.Select(x => x.Mreza).ToList()));
        for (var i = 0; i < OdmaciRuba.Length; i++)
        {
            var k = i;
            sb.AppendLine(ZbrojRed(FormattableString.Invariant($"uz rub ±{OdmaciRuba[k]} mm"), r.Select(x => x.Rub[k]).ToList()));
        }

        sb.AppendLine();

        sb.AppendLine("### Mikro-listići (bez velikih rupa)");
        sb.AppendLine();
        var t = r.Select(x => x.C1Topo).ToList();
        var pomak = r.Where(x => x.PomakTopo is not null).ToList();
        sb.AppendLine(FormattableString.Invariant(
            $"- C1: **{t.Sum(x => x.Mikro)}** listića u {t.Count(x => x.Mikro > 0)} parova; najveći **{t.Max(x => x.MikroMax):0.######} mm²**; ukupno **{t.Sum(x => x.MikroPovrsina):0.######} mm²**."));
        sb.AppendLine(FormattableString.Invariant(
            $"- nakon pomaka ispod rešetke: {pomak.Sum(x => x.PomakTopo!.Mikro)} listića (prije {pomak.Sum(x => x.C1Topo.Mikro)}); najveći {pomak.Max(x => x.PomakTopo!.MikroMax):0.######} mm²; ukupno {pomak.Sum(x => x.PomakTopo!.MikroPovrsina):0.######} mm²."));
        var refT = r.Where(x => x.RefTopo is not null).ToList();
        sb.AppendLine(FormattableString.Invariant(
            $"- ref ({refT.Count} parova s izračunatim ref): **{refT.Sum(x => x.RefTopo!.Mikro)}** listića (C1 na istim parovima: {refT.Sum(x => x.C1Topo.Mikro)})."));
        sb.AppendLine();

        sb.AppendLine("### Velike rupe i otoci");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"- velike rupe C1: {t.Sum(x => x.Velikih)} u {t.Count(x => x.Velikih > 0)} parova; nakon pomaka {pomak.Sum(x => x.PomakTopo!.Velikih)} (prije {pomak.Sum(x => x.C1Topo.Velikih)}), površina {pomak.Sum(x => x.PomakTopo!.VelikePovrsina):0.###} (prije {pomak.Sum(x => x.C1Topo.VelikePovrsina):0.###}) mm²."));
        sb.AppendLine(FormattableString.Invariant(
            $"- otoci C1: {t.Sum(x => x.Otoka)} u {t.Count(x => x.Otoka > 0)} parova; ref: {refT.Sum(x => x.RefTopo!.Otoka)} (C1 na istim parovima {refT.Sum(x => x.C1Topo.Otoka)})."));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant($"Opasnih točaka ispisano pojedinačno: {iz.BrojOpasnih}."));
        sb.AppendLine();
        sb.AppendLine("> Spike. Iz ovoga se ne izvodi produkcijska odluka bez izričitog GO. Svi parovi u `N5-5-SPIKE-C-SEK.csv`.");
        sb.AppendLine();
    }

    private static string ZbrojRed(string naziv, List<Valid> v)
        => FormattableString.Invariant(
            $"| {naziv} | {v.Sum(x => x.Tocaka)} | {v.Sum(x => x.C1Konz)} | **{v.Sum(x => x.C1Opasno)}** | {v.Sum(x => x.C1Rubno)} | {v.Sum(x => x.RefTocaka)} | {v.Sum(x => x.RefKonz)} | **{v.Sum(x => x.RefOpasno)}** |");

    private static void Csv(string putanja, List<RezPara> r)
    {
        var sb = new StringBuilder();
        sb.AppendLine("stacionarni;pomicni;vrhA;vrhB;msC1;msRef;refIzvor;velikihRupa;velikePovrsina;mikro;mikroMax;mikroPovrsina;otoka;otociIzvan;mikroIzvan;otociMaxIzvanMm;mikroMaxIzvanMm;refVelikih;refMikro;refOtoka;pomakVelikih;pomakMikro;pomakMikroPovrsina;vanjskiC1;vanjskiRef;hausdorff;xor;mrezaC1Konz;mrezaC1Opasno;rubC1Konz;rubC1Opasno;refKonz;refOpasno");
        foreach (var x in r)
        {
            sb.AppendLine(FormattableString.Invariant(
                $"{x.A};{x.B};{x.VrhA};{x.VrhB};{x.C1Ms:0.###};{x.RefMs:0.###};{x.RefIzvor};{x.C1Topo.Velikih};{x.C1Topo.VelikePovrsina:0.######};{x.C1Topo.Mikro};{x.C1Topo.MikroMax:0.########};{x.C1Topo.MikroPovrsina:0.########};{x.C1Topo.Otoka};{x.OtociIzvan};{x.MikroIzvan};{x.OtociMaxIzvanMm:0.########};{x.MikroMaxIzvanMm:0.########};{x.RefTopo?.Velikih};{x.RefTopo?.Mikro};{x.RefTopo?.Otoka};{x.PomakTopo?.Velikih};{x.PomakTopo?.Mikro};{x.PomakTopo?.MikroPovrsina:0.########};{x.VanjskiC1Vrhova};{x.VanjskiRefVrhova};{x.Hausdorff:0.########};{x.Xor:0.########};{x.Mreza.C1Konz};{x.Mreza.C1Opasno};{x.Rub.Sum(v => v.C1Konz)};{x.Rub.Sum(v => v.C1Opasno)};{x.Mreza.RefKonz + x.Rub.Sum(v => v.RefKonz)};{x.Mreza.RefOpasno + x.Rub.Sum(v => v.RefOpasno)}"));
        }

        File.WriteAllText(putanja, sb.ToString());
    }

    /// <summary>Poznata ref vremena iz mjerenja N5-5 (stupac msPrije).</summary>
    private static Dictionary<(string, string), double> PoznataRefVremena(string csv)
    {
        var rezultat = new Dictionary<(string, string), double>();
        if (!File.Exists(csv))
        {
            return rezultat;
        }

        foreach (var redak in File.ReadAllLines(csv).Skip(1))
        {
            var c = redak.Split(';');
            rezultat[(c[0], c[1])] = double.Parse(c[5], CultureInfo.InvariantCulture);
        }

        return rezultat;
    }

    private static double XorPovrsina(List<Point2> a, List<Point2> b)
    {
        var x = Clipper.Xor([ToPath(a)], [ToPath(b)], FillRule.NonZero);
        return x.Sum(p => Math.Abs(Clipper.Area(p))) / (Scale * Scale);
    }

    // ---- Pretvorbe i ulazi -----------------------------------------------------------------------------------

    private static Point64 ToPoint(Point2 p) => new((long)Math.Round(p.X * Scale), (long)Math.Round(p.Y * Scale));

    private static Path64 ToPath(List<Point2> ring)
    {
        var path = new Path64(ring.Count);
        foreach (var p in ring)
        {
            path.Add(ToPoint(p));
        }

        return path;
    }

    private static List<List<Point2>> FromPaths(Paths64 paths)
        => [.. paths.Select(path => path.Select(p => new Point2(p.X / Scale, p.Y / Scale)).ToList())];

    private static (Guid Id, IReadOnlyList<Contour> Konture) UcitajDxf(string relativnaPutanja)
    {
        var source = ProjectDxfSource.Create(Path.GetFileName(relativnaPutanja), IntegrationChain.ByVendor(relativnaPutanja));
        var part = new Part { Name = Path.GetFileNameWithoutExtension(relativnaPutanja), Source = PartSource.FromDxf(source.Id) };
        return (part.Id, Pipeline().Process(Resolver().Resolve(part.Source, [source]), ContourBuildSettings.Default).Contours);
    }

    private static PartGeometryResolver Resolver() => new(
        new NetDxfImporter(),
        new ShapeTemplateCatalog(new IShapeTemplate[] { new RingTemplate() }));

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
