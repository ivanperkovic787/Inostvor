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
using Inostvor.Kernel.Intersections;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// H1 — MJERENJE prije promjene <c>HasCollision</c> (gabarit → stvarni metal). Produkcija se NE mijenja.
///
/// <para><b>Gabaritni put</b> je 1:1 prijepis dijela <c>NestingViewModel.RebuildPlacements</c> koji računa koliziju
/// (gabarit iz kontura kroz <c>PlacementOrientation.Bounds</c> za svaki komad + svaki par <c>Aabb.Intersects</c>).
/// Ostatak <c>RebuildPlacements</c> (putanja, G-code gate, obavijesti) ovom promjenom nije pogođen i ne mjeri se.</para>
///
/// <para><b>Metalni put</b> je zasebna mjerna jezgra (NE budući H2): za par čiji se okviri sijeku — presjek granica
/// (svi zatvoreni obrisi, <c>SegmentIntersection</c>, s okvirom segmenta kao prefiltrom) → kolizija (uključuje
/// dodir); inače sadržavanje (točka obrisa jednog komada na METALU drugog, even-odd kao <c>HitsMetal</c>) →
/// kolizija; komad u rupi drugog → nije.</para>
///
/// <para>Odziv: rasporedi K (katalog 10 × 4) i LUBANJA (3 + 12 utora + 2 sub) iz produkcijskog NFP raspoređivača;
/// simulirano povlačenje svakog komada 20 koraka po 5 mm udesno, svaki korak = puna obnova. Median, p95, max.
/// Klasifikacija dodir / preklapanje i provjera promašaja (Clipper površina presjeka, IZVAN štoperica).</para>
/// </summary>
public sealed class NestingCollisionH1Tests
{
    private const double Razmak = 5.0;
    private const double Margina = 10.0;
    private const double PovrsinaEps = 1e-6;
    private const int Koraka = 20;
    private const double Korak = 5.0;

    private static readonly double[] Kutovi = [0.0, 90.0];

    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void H1_TrosakKolizijePoObrisu()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "N5-9-H1-KOLIZIJA.md");
        var sb = new StringBuilder();
        void Flush() => File.WriteAllText(izvjestaj, sb.ToString());

        sb.AppendLine("# H1 — trošak kolizije po stvarnom metalu (mjerenje prije H2)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} — `NestingCollisionH1Tests` (trait `Mjerenje`). **Produkcija nije mijenjana.** Jedno pokretanje."));
        sb.AppendLine();
        sb.AppendLine("- **gabaritni put** = 1:1 prijepis kolizijskog dijela `RebuildPlacements` (gabarit iz kontura za svaki komad + `Aabb.Intersects` za svaki par); ostatak `RebuildPlacements` nije pogođen i ne mjeri se;");
        sb.AppendLine("- **metalni put** = mjerna jezgra (ne budući H2): samo za parove čiji se okviri sijeku — presjek granica (`SegmentIntersection`, okvir segmenta kao prefiltar; dodir se računa) → inače sadržavanje (even-odd, kao `HitsMetal`); vrijeme metala je DODATAK na gabaritni put;");
        sb.AppendLine(FormattableString.Invariant(
            $"- **povlačenje**: svaki komad {Koraka} koraka po {Korak:0} mm udesno, svaki korak puna obnova (kao `RebuildPlacements` pri svakom pomaku miša); plus 5 obnova mirnog rasporeda;"));
        sb.AppendLine("- **provjera jezgre** (izvan štoperica): Clipper površina presjeka nenapuhanih vanjskih obrisa; *promašaj* = površina > 1e-6 mm², a jezgra kaže *nema kolizije* (mora biti 0); *dodir* = granice se sijeku, površina ≤ 1e-6 mm².");
        sb.AppendLine();
        Flush();

        foreach (var (naziv, dijelovi, sirina, visina) in Rasporedi())
        {
            var (placements, konture, obrisi) = Rasporedi(dijelovi, sirina, visina);
            Rezultat(sb, naziv, placements, konture, obrisi);
            Flush();
        }

        sb.AppendLine("> Samo mjerenje. Numerička tolerancija dodira i odluka o H2 su zasebni koraci.");
        Flush();
    }

    // ---- Jedan raspored -----------------------------------------------------------------------------------------

    private enum Ishod
    {
        Nista,
        Granica,
        Sadrzano,
    }

    private sealed record Obnova(double MsGabarit, double MsMetal, int Kandidata, int Granica, int Sadrzano, int CrvenoGabarit, int CrvenoMetal);

    private static void Rezultat(
        StringBuilder sb,
        string naziv,
        List<Placement> placements,
        Dictionary<Guid, IReadOnlyList<Contour>> konture,
        Dictionary<(Guid, double), List<Point2>> obrisi)
    {
        // Zagrijavanje.
        _ = Obnovi(placements, konture, obrisi, provjera: null);

        var mirno = new List<Obnova>();
        for (var r = 0; r < 5; r++)
        {
            mirno.Add(Obnovi(placements, konture, obrisi, provjera: null));
        }

        var provjera = new Provjera();
        _ = Obnovi(placements, konture, obrisi, provjera);   // provjera jezgre na mirnom rasporedu

        var povlacenje = new List<Obnova>();
        for (var i = 0; i < placements.Count; i++)
        {
            var izvorni = placements[i];
            for (var k = 1; k <= Koraka; k++)
            {
                var pomaknut = izvorni with { Position = new Point2(izvorni.Position.X + (k * Korak), izvorni.Position.Y) };
                var lista = new List<Placement>(placements) { [i] = pomaknut };
                povlacenje.Add(Obnovi(lista, konture, obrisi, provjera));
            }
        }

        var m = mirno[^1];
        sb.AppendLine(FormattableString.Invariant($"## {naziv} — {placements.Count} komada"));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"**Miran raspored (UX):** crveno danas (gabarit) **{m.CrvenoGabarit}** / {placements.Count} → po metalu **{m.CrvenoMetal}** / {placements.Count}; parova s preklopljenim okvirima {m.Kandidata}, od toga granice se sijeku {m.Granica}, sadržavanje {m.Sadrzano}."));
        sb.AppendLine();
        sb.AppendLine("| obnove | n | gabaritni put [ms] median / p95 / max | metal (dodatak) [ms] median / p95 / max | ukupno [ms] median / p95 / max | kandidata (okviri se sijeku) median / max |");
        sb.AppendLine("|---|---|---|---|---|---|");
        sb.AppendLine(Red("mirno", mirno));
        sb.AppendLine(Red("povlačenje", povlacenje));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Povlačenje, zbirno: parova s preklopljenim okvirima {povlacenje.Sum(o => o.Kandidata):N0}; granice se sijeku {povlacenje.Sum(o => o.Granica):N0}; sadržavanje {povlacenje.Sum(o => o.Sadrzano):N0}; testova segmenata {provjera.TestovaSegmenata:N0}."));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Provjera jezgre (mirno + povlačenje, {provjera.Parova:N0} parova): **promašaja {provjera.Promasaja}** {(provjera.Promasaja == 0 ? "✓" : "✗")}; dodira (granice se sijeku, površina ≤ 1e-6) {provjera.Dodira}; preklapanja s površinom {provjera.Preklapanja}; sadržavanja {provjera.Sadrzanih}."));
        sb.AppendLine();
    }

    private static string Red(string naziv, List<Obnova> o)
        => FormattableString.Invariant(
            $"| {naziv} | {o.Count} | {Med(o, x => x.MsGabarit):0.###} / {P95(o, x => x.MsGabarit):0.###} / {o.Max(x => x.MsGabarit):0.###} | {Med(o, x => x.MsMetal):0.###} / {P95(o, x => x.MsMetal):0.###} / {o.Max(x => x.MsMetal):0.###} | {Med(o, x => x.MsGabarit + x.MsMetal):0.###} / {P95(o, x => x.MsGabarit + x.MsMetal):0.###} / {o.Max(x => x.MsGabarit + x.MsMetal):0.###} | {Med(o, x => x.Kandidata):0} / {o.Max(x => x.Kandidata)} |");

    private static double Med(List<Obnova> o, Func<Obnova, double> f) => Percentil(o.Select(f), 0.5);

    private static double P95(List<Obnova> o, Func<Obnova, double> f) => Percentil(o.Select(f), 0.95);

    private static double Percentil(IEnumerable<double> v, double p)
    {
        var s = v.OrderBy(x => x).ToList();
        return s.Count == 0 ? 0.0 : s[Math.Min(s.Count - 1, (int)Math.Floor(p * s.Count))];
    }

    // ---- Jedna obnova ------------------------------------------------------------------------------------------

    private sealed class Provjera
    {
        public long Parova { get; set; }

        public long Promasaja { get; set; }

        public long Dodira { get; set; }

        public long Preklapanja { get; set; }

        public long Sadrzanih { get; set; }

        public long TestovaSegmenata { get; set; }
    }

    private static Obnova Obnovi(
        List<Placement> placements,
        Dictionary<Guid, IReadOnlyList<Contour>> konture,
        Dictionary<(Guid, double), List<Point2>> obrisi,
        Provjera? provjera)
    {
        // ---- Gabaritni put: 1:1 kolizijski dio RebuildPlacements --------------------------------------------
        var sw = Stopwatch.StartNew();
        var corrected = new List<Placement>(placements.Count);
        foreach (var placement in placements)
        {
            var drawn = PlacementOrientation.Bounds(placement, konture[placement.PartId]);
            corrected.Add(drawn is { } box ? placement with { BoundingBox = box } : placement);
        }

        var crvenoGabarit = 0;
        for (var i = 0; i < corrected.Count; i++)
        {
            var p = corrected[i];
            if (corrected.Any(o => o.Id != p.Id && o.BoundingBox.Intersects(p.BoundingBox)))
            {
                crvenoGabarit++;
            }
        }

        var msGabarit = sw.Elapsed.TotalMilliseconds;

        // ---- Metalni put (dodatak): samo parovi čiji se okviri sijeku -------------------------------------------
        sw.Restart();
        var transformirane = new Dictionary<int, List<Contour>>();
        List<Contour> Zatvorene(int i)
        {
            if (!transformirane.TryGetValue(i, out var lista))
            {
                var t = new PlacementTransform(corrected[i]);
                lista = [.. konture[corrected[i].PartId].Where(c => c.Kind is ContourKind.Outer or ContourKind.Hole).Select(c => t.Apply(c))];
                transformirane[i] = lista;
            }

            return lista;
        }

        var crvene = new bool[corrected.Count];
        int kandidata = 0, granica = 0, sadrzano = 0;
        long testova = 0;
        var parovi = new List<(int I, int J, Ishod Ishod)>();
        for (var i = 0; i < corrected.Count; i++)
        {
            for (var j = i + 1; j < corrected.Count; j++)
            {
                if (!corrected[i].BoundingBox.Intersects(corrected[j].BoundingBox))
                {
                    continue;
                }

                kandidata++;
                var ishod = Metal(Zatvorene(i), corrected[i].BoundingBox, Zatvorene(j), corrected[j].BoundingBox, ref testova);
                parovi.Add((i, j, ishod));
                if (ishod != Ishod.Nista)
                {
                    crvene[i] = crvene[j] = true;
                    granica += ishod == Ishod.Granica ? 1 : 0;
                    sadrzano += ishod == Ishod.Sadrzano ? 1 : 0;
                }
            }
        }

        var msMetal = sw.Elapsed.TotalMilliseconds;

        // ---- Provjera jezgre (izvan štoperica) -----------------------------------------------------------------
        if (provjera is not null)
        {
            provjera.TestovaSegmenata += testova;
            foreach (var (i, j, ishod) in parovi)
            {
                provjera.Parova++;
                var a = Pomaknut(obrisi[(corrected[i].PartId, corrected[i].RotationDegrees)], corrected[i].Position);
                var b = Pomaknut(obrisi[(corrected[j].PartId, corrected[j].RotationDegrees)], corrected[j].Position);
                var povrsina = ClipperAdapter.IntersectionArea(a, b);
                if (povrsina > PovrsinaEps && ishod == Ishod.Nista)
                {
                    provjera.Promasaja++;
                }
                else if (ishod == Ishod.Granica && povrsina <= PovrsinaEps)
                {
                    provjera.Dodira++;
                }
                else if (ishod == Ishod.Granica)
                {
                    provjera.Preklapanja++;
                }
                else if (ishod == Ishod.Sadrzano)
                {
                    provjera.Sadrzanih++;
                }
            }
        }

        return new Obnova(msGabarit, msMetal, kandidata, granica, sadrzano, crvenoGabarit, crvene.Count(c => c));
    }

    /// <summary>Mjerna jezgra: granice se sijeku (uključuje dodir) → inače metal jednog na metalu drugog (even-odd).</summary>
    private static Ishod Metal(List<Contour> a, Aabb okvirA, List<Contour> b, Aabb okvirB, ref long testova)
    {
        Span<Point2> tocke = stackalloc Point2[2];
        foreach (var ca in a)
        {
            foreach (var sa in ca.Polyline)
            {
                if (!sa.Bounds.Intersects(okvirB))
                {
                    continue;
                }

                foreach (var cb in b)
                {
                    foreach (var sb in cb.Polyline)
                    {
                        if (!sa.Bounds.Intersects(sb.Bounds))
                        {
                            continue;
                        }

                        testova++;
                        if (SegmentIntersection.Intersect(sa, sb, tocke) > 0)
                        {
                            return Ishod.Granica;
                        }
                    }
                }
            }
        }

        // Granice se ne sijeku: ili je jedan cijeli na metalu drugog, ili su odvojeni (ili je jedan u rupi drugog).
        var vanjskiA = a.FirstOrDefault(c => c.Kind == ContourKind.Outer);
        var vanjskiB = b.FirstOrDefault(c => c.Kind == ContourKind.Outer);
        if (vanjskiA is not null && okvirB.Contains(vanjskiA.Polyline[0].StartPoint) && NaMetalu(b, vanjskiA.Polyline[0].StartPoint))
        {
            return Ishod.Sadrzano;
        }

        if (vanjskiB is not null && okvirA.Contains(vanjskiB.Polyline[0].StartPoint) && NaMetalu(a, vanjskiB.Polyline[0].StartPoint))
        {
            return Ishod.Sadrzano;
        }

        return Ishod.Nista;
    }

    private static bool NaMetalu(List<Contour> zatvorene, Point2 t)
    {
        var unutra = false;
        foreach (var c in zatvorene)
        {
            if (PointInPolygon.Contains(c.Polyline, t))
            {
                unutra = !unutra;
            }
        }

        return unutra;
    }

    private static List<Point2> Pomaknut(List<Point2> obris, Point2 t) => [.. obris.Select(p => new Point2(p.X + t.X, p.Y + t.Y))];

    // ---- Rasporedi iz produkcijskog NFP raspoređivača -----------------------------------------------------------

    private sealed record Dio(Guid Id, IReadOnlyList<Contour> Konture, int Komada);

    private static List<(string Naziv, List<Dio> Dijelovi, double Sirina, double Visina)> Rasporedi() =>
    [
        ("K — katalog 10 × 4, lim 800 × 800", KatalogKomadi(), 800.0, 800.0),
        ("LUBANJA — 3 + 12 utora + 2 sub, lim 1500 × 500", [Dxf("LUBANJA_VW_200x190.dxf", 3), Oblik("std.slot", 12, ("length", 60.0), ("width", 15.0)), Dxf("sub_93x51.dxf", 2)], 1500.0, 500.0),
    ];

    private static (List<Placement> Placements, Dictionary<Guid, IReadOnlyList<Contour>> Konture, Dictionary<(Guid, double), List<Point2>> Obrisi) Rasporedi(
        List<Dio> dijelovi, double sirina, double visina)
    {
        var konture = dijelovi.ToDictionary(d => d.Id, d => d.Konture);
        var lim = Guid.NewGuid();
        var placements = dijelovi
            .SelectMany(d => Enumerable.Repeat(d.Id, d.Komada))
            .Select(id => new Placement { PartId = id, SheetId = lim })
            .ToList();

        var okviri = new Dictionary<SheetArrangeOrientationKey, Aabb>();
        foreach (var p in placements)
        {
            foreach (var kut in Kutovi)
            {
                okviri[new SheetArrangeOrientationKey(p.Id, kut)] =
                    PlacementOrientation.Bounds(p with { Position = Point2.Origin, RotationDegrees = kut }, konture[p.PartId])!.Value;
            }
        }

        var ulaz = new SheetArrangeInput
        {
            UsableSheetBounds = new Aabb(Margina, Margina, sirina - Margina, visina - Margina),
            SpacingBetweenPartsMm = Razmak,
            AllowedRotationsDegrees = Kutovi,
            Placements = placements,
            OrientedBounds = okviri,
        };

        var opcije = new NestingGeometryOptions
        {
            SpacingBetweenPartsMm = Razmak,
            TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
        };
        var geometrija = new NestingGeometryService(Resolver(), Pipeline());
        var producent = new PreparedNfpSetBuilder(geometrija, new NestingCollisionService());
        var razrjesenje = producent.ResolveVariants(
            new NfpPreparationInput
            {
                Parts = [.. dijelovi.Select(d => new NfpPartContours { PartId = d.Id, Contours = d.Konture })],
                RotationsDegrees = Kutovi,
                Options = opcije,
            },
            CancellationToken.None);
        razrjesenje.IsComplete.ShouldBeTrue();
        var rezultat = new NfpSheetArrangeStrategy().Arrange(ulaz, producent.PreparePairs(razrjesenje, null, CancellationToken.None));
        rezultat.Outcome.ShouldBe(SheetArrangeOutcome.Success);

        // Nenapuhani vanjski obrisi (razmak 0) po (dio, kut) — samo za provjeru jezgre.
        var bezRazmaka = opcije with { SpacingBetweenPartsMm = 0.0 };
        var obrisi = new Dictionary<(Guid, double), List<Point2>>();
        foreach (var d in dijelovi)
        {
            foreach (var kut in Kutovi)
            {
                obrisi[(d.Id, kut)] = [.. geometrija.FromContours(d.Id, d.Konture, kut, bezRazmaka).Polygon!.Outline];
            }
        }

        return ([.. rezultat.Placements], konture, obrisi);
    }

    private static List<Dio> KatalogKomadi() =>
    [
        Oblik("std.circle", 4, ("diameter", 50.0)),
        Oblik("std.circle", 4, ("diameter", 80.0)),
        Oblik("inostvor.shape.ring", 4, ("outer", 100.0), ("inner", 60.0)),
        Oblik("std.hexagon", 4, ("acrossFlats", 60.0)),
        Oblik("std.rectangle", 4, ("width", 120.0), ("height", 60.0), ("corner", 0.0)),
        Oblik("std.rectangle", 4, ("width", 80.0), ("height", 40.0), ("corner", 5.0)),
        Oblik("std.rectangle", 4, ("width", 60.0), ("height", 60.0), ("corner", 0.0)),
        Oblik("std.slot", 4, ("length", 100.0), ("width", 20.0)),
        Oblik("std.slot", 4, ("length", 60.0), ("width", 15.0)),
        Oblik("inostvor.shape.plate4holes", 4, ("width", 150.0), ("height", 100.0), ("corner", 10.0), ("hole", 13.0), ("edgeX", 20.0), ("edgeY", 20.0)),
    ];

    private static Dio Oblik(string templateId, int komada, params (string Kljuc, double Vrijednost)[] parametri)
    {
        var part = new Part
        {
            Name = templateId,
            Source = PartSource.FromShape(templateId, parametri.ToDictionary(p => p.Kljuc, p => p.Vrijednost)),
        };

        return new Dio(part.Id, Pipeline().Process(Resolver().Resolve(part.Source, []), ContourBuildSettings.Default).Contours, komada);
    }

    private static Dio Dxf(string datoteka, int komada)
    {
        var source = ProjectDxfSource.Create(datoteka, IntegrationChain.ByVendor(datoteka));
        var part = new Part { Name = Path.GetFileNameWithoutExtension(datoteka), Source = PartSource.FromDxf(source.Id) };
        return new Dio(part.Id, Pipeline().Process(Resolver().Resolve(part.Source, [source]), ContourBuildSettings.Default).Contours, komada);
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
