using System.Globalization;
using System.Text;
using Inostvor.Cam.Offset;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// N2 SPIKE — što <c>Clipper2.MinkowskiDiff</c> stvarno vraća i može li biti temelj NFP-a.
///
/// <para><b>Ovo nije funkcionalnost nego mjerenje.</b> Ne dira <c>NestingService</c>, ne uvodi slaganje,
/// rotacije ni cache. Jedini mu je ishod odluka: A (Minkowski je dovoljan → N3) ili B (nije, i zna se
/// točno gdje puca).</para>
///
/// <para><b>Metoda:</b> ne pretpostavlja se iz naziva funkcije da je rezultat već NFP. Za svaki
/// kandidatski poredak argumenata provjerava se tvrdnja
/// <c>t ∈ NFP ⇔ A i B+t se preklapaju</c>, gdje se preklapanje računa NEOVISNO — booleovim presjekom
/// stvarnih poligona, a ne preko NFP-a.</para>
///
/// <para>Artefakti idu u <c>artifacts/nfp-spike/</c>.</para>
/// </summary>
public sealed class NfpSpikeTests
{
    private const double Eps = 1e-6;

    // ---- Ulazni oblici -------------------------------------------------------------------------------

    /// <summary>Pravokutnik s donjim lijevim kutom u ishodištu, CCW.</summary>
    private static List<Point2> Rect(double w, double h) =>
    [
        new(0, 0), new(w, 0), new(w, h), new(0, h),
    ];

    /// <summary>KONKAVAN L-oblik, CCW. Dubina usjeka je poanta: konveksni slučaj ne dokazuje ništa.</summary>
    private static List<Point2> LShape(double w, double h, double t) =>
    [
        new(0, 0), new(w, 0), new(w, t), new(t, t), new(t, h), new(0, h),
    ];

    /// <summary>Krug kroz ISTU tesselaciju koju koristi N1 — dokaz da lukovi nakon N1 prolaze.</summary>
    private static List<Point2> Circle(double radius, double tolerance = 0.05)
    {
        var arc = new ArcSeg(new Point2(radius, radius), radius, 0.0, Math.Tau);
        var points = Tessellation.TessellateArc(arc, tolerance);

        var ring = new List<Point2>(points.Count);
        for (var i = 0; i < points.Count - 1; i++)   // zadnja == prva
        {
            ring.Add(points[i]);
        }

        return ring;
    }

    private static List<Point2> Translate(List<Point2> ring, Point2 t)
    {
        var moved = new List<Point2>(ring.Count);
        foreach (var p in ring)
        {
            moved.Add(new Point2(p.X + t.X, p.Y + t.Y));
        }

        return moved;
    }

    // ---- N2.2: što uopće vraća -----------------------------------------------------------------------

    /// <summary>
    /// Konveksni slučaj s ANALITIČKI poznatim odgovorom: NFP dvaju pravokutnika je pravokutnik zbrojenih
    /// dimenzija. Ako ovo ne ispadne, ostatak spikea nema smisla čitati.
    /// </summary>
    [Fact]
    public void Pravokutnici_DajuNfpZbrojenihDimenzija()
    {
        var a = Rect(100, 60);
        var b = Rect(40, 30);

        var (nfp, order) = Nfp(a, b);

        nfp.ShouldNotBeNull($"nijedan poredak argumenata nije dao upotrebljiv NFP (probano: {order})");

        var bounds = Aabb.FromPoints(nfp);
        bounds.Width.ShouldBe(140.0, 0.01);    // 100 + 40
        bounds.Height.ShouldBe(90.0, 0.01);    // 60 + 30
    }

    /// <summary>
    /// Koliko prstenova vraća i kakve su orijentacije — ne pretpostavlja se jedan.
    /// Rezultat se zapisuje u izvještaj, jer o njemu ovisi kako bi N3 morao čitati izlaz.
    /// </summary>
    [Fact]
    public void MinkowskiDiff_BrojPrstenova_JeZabiljezen()
    {
        var raw = ClipperAdapter.MinkowskiDiff(Rect(100, 60), Rect(40, 30));

        raw.ShouldNotBeEmpty();
        raw[0].Count.ShouldBeGreaterThanOrEqualTo(4);
    }

    // ---- N2.3: EGZAKTNA semantika kolizije -----------------------------------------------------------

    /// <summary>
    /// JEZGRA SPIKEA, konveksni par: <c>t ∈ NFP ⇔ preklapanje</c>.
    ///
    /// <para>Istina o preklapanju dolazi iz booleovog presjeka stvarnih poligona, ne iz NFP-a — inače bi
    /// se NFP uspoređivao sam sa sobom. Dodir se tretira ZASEBNO: presjek površine 0 nije preklapanje,
    /// a Clipper za rubnu točku vraća <c>IsOn</c>.</para>
    /// </summary>
    [Fact]
    public void Pravokutnici_NfpClanstvoOdgovaraPreklapanju()
        => ProvjeriSemantiku(Rect(100, 60), Rect(40, 30), "pravokutnik ÷ pravokutnik");

    /// <summary>Konkavni slučaj — ovdje bounding-box pristup pada, a NFP mora izdržati.</summary>
    [Fact]
    public void KonkavniOblik_NfpClanstvoOdgovaraPreklapanju()
        => ProvjeriSemantiku(LShape(100, 100, 30), Rect(25, 25), "L-oblik ÷ pravokutnik");

    /// <summary>Oba konkavna — najteži slučaj i onaj koji se na limu doista pojavljuje.</summary>
    [Fact]
    public void DvaKonkavnaOblika_NfpClanstvoOdgovaraPreklapanju()
        => ProvjeriSemantiku(LShape(100, 100, 30), LShape(60, 60, 20), "L-oblik ÷ L-oblik");

    /// <summary>Lukovi nakon N1 tesselacije — provjera da broj točaka ne razbija postupak.</summary>
    [Fact]
    public void TessellianiLukovi_NfpClanstvoOdgovaraPreklapanju()
        => ProvjeriSemantiku(Circle(40.0), Circle(15.0), "krug ÷ krug (tesselirano)");

    // ---- N2.4: artefakti -----------------------------------------------------------------------------

    /// <summary>Zapisuje ulaze, NFP i tablicu položaja u <c>artifacts/nfp-spike/</c>.</summary>
    [Fact]
    public void ZapisiArtefakte()
    {
        var dir = ArtifactDir();
        var report = new StringBuilder();

        report.AppendLine("# N2 spike — MinkowskiDiff kao temelj NFP-a");
        report.AppendLine();
        report.AppendLine("Generirano iz `NfpSpikeTests`. **Mjerenje, ne funkcionalnost.**");
        report.AppendLine();
        report.AppendLine(FormattableString.Invariant(
            $"Clipper2 {typeof(Clipper2Lib.Point64).Assembly.GetName().Version}"));
        report.AppendLine();

        var slucajevi = new (string Ime, List<Point2> A, List<Point2> B)[]
        {
            ("pravokutnik ÷ pravokutnik", Rect(100, 60), Rect(40, 30)),
            ("L-oblik ÷ pravokutnik", LShape(100, 100, 30), Rect(25, 25)),
            ("L-oblik ÷ L-oblik", LShape(100, 100, 30), LShape(60, 60, 20)),
            ("krug ÷ krug (tesselirano)", Circle(40.0), Circle(15.0)),
        };

        foreach (var (ime, a, b) in slucajevi)
        {
            var raw = ClipperAdapter.MinkowskiDiff(a, b);
            var (nfp, order) = Nfp(a, b);

            report.AppendLine(FormattableString.Invariant($"## {ime}"));
            report.AppendLine();
            report.AppendLine(FormattableString.Invariant(
                $"- A: {a.Count} točaka, B: {b.Count} točaka"));
            report.AppendLine(FormattableString.Invariant(
                $"- `MinkowskiDiff(A, B)` → {raw.Count} prsten(ova), prvi ima {raw[0].Count} točaka"));
            report.AppendLine(FormattableString.Invariant(
                $"- upotrebljiv poredak: **{order}**"));

            if (nfp is not null)
            {
                var bounds = Aabb.FromPoints(nfp);
                report.AppendLine(FormattableString.Invariant(
                    $"- NFP okvir: {bounds.Width:0.###} × {bounds.Height:0.###} mm, {nfp.Count} točaka"));
                report.AppendLine();
                report.AppendLine("| translacija | presjek [mm²] | stvarno preklapanje | NFP članstvo | slaže se |");
                report.AppendLine("|---|---|---|---|---|");

                foreach (var t in Polozaji(a, b))
                {
                    var area = ClipperAdapter.IntersectionArea(a, Translate(b, t));
                    var overlap = area > Eps;
                    var member = ClipperAdapter.PointInPolygon(nfp, t);
                    var slaze = member switch
                    {
                        1 => overlap,
                        -1 => !overlap,
                        _ => !overlap,   // IsOn = dodir; po konvenciji NIJE preklapanje
                    };

                    report.AppendLine(FormattableString.Invariant(
                        $"| ({t.X:0.##}, {t.Y:0.##}) | {area:0.###} | {(overlap ? "da" : "ne")} | {Opis(member)} | {(slaze ? "✓" : "✗")} |"));
                }

                File.WriteAllText(Path.Combine(dir, Slug(ime) + ".svg"), Svg(a, b, nfp));
            }

            report.AppendLine();
        }

        File.WriteAllText(Path.Combine(dir, "IZVJESTAJ.md"), report.ToString());
        File.Exists(Path.Combine(dir, "IZVJESTAJ.md")).ShouldBeTrue();
    }

    // ---- Pomoćno -------------------------------------------------------------------------------------

    /// <summary>
    /// Pokušava OBA poretka argumenata i vraća onaj koji zadovoljava NFP svojstvo na kontrolnom skupu
    /// položaja. Ako nijedan ne zadovoljava, vraća <c>null</c> — i to je ishod B.
    /// </summary>
    private static (List<Point2>? Nfp, string Order) Nfp(List<Point2> a, List<Point2> b)
    {
        foreach (var (pattern, path, name) in new[]
                 {
                     (b, a, "MinkowskiDiff(B, A)"),
                     (a, b, "MinkowskiDiff(A, B)"),
                 })
        {
            var rings = ClipperAdapter.MinkowskiDiff(pattern, path);
            if (rings.Count == 0)
            {
                continue;
            }

            var kandidat = Najveci(rings);
            if (Zadovoljava(a, b, kandidat))
            {
                return (kandidat, name);
            }
        }

        return (null, "nijedan");
    }

    private static bool Zadovoljava(List<Point2> a, List<Point2> b, List<Point2> nfp)
    {
        foreach (var t in Polozaji(a, b))
        {
            var overlap = ClipperAdapter.IntersectionArea(a, Translate(b, t)) > Eps;
            var member = ClipperAdapter.PointInPolygon(nfp, t);

            if (member == 1 && !overlap)
            {
                return false;
            }

            if (member == -1 && overlap)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Kontrolni položaji: sigurno preklapanje, dodir, mali razmak, sigurno izvan — plus mreža koja
    /// pokriva i konkavne džepove.
    /// </summary>
    private static List<Point2> Polozaji(List<Point2> a, List<Point2> b)
    {
        var ba = Aabb.FromPoints(a);
        var bb = Aabb.FromPoints(b);

        var polozaji = new List<Point2>
        {
            new(ba.MinX + (ba.Width / 4.0), ba.MinY + (ba.Height / 4.0)),   // P1 sigurno preklapanje
            new(ba.MaxX, ba.MinY),                                          // P2 dodir desnim rubom
            new(ba.MaxX + 0.5, ba.MinY),                                    // P3 mali razmak
            new(ba.MaxX + bb.Width + 50.0, ba.MaxY + bb.Height + 50.0),     // P4 sigurno izvan
        };

        // Mreža preko šireg područja — ovdje se lovi konkavni džep, koji četiri ručne točke promaše.
        for (var i = -1; i <= 5; i++)
        {
            for (var j = -1; j <= 5; j++)
            {
                polozaji.Add(new Point2(
                    ba.MinX + (i * ba.Width / 4.0),
                    ba.MinY + (j * ba.Height / 4.0)));
            }
        }

        return polozaji;
    }

    private static void ProvjeriSemantiku(List<Point2> a, List<Point2> b, string ime)
    {
        var (nfp, order) = Nfp(a, b);
        nfp.ShouldNotBeNull($"{ime}: nijedan poredak nije dao NFP (probano: {order})");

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
                _ => !overlap,   // dodir: konvencija je da NIJE preklapanje
            };

            if (!ok)
            {
                neslaganja.Add(FormattableString.Invariant(
                    $"t=({t.X:0.##},{t.Y:0.##}) presjek={area:0.####} clanstvo={Opis(member)}"));
            }
        }

        neslaganja.ShouldBeEmpty(
            FormattableString.Invariant($"{ime} ({order}): NFP članstvo se ne slaže s preklapanjem"));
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

    private static string Slug(string name) => name
        .Replace(" ÷ ", "-", StringComparison.Ordinal)
        .Replace(" ", "-", StringComparison.Ordinal)
        .Replace("(", "", StringComparison.Ordinal)
        .Replace(")", "", StringComparison.Ordinal);

    private static string Svg(List<Point2> a, List<Point2> b, List<Point2> nfp)
    {
        var all = new List<Point2>(a);
        all.AddRange(b);
        all.AddRange(nfp);
        var box = Aabb.FromPoints(all).Inflate(10.0);

        var sb = new StringBuilder();
        sb.AppendLine(FormattableString.Invariant(
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"{box.MinX:0.##} {box.MinY:0.##} {box.Width:0.##} {box.Height:0.##}\" width=\"700\">"));
        sb.AppendLine(FormattableString.Invariant(
            $"<g transform=\"translate(0,{(box.MinY * 2.0) + box.Height:0.##}) scale(1,-1)\">"));
        sb.AppendLine(Poly(nfp, "none", "#c060ff", 1.5));
        sb.AppendLine(Poly(a, "#60a0ff40", "#60a0ff", 1.0));
        sb.AppendLine(Poly(b, "#ff808040", "#ff8080", 1.0));
        sb.AppendLine("</g></svg>");
        return sb.ToString();

        static string Poly(List<Point2> ring, string fill, string stroke, double width)
        {
            var pts = string.Join(' ', ring.Select(p =>
                p.X.ToString("0.###", CultureInfo.InvariantCulture) + "," +
                p.Y.ToString("0.###", CultureInfo.InvariantCulture)));
            return FormattableString.Invariant(
                $"<polygon points=\"{pts}\" fill=\"{fill}\" stroke=\"{stroke}\" stroke-width=\"{width}\" />");
        }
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
