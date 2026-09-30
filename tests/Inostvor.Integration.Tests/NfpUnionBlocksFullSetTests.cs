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
/// N5.5 SPIKE C′ — C1 (unija po blokovima) nad SVIH 100 uređenih parova skupa D (DXFPAR0101–0105 × [0°, 90°]).
///
/// <para><b>Samo spike, nije kandidat za produkciju.</b> Produkcija se ne mijenja. C1 je ovdje PREPISAN iz
/// <c>NfpUnionBlocksSpikeTests</c> (čiji je gate C0 prošao) — ne dijeli se, da se izmjereni artefakt spikea C
/// ne može tiho promijeniti.</para>
///
/// <para>Tri pitanja: (A) vrijeme C1 kroz cijeli D; (B) validnost C1 i ref prema STVARNOM presjeku — mreža +
/// gušćenje oko svakog ruba; (C) topologija: svaka rupa i svaki dodatni vanjski prsten C1 rezultata, s
/// provjerom je li rupa stvarno slobodna (istina) ili artefakt, i je li stabilna pri pomaku ispod rešetke.</para>
///
/// <para><b>ref</b> (produkcija, <c>ClipperAdapter.MinkowskiDiff</c>) se računa samo kad je jeftin: poznato
/// vrijeme iz <c>N5-5-PAROVI-D.csv</c> ispod praga, ili nepoznato a oba obrisa mala. Višeminutni parovi se ne
/// ponavljaju; za njih je istina jedina referenca.</para>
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

    /// <summary>Rupa „dodiruje" vanjski prsten ako joj je vrh unutar dvije jedinice rešetke (mm).</summary>
    private const double DodirMm = 0.002;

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
        var izvjestaj = Path.Combine(dir, "N5-5-SPIKE-C-PRIM.md");
        var sb = new StringBuilder();
        var tijek = new StringBuilder();
        var rupeSb = new StringBuilder();
        void Flush() => File.WriteAllText(izvjestaj, sb.ToString() + tijek + rupeSb);

        Zaglavlje(sb);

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

        tijek.AppendLine("## Tijek po paru (upis po paru)");
        tijek.AppendLine();
        tijek.AppendLine("| # | stacionarni | pomični | vrhova | C1 [ms] | ref [ms] | izvor ref | prstenova C1 (vanj./rupa/otok) | vanjski C1/ref vrhova | Hausdorff [mm] | XOR [mm²] | mreža: C1 / C1+rupe / ref krivo | rub 0,005 / 0,02 / 0,1: C1 krivo | rub: C1+rupe krivo | rub: ref krivo | rupe nakon pomaka (broj / površina mm²) |");
        tijek.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");

        rupeSb.AppendLine();
        rupeSb.AppendLine("## Rupe i dodatni vanjski prstenovi C1 (svaki pojedinačno)");
        rupeSb.AppendLine();
        rupeSb.AppendLine("| par | vrsta | površina [mm²] | udio vanjskog | težište [mm] | vrhova | najmanja udalj. od vanjskog [mm] | dodiruje vanjski | unutarnja točka | istina u točki | ref zabranjuje točku |");
        rupeSb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|");
        Flush();

        var rezultati = new List<RezPara>();
        var redni = 0;
        foreach (var (nazivA, a) in varijante)
        {
            foreach (var (nazivB, b) in varijante)
            {
                redni++;
                var rez = Par(nazivA, a, nazivB, b, poznatiRef, rupeSb);
                rezultati.Add(rez);
                tijek.AppendLine(Red(redni, rez));
                Flush();
            }
        }

        Sazetak(sb, rezultati);
        Flush();
        Csv(Path.Combine(dir, "N5-5-SPIKE-C-PRIM.csv"), rezultati);
    }

    // ---- Jedan par -------------------------------------------------------------------------------------------

    private sealed record Valid(int Tocaka, int C1Krivo, int C1Rubno, int C1RupeKrivo, int RefTocaka, int RefKrivo);

    private sealed record RezPara(
        string A,
        string B,
        int VrhA,
        int VrhB,
        double C1Ms,
        double? RefMs,
        string RefIzvor,
        int Vanjskih,
        int Rupa,
        int Otoka,
        double PovrsinaRupa,
        double NajvecaRupaUdio,
        int VanjskiC1Vrhova,
        int? VanjskiRefVrhova,
        double? Hausdorff,
        double? Xor,
        Valid Mreza,
        IReadOnlyList<Valid> Rub,
        int? PomakRupa,
        double? PomakPovrsina,
        int RupeSlobodne,
        int RupeKolizija);

    private static RezPara Par(
        string nazivA,
        List<Point2> a,
        string nazivB,
        List<Point2> b,
        Dictionary<(string, string), double> poznatiRef,
        StringBuilder rupeSb)
    {
        var naziv = FormattableString.Invariant($"{nazivA} × {nazivB}");

        // ---- C1 ----------------------------------------------------------------------------------------------
        var sw = Stopwatch.StartNew();
        var c1 = C1(ToPath(b), ToPath(a));   // pattern = pomični, path = nepomični (NestingCollisionService)
        var c1Ms = sw.Elapsed.TotalMilliseconds;
        var c1Prstenovi = FromPaths(c1);
        var (vanjski, rupe, otoci) = Razvrstaj(c1Prstenovi);
        var povrsinaVanjskog = Math.Abs(MjernaGeometrija.Povrsina(vanjski));

        // ---- ref (samo jeftin) -------------------------------------------------------------------------------
        List<Point2>? refVanjski = null;
        double? refMs = null;
        string refIzvor;
        var poznato = poznatiRef.TryGetValue((nazivA, nazivB), out var poznatoMs);
        var racunaj = poznato ? poznatoMs < RefDoMs : Math.Max(a.Count, b.Count) <= RefNajviseVrhova;
        if (racunaj)
        {
            sw.Restart();
            var refPrstenovi = ClipperAdapter.MinkowskiDiff(b, a);
            refMs = sw.Elapsed.TotalMilliseconds;
            refVanjski = Razvrstaj(refPrstenovi).Vanjski;
            refIzvor = "izračunat";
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

        // ---- Validnost ---------------------------------------------------------------------------------------
        var istina = new Istina(a, b);
        var c1Vanjski = ToPath(vanjski);
        var c1Rupe = rupe.Select(ToPath).ToList();
        var refPath = refVanjski is null ? null : ToPath(refVanjski);

        var mreza = Provjeri(MrezaTocaka(vanjski), istina, c1Vanjski, c1Rupe, refPath, vanjski);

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

            rub.Add(Provjeri(tocke, istina, c1Vanjski, c1Rupe, refPath, vanjski));
        }

        // ---- Topologija: svaka rupa i otok -------------------------------------------------------------------
        var slobodne = 0;
        var kolizija = 0;
        foreach (var (prsten, vrsta) in rupe.Select(r => (r, "rupa")).Concat(otoci.Select(o => (o, "otok"))))
        {
            var p = Math.Abs(MjernaGeometrija.Povrsina(prsten));
            var c = MjernaGeometrija.Teziste(prsten);
            var udaljenost = prsten.Min(v => MjernaGeometrija.DoPrstena(vanjski, v));
            var tocka = UnutarnjaTocka(prsten);

            string istinaTekst = "—", refTekst = "—", tockaTekst = "nije nađena (listić)";
            if (tocka is { } t)
            {
                tockaTekst = FormattableString.Invariant($"({t.X:0.####}, {t.Y:0.####})");
                var sudar = istina.Sudar(t);
                istinaTekst = sudar ? "kolizija" : "**slobodno**";
                if (vrsta == "rupa")
                {
                    if (sudar)
                    {
                        kolizija++;
                    }
                    else
                    {
                        slobodne++;
                    }
                }

                if (refPath is not null)
                {
                    refTekst = Clipper.PointInPolygon(ToPoint(t), refPath) == PointInPolygonResult.IsInside ? "da" : "ne";
                }
            }

            rupeSb.AppendLine(FormattableString.Invariant(
                $"| {naziv} | {vrsta} | {p:0.######} | {100.0 * p / povrsinaVanjskog:0.######} % | ({c.X:0.###}, {c.Y:0.###}) | {prsten.Count} | {udaljenost:0.####} | {(udaljenost < DodirMm ? "da" : "ne")} | {tockaTekst} | {istinaTekst} | {refTekst} |"));
        }

        // ---- Stabilnost: pomak nepomičnog ispod rešetke -------------------------------------------------------
        int? pomakRupa = null;
        double? pomakPovrsina = null;
        if (rupe.Count + otoci.Count > 0)
        {
            var pomaknut = a.Select(p => new Point2(p.X + Perturbacija.X, p.Y + Perturbacija.Y)).ToList();
            var (_, rupe2, _) = Razvrstaj(FromPaths(C1(ToPath(b), ToPath(pomaknut))));
            pomakRupa = rupe2.Count;
            pomakPovrsina = rupe2.Sum(r => Math.Abs(MjernaGeometrija.Povrsina(r)));
        }

        return new RezPara(
            nazivA,
            nazivB,
            a.Count,
            b.Count,
            c1Ms,
            refMs,
            refIzvor,
            1,
            rupe.Count,
            otoci.Count,
            rupe.Sum(r => Math.Abs(MjernaGeometrija.Povrsina(r))),
            rupe.Count == 0 ? 0.0 : rupe.Max(r => Math.Abs(MjernaGeometrija.Povrsina(r))) / povrsinaVanjskog,
            vanjski.Count,
            refVanjski?.Count,
            refVanjski is null ? null : MjernaGeometrija.Hausdorff(vanjski, refVanjski),
            refVanjski is null ? null : XorPovrsina(vanjski, refVanjski),
            mreza,
            rub,
            pomakRupa,
            pomakPovrsina,
            slobodne,
            kolizija);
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
        var vanjski = prstenovi.OrderByDescending(p => Math.Abs(MjernaGeometrija.Povrsina(p))).First();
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

    private static Valid Provjeri(
        List<Point2> tocke,
        Istina istina,
        Path64 c1Vanjski,
        List<Path64> c1Rupe,
        Path64? refVanjski,
        List<Point2> c1VanjskiTocke)
    {
        int c1Krivo = 0, c1Rubno = 0, c1RupeKrivo = 0, refTocaka = 0, refKrivo = 0;
        foreach (var t in tocke)
        {
            var tp = ToPoint(t);
            var sudar = istina.Sudar(t);

            // Ugovor danas: vanjski prsten popunjen, rupe se zanemaruju.
            var c1Zabrani = Clipper.PointInPolygon(tp, c1Vanjski) == PointInPolygonResult.IsInside;
            if (c1Zabrani != sudar)
            {
                c1Krivo++;
                c1Rubno += MjernaGeometrija.DoPrstena(c1VanjskiTocke, t) < RubMm ? 1 : 0;
            }

            // Da se rupe poštuju: zabranjeno = unutar vanjskog i NIJE unutar nijedne rupe.
            var uRupi = c1Rupe.Any(r => Clipper.PointInPolygon(tp, r) == PointInPolygonResult.IsInside);
            if ((c1Zabrani && !uRupi) != sudar)
            {
                c1RupeKrivo++;
            }

            if (refVanjski is not null)
            {
                refTocaka++;
                if ((Clipper.PointInPolygon(tp, refVanjski) == PointInPolygonResult.IsInside) != sudar)
                {
                    refKrivo++;
                }
            }
        }

        return new Valid(tocke.Count, c1Krivo, c1Rubno, c1RupeKrivo, refTocaka, refKrivo);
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
        sb.AppendLine("# N5.5 — SPIKE C′: C1 nad svih 100 parova skupa D (samo spike, nije kandidat za produkciju)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} — `NfpUnionBlocksFullSetTests` (trait `Mjerenje`)."));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"DXFPAR0101–0105 × [0°, 90°], razmak {Razmak:0} mm, produkcijski `FromContours`. C1 prepisan iz spikea C (gate C0 prošao). Jedno pokretanje."));
        sb.AppendLine();
        sb.AppendLine("Metoda:");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"- **ref** (produkcija) se računa samo kad je jeftin: poznato vrijeme iz `N5-5-PAROVI-D.csv` < {RefDoMs / 1000.0:0} s, ili nepoznato a oba obrisa ≤ {RefNajviseVrhova} vrhova. Skupi parovi se NE ponavljaju — njihova jedina referenca je istina;"));
        sb.AppendLine(FormattableString.Invariant(
            $"- **istina** = površina presjeka nepomičnog i pomaknutog pomičnog obrisa > {PovrsinaEps:0e0} mm²;"));
        sb.AppendLine(FormattableString.Invariant(
            $"- **mreža** {Mreza}×{Mreza} preko okvira C1 (+5 %); neslaganje unutar {RubMm:0.00} mm od ruba C1 = rubno;"));
        sb.AppendLine(FormattableString.Invariant(
            $"- **gušćenje uz rub**: sredine ~{UzorakRuba} bridova vanjskog C1 i ref (i ~{UzorakRupe} svake rupe/otoka), s obje strane na 0,005 / 0,02 / 0,1 mm;"));
        sb.AppendLine("- **C1** = ugovor danas (vanjski prsten popunjen, rupe zanemarene); **C1+rupe** = kad bi se rupe poštovale;");
        sb.AppendLine(FormattableString.Invariant(
            $"- **rupa**: površina, udio, težište, vrhovi, udaljenost od vanjskog (dodir < {DodirMm:0.000} mm), unutarnja točka i ISTINA u njoj (slobodno = stvarni džep; kolizija = artefakt), te stabilnost pri pomaku nepomičnog za ({Perturbacija.X}, {Perturbacija.Y}) mm (ispod rešetke)."));
        sb.AppendLine();
    }

    private static string Red(int redni, RezPara r)
    {
        static string Rub(IReadOnlyList<Valid> v, Func<Valid, int> f) => string.Join(" / ", v.Select(x => f(x).ToString(CultureInfo.InvariantCulture)));

        var refKrivoMreza = r.Mreza.RefTocaka == 0 ? "—" : r.Mreza.RefKrivo.ToString(CultureInfo.InvariantCulture);
        var refKrivoRub = r.Rub[0].RefTocaka == 0 ? "—" : Rub(r.Rub, x => x.RefKrivo);
        var pomak = r.PomakRupa is null ? "—" : FormattableString.Invariant($"{r.PomakRupa} / {r.PomakPovrsina:0.######}");

        return FormattableString.Invariant(
            $"| {redni} | {r.A} | {r.B} | {r.VrhA} + {r.VrhB} | {r.C1Ms:0.#} | {(r.RefMs is null ? "—" : FormattableString.Invariant($"{r.RefMs:0.#}"))} | {r.RefIzvor} | {r.Vanjskih} / {r.Rupa} / {r.Otoka} | {r.VanjskiC1Vrhova} / {(r.VanjskiRefVrhova?.ToString(CultureInfo.InvariantCulture) ?? "—")} | {(r.Hausdorff is null ? "—" : FormattableString.Invariant($"{r.Hausdorff:0.######}"))} | {(r.Xor is null ? "—" : FormattableString.Invariant($"{r.Xor:0.######}"))} | {r.Mreza.C1Krivo} ({r.Mreza.C1Rubno} rub.) / {r.Mreza.C1RupeKrivo} / {refKrivoMreza} | {Rub(r.Rub, x => x.C1Krivo)} | {Rub(r.Rub, x => x.C1RupeKrivo)} | {refKrivoRub} | {pomak} |");
    }

    private static void Sazetak(StringBuilder sb, List<RezPara> r)
    {
        var ukupnoC1 = r.Sum(x => x.C1Ms);
        var sRefom = r.Where(x => x.RefMs is not null).ToList();

        sb.AppendLine("## Sažetak");
        sb.AppendLine();
        sb.AppendLine("### (A) Vrijeme");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"- C1, svih {r.Count} parova: **{ukupnoC1 / 1000.0:0.0} s** (najdulji par {r.Max(x => x.C1Ms) / 1000.0:0.00} s, medijan {Medijan(r.Select(x => x.C1Ms)):0} ms)."));
        sb.AppendLine(FormattableString.Invariant(
            $"- parovi s poznatim ili izračunatim ref ({sRefom.Count}): ref {sRefom.Sum(x => x.RefMs!.Value) / 1000.0:0.0} s → C1 {sRefom.Sum(x => x.C1Ms) / 1000.0:0.0} s (omjer {sRefom.Sum(x => x.RefMs!.Value) / Math.Max(1e-9, sRefom.Sum(x => x.C1Ms)):0.0}×; po paru od {sRefom.Min(x => x.RefMs!.Value / x.C1Ms):0.0}× do {sRefom.Max(x => x.RefMs!.Value / x.C1Ms):0.0}×)."));
        sb.AppendLine();

        sb.AppendLine("### (B) Validnost prema istini (zbroj svih parova)");
        sb.AppendLine();
        sb.AppendLine("| skup točaka | točaka | C1 krivo (od toga rubno) | C1+rupe krivo | ref točaka | ref krivo |");
        sb.AppendLine("|---|---|---|---|---|---|");
        sb.AppendLine(ZbrojRed("mreža 41×41", r.Select(x => x.Mreza).ToList()));
        for (var i = 0; i < OdmaciRuba.Length; i++)
        {
            var k = i;
            sb.AppendLine(ZbrojRed(FormattableString.Invariant($"uz rub ±{OdmaciRuba[k]} mm"), r.Select(x => x.Rub[k]).ToList()));
        }

        sb.AppendLine();

        sb.AppendLine("### (C) Topologija");
        sb.AppendLine();
        var sRupama = r.Where(x => x.Rupa > 0).ToList();
        var sOtocima = r.Where(x => x.Otoka > 0).ToList();
        sb.AppendLine(FormattableString.Invariant(
            $"- parova s rupama: **{sRupama.Count} / {r.Count}**, rupa ukupno {r.Sum(x => x.Rupa)}, ukupna površina {r.Sum(x => x.PovrsinaRupa):0.######} mm²; najveća rupa {(sRupama.Count == 0 ? 0.0 : sRupama.Max(x => x.NajvecaRupaUdio) * 100.0):0.######} % vanjskog."));
        sb.AppendLine(FormattableString.Invariant(
            $"- rupe po istini u unutarnjoj točki: **slobodno {r.Sum(x => x.RupeSlobodne)}**, kolizija {r.Sum(x => x.RupeKolizija)}, bez unutarnje točke {r.Sum(x => x.Rupa) - r.Sum(x => x.RupeSlobodne) - r.Sum(x => x.RupeKolizija)}."));
        sb.AppendLine(FormattableString.Invariant(
            $"- dodatni vanjski prstenovi (otoci) — produkcija bi ih ZANEMARILA: **{r.Sum(x => x.Otoka)}** u {sOtocima.Count} parova."));
        var pomak = r.Where(x => x.PomakRupa is not null).ToList();
        sb.AppendLine(FormattableString.Invariant(
            $"- stabilnost (pomak ispod rešetke), parovi s rupama/otocima: rupa prije {pomak.Sum(x => x.Rupa)} → poslije {pomak.Sum(x => x.PomakRupa!.Value)}; površina prije {pomak.Sum(x => x.PovrsinaRupa):0.######} → poslije {pomak.Sum(x => x.PomakPovrsina!.Value):0.######} mm²."));
        var sGeometrijom = r.Where(x => x.Hausdorff is not null).ToList();
        if (sGeometrijom.Count > 0)
        {
            sb.AppendLine(FormattableString.Invariant(
                $"- vanjski prsten prema ref ({sGeometrijom.Count} parova s izračunatim ref): Hausdorff najviše {sGeometrijom.Max(x => x.Hausdorff!.Value):0.######} mm, XOR najviše {sGeometrijom.Max(x => x.Xor!.Value):0.######} mm², vrhova C1 − ref od {sGeometrijom.Min(x => x.VanjskiC1Vrhova - x.VanjskiRefVrhova!.Value)} do {sGeometrijom.Max(x => x.VanjskiC1Vrhova - x.VanjskiRefVrhova!.Value)}."));
        }

        sb.AppendLine();
        sb.AppendLine("> Spike. Iz ovoga se ne izvodi produkcijska odluka. Detalji po paru i po rupi ispod; svi parovi u `N5-5-SPIKE-C-PRIM.csv`.");
        sb.AppendLine();
    }

    private static string ZbrojRed(string naziv, List<Valid> v)
        => FormattableString.Invariant(
            $"| {naziv} | {v.Sum(x => x.Tocaka)} | {v.Sum(x => x.C1Krivo)} ({v.Sum(x => x.C1Rubno)}) | {v.Sum(x => x.C1RupeKrivo)} | {v.Sum(x => x.RefTocaka)} | {v.Sum(x => x.RefKrivo)} |");

    private static double Medijan(IEnumerable<double> vrijednosti)
    {
        var s = vrijednosti.OrderBy(x => x).ToList();
        return s.Count == 0 ? 0.0 : s[s.Count / 2];
    }

    private static void Csv(string putanja, List<RezPara> r)
    {
        var sb = new StringBuilder();
        sb.AppendLine("stacionarni;pomicni;vrhA;vrhB;msC1;msRef;refIzvor;rupa;otoka;povrsinaRupa;vanjskiC1;vanjskiRef;hausdorff;xor;mrezaC1Krivo;mrezaC1RupeKrivo;mrezaRefKrivo;rubC1Krivo;rubC1RupeKrivo;rubRefKrivo;pomakRupa;pomakPovrsina;rupeSlobodne;rupeKolizija");
        foreach (var x in r)
        {
            sb.AppendLine(FormattableString.Invariant(
                $"{x.A};{x.B};{x.VrhA};{x.VrhB};{x.C1Ms:0.###};{x.RefMs:0.###};{x.RefIzvor};{x.Rupa};{x.Otoka};{x.PovrsinaRupa:0.########};{x.VanjskiC1Vrhova};{x.VanjskiRefVrhova};{x.Hausdorff:0.########};{x.Xor:0.########};{x.Mreza.C1Krivo};{x.Mreza.C1RupeKrivo};{x.Mreza.RefKrivo};{x.Rub.Sum(v => v.C1Krivo)};{x.Rub.Sum(v => v.C1RupeKrivo)};{x.Rub.Sum(v => v.RefKrivo)};{x.PomakRupa};{x.PomakPovrsina:0.########};{x.RupeSlobodne};{x.RupeKolizija}"));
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
