using System.Diagnostics;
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
/// N4 međukorak — ODAKLE dolaze točke obrisa i što ih uopće može smanjiti.
///
/// <para><b>Mjerenje, ne test.</b> Nema praga koji bi pao. Pitanje: je li 886 točaka `LUBANJE`
/// posljedica stroge nesting tolerancije (pa je dovoljno olabaviti toleranciju) ili samog DXF-a
/// (pa je potreban simplifier). Odgovor se NE pretpostavlja — mjere se obje grane.</para>
///
/// <para><b>Douglas-Peucker ovdje NIJE rješenje nego kandidat.</b> Brzina NFP-a je samo jedan od
/// tri stupca; geometrijska posljedica na konkavne dijelove i na uske utore mjeri se ravnopravno i
/// smije ga oboriti. Zato odjeljak 3 postoji čak i ako odjeljak 4 ispadne sjajan.</para>
///
/// <para>Sve je u test projektu. U <c>src/</c> ne ide ništa dok mjerenje ne odluči treba li uopće.</para>
/// </summary>
public sealed class NestingToleranceTests
{
    // ---- Zajednički lanac (namjerna kopija iz NfpBenchmarkTests) -------------------------------------
    //
    // Kopija, a ne dijeljeni helper: mjerni lanac se ne smije tiho promijeniti ispod već zapisanog
    // artefakta. Dva mjerenja, dva vlastita lanca.

    private static (PartGeometryResolver Resolver, GeometryPipeline Pipeline) Lanac()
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

        return (resolver, pipeline);
    }

    /// <summary>Vanjska kontura dijela, prije tessellacije — da se segmenti mogu prebrojati po vrsti.</summary>
    private static Contour VanjskaKontura(string fileName)
    {
        var (resolver, pipeline) = Lanac();
        var source = ProjectDxfSource.Create(fileName, IntegrationChain.ByVendor(fileName));
        var part = new Part { Name = fileName, Source = PartSource.FromDxf(source.Id) };

        var entities = resolver.Resolve(part.Source, [source]);
        var contours = pipeline.Process(entities, ContourBuildSettings.Default).Contours;

        Contour? outer = null;
        foreach (var contour in contours)
        {
            if (contour.Kind == ContourKind.Outer)
            {
                outer = contour;
                break;
            }
        }

        outer.ShouldNotBeNull(fileName);
        return outer;
    }

    /// <summary>
    /// Obris kroz N1, s razmakom 0.
    ///
    /// <para>Razmak je NAMJERNO 0: `Inflate` ide kroz Clipper, koji zaobljene spojeve aproksimira
    /// vlastitom tolerancijom. To je druga, neovisna aproksimacija — da nije isključena, ne bi se
    /// znalo koje odstupanje mjerimo.</para>
    /// </summary>
    private static List<Point2> Obris(string fileName, double tolerancija)
    {
        var (resolver, pipeline) = Lanac();
        var service = new NestingGeometryService(resolver, pipeline);

        var source = ProjectDxfSource.Create(fileName, IntegrationChain.ByVendor(fileName));
        var part = new Part { Name = fileName, Source = PartSource.FromDxf(source.Id) };

        var polygon = service.Resolve(part, [source], new NestingGeometryOptions
        {
            SpacingBetweenPartsMm = 0.0,
            TessellationToleranceMm = tolerancija,
        });

        polygon.ShouldNotBeNull(fileName);
        return [.. polygon.Outline];
    }

    private static readonly string[] Datoteke =
    [
        "LUBANJA_VW_200x190.dxf",
        "sub_93x51.dxf",
        "fi55.dxf",
        "1.dxf",
    ];

    private static readonly double[] Tolerancije = [0.05, 0.10, 0.20, 0.50, 1.00];

    [Fact]
    // MJERENJE, ne test ugovora: isključeno iz svakodnevnog prolaza (vidi Inostvor.runsettings).
    [Trait("Kategorija", "Mjerenje")]
    public void IzmjeriToleranciju()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "N4-TOLERANCIJA.md");
        var sb = new StringBuilder();
        void Flush() => File.WriteAllText(izvjestaj, sb.ToString());

        sb.AppendLine("# N4 — tolerancija, Douglas-Peucker i posljedice");
        sb.AppendLine();
        sb.AppendLine("Generirano iz `NestingToleranceTests`. **Mjerenje, ne test** — nema pragova.");
        sb.AppendLine();
        sb.AppendLine("Razmak je svugdje 0 mm, pa `Inflate` (Clipper) ne sudjeluje — mjeri se samo");
        sb.AppendLine("aproksimacija obrisa, bez druge aproksimacije iz zaobljenja spojeva.");
        sb.AppendLine();
        Flush();

        // ---- 0. Sastav konture ----------------------------------------------------------------------
        sb.AppendLine("## 0. Od čega je vanjska kontura sastavljena");
        sb.AppendLine();
        sb.AppendLine("Tolerancija djeluje SAMO na lukove: `TessellateArc` dijeli luk po sagitti, a svaki");
        sb.AppendLine("drugi segment doprinosi točno jednu točku. Ovaj odjeljak zato odlučuje ima li");
        sb.AppendLine("labavija tolerancija ikakav manevarski prostor.");
        sb.AppendLine();
        sb.AppendLine("| dio | lukova | ostalih segmenata | udio lukova |");
        sb.AppendLine("|---|---|---|---|");

        foreach (var file in Datoteke)
        {
            var kontura = VanjskaKontura(file);
            var lukova = 0;
            var ostalih = 0;
            foreach (var segment in kontura.Polyline)
            {
                if (segment is ArcSeg)
                {
                    lukova++;
                }
                else
                {
                    ostalih++;
                }
            }

            var ukupno = lukova + ostalih;
            var udio = ukupno > 0 ? 100.0 * lukova / ukupno : 0.0;
            sb.AppendLine(FormattableString.Invariant($"| {file} | {lukova} | {ostalih} | {udio:0.#} % |"));
            Flush();
        }

        // ---- 1. Tolerancija -------------------------------------------------------------------------
        sb.AppendLine();
        sb.AppendLine("## 1. Nesting tessellation tolerance → broj točaka");
        sb.AppendLine();
        sb.AppendLine("| dio | 0.05 | 0.10 | 0.20 | 0.50 | 1.00 | smanjenje |");
        sb.AppendLine("|---|---|---|---|---|---|---|");

        var bazni = new Dictionary<string, List<Point2>>(StringComparer.Ordinal);

        foreach (var file in Datoteke)
        {
            var red = new StringBuilder();
            red.Append("| ").Append(file);

            var prvi = 0;
            var zadnji = 0;
            foreach (var t in Tolerancije)
            {
                var obris = Obris(file, t);
                if (t.Equals(0.05))
                {
                    bazni[file] = obris;
                    prvi = obris.Count;
                }

                zadnji = obris.Count;
                red.Append(FormattableString.Invariant($" | {obris.Count}"));
            }

            var faktor = zadnji > 0 ? (double)prvi / zadnji : 0.0;
            red.Append(FormattableString.Invariant($" | {faktor:0.0}× |"));
            sb.AppendLine(red.ToString());
            Flush();
        }

        sb.AppendLine();
        sb.AppendLine("Maksimalno odstupanje tessellacije je po konstrukciji **jednako toleranciji** i uvijek");
        sb.AppendLine("ide prema UNUTRA (tetiva leži unutar konveksnog luka), pa ga ne treba mjeriti — ali");
        sb.AppendLine("to jamstvo vrijedi samo za lukove. Za segmente iz odjeljka 0 tolerancija ne znači ništa.");
        Flush();

        // ---- 2. Douglas-Peucker ---------------------------------------------------------------------
        sb.AppendLine();
        sb.AppendLine("## 2. Douglas-Peucker nad obrisom pri toleranciji 0.05");
        sb.AppendLine();
        sb.AppendLine("Odstupanje se mjeri od SVAKE točke finog obrisa do granice reduciranog, s predznakom:");
        sb.AppendLine();
        sb.AppendLine("- **van** — fina točka je IZVAN reduciranog poligona, dakle materijal strši iz nesting");
        sb.AppendLine("  obrisa. To je opasan smjer: troši razmak između komada.");
        sb.AppendLine("- **unutra** — reducirani je širi od stvarnog dijela. Gubi se prostor, ali je sigurno.");
        sb.AppendLine("- **konkavno** — najveće odstupanje na udubljenim (refleksnim) vrhovima. Tu se zatvaraju");
        sb.AppendLine("  uski utori, pa je ovaj stupac važniji od ukupnog maksimuma.");
        sb.AppendLine();
        sb.AppendLine("| dio | ε [mm] | točaka | van [mm] | unutra [mm] | konkavno [mm] |");
        sb.AppendLine("|---|---|---|---|---|---|");

        foreach (var file in Datoteke)
        {
            var fino = bazni[file];
            var refleksni = Refleksni(fino);

            foreach (var eps in Tolerancije)
            {
                var grubo = DouglasPeucker(fino, eps);
                var (van, unutra, konkavno) = Odstupanje(fino, grubo, refleksni);

                sb.AppendLine(FormattableString.Invariant(
                    $"| {file} | {eps:0.00} | {grubo.Count} | {van:0.###} | {unutra:0.###} | {konkavno:0.###} |"));
                Flush();
            }
        }

        // ---- 3. Uski utor ---------------------------------------------------------------------------
        sb.AppendLine();
        sb.AppendLine("## 3. Posljedica na uski konkavni utor");
        sb.AppendLine();
        sb.AppendLine("Sintetički dio: pravokutnik 100 × 60 mm s utorom širine **2 mm** i dubine **30 mm**,");
        sb.AppendLine("uzorkovan svakih 0.1 mm. Stvarni dijelovi ne moraju imati takav detalj, pa se pitanje");
        sb.AppendLine("postavlja izravno: pri kojoj ε utor prestaje postojati.");
        sb.AppendLine();
        sb.AppendLine("Zatvaranje utora vidi se kao SKOK površine: pun utor nosi 2 × 30 = 60 mm².");
        sb.AppendLine();
        sb.AppendLine("| ε [mm] | točaka | površina [mm²] | Δ površine [mm²] | utor |");
        sb.AppendLine("|---|---|---|---|---|");

        var utor = Utor();
        var povrsinaUtora = Math.Abs(Povrsina(utor));

        foreach (var eps in new[] { 0.05, 0.10, 0.20, 0.50, 1.00, 2.00 })
        {
            var grubo = DouglasPeucker(utor, eps);
            var p = Math.Abs(Povrsina(grubo));
            var delta = p - povrsinaUtora;

            // 60 mm² je puna površina utora; polovica je već nedvojben gubitak detalja.
            var stanje = delta >= 30.0 ? "**ZATVOREN**" : delta >= 6.0 ? "načet" : "očuvan";

            sb.AppendLine(FormattableString.Invariant(
                $"| {eps:0.00} | {grubo.Count} | {p:0.##} | {delta:+0.##;-0.##;0} | {stanje} |"));
            Flush();
        }

        // ---- 4. NFP nakon redukcije -----------------------------------------------------------------
        sb.AppendLine();
        sb.AppendLine("## 4. `LUBANJA ÷ LUBANJA` nakon redukcije");
        sb.AppendLine();
        sb.AppendLine("Puni obris (886 + 886) nije završio ni nakon 122 s. Ovdje se ide od NAJJAČE redukcije");
        sb.AppendLine("prema najslabijoj, pa ako se opet objesi, u tablici već stoji dokle se stiglo.");
        sb.AppendLine();
        sb.AppendLine("| ε [mm] | točaka | NFP [ms] | NFP/s | van [mm] | konkavno [mm] |");
        sb.AppendLine("|---|---|---|---|---|---|");

        var lubanja = bazni["LUBANJA_VW_200x190.dxf"];
        var lubanjaRefleksni = Refleksni(lubanja);

        foreach (var eps in new[] { 1.00, 0.50, 0.20, 0.10 })
        {
            var grubo = DouglasPeucker(lubanja, eps);
            var (van, _, konkavno) = Odstupanje(lubanja, grubo, lubanjaRefleksni);

            var a = Polygon(grubo, eps, 1.0);
            var b = Polygon(grubo, eps, 2.0);

            var sw = Stopwatch.StartNew();
            new NestingCollisionService().GetForbiddenTranslations(a, b);
            sw.Stop();

            var ms = sw.Elapsed.TotalMilliseconds;
            sb.AppendLine(FormattableString.Invariant(
                $"| {eps:0.00} | {grubo.Count} | {ms:0.##} | {(ms > 0 ? 1000.0 / ms : double.PositiveInfinity):0} | {van:0.###} | {konkavno:0.###} |"));
            Flush();
        }

        sb.AppendLine();
        sb.AppendLine("> **Zaključak se NE donosi ovdje.** Brzina iz odjeljka 4 ne smije sama proglasiti");
        sb.AppendLine("> Douglas-Peucker rješenjem: ako ε koja daje upotrebljivu brzinu istovremeno zatvara");
        sb.AppendLine("> utor iz odjeljka 3 ili pomiče granicu prema van više nego što razmak podnosi, to je");
        sb.AppendLine("> jednako valjan nalaz protiv njega.");

        Flush();
        File.Exists(izvjestaj).ShouldBeTrue();
    }

    // ---- Douglas-Peucker (samo za mjerenje) ---------------------------------------------------------

    /// <summary>
    /// DP nad ZATVORENIM prstenom.
    ///
    /// <para>Prsten nema prirodne krajeve, pa se reže na dvije sidrene točke — prvu i njoj najudaljeniju.
    /// Bez toga bi rezultat ovisio o tome gdje prsten slučajno počinje.</para>
    /// </summary>
    private static List<Point2> DouglasPeucker(List<Point2> prsten, double eps)
    {
        if (prsten.Count < 4 || eps <= 0.0)
        {
            return [.. prsten];
        }

        var daleko = 0;
        var najveca = -1.0;
        for (var i = 1; i < prsten.Count; i++)
        {
            var d = prsten[0].DistanceTo(prsten[i]);
            if (d > najveca)
            {
                najveca = d;
                daleko = i;
            }
        }

        var prva = prsten.GetRange(0, daleko + 1);
        var druga = prsten.GetRange(daleko, prsten.Count - daleko);
        druga.Add(prsten[0]);

        var a = Otvoreni(prva, eps);
        var b = Otvoreni(druga, eps);

        var rezultat = new List<Point2>(a.Count + b.Count);
        rezultat.AddRange(a.GetRange(0, a.Count - 1));
        rezultat.AddRange(b.GetRange(0, b.Count - 1));
        return rezultat;
    }

    private static List<Point2> Otvoreni(List<Point2> putanja, double eps)
    {
        if (putanja.Count < 3)
        {
            return [.. putanja];
        }

        var drzi = new bool[putanja.Count];
        drzi[0] = true;
        drzi[^1] = true;

        var stog = new Stack<(int Od, int Do)>();
        stog.Push((0, putanja.Count - 1));

        while (stog.Count > 0)
        {
            var (od, kraj) = stog.Pop();
            if (kraj - od < 2)
            {
                continue;
            }

            var najdalje = -1;
            var najveca = eps;
            for (var i = od + 1; i < kraj; i++)
            {
                var d = DoDuzine(putanja[i], putanja[od], putanja[kraj]);
                if (d > najveca)
                {
                    najveca = d;
                    najdalje = i;
                }
            }

            if (najdalje < 0)
            {
                continue;
            }

            drzi[najdalje] = true;
            stog.Push((od, najdalje));
            stog.Push((najdalje, kraj));
        }

        var rezultat = new List<Point2>();
        for (var i = 0; i < putanja.Count; i++)
        {
            if (drzi[i])
            {
                rezultat.Add(putanja[i]);
            }
        }

        return rezultat;
    }

    // ---- Mjere ---------------------------------------------------------------------------------------

    /// <summary>Udaljenost točke do DUŽINE (ne do pravca) — inače bi DP rezao preko krajeva.</summary>
    private static double DoDuzine(Point2 p, Point2 a, Point2 b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var kvadrat = (dx * dx) + (dy * dy);
        if (kvadrat <= 0.0)
        {
            return p.DistanceTo(a);
        }

        var t = (((p.X - a.X) * dx) + ((p.Y - a.Y) * dy)) / kvadrat;
        t = Math.Clamp(t, 0.0, 1.0);
        return p.DistanceTo(new Point2(a.X + (t * dx), a.Y + (t * dy)));
    }

    private static double DoPrstena(List<Point2> prsten, Point2 p)
    {
        var najmanja = double.PositiveInfinity;
        for (var i = 0; i < prsten.Count; i++)
        {
            var d = DoDuzine(p, prsten[i], prsten[(i + 1) % prsten.Count]);
            if (d < najmanja)
            {
                najmanja = d;
            }
        }

        return najmanja;
    }

    /// <summary>Refleksni (udubljeni) vrhovi. Prsten iz N1 je CCW, pa je negativan vektorski umnožak udubljenje.</summary>
    private static bool[] Refleksni(List<Point2> prsten)
    {
        var rezultat = new bool[prsten.Count];
        for (var i = 0; i < prsten.Count; i++)
        {
            var a = prsten[(i - 1 + prsten.Count) % prsten.Count];
            var b = prsten[i];
            var c = prsten[(i + 1) % prsten.Count];
            var cross = ((b.X - a.X) * (c.Y - b.Y)) - ((b.Y - a.Y) * (c.X - b.X));
            rezultat[i] = cross < 0.0;
        }

        return rezultat;
    }

    private static (double Van, double Unutra, double Konkavno) Odstupanje(
        List<Point2> fino,
        List<Point2> grubo,
        bool[] refleksni)
    {
        var van = 0.0;
        var unutra = 0.0;
        var konkavno = 0.0;

        for (var i = 0; i < fino.Count; i++)
        {
            var p = fino[i];
            var d = DoPrstena(grubo, p);

            if (MathUtil.PointInPolygon(grubo, p))
            {
                unutra = Math.Max(unutra, d);
            }
            else
            {
                van = Math.Max(van, d);
            }

            if (refleksni[i])
            {
                konkavno = Math.Max(konkavno, d);
            }
        }

        return (van, unutra, konkavno);
    }

    private static double Povrsina(List<Point2> prsten)
    {
        var suma = 0.0;
        for (var i = 0; i < prsten.Count; i++)
        {
            var a = prsten[i];
            var b = prsten[(i + 1) % prsten.Count];
            suma += (a.X * b.Y) - (b.X * a.Y);
        }

        return suma / 2.0;
    }

    /// <summary>Pravokutnik 100 × 60 s uskim utorom, gusto uzorkovan — da DP ima što ukloniti.</summary>
    private static List<Point2> Utor()
    {
        const double Korak = 0.1;
        var t = new List<Point2>();

        void Rub(Point2 od, Point2 doTocke)
        {
            var n = Math.Max(1, (int)Math.Ceiling(od.DistanceTo(doTocke) / Korak));
            for (var i = 0; i < n; i++)
            {
                var u = (double)i / n;
                t.Add(new Point2(od.X + (u * (doTocke.X - od.X)), od.Y + (u * (doTocke.Y - od.Y))));
            }
        }

        // CCW, utor ulazi s gornjeg brida prema dolje (x = 49..51, dubina 30 od y = 60).
        Rub(new Point2(0, 0), new Point2(100, 0));
        Rub(new Point2(100, 0), new Point2(100, 60));
        Rub(new Point2(100, 60), new Point2(51, 60));
        Rub(new Point2(51, 60), new Point2(51, 30));
        Rub(new Point2(51, 30), new Point2(49, 30));
        Rub(new Point2(49, 30), new Point2(49, 60));
        Rub(new Point2(49, 60), new Point2(0, 60));
        Rub(new Point2(0, 60), new Point2(0, 0));

        return t;
    }

    /// <summary>Reducirani obris upakiran u <see cref="NestingPolygon"/> — ključ nosi ε i ulogu.</summary>
    private static NestingPolygon Polygon(List<Point2> obris, double eps, double uloga)
        => new()
        {
            PartId = Guid.Empty,
            Outline = obris,
            Bounds = Aabb.FromPoints(obris),
            Key = new NestingGeometryKey(new NestingGeometryFingerprint(FormattableString.Invariant($"{Guid.Empty}")), RotationDegrees: uloga, SpacingMm: 0.0, ToleranceMm: eps),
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
