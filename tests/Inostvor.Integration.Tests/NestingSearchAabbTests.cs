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
/// N5.4 spike — AABB PREDFILTAR nad pretragom kandidata.
///
/// <para>Baseline je <see cref="NestingSearchScalingTests"/> i njegov artefakt
/// <c>N5-4-PRETRAGA.md</c>, koji se NE dira: on pokazuje zašto je filtar potreban (O(N²) trošak uz
/// linearan broj kandidata).</para>
///
/// <para><b>Jedina promjena</b> je predfiltar prije stvarne geometrije:</para>
/// <list type="bullet">
///   <item>generiranje: presjeci NFP × NFP tek ako se GABARITI preklapaju;</item>
///   <item>validacija: NFP provjera tek ako je kandidat u GABARITU tog NFP-a.</item>
/// </list>
///
/// <para><b>Filtar mora biti nadskup, nikad podskup.</b> Rezultat mora biti SEMANTIČKI ISTI — test to
/// tvrdi i pada ako se kandidatni skupovi ili broj prihvatljivih razlikuju.</para>
///
/// <para>Obje varijante mjere se U ISTOM POKRETANJU nad ISTIM NFP-ovima, jer je rasipanje između
/// pokretanja ~2×. Filtrirana ide PRVA: ako postoji pristranost zagrijavanja, ide u korist baselinea,
/// pa je izmjereno ubrzanje konzervativno.</para>
///
/// <para>Bez AabbTree — to je sljedeća razina i uvodi se samo ako ova ne bude dovoljna.</para>
/// </summary>
public sealed class NestingSearchAabbTests
{
    private const double Eps = 0.02;
    private const double SpacingMm = 5.0;
    private const double MarginMm = 10.0;
    private const double SheetW = 2000.0;
    private const double SheetH = 1000.0;
    private const double Grid = 1e-4;
    private const double Korak = 150.0;

    /// <summary>
    /// Margina gabaritnog testa. <c>LineLineIntersection</c> prihvaća dodir unutar
    /// <c>Tolerance.Geometric</c> (1e-6 mm); margina je tisuću puta veća, pa filtar ostaje nadskup.
    /// </summary>
    private const double FiltarMargina = 1e-3;

    private static readonly double[] Rotacije = [0.0, 90.0];
    private static readonly int[] Brojevi = [1, 2, 4, 8, 16];

    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void IzmjeriAabbPredfiltar()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "N5-4-PRETRAGA-AABB.md");
        var sb = new StringBuilder();
        void Flush() => File.WriteAllText(izvjestaj, sb.ToString());

        sb.AppendLine("# N5.4 spike — AABB predfiltar nad pretragom");
        sb.AppendLine();
        sb.AppendLine("Pokus identičan `N5-4-PRETRAGA.md` (baseline, nepromijenjen), uz JEDINU promjenu:");
        sb.AppendLine("gabaritni predfiltar prije stvarne geometrije. Obje varijante u ISTOM pokretanju,");
        sb.AppendLine("nad ISTIM NFP-ovima; filtrirana ide prva, pa je ubrzanje konzervativno.");
        sb.AppendLine();
        sb.AppendLine("| N | NFP-ova | NFP parova | parova kroz filtar | kandidata | provjera | provjera kroz filtar | gen. bez [ms] | gen. AABB [ms] | val. bez [ms] | val. AABB [ms] | ukupno AABB [ms] | isti skup |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|");
        Flush();

        var collision = new NestingCollisionService();
        var kanonske = new[] { Geometrije("sub_93x51.dxf"), Geometrije("fi55.dxf") };
        var usable = new Aabb(MarginMm, MarginMm, SheetW - MarginMm, SheetH - MarginMm);
        var novi = kanonske[0];

        // IFP po rotaciji novog komada — ne ovisi o N.
        var ifpovi = new List<Aabb>(Rotacije.Length);
        foreach (var rotacija in Rotacije)
        {
            var bb = novi[IndeksRotacije(rotacija)].Bounds;
            ifpovi.Add(new Aabb(
                usable.MinX - bb.MinX, usable.MinY - bb.MinY,
                usable.MaxX - bb.MaxX, usable.MaxY - bb.MaxY));
        }

        foreach (var n in Brojevi)
        {
            // ---- NFP-ovi: zajednički za obje varijante --------------------------------------------
            var nfpovi = new List<List<Point2>>(n * Rotacije.Length);
            var gabariti = new List<Aabb>(n * Rotacije.Length);

            for (var i = 0; i < n; i++)
            {
                var kanonska = kanonske[i % kanonske.Length][(i / kanonske.Length) % Rotacije.Length];
                var cilj = new Point2(usable.MinX + ((i % 4) * Korak), usable.MinY + ((i / 4) * Korak));
                var pomak = new Point2(cilj.X - kanonska.Bounds.MinX, cilj.Y - kanonska.Bounds.MinY);

                foreach (var rotacija in Rotacije)
                {
                    var region = collision.GetForbiddenTranslations(kanonska, novi[IndeksRotacije(rotacija)]);
                    var nfp = MjernaGeometrija.NaCcw(MjernaGeometrija.Pomak([.. region.Outline], pomak));
                    nfpovi.Add(nfp);
                    gabariti.Add(Aabb.FromPoints(nfp));
                }
            }

            // ---- S FILTROM (prvi) ------------------------------------------------------------------
            var swGenF = Stopwatch.StartNew();
            var (kandidatiF, parovaKroz) = Generiraj(nfpovi, gabariti, ifpovi, filtar: true);
            swGenF.Stop();

            var swValF = Stopwatch.StartNew();
            var (prihvatljiviF, provjera, provjeraKroz) = Validiraj(kandidatiF, nfpovi, gabariti, ifpovi, filtar: true);
            swValF.Stop();

            // ---- BEZ FILTRA (baseline u istom pokretanju) ------------------------------------------
            var swGen = Stopwatch.StartNew();
            var (kandidati, parova) = Generiraj(nfpovi, gabariti, ifpovi, filtar: false);
            swGen.Stop();

            var swVal = Stopwatch.StartNew();
            var (prihvatljivi, _, _) = Validiraj(kandidati, nfpovi, gabariti, ifpovi, filtar: false);
            swVal.Stop();

            // ---- SEMANTIČKA ISTOVJETNOST -----------------------------------------------------------
            // Skupovi su već deduplicirani i DETERMINISTIČKI poredani, pa se uspoređuju element po
            // element u kvantiziranom obliku.
            var istiSkup = kandidati.Count == kandidatiF.Count
                && kandidati.Select(Kljuc).SequenceEqual(kandidatiF.Select(Kljuc))
                && prihvatljivi == prihvatljiviF;

            sb.AppendLine(FormattableString.Invariant(
                $"| {n} | {nfpovi.Count} | {parova} | {parovaKroz} | {kandidati.Count} | {provjera} | {provjeraKroz} | {swGen.Elapsed.TotalMilliseconds:0.##} | {swGenF.Elapsed.TotalMilliseconds:0.##} | {swVal.Elapsed.TotalMilliseconds:0.##} | {swValF.Elapsed.TotalMilliseconds:0.##} | {swGenF.Elapsed.TotalMilliseconds + swValF.Elapsed.TotalMilliseconds:0.##} | {(istiSkup ? "da" : "**NE**")} |"));
            Flush();

            istiSkup.ShouldBeTrue(FormattableString.Invariant(
                $"N = {n}: filtar je promijenio kandidatni skup ili broj prihvatljivih — nije nadskup"));
        }

        sb.AppendLine();
        sb.AppendLine("## Kako se čita");
        sb.AppendLine();
        sb.AppendLine("- **parova kroz filtar** / **provjera kroz filtar** — koliko stvarnog geometrijskog rada");
        sb.AppendLine("  ostaje nakon predfiltra. Ako raste linearno s N, filtar pretvara O(N²) u O(N).");
        sb.AppendLine("- **isti skup** — kandidati i broj prihvatljivih identični s baselineom. Test pada ako nisu.");
        sb.AppendLine("- Baseline je izmjeren **ponovno u ovom pokretanju**; stari `N5-4-PRETRAGA.md` ostaje kao");
        sb.AppendLine("  zapis mjerenja koje je pokazalo potrebu za filtrom.");
        sb.AppendLine();
        sb.AppendLine("## Doseg ovih brojeva");
        sb.AppendLine();
        sb.AppendLine("Vremena su mjerenje **generiranja i validacije kandidata** za konkretan skup");
        sb.AppendLine("`sub_93x51` + `fi55`, rotacije `[0°, 90°]`, i konkretan raspored (mreža s korakom 150 mm).");
        sb.AppendLine("**Nisu opća tvrdnja o performansama N5.4.** Preostali trošak je ~18–19 ms po paru koji se");
        sb.AppendLine("preklapa i raste s O(v²) u broju vrhova, pa geometrija s više vrhova (npr. LUBANJA-klasa)");
        sb.AppendLine("daje drukčije brojke; gušći raspored daje više parova kroz filtar.");

        Flush();
        File.Exists(izvjestaj).ShouldBeTrue();
    }

    // ---- Generiranje ---------------------------------------------------------------------------------

    private static (List<Point2> Kandidati, int Parova) Generiraj(
        List<List<Point2>> nfpovi, List<Aabb> gabariti, List<Aabb> ifpovi, bool filtar)
    {
        var sirovi = new List<Point2>();
        foreach (var nfp in nfpovi)
        {
            sirovi.AddRange(nfp);
        }

        foreach (var ifp in ifpovi)
        {
            sirovi.Add(new Point2(ifp.MinX, ifp.MinY));
            sirovi.Add(new Point2(ifp.MaxX, ifp.MinY));
            sirovi.Add(new Point2(ifp.MaxX, ifp.MaxY));
            sirovi.Add(new Point2(ifp.MinX, ifp.MaxY));
        }

        var parova = 0;
        for (var i = 0; i < nfpovi.Count; i++)
        {
            for (var j = i + 1; j < nfpovi.Count; j++)
            {
                // Gabariti koji se ne preklapaju ne mogu dati presjek. Margina čuva nadskup.
                if (filtar && !gabariti[i].Intersects(gabariti[j], FiltarMargina))
                {
                    continue;
                }

                parova++;
                sirovi.AddRange(Presjeci(nfpovi[i], nfpovi[j]));
            }
        }

        return (Dedup(sirovi), parova);
    }

    // ---- Validacija ----------------------------------------------------------------------------------

    private static (int Prihvatljivih, int Provjera, int ProvjeraKroz) Validiraj(
        List<Point2> kandidati, List<List<Point2>> nfpovi, List<Aabb> gabariti, List<Aabb> ifpovi, bool filtar)
    {
        var prihvatljivih = 0;
        var provjera = 0;
        var provjeraKroz = 0;

        foreach (var t in kandidati)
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
                continue;
            }

            var odbijen = false;
            for (var k = 0; k < nfpovi.Count; k++)
            {
                provjera++;

                // `Unutra` implicira da je točka u gabaritu poligona. NFP čiji gabarit ne sadrži
                // kandidata ne može ga odbiti — preskok je egzaktan, ne aproksimacija.
                if (filtar && !gabariti[k].Contains(t, FiltarMargina))
                {
                    continue;
                }

                provjeraKroz++;
                if (MjernaGeometrija.DoPrstena(nfpovi[k], t) > Eps && Unutra(nfpovi[k], t))
                {
                    odbijen = true;
                    break;
                }
            }

            if (!odbijen)
            {
                prihvatljivih++;
            }
        }

        return (prihvatljivih, provjera, filtar ? provjeraKroz : provjera);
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

    // ---- Kandidati (namjerna kopija iz NestingSearchScalingTests — baseline se ne dira) -------------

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
            if (vidjeno.Add(Kljuc(p)))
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

    private static (long X, long Y) Kljuc(Point2 p) => (Kvant(p.X), Kvant(p.Y));

    private static long Kvant(double value)
        => (long)Math.Round(value / Grid, MidpointRounding.AwayFromZero);

    private static int IndeksRotacije(double rotacija) => rotacija == 0.0 ? 0 : 1;

    // ---- Geometrije ----------------------------------------------------------------------------------

    private static NestingPolygon[] Geometrije(string fileName)
    {
        var osnovni = Obris(fileName);
        var partId = Guid.NewGuid();   // stabilan po DATOTECI, ne po komadu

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
