using System.Diagnostics;
using System.Text;
using Inostvor.Cam.Nesting;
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
/// N5.4 spike — SKALIRANJE PRETRAGE: N postavljenih komada + jedan novi.
///
/// <para>Dva pitanja, i samo je drugo stvarno otvoreno:</para>
/// <list type="number">
///   <item><b>Raste li skup potrebnih NFP parova tijekom pretrage?</b> Iz ključa slijedi da ne —
///     translacija je namjerno izvan njega, pa NFP ovisi samo o dva oblika i njihovim orijentacijama.
///     Ovdje se to POTVRĐUJE mjerenjem: promašaji keša moraju se zasititi na (k·r)² dok N raste.</item>
///   <item><b>Koliko brzo raste kandidatni skup?</b> Vrhovi NFP-a rastu linearno u N, ali presjeci
///     NFP × NFP kvadratno. Koji član dominira pri stvarnim N — ne znamo.</item>
/// </list>
///
/// <para><b>Ključna konstrukcija:</b> NFP se traži za KANONSKE obrise (onako kako izlaze iz N1), pa se
/// rezultat translatira na mjesto postavljenog komada: <c>NFP(A na p, B) = NFP(A, B) + p</c>. Bez toga
/// bi svaki položaj tražio vlastiti izračun i mjerenje bi lažno pokazalo da skup raste — a pokazalo bi
/// samo grešku u konstrukciji pokusa.</para>
///
/// <para>Identitet geometrije je po DATOTECI, ne po komadu: svih N komada istog oblika dijeli isti
/// <c>PartId</c> u ključu, kao i u produkciji.</para>
///
/// <para>Bez LUBANJE (bila bi minute samo na predračunu), bez AabbTree, bez produkcijskog koda.</para>
/// </summary>
public sealed class NestingSearchScalingTests
{
    private const double Eps = 0.02;
    private const double SpacingMm = 5.0;
    private const double MarginMm = 10.0;
    private const double SheetW = 2000.0;
    private const double SheetH = 1000.0;
    private const double Grid = 1e-4;

    /// <summary>Korak mreže na koju se postavljaju stacionarni komadi. Veći od najvećeg gabarita.</summary>
    private const double Korak = 150.0;

    private static readonly double[] Rotacije = [0.0, 90.0];
    private static readonly int[] Brojevi = [1, 2, 4, 8, 16];

    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void IzmjeriSkaliranjePretrage()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "N5-4-PRETRAGA.md");
        var sb = new StringBuilder();
        void Flush() => File.WriteAllText(izvjestaj, sb.ToString());

        sb.AppendLine("# N5.4 spike — skaliranje pretrage (N postavljenih + jedan novi)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Lim {SheetW:0} × {SheetH:0} mm, margina {MarginMm:0} mm, razmak {SpacingMm:0} mm, ε = {Eps:0.00} mm."));
        sb.AppendLine("Geometrije: `sub_93x51` i `fi55`; rotacije `[0°, 90°]`. Dakle **k = 2**, **r = 2**.");
        sb.AppendLine();
        sb.AppendLine("NFP se računa za KANONSKE obrise pa translatira na položaj komada:");
        sb.AppendLine("`NFP(A na p, B) = NFP(A, B) + p`. Zato položaj nije u ključu.");
        sb.AppendLine();
        sb.AppendLine("| N | k | (k·r)² | promašaja (kum.) | novih ključeva | pogodaka (kum.) | kandidata | po komadu | dohvat [ms] | generiranje [ms] | validacija [ms] |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|");
        Flush();

        // JEDNA instanca kroz cijeli pokus — zasićenje se vidi samo ako keš preživi sve N.
        var collision = new NestingCollisionService();

        var sub = Geometrije("sub_93x51.dxf");
        var fi55 = Geometrije("fi55.dxf");
        var kanonske = new[] { sub, fi55 };

        var usable = new Aabb(MarginMm, MarginMm, SheetW - MarginMm, SheetH - MarginMm);
        var prethodniPromasaji = 0;

        foreach (var n in Brojevi)
        {
            // ---- Postavljeni komadi: stvarne pozicije u korisnoj plohi ------------------------------
            var postavljeni = new List<(NestingPolygon Kanonska, Point2 Pomak)>(n);
            for (var i = 0; i < n; i++)
            {
                var geometrija = kanonske[i % kanonske.Length][(i / kanonske.Length) % Rotacije.Length];
                var red = i / 4;
                var stupac = i % 4;
                var cilj = new Point2(usable.MinX + (stupac * Korak), usable.MinY + (red * Korak));
                var pomak = new Point2(cilj.X - geometrija.Bounds.MinX, cilj.Y - geometrija.Bounds.MinY);
                postavljeni.Add((geometrija, pomak));
            }

            // Novi komad: prva geometrija, obje dopuštene rotacije.
            var novi = kanonske[0];

            // ---- Dohvat NFP-ova ---------------------------------------------------------------------
            var swDohvat = Stopwatch.StartNew();
            var nfpovi = new List<List<Point2>>(n * Rotacije.Length);
            foreach (var (kanonska, pomak) in postavljeni)
            {
                foreach (var rotacija in Rotacije)
                {
                    var region = collision.GetForbiddenTranslations(kanonska, novi[IndeksRotacije(rotacija)]);

                    // TRANSLACIJA kanonskog NFP-a na stvarni položaj — jezgra ovog mjerenja.
                    nfpovi.Add(MjernaGeometrija.NaCcw(MjernaGeometrija.Pomak([.. region.Outline], pomak)));
                }
            }

            swDohvat.Stop();

            // ---- Generiranje kandidata --------------------------------------------------------------
            var swGen = Stopwatch.StartNew();

            var sirovi = new List<Point2>();
            foreach (var nfp in nfpovi)
            {
                sirovi.AddRange(nfp);
            }

            // IFP po rotaciji novog komada (gabarit se mijenja s rotacijom).
            var ifpovi = new List<Aabb>(Rotacije.Length);
            foreach (var rotacija in Rotacije)
            {
                var bb = novi[IndeksRotacije(rotacija)].Bounds;
                var ifp = new Aabb(
                    usable.MinX - bb.MinX, usable.MinY - bb.MinY,
                    usable.MaxX - bb.MaxX, usable.MaxY - bb.MaxY);
                ifpovi.Add(ifp);

                sirovi.Add(new Point2(ifp.MinX, ifp.MinY));
                sirovi.Add(new Point2(ifp.MaxX, ifp.MinY));
                sirovi.Add(new Point2(ifp.MaxX, ifp.MaxY));
                sirovi.Add(new Point2(ifp.MinX, ifp.MaxY));
            }

            // KVADRATNI član: presjeci NFP × NFP. Ovo je ono što se mjeri.
            for (var i = 0; i < nfpovi.Count; i++)
            {
                for (var j = i + 1; j < nfpovi.Count; j++)
                {
                    sirovi.AddRange(Presjeci(nfpovi[i], nfpovi[j]));
                }
            }

            var kandidati = Dedup(sirovi);
            swGen.Stop();

            // ---- Validacija --------------------------------------------------------------------------
            var swVal = Stopwatch.StartNew();
            var prihvatljivih = 0;
            foreach (var kandidat in kandidati)
            {
                if (Prihvatljiv(kandidat, nfpovi, ifpovi))
                {
                    prihvatljivih++;
                }
            }

            swVal.Stop();

            var novihKljuceva = collision.CacheMisses - prethodniPromasaji;
            prethodniPromasaji = collision.CacheMisses;

            var teoretski = kanonske.Length * Rotacije.Length;
            teoretski *= teoretski;

            sb.AppendLine(FormattableString.Invariant(
                $"| {n} | {kanonske.Length} | {teoretski} | {collision.CacheMisses} | {novihKljuceva} | {collision.CacheHits} | {kandidati.Count} | {(double)kandidati.Count / n:0.#} | {swDohvat.Elapsed.TotalMilliseconds:0.##} | {swGen.Elapsed.TotalMilliseconds:0.##} | {swVal.Elapsed.TotalMilliseconds:0.##} |"));
            Flush();

            prihvatljivih.ShouldBeGreaterThanOrEqualTo(0);
        }

        sb.AppendLine();
        sb.AppendLine("## Kako se čita");
        sb.AppendLine();
        sb.AppendLine("**Zasićenje:** ako `novih ključeva` padne na 0 dok N raste, skup potrebnih NFP parova");
        sb.AppendLine("je zatvoren i odrediv iz ulaza — predračun se može odraditi unaprijed, s napretkom i");
        sb.AppendLine("otkazivanjem. Ako i dalje raste, granica je postavljena krivo.");
        sb.AppendLine();
        sb.AppendLine("**Rast kandidata:** vrhovi NFP-a daju linearni član, presjeci NFP × NFP kvadratni.");
        sb.AppendLine("Koji dominira vidi se iz stupca `po komadu`: ako je konstantan, linearni; ako raste");
        sb.AppendLine("s N, kvadratni.");
        sb.AppendLine();
        sb.AppendLine("**Dohvat** je gotovo cijeli keš (osim prvih nekoliko), pa mjeri cijenu pogotka i");
        sb.AppendLine("translacije, ne izračuna.");

        Flush();
        File.Exists(izvjestaj).ShouldBeTrue();
    }

    // ---- Provjera ------------------------------------------------------------------------------------

    private static bool Prihvatljiv(Point2 t, List<List<Point2>> nfpovi, List<Aabb> ifpovi)
    {
        var uIfp = false;
        foreach (var ifp in ifpovi)
        {
            if (t.X >= ifp.MinX - Eps && t.X <= ifp.MaxX + Eps
                && t.Y >= ifp.MinY - Eps && t.Y <= ifp.MaxY + Eps)
            {
                uIfp = true;
                break;
            }
        }

        if (!uIfp)
        {
            return false;
        }

        foreach (var nfp in nfpovi)
        {
            // Rani izlaz: većina kandidata pada na prvom ili drugom NFP-u.
            if (MjernaGeometrija.DoPrstena(nfp, t) > Eps && Unutra(nfp, t))
            {
                return false;
            }
        }

        return true;
    }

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

    private static List<Point2> Presjeci(List<Point2> a, List<Point2> b)
    {
        var rezultat = new List<Point2>();

        for (var i = 0; i < a.Count; i++)
        {
            var a1 = a[i];
            var a2 = a[(i + 1) % a.Count];
            if (a1.DistanceTo(a2) <= 0.0)
            {
                continue;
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

    private static List<Point2> Dedup(List<Point2> tocke)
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

    private static long Kvant(double value)
        => (long)Math.Round(value / Grid, MidpointRounding.AwayFromZero);

    private static int IndeksRotacije(double rotacija) => rotacija == 0.0 ? 0 : 1;

    // ---- Geometrije ----------------------------------------------------------------------------------

    /// <summary>
    /// Jedna geometrija po rotaciji, s **stabilnim identitetom po DATOTECI**.
    ///
    /// <para>Svih N komada istog oblika dijeli isti <c>PartId</c> u ključu — kao i u produkciji, gdje
    /// ključ nosi <c>Part.Id</c>, ne <c>Placement.Id</c>. Da je identitet po komadu, keš bi promašio
    /// svaki put i mjerenje bi „oborilo" tvrdnju vlastitom greškom.</para>
    /// </summary>
    private static NestingPolygon[] Geometrije(string fileName)
    {
        var osnovni = Obris(fileName);
        var partId = Guid.NewGuid();   // stabilan po datoteci, ne po komadu

        var rezultat = new NestingPolygon[Rotacije.Length];
        for (var i = 0; i < Rotacije.Length; i++)
        {
            var obris = Zakreni(osnovni, Rotacije[i]);
            rezultat[i] = new NestingPolygon
            {
                PartId = partId,
                Outline = obris,
                Bounds = Aabb.FromPoints(obris),
                Key = new NestingGeometryKey(new NestingGeometryFingerprint(FormattableString.Invariant($"{partId}")), Rotacije[i], SpacingMm, 0.05),
            };
        }

        return rezultat;
    }

    private static List<Point2> Zakreni(List<Point2> obris, double stupnjeva)
    {
        if (stupnjeva == 0.0)
        {
            return [.. obris];
        }

        var rad = stupnjeva * Math.PI / 180.0;
        var cos = Math.Cos(rad);
        var sin = Math.Sin(rad);

        var rezultat = new List<Point2>(obris.Count);
        foreach (var p in obris)
        {
            rezultat.Add(new Point2((p.X * cos) - (p.Y * sin), (p.X * sin) + (p.Y * cos)));
        }

        return rezultat;
    }

    private static List<Point2> Obris(string fileName)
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
            SpacingBetweenPartsMm = SpacingMm,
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
