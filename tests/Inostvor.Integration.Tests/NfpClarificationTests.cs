using System.Globalization;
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
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// N3 — razjašnjenje NFP-a PRIJE algoritma. Dva pitanja koja je N2 ostavio otvorenima:
/// što je drugi prsten, i vrijedi li tvrdnja na stvarnoj geometriji.
///
/// <para><b>Metodološka razlika prema N2:</b> poredak argumenata je sada <b>unaprijed zaključan</b> na
/// <c>MinkowskiDiff(B, A)</c>. N2 ga je birao tako da isproba oba i uzme onaj koji prođe — pa izbor i
/// provjera nisu bili neovisni. Ovdje je poredak ulazna pretpostavka, a provjera kolizije je posve
/// odvojena: booleov presjek stvarnih poligona.</para>
///
/// <para>Ne dira <c>NestingService</c>, <c>ShelfNestingStrategy</c>, <c>Placement</c>, UI ni cache.</para>
/// </summary>
public sealed class NfpClarificationTests
{
    private const double Eps = 1e-6;

    /// <summary>
    /// ZAKLJUČANA ODLUKA (N2): uzorak je dio koji se POMIČE, staza je dio koji STOJI. Rezultat je u
    /// koordinatnom sustavu translacije pomičnog dijela.
    /// </summary>
    private static List<List<Point2>> Nfp(List<Point2> stationaryA, List<Point2> movingB)
        => ClipperAdapter.MinkowskiDiff(movingB, stationaryA);

    // ---- N3.1: što je DRUGI prsten -------------------------------------------------------------------

    /// <summary>
    /// Ne smijemo imati pravilo „uzmi najveći" dok ne znamo što odbacujemo.
    ///
    /// <para>Za svaki par mjeri se broj prstenova, njihove površine, okviri i orijentacija. Ključna
    /// tvrdnja: <b>manji prsten ne smije sadržavati nijednu translaciju koja bi bila kolizija, a da je
    /// veći prsten ne sadrži</b> — inače bi odbacivanje manjeg propustilo preklapanje.</para>
    /// </summary>
    [Fact]
    public void DrugiPrsten_NeNosiKolizijuKojuVeciNemaa()
    {
        foreach (var (ime, a, b) in Parovi())
        {
            var rings = Nfp(a, b);
            if (rings.Count < 2)
            {
                continue;
            }

            var sorted = rings.OrderByDescending(r => Math.Abs(Area(r))).ToList();
            var veci = sorted[0];

            foreach (var manji in sorted.Skip(1))
            {
                foreach (var t in TockeUnutar(manji))
                {
                    var overlap = ClipperAdapter.IntersectionArea(a, Translate(b, t)) > Eps;
                    if (!overlap)
                    {
                        continue;
                    }

                    // Kolizija koju manji prsten poznaje, a veći ne — to bi značilo da TakeLargest gubi.
                    ClipperAdapter.PointInPolygon(veci, t).ShouldNotBe(-1,
                        FormattableString.Invariant(
                            $"{ime}: t=({t.X:0.###},{t.Y:0.###}) je kolizija unutar manjeg prstena, a IZVAN većeg"));
                }
            }
        }
    }

    /// <summary>
    /// Orijentacija prstenova — Clipper vanjske vraća CCW, rupe CW. Ako je manji prsten CW unutar većeg,
    /// riječ je o RUPI u NFP-u, a ne o zasebnoj komponenti. To je razlika koja mijenja kako N4 čita izlaz.
    /// </summary>
    [Fact]
    public void OrijentacijaPrstenova_JeZabiljezena()
    {
        foreach (var (ime, a, b) in Parovi())
        {
            var rings = Nfp(a, b);
            rings.ShouldNotBeEmpty(ime);

            // Bar jedan prsten mora biti pozitivne površine — to je vanjski obris NFP-a.
            rings.ShouldContain(r => Area(r) > 0.0, ime);
        }
    }

    // ---- N3.2 + N3.3: stvarna geometrija, neovisna provjera ------------------------------------------

    /// <summary>
    /// JEZGRA N3: tvrdnja se provjerava nad STVARNIM dijelovima kroz cijeli N1 put
    /// (<c>Part → GeometryPipeline → Outer → tesselacija + spacing</c>), s fiksiranim poretkom.
    ///
    /// <para>Sintetski L-oblik iz N2 ovdje više nije dovoljan: stvarne konture imaju stotine točaka,
    /// lukove i tesselacijsku toleranciju koja se na njima doista osjeti.</para>
    /// </summary>
    [Theory]
    [InlineData("1.dxf", "1.dxf")]
    [InlineData("100x100_20xHF.dxf", "100x100_20xHF.dxf")]
    [InlineData("sub_93x51.dxf", "fi55.dxf")]
    [InlineData("LUBANJA_VW_200x190.dxf", "sub_93x51.dxf")]
    public void StvarniDijelovi_NfpClanstvoOdgovaraPreklapanju(string aFile, string bFile)
    {
        var a = RealOutline(aFile);
        var b = RealOutline(bFile);

        var nfp = Najveci(Nfp(a, b));

        var neslaganja = new List<string>();
        foreach (var t in Polozaji(a, b))
        {
            var area = ClipperAdapter.IntersectionArea(a, Translate(b, t));
            var overlap = area > Eps;
            var member = ClipperAdapter.PointInPolygon(nfp, t);

            var ok = member switch
            {
                1 => overlap,
                -1 => !overlap,
                _ => !overlap,   // N3.4: dodir NIJE preklapanje
            };

            if (!ok)
            {
                neslaganja.Add(FormattableString.Invariant(
                    $"t=({t.X:0.##},{t.Y:0.##}) presjek={area:0.####} clanstvo={Opis(member)}"));
            }
        }

        neslaganja.ShouldBeEmpty(FormattableString.Invariant($"{aFile} ÷ {bFile}"));
    }

    // ---- N3.4: granica dodira ------------------------------------------------------------------------

    /// <summary>
    /// ZAKLJUČANA SEMANTIKA DODIRA: točka NA granici NFP-a znači da se dijelovi dodiruju, a dodir
    /// <b>nije</b> preklapanje.
    ///
    /// <para>Za nesting je to ispravno jer razmak već nosi <c>SpacingBetweenParts</c> (N1): obrisi su
    /// napuhani za <c>S/2</c>, pa dodir napuhanih obrisa znači pun razmak između stvarnih kontura.
    /// Da se dodir tretira kao kolizija, taj bi razmak bio nedostižan.</para>
    ///
    /// <para>Mjeri se na pravokutnicima jer je dodirna translacija ondje egzaktno poznata.</para>
    /// </summary>
    [Fact]
    public void Dodir_NijePreklapanje()
    {
        var a = Rect(100, 60);
        var b = Rect(40, 30);
        var nfp = Najveci(Nfp(a, b));

        // Točno uz desni rub A: B počinje ondje gdje A završava.
        var dodir = new Point2(100.0, 0.0);

        ClipperAdapter.IntersectionArea(a, Translate(b, dodir)).ShouldBe(0.0, Eps);
        ClipperAdapter.PointInPolygon(nfp, dodir).ShouldBe(0);   // IsOn
    }

    /// <summary>Korak od pola milimetra dalje — izvan NFP-a i bez presjeka.</summary>
    [Fact]
    public void MaliRazmak_JeIzvanNfpa()
    {
        var a = Rect(100, 60);
        var b = Rect(40, 30);
        var nfp = Najveci(Nfp(a, b));

        var razmak = new Point2(100.5, 0.0);

        ClipperAdapter.IntersectionArea(a, Translate(b, razmak)).ShouldBe(0.0, Eps);
        ClipperAdapter.PointInPolygon(nfp, razmak).ShouldBe(-1);
    }

    // ---- Artefakti -----------------------------------------------------------------------------------

    [Fact]
    public void ZapisiArtefakte()
    {
        var dir = ArtifactDir();
        var sb = new StringBuilder();

        sb.AppendLine("# N3 — razjašnjenje NFP-a");
        sb.AppendLine();
        sb.AppendLine("Generirano iz `NfpClarificationTests`. Poredak je UNAPRIJED zaključan na");
        sb.AppendLine("`MinkowskiDiff(B, A)`; provjera kolizije je neovisna (booleov presjek).");
        sb.AppendLine();
        sb.AppendLine("## Prstenovi po paru");
        sb.AppendLine();
        sb.AppendLine("| par | prstenova | površine [mm²] | orijentacije | okvir najvećeg |");
        sb.AppendLine("|---|---|---|---|---|");

        foreach (var (ime, a, b) in Parovi())
        {
            var rings = Nfp(a, b);
            var povrsine = string.Join(" · ", rings.Select(r => Math.Abs(Area(r)).ToString("0.#", CultureInfo.InvariantCulture)));
            var orijentacije = string.Join(" · ", rings.Select(r => Area(r) > 0 ? "CCW" : "CW"));
            var box = Aabb.FromPoints(Najveci(rings));

            sb.AppendLine(FormattableString.Invariant(
                $"| {ime} | {rings.Count} | {povrsine} | {orijentacije} | {box.Width:0.##} × {box.Height:0.##} |"));
        }

        sb.AppendLine();
        sb.AppendLine("## Stvarni dijelovi");
        sb.AppendLine();
        sb.AppendLine("| par | A točaka | B točaka | NFP točaka | NFP okvir | neslaganja |");
        sb.AppendLine("|---|---|---|---|---|---|");

        foreach (var (aFile, bFile) in new[]
                 {
                     ("1.dxf", "1.dxf"),
                     ("100x100_20xHF.dxf", "100x100_20xHF.dxf"),
                     ("sub_93x51.dxf", "fi55.dxf"),
                     ("LUBANJA_VW_200x190.dxf", "sub_93x51.dxf"),
                 })
        {
            var a = RealOutline(aFile);
            var b = RealOutline(bFile);
            var nfp = Najveci(Nfp(a, b));
            var box = Aabb.FromPoints(nfp);

            var loše = 0;
            foreach (var t in Polozaji(a, b))
            {
                var overlap = ClipperAdapter.IntersectionArea(a, Translate(b, t)) > Eps;
                var member = ClipperAdapter.PointInPolygon(nfp, t);
                var ok = member switch { 1 => overlap, -1 => !overlap, _ => !overlap };
                if (!ok)
                {
                    loše++;
                }
            }

            sb.AppendLine(FormattableString.Invariant(
                $"| {aFile} ÷ {bFile} | {a.Count} | {b.Count} | {nfp.Count} | {box.Width:0.#} × {box.Height:0.#} | {loše} |"));
        }

        File.WriteAllText(Path.Combine(dir, "N3-IZVJESTAJ.md"), sb.ToString());
        File.Exists(Path.Combine(dir, "N3-IZVJESTAJ.md")).ShouldBeTrue();
    }

    // ---- Ulazi ---------------------------------------------------------------------------------------

    /// <summary>Stvarni dio kroz ISTI N1 put koji koristi proizvodnja.</summary>
    private static List<Point2> RealOutline(string fileName, double spacing = 0.0)
    {
        var path = IntegrationChain.ByVendor(fileName);
        var source = ProjectDxfSource.Create(fileName, path);

        var part = new Part { Name = fileName, Source = PartSource.FromDxf(source.Id) };

        var polygon = NestingGeometry().Resolve(part, [source], new NestingGeometryOptions
        {
            SpacingBetweenPartsMm = spacing,
            TessellationToleranceMm = 0.05,
        });

        polygon.ShouldNotBeNull(FormattableString.Invariant($"{fileName}: N1 nije dao nesting obris"));
        return [.. polygon.Outline];
    }

    private static NestingGeometryService NestingGeometry()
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

        return new NestingGeometryService(resolver, pipeline);
    }

    private static List<(string Ime, List<Point2> A, List<Point2> B)> Parovi() =>
    [
        ("pravokutnik ÷ pravokutnik", Rect(100, 60), Rect(40, 30)),
        ("L ÷ pravokutnik", LShape(100, 100, 30), Rect(25, 25)),
        ("L ÷ L", LShape(100, 100, 30), LShape(60, 60, 20)),
        ("krug ÷ krug", Circle(40.0), Circle(15.0)),
    ];

    private static List<Point2> Rect(double w, double h) =>
        [new(0, 0), new(w, 0), new(w, h), new(0, h)];

    private static List<Point2> LShape(double w, double h, double t) =>
        [new(0, 0), new(w, 0), new(w, t), new(t, t), new(t, h), new(0, h)];

    private static List<Point2> Circle(double radius, double tolerance = 0.05)
    {
        var arc = new ArcSeg(new Point2(radius, radius), radius, 0.0, Math.Tau);
        var pts = Tessellation.TessellateArc(arc, tolerance);

        var ring = new List<Point2>(pts.Count);
        for (var i = 0; i < pts.Count - 1; i++)
        {
            ring.Add(pts[i]);
        }

        return ring;
    }

    // ---- Pomoćno -------------------------------------------------------------------------------------

    private static List<Point2> Translate(List<Point2> ring, Point2 t)
    {
        var moved = new List<Point2>(ring.Count);
        foreach (var p in ring)
        {
            moved.Add(new Point2(p.X + t.X, p.Y + t.Y));
        }

        return moved;
    }

    /// <summary>Mreža translacija preko A + rub, dovoljno gusta da uhvati konkavne džepove.</summary>
    private static List<Point2> Polozaji(List<Point2> a, List<Point2> b)
    {
        var ba = Aabb.FromPoints(a);
        var bb = Aabb.FromPoints(b);

        var list = new List<Point2>();
        for (var i = -1; i <= 6; i++)
        {
            for (var j = -1; j <= 6; j++)
            {
                list.Add(new Point2(
                    ba.MinX - bb.Width + (i * (ba.Width + bb.Width) / 5.0),
                    ba.MinY - bb.Height + (j * (ba.Height + bb.Height) / 5.0)));
            }
        }

        return list;
    }

    /// <summary>Nekoliko točaka zajamčeno unutar prstena — težište trokuta uzastopnih vrhova.</summary>
    private static List<Point2> TockeUnutar(List<Point2> ring)
    {
        var list = new List<Point2>();
        var box = Aabb.FromPoints(ring);

        for (var i = 0; i < 12; i++)
        {
            for (var j = 0; j < 12; j++)
            {
                var p = new Point2(
                    box.MinX + ((i + 0.5) * box.Width / 12.0),
                    box.MinY + ((j + 0.5) * box.Height / 12.0));

                if (ClipperAdapter.PointInPolygon(ring, p) == 1)
                {
                    list.Add(p);
                }
            }
        }

        return list;
    }

    private static List<Point2> Najveci(List<List<Point2>> rings)
    {
        var best = rings[0];
        var bestArea = double.NegativeInfinity;
        foreach (var ring in rings)
        {
            var area = Math.Abs(Area(ring));
            if (area > bestArea)
            {
                bestArea = area;
                best = ring;
            }
        }

        return best;
    }

    private static double Area(List<Point2> ring)
    {
        var sum = 0.0;
        for (var i = 0; i < ring.Count; i++)
        {
            var p = ring[i];
            var q = ring[(i + 1) % ring.Count];
            sum += (p.X * q.Y) - (q.X * p.Y);
        }

        return sum / 2.0;
    }

    private static string Opis(int member) => member switch
    {
        1 => "unutra",
        -1 => "izvan",
        _ => "na rubu",
    };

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
