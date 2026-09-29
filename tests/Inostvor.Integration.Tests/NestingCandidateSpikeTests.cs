using System.Diagnostics;
using System.Text;
using Inostvor.Cam.Nesting;
using Inostvor.Cam.Offset;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Geometry.Contours;
using Inostvor.Geometry.Rules;
using Inostvor.Geometry.Shapes;
using Inostvor.Geometry.Validation;
using Inostvor.Import.NetDxf;
using Inostvor.Kernel.Intersections;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// N5.4 spike — INNER FIT + GENERIRANJE KANDIDATA nad jednim parom.
///
/// <para>Cilj su tri broja kojih nemamo: koliko kandidata nastaje po paru, koliko ih preživi
/// provjeru, i koliko provjera traje. O njima ovisi je li pretraga izvediva NAKON što je predračun
/// gotov — a to je pitanje na koje asinkrona infrastruktura ne odgovara.</para>
///
/// <para><b>Zaključana semantika</b> (prije mjerenja, da pokus ne bude neupotrebljiv kasnije):</para>
/// <code>
/// stationary = A,  moving = B
/// NFP  = MinkowskiDiff(B, A)                     — zabranjene translacije B
/// IFP  = dopuštene translacije referentne točke B unutar korisne plohe
/// kandidat = vrh NFP-a  ∪  vrh IFP-a  ∪  presjeci granica
/// </code>
///
/// <para><b>ε nije dio NFP-a</b> nego granica PRIHVATLJIVOSTI kandidata. Ostaje parametar ovog
/// spikea: u <c>Tolerance</c> ne ide, jer ondje žive numeričke preciznosti (1e-6 mm), a ovo je
/// izmjerena greška NFP granice (~0.01 mm) — druga vrsta veličine.</para>
///
/// <para><b>`NfpRegion.Forbids` se NE koristi.</b> Oslanja se na <c>MathUtil.PointInPolygon</c>, koji
/// u vlastitoj dokumentaciji kaže da su točke na rubu NEDEFINIRANE — a kandidati su po definiciji na
/// rubu. Klasifikacija unutra / na granici / vani radi se ovdje eksplicitno, s ε.</para>
///
/// <para>Bez AabbTree, bez async, bez keša, bez diranja produkcijskog arrangera i
/// <c>SheetArrangeInput</c>.</para>
/// </summary>
public sealed class NestingCandidateSpikeTests
{
    /// <summary>Granica prihvatljivosti kandidata. Izmjereno ≈0.01 mm (N5.1.3), odabrano dvostruko.</summary>
    private const double Eps = 0.02;

    private const double SpacingMm = 5.0;
    private const double MarginMm = 10.0;
    private const double SheetW = 2000.0;
    private const double SheetH = 1000.0;

    /// <summary>Rešetka deduplikacije: 1e-4 mm. Znatno ispod ε, znatno iznad šuma doublea.</summary>
    private const double Grid = 1e-4;

    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void IzmjeriKandidate()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "N5-4-KANDIDATI.md");
        var sb = new StringBuilder();
        void Flush() => File.WriteAllText(izvjestaj, sb.ToString());

        sb.AppendLine("# N5.4 spike — Inner Fit i kandidatske pozicije");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Lim {SheetW:0} × {SheetH:0} mm, margina {MarginMm:0} mm po strani, razmak {SpacingMm:0} mm, ε = {Eps:0.00} mm."));
        sb.AppendLine();
        sb.AppendLine("`NFP` je vrijeme samog Minkowskog i odvojeno je namjerno — taj trošak već znamo");
        sb.AppendLine("iz N4 i nije predmet ovog mjerenja.");
        sb.AppendLine();
        sb.AppendLine("| par | NFP vrhovi | IFP vrhovi | presjeci | sirovi kandidati | jedinstveni | prihvatljivi | NFP [ms] | generiranje [ms] | validacija [ms] |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|");
        Flush();

        var usable = new Aabb(MarginMm, MarginMm, SheetW - MarginMm, SheetH - MarginMm);

        foreach (var (naziv, a, b) in Parovi())
        {
            // ---- NFP (vrijeme odvojeno) ---------------------------------------------------------
            var swNfp = Stopwatch.StartNew();
            var nfp = new NestingCollisionService().GetForbiddenTranslations(a, b);
            swNfp.Stop();

            var nfpRing = MjernaGeometrija.NaCcw([.. nfp.Outline]);

            // ---- IFP: EGZAKTAN pravokutnik, bez Clippera ----------------------------------------
            //
            // Poligon leži unutar osno poravnanog pravokutnika onda i samo onda ako njegov GABARIT
            // leži unutra — nekonveksnost ne igra. Erozija bi trebala tek za nepravokutni lim.
            var bb = b.Bounds;
            var ifp = new Aabb(
                usable.MinX - bb.MinX, usable.MinY - bb.MinY,
                usable.MaxX - bb.MaxX, usable.MaxY - bb.MaxY);

            var ifpPrazan = ifp.Width < 0.0 || ifp.Height < 0.0;
            var ifpRing = new List<Point2>();
            if (!ifpPrazan)
            {
                ifpRing.Add(new Point2(ifp.MinX, ifp.MinY));
                ifpRing.Add(new Point2(ifp.MaxX, ifp.MinY));
                ifpRing.Add(new Point2(ifp.MaxX, ifp.MaxY));
                ifpRing.Add(new Point2(ifp.MinX, ifp.MaxY));
            }

            // ---- Generiranje kandidata ----------------------------------------------------------
            var swGen = Stopwatch.StartNew();

            var sirovi = new List<Point2>(nfpRing.Count + ifpRing.Count + 64);
            sirovi.AddRange(nfpRing);
            sirovi.AddRange(ifpRing);

            var presjeka = 0;
            if (ifpRing.Count > 0)
            {
                foreach (var tocka in Presjeci(nfpRing, ifpRing))
                {
                    sirovi.Add(tocka);
                    presjeka++;
                }
            }

            var jedinstveni = Dedup(sirovi);
            swGen.Stop();

            // ---- Validacija s ε -----------------------------------------------------------------
            var swVal = Stopwatch.StartNew();
            var prihvatljivih = 0;
            foreach (var kandidat in jedinstveni)
            {
                if (Prihvatljiv(kandidat, nfpRing, ifp, ifpPrazan))
                {
                    prihvatljivih++;
                }
            }

            swVal.Stop();

            sb.AppendLine(FormattableString.Invariant(
                $"| {naziv} | {nfpRing.Count} | {ifpRing.Count} | {presjeka} | {sirovi.Count} | {jedinstveni.Count} | {prihvatljivih} | {swNfp.Elapsed.TotalMilliseconds:0.##} | {swGen.Elapsed.TotalMilliseconds:0.##} | {swVal.Elapsed.TotalMilliseconds:0.##} |"));
            Flush();

            jedinstveni.Count.ShouldBeGreaterThan(0, naziv);
        }

        sb.AppendLine();
        sb.AppendLine("## OGRANIČENJE SPIKEA");
        sb.AppendLine();
        sb.AppendLine("Stacionarni komad u ovom eksperimentu **nije bio postavljen u korisnu plohu lima** —");
        sb.AppendLine("ostao je na sirovim DXF koordinatama. Zbog toga broj presjeka NFP–IFP i broj");
        sb.AppendLine("prihvatljivih kandidata ovise o proizvoljnom položaju te **nisu valjani** kao mjera");
        sb.AppendLine("kandidacijske gustoće. Ta će se metrika mjeriti tek u višekomadnom spikeu s konkretnim");
        sb.AppendLine("rasporedom na limu.");
        sb.AppendLine();
        sb.AppendLine("**Nije pogođeno:** broj vrhova NFP-a, broj jedinstvenih kandidata i sva tri vremena.");
        sb.AppendLine();
        sb.AppendLine("Mjeren je i samo **jedan par**: presjeka NFP × NFP, koji su u stvarnoj pretrazi glavni");
        sb.AppendLine("izvor kandidata, ovdje nema.");
        sb.AppendLine();
        sb.AppendLine("## Rasipanje NFP vremena");
        sb.AppendLine();
        sb.AppendLine("Ista konfiguracija (`DP 0.05 + arc 0.10`, 323 točke) izmjerena je u `N4-REDUKCIJA.md`");
        sb.AppendLine("kao **28,35 s**, a ovdje kao **55,7 s** — dvostruko. Ovaj spike je zadnji u nizu od šest");
        sb.AppendLine("mjerenja, pa nasljeđuje GC i JIT stanje. Zaključak: trošak NFP-a ima **~2× rasipanje**");
        sb.AppendLine("između pokretanja; red veličine (desetci sekundi) stoji, točnija brojka nije upotrebljiva.");
        sb.AppendLine();
        sb.AppendLine("## Klasifikacija kandidata");
        sb.AppendLine();
        sb.AppendLine("`NfpRegion.Forbids` NIJE korišten: gradi se na `MathUtil.PointInPolygon`, koji za");
        sb.AppendLine("točke NA RUBU izrijekom kaže da je ponašanje nedefinirano — a kandidati su po");
        sb.AppendLine("definiciji na rubu. Umjesto toga:");
        sb.AppendLine();
        sb.AppendLine("- udaljenost do granice NFP-a **> ε** i točka unutar → **zabranjeno** (preklap);");
        sb.AppendLine("- udaljenost **≤ ε** → **dodir**, dopušteno (to je najbolji položaj koji postoji);");
        sb.AppendLine("- izvan NFP-a → dopušteno;");
        sb.AppendLine("- uz to mora biti unutar IFP-a, uz istu ε toleranciju na rubu.");

        Flush();
        File.Exists(izvjestaj).ShouldBeTrue();
    }

    // ---- Klasifikacija -------------------------------------------------------------------------------

    /// <summary>
    /// Eksplicitna klasifikacija umjesto <c>Forbids</c>: unutra dublje od ε je preklap, unutar ε je
    /// dodir, vani je slobodno. Uz uvjet da je translacija u Inner Fit području.
    /// </summary>
    private static bool Prihvatljiv(Point2 t, List<Point2> nfp, Aabb ifp, bool ifpPrazan)
    {
        if (ifpPrazan)
        {
            return false;
        }

        // Rub IFP-a je dopušten: komad tada dodiruje granicu korisne plohe.
        if (t.X < ifp.MinX - Eps || t.X > ifp.MaxX + Eps
            || t.Y < ifp.MinY - Eps || t.Y > ifp.MaxY + Eps)
        {
            return false;
        }

        var d = MjernaGeometrija.DoPrstena(nfp, t);
        if (d <= Eps)
        {
            return true;   // dodir — komadi su točno na razmaku
        }

        return !Unutra(nfp, t);
    }

    /// <summary>Even-odd, isključivo za točke koje su SIGURNO dalje od ε od granice.</summary>
    private static bool Unutra(List<Point2> prsten, Point2 p)
    {
        var inside = false;
        for (int i = 0, j = prsten.Count - 1; i < prsten.Count; j = i++)
        {
            var a = prsten[i];
            var b = prsten[j];
            if (a.Y > p.Y != b.Y > p.Y
                && p.X < ((b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y)) + a.X)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    // ---- Kandidati -----------------------------------------------------------------------------------

    /// <summary>Presjeci granica, kroz PRODUKCIJSKI <see cref="LineLineIntersection"/>.</summary>
    private static List<Point2> Presjeci(List<Point2> a, List<Point2> b)
    {
        var rezultat = new List<Point2>();

        for (var i = 0; i < a.Count; i++)
        {
            var a1 = a[i];
            var a2 = a[(i + 1) % a.Count];
            if (a1.DistanceTo(a2) <= 0.0)
            {
                continue;   // degeneriran brid — LineSeg bi imao nultu duljinu
            }

            var segA = new LineSeg(a1, a2);

            for (var j = 0; j < b.Count; j++)
            {
                var b1 = b[j];
                var b2 = b[(j + 1) % b.Count];
                if (b1.DistanceTo(b2) <= 0.0)
                {
                    continue;
                }

                if (LineLineIntersection.TryIntersect(segA, new LineSeg(b1, b2), out var point))
                {
                    rezultat.Add(point);
                }
            }
        }

        return rezultat;
    }

    /// <summary>
    /// Deterministička deduplikacija: kvantizacija na rešetku pa stabilan poredak (Y ↑, X ↑).
    ///
    /// <para>Poredak je dio ugovora, ne kozmetika: isti ulaz mora dati isti redoslijed kandidata,
    /// inače pretraga nije deterministička.</para>
    /// </summary>
    private static List<Point2> Dedup(List<Point2> tocke)
    {
        var vidjeno = new HashSet<(long X, long Y)>();
        var rezultat = new List<Point2>(tocke.Count);

        foreach (var p in tocke)
        {
            var kljuc = (Kvant(p.X), Kvant(p.Y));
            if (vidjeno.Add(kljuc))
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

    private static long Kvant(double value)
        => (long)Math.Round(value / Grid, MidpointRounding.AwayFromZero);

    // ---- Ulazni parovi -------------------------------------------------------------------------------

    private static List<(string Naziv, NestingPolygon A, NestingPolygon B)> Parovi()
    {
        // LUBANJA u PROIZVODNOJ kandidatnoj konfiguraciji: DP 0.05 + arc 0.10 → ~323 točke.
        // Puni obris (886) nije izvediv: NFP sam sa sobom nije završio ni nakon 122 s.
        var lubanja = Reducirani("LUBANJA_VW_200x190.dxf", dpEps: 0.05, arc: 0.10);

        // Normalan par: kroz N1 kakav jest, bez umjetnog reduciranja.
        var sub = Napuhan("sub_93x51.dxf");
        var fi55 = Napuhan("fi55.dxf");

        return
        [
            ("LUBANJA ÷ LUBANJA (DP 0.05 + arc 0.10)", lubanja, Kopija(lubanja)),
            ("sub_93x51 ÷ fi55", sub, fi55),
        ];
    }

    /// <summary>Sirovi obris (razmak 0) → DP → napuhivanje s eksplicitnom arc tolerancijom.</summary>
    private static NestingPolygon Reducirani(string fileName, double dpEps, double arc)
    {
        var sirovi = Obris(fileName, 0.0);
        var reducirani = MjernaGeometrija.DouglasPeucker(sirovi, dpEps);
        var napuhan = Najveci(ClipperAdapter.InflateClosed(reducirani, SpacingMm / 2.0, arc));
        return Zapakiraj(napuhan);
    }

    /// <summary>Obris kroz N1 s razmakom, dakle sa zadanom Clipperovom arc tolerancijom.</summary>
    private static NestingPolygon Napuhan(string fileName) => Zapakiraj(Obris(fileName, SpacingMm));

    /// <summary>Isti oblik, NOV ključ — inače bi keš vratio isti NFP za par sa samim sobom.</summary>
    private static NestingPolygon Kopija(NestingPolygon p) => Zapakiraj([.. p.Outline]);

    private static NestingPolygon Zapakiraj(List<Point2> obris)
    {
        var id = Guid.NewGuid();
        return new NestingPolygon
        {
            PartId = id,
            Outline = obris,
            Bounds = Aabb.FromPoints(obris),
            Key = new NestingGeometryKey(new NestingGeometryFingerprint(FormattableString.Invariant($"{id}")), 0.0, SpacingMm, 0.05),
        };
    }

    private static List<Point2> Najveci(List<List<Point2>> prstenovi)
    {
        prstenovi.Count.ShouldBeGreaterThan(0);

        var best = prstenovi[0];
        var bestArea = double.NegativeInfinity;
        foreach (var prsten in prstenovi)
        {
            var area = Math.Abs(MjernaGeometrija.Povrsina(prsten));
            if (area > bestArea)
            {
                bestArea = area;
                best = prsten;
            }
        }

        return best;
    }

    private static List<Point2> Obris(string fileName, double spacing)
    {
        var resolver = new PartGeometryResolver(
            new NetDxfImporter(),
            new ShapeTemplateCatalog(new IShapeTemplate[] { new RingTemplate(), new PlateWith4HolesTemplate() }));

        var pipeline = new GeometryPipeline(
            new ContourBuilder(),
            new ContourClassifier(),
            new ToolpathValidator(
            [
                new OpenContourRule(),
                new JoinedGapsRule(),
                new SelfIntersectionRule(),
                new DuplicateGeometryRule(),
            ]));

        var source = ProjectDxfSource.Create(fileName, IntegrationChain.ByVendor(fileName));
        var part = new Part { Name = fileName, Source = PartSource.FromDxf(source.Id) };

        var polygon = new NestingGeometryService(resolver, pipeline).Resolve(part, [source], new NestingGeometryOptions
        {
            SpacingBetweenPartsMm = spacing,
            TessellationToleranceMm = 0.05,
        });

        polygon.ShouldNotBeNull(fileName);
        return [.. polygon.Outline];
    }

    private static string ArtifactDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Inostvor.sln")))
        {
            dir = dir.Parent;
        }

        if (dir is null)
        {
            throw new InvalidOperationException("Korijen repozitorija nije pronađen.");
        }

        var path = Path.Combine(dir.FullName, "artifacts", "nfp-spike");
        Directory.CreateDirectory(path);
        return path;
    }
}
