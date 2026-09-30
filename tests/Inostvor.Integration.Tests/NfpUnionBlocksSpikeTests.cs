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
/// N5.5 SPIKE C — isti Clipperov Minkowski, ali UNIJA PO BLOKOVIMA umjesto jedne velike unije.
///
/// <para><b>Samo spike, nije kandidat za produkciju.</b> Produkcija se ne mijenja. Pitanje: je li dominantni
/// trošak self-para u načinu spajanja n·m preklapajućih četverokuta (jedna unija), a ne u samom NFP-u?</para>
///
/// <para>Četverokuti se grade IDENTIČNO kao u Clipper2 <c>Minkowski.Diff(pattern, path, closed)</c>
/// (pattern = pomični, path = nepomični — poredak iz <c>NestingCollisionService</c>). Varijante:</para>
/// <list type="bullet">
/// <item><b>ref</b> — <c>ClipperAdapter.MinkowskiDiff</c>, dakle produkcijski izračun (svi prstenovi);</item>
/// <item><b>C0</b> — vlastiti četverokuti + JEDNA unija; kontrola da su četverokuti isti kao Clipperovi
/// (samo na jeftinim parovima);</item>
/// <item><b>C1</b> — unija po retku (svi četverokuti jednog vrha nepomičnog), pa stablo parnih unija.</item>
/// </list>
///
/// <para>Validnost: na mreži translacija NFP (strogo unutar vanjskog prstena) uspoređuje se s neovisnom
/// istinom — površinom presjeka postavljenih obrisa.</para>
/// </summary>
public sealed class NfpUnionBlocksSpikeTests
{
    private const double Razmak = 5.0;
    private const double Scale = ClipperAdapter.Scale;

    /// <summary>C0 se računa samo ako ref traje manje od ovoga — na skupim parovima udvostručio bi mjerenje.</summary>
    private const double KontrolaDoMs = 5000.0;

    /// <summary>Gate kontrole: rešetka Clippera je 1 µm.</summary>
    private const double KontrolaMm = 0.002;

    private const int Mreza = 41;

    /// <summary>Presjek manji od ovoga je dodir, ne kolizija (mm²).</summary>
    private const double PovrsinaEps = 1e-6;

    /// <summary>Neslaganje unutar ove udaljenosti od ref ruba broji se kao rubni slučaj (mm).</summary>
    private const double RubMm = 0.01;

    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void UnijaPoBlokovima_NaspramJedneUnije()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "N5-5-SPIKE-C.md");
        var sb = new StringBuilder();
        void Flush() => File.WriteAllText(izvjestaj, sb.ToString());

        sb.AppendLine("# N5.5 — SPIKE C: unija po blokovima (samo spike, nije kandidat za produkciju)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} — `NfpUnionBlocksSpikeTests` (trait `Mjerenje`)."));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Produkcijski obrisi (`FromContours`, razmak {Razmak:0} mm, pod 0°). **ref** = `ClipperAdapter.MinkowskiDiff` (produkcija); **C0** = vlastiti četverokuti + jedna unija (kontrola, samo ako ref < {KontrolaDoMs / 1000.0:0} s); **C1** = unija po retku nepomičnog + stablo parnih unija. Validnost: mreža {Mreza}×{Mreza} translacija preko okvira ref NFP-a, istina = površina presjeka > {PovrsinaEps:0e0} mm²; neslaganje unutar {RubMm:0.00} mm od ref ruba = rubni slučaj. Jedno pokretanje."));
        sb.AppendLine();
        Flush();

        var geometrija = new NestingGeometryService(Resolver(), Pipeline());
        var opcije = new NestingGeometryOptions
        {
            SpacingBetweenPartsMm = Razmak,
            TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
        };

        NestingPolygon Obris(Guid id, IReadOnlyList<Contour> konture)
            => geometrija.FromContours(id, konture, 0.0, opcije).Polygon!;

        var prsten = Oblik("prsten100", "inostvor.shape.ring", ("outer", 100.0), ("inner", 60.0));
        var d0101 = UcitajDxf("DXF/DXFPAR0101.dxf");
        var d0102 = UcitajDxf("DXF/DXFPAR0102.dxf");
        var d0103 = UcitajDxf("DXF/DXFPAR0103.dxf");

        var slucajevi = new (string Naziv, NestingPolygon Stac, NestingPolygon Pom)[]
        {
            ("prsten100 × prsten100 (katalog, self)", Obris(prsten.Id, prsten.Konture), Obris(prsten.Id, prsten.Konture)),
            ("DXFPAR0101 × DXFPAR0102 (križni)", Obris(d0101.Id, d0101.Konture), Obris(d0102.Id, d0102.Konture)),
            ("DXFPAR0103 × DXFPAR0103 (self, patološki)", Obris(d0103.Id, d0103.Konture), Obris(d0103.Id, d0103.Konture)),
        };

        // Zagrijavanje JIT-a na malom paru.
        _ = ClipperAdapter.MinkowskiDiff(slucajevi[0].Pom.Outline, slucajevi[0].Stac.Outline);
        _ = UnijaPoBlokovima(Cetverokuti(ToPath(slucajevi[0].Pom.Outline), ToPath(slucajevi[0].Stac.Outline)), out _);

        var kontrolaPala = new List<string>();

        foreach (var (naziv, stac, pom) in slucajevi)
        {
            sb.AppendLine(FormattableString.Invariant($"## {naziv}"));
            sb.AppendLine();
            sb.AppendLine(FormattableString.Invariant(
                $"Vrhova: nepomični {stac.Outline.Count}, pomični {pom.Outline.Count} → {stac.Outline.Count * pom.Outline.Count} četverokuta."));
            sb.AppendLine();
            Flush();

            // ---- ref (produkcija) ----------------------------------------------------------------------------
            var sw = Stopwatch.StartNew();
            var refPrstenovi = ClipperAdapter.MinkowskiDiff(pom.Outline, stac.Outline);
            var refMs = sw.Elapsed.TotalMilliseconds;
            var refRez = Rezultat(refPrstenovi, refMs);

            sb.AppendLine("| varijanta | vrijeme [ms] | prstenova (vanjskih / rupa) | vrhova ukupno | vrhova vanjskog | okvir vanjskog [mm] | površina vanjskog [mm²] | Hausdorff prema ref [mm] | XOR površina prema ref [mm²] |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|---|");
            sb.AppendLine(Red("ref (produkcija)", refRez, null));
            Flush();

            // ---- C0 (kontrola) -------------------------------------------------------------------------------
            if (refMs < KontrolaDoMs)
            {
                sw.Restart();
                var c0 = Clipper.Union(Ravno(Cetverokuti(ToPath(pom.Outline), ToPath(stac.Outline))), FillRule.NonZero);
                var c0Rez = Rezultat(c0, sw.Elapsed.TotalMilliseconds);
                var h = MjernaGeometrija.Hausdorff(c0Rez.Vanjski, refRez.Vanjski);
                if (h > KontrolaMm || c0Rez.Prstenovi.Count != refRez.Prstenovi.Count)
                {
                    kontrolaPala.Add(naziv);
                }

                sb.AppendLine(Red("C0 (kontrola: jedna unija)", c0Rez, refRez));
            }
            else
            {
                sb.AppendLine("| C0 (kontrola: jedna unija) | — preskočeno (ref preskup) | | | | | | | |");
            }

            Flush();

            // ---- C1 (unija po blokovima) --------------------------------------------------------------------
            // Vrijeme C1 UKLJUČUJE gradnju četverokuta — ref ih također gradi.
            sw.Restart();
            var cetverokuti = Cetverokuti(ToPath(pom.Outline), ToPath(stac.Outline));
            var msCetverokuti = sw.Elapsed.TotalMilliseconds;
            var c1 = UnijaPoBlokovima(cetverokuti, out var faze);
            var c1Rez = Rezultat(c1, sw.Elapsed.TotalMilliseconds);
            faze = faze with { Cetverokuti = msCetverokuti };
            sb.AppendLine(Red("C1 (retci + stablo)", c1Rez, refRez));
            sb.AppendLine();
            sb.AppendLine(FormattableString.Invariant(
                $"C1 po fazama: četverokuti {faze.Cetverokuti:0} ms, unije redaka {faze.Retci:0} ms, stablo {faze.Stablo:0} ms. Omjer ref / C1: **{(c1Rez.Ms > 0 ? refMs / c1Rez.Ms : 0):0.0}×**."));
            sb.AppendLine();
            Flush();

            // ---- Validnost za placement ---------------------------------------------------------------------
            var v = Validnost(stac.Outline, pom.Outline, refRez.Vanjski, c1Rez.Vanjski);
            sb.AppendLine("Validnost na mreži translacija (istina = presjek postavljenih obrisa):");
            sb.AppendLine();
            sb.AppendLine("| | točaka | slaže se s istinom | neslaganja (od toga rubnih) |");
            sb.AppendLine("|---|---|---|---|");
            sb.AppendLine(FormattableString.Invariant($"| ref | {v.Ukupno} | {v.Ukupno - v.RefKrivo} | {v.RefKrivo} ({v.RefKrivoRub}) |"));
            sb.AppendLine(FormattableString.Invariant($"| C1 | {v.Ukupno} | {v.Ukupno - v.C1Krivo} | {v.C1Krivo} ({v.C1KrivoRub}) |"));
            sb.AppendLine(FormattableString.Invariant($"| C1 prema ref | {v.Ukupno} | {v.Ukupno - v.C1RazlicitOdRef} | {v.C1RazlicitOdRef} |"));
            sb.AppendLine();
            Flush();
        }

        sb.AppendLine("## Gate kontrole C0");
        sb.AppendLine();
        sb.AppendLine(kontrolaPala.Count == 0
            ? "**PROŠLO** — vlastiti četverokuti + jedna unija reproduciraju produkcijski rezultat na parovima gdje je izmjereno. C1 se smije interpretirati kao isti izračun s drugim redoslijedom unije."
            : FormattableString.Invariant($"**PALO** na: {string.Join(", ", kontrolaPala)}. Četverokuti se ne podudaraju s Clipperovim — C1 se NE interpretira."));
        sb.AppendLine();
        sb.AppendLine("> Spike. Iz ovoga se ne izvodi produkcijska odluka.");
        Flush();

        kontrolaPala.ShouldBeEmpty("gate kontrole C0");
    }

    // ---- Četverokuti i unije ---------------------------------------------------------------------------------

    /// <summary>
    /// Prijepis Clipper2 <c>Minkowski.MinkowskiInternal(pattern, path, isSum: false, isClosed: true)</c>.
    /// Vraća četverokute GRUPIRANE po vrhu nepomičnog (redak i), da ih C1 može spajati po retku.
    /// </summary>
    private static List<Paths64> Cetverokuti(Path64 pattern, Path64 path)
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

        var retci = new List<Paths64>(pathLen);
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

            retci.Add(redak);
            g = i;
        }

        return retci;
    }

    private sealed record Faze(double Cetverokuti, double Retci, double Stablo);

    private static Paths64 UnijaPoBlokovima(List<Paths64> retci, out Faze faze)
    {
        var sw = Stopwatch.StartNew();
        var dijelovi = retci.Select(r => Clipper.Union(r, FillRule.NonZero)).ToList();
        var msRetci = sw.Elapsed.TotalMilliseconds;

        sw.Restart();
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

        faze = new Faze(0.0, msRetci, sw.Elapsed.TotalMilliseconds);
        return dijelovi.Count == 0 ? [] : dijelovi[0];
    }

    /// <summary>Svi četverokuti u jednoj listi — ulaz za C0 (jedna unija, kao Clipper).</summary>
    private static Paths64 Ravno(List<Paths64> retci)
    {
        var rez = new Paths64();
        foreach (var r in retci)
        {
            rez.AddRange(r);
        }

        return rez;
    }

    // ---- Rezultat i usporedba --------------------------------------------------------------------------------

    private sealed record Rez(List<List<Point2>> Prstenovi, List<Point2> Vanjski, double Ms);

    private static Rez Rezultat(Paths64 paths, double ms) => Rezultat(FromPaths(paths), ms);

    private static Rez Rezultat(List<List<Point2>> prstenovi, double ms)
    {
        prstenovi.Count.ShouldBeGreaterThan(0);
        var vanjski = prstenovi.OrderByDescending(p => Math.Abs(MjernaGeometrija.Povrsina(p))).First();
        return new Rez(prstenovi, vanjski, ms);
    }

    private static string Red(string naziv, Rez r, Rez? referenca)
    {
        var vanjskih = r.Prstenovi.Count(p => MjernaGeometrija.Povrsina(p) > 0.0);
        var rupa = r.Prstenovi.Count - vanjskih;
        var b = Aabb.FromPoints(r.Vanjski);
        var povrsina = Math.Abs(MjernaGeometrija.Povrsina(r.Vanjski));

        var h = referenca is null ? "—" : FormattableString.Invariant($"{MjernaGeometrija.Hausdorff(r.Vanjski, referenca.Vanjski):0.######}");
        var xor = referenca is null ? "—" : FormattableString.Invariant($"{XorPovrsina(r.Vanjski, referenca.Vanjski):0.######}");

        return FormattableString.Invariant(
            $"| {naziv} | {r.Ms:0.#} | {r.Prstenovi.Count} ({vanjskih} / {rupa}) | {r.Prstenovi.Sum(p => p.Count)} | {r.Vanjski.Count} | {b.Width:0.###} × {b.Height:0.###} | {povrsina:0.###} | {h} | {xor} |");
    }

    private static double XorPovrsina(List<Point2> a, List<Point2> b)
    {
        var x = Clipper.Xor([ToPath(a)], [ToPath(b)], FillRule.NonZero);
        return x.Sum(p => Math.Abs(Clipper.Area(p))) / (Scale * Scale);
    }

    private sealed record Val(int Ukupno, int RefKrivo, int RefKrivoRub, int C1Krivo, int C1KrivoRub, int C1RazlicitOdRef);

    private static Val Validnost(IReadOnlyList<Point2> stac, IReadOnlyList<Point2> pom, List<Point2> refNfp, List<Point2> c1Nfp)
    {
        var b = Aabb.FromPoints(refNfp);
        var mx = b.Width * 0.05;
        var my = b.Height * 0.05;
        var refPath = ToPath(refNfp);
        var c1Path = ToPath(c1Nfp);
        var stacPath = ToPath(stac);

        int ukupno = 0, refKrivo = 0, refKrivoRub = 0, c1Krivo = 0, c1KrivoRub = 0, razlicit = 0;
        for (var ix = 0; ix < Mreza; ix++)
        {
            for (var iy = 0; iy < Mreza; iy++)
            {
                var t = new Point2(
                    b.MinX - mx + ((b.Width + (2 * mx)) * ix / (Mreza - 1)),
                    b.MinY - my + ((b.Height + (2 * my)) * iy / (Mreza - 1)));
                var tp = new Point64((long)Math.Round(t.X * Scale), (long)Math.Round(t.Y * Scale));

                var pomaknut = new Path64(pom.Count);
                foreach (var p in pom)
                {
                    pomaknut.Add(new Point64((long)Math.Round((p.X + t.X) * Scale), (long)Math.Round((p.Y + t.Y) * Scale)));
                }

                var presjek = Clipper.Intersect([stacPath], [pomaknut], FillRule.NonZero)
                    .Sum(p => Math.Abs(Clipper.Area(p))) / (Scale * Scale);
                var istina = presjek > PovrsinaEps;

                var refZabrani = Clipper.PointInPolygon(tp, refPath) == PointInPolygonResult.IsInside;
                var c1Zabrani = Clipper.PointInPolygon(tp, c1Path) == PointInPolygonResult.IsInside;
                var rub = MjernaGeometrija.DoPrstena(refNfp, t) < RubMm;

                ukupno++;
                if (refZabrani != istina)
                {
                    refKrivo++;
                    refKrivoRub += rub ? 1 : 0;
                }

                if (c1Zabrani != istina)
                {
                    c1Krivo++;
                    c1KrivoRub += rub ? 1 : 0;
                }

                razlicit += c1Zabrani != refZabrani ? 1 : 0;
            }
        }

        return new Val(ukupno, refKrivo, refKrivoRub, c1Krivo, c1KrivoRub, razlicit);
    }

    // ---- Pretvorbe -------------------------------------------------------------------------------------------

    private static Path64 ToPath(IReadOnlyList<Point2> ring)
    {
        var path = new Path64(ring.Count);
        foreach (var p in ring)
        {
            path.Add(new Point64((long)Math.Round(p.X * Scale), (long)Math.Round(p.Y * Scale)));
        }

        return path;
    }

    private static List<List<Point2>> FromPaths(Paths64 paths)
        => [.. paths.Select(path => path.Select(p => new Point2(p.X / Scale, p.Y / Scale)).ToList())];

    // ---- Ulazi -----------------------------------------------------------------------------------------------

    private sealed record Dio(Guid Id, IReadOnlyList<Contour> Konture);

    private static Dio Oblik(string naziv, string templateId, params (string Kljuc, double Vrijednost)[] parametri)
    {
        var part = new Part
        {
            Name = naziv,
            Source = PartSource.FromShape(templateId, parametri.ToDictionary(p => p.Kljuc, p => p.Vrijednost)),
        };

        return new Dio(part.Id, Pipeline().Process(Resolver().Resolve(part.Source, []), ContourBuildSettings.Default).Contours);
    }

    private static Dio UcitajDxf(string relativnaPutanja)
    {
        var source = ProjectDxfSource.Create(Path.GetFileName(relativnaPutanja), IntegrationChain.ByVendor(relativnaPutanja));
        var part = new Part { Name = Path.GetFileNameWithoutExtension(relativnaPutanja), Source = PartSource.FromDxf(source.Id) };
        return new Dio(part.Id, Pipeline().Process(Resolver().Resolve(part.Source, [source]), ContourBuildSettings.Default).Contours);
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
