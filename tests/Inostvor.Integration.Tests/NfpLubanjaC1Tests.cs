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
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// N5.8 L1 — LUBANJA (najteži poznati obris) kroz PRODUKCIJSKI C1 put. Samo mjerenje, produkcija se ne mijenja.
///
/// <para>N4: LUBANJA × LUBANJA s jednom Clipperovom unijom nije završio ni nakon 122 s — ref se ovdje NE pokreće.</para>
///
/// <para>Četiri dijela: (1) varijante 0°/90°; (2) parovi kroz <c>NestingCollisionService</c> (C1) s vremenom;
/// (3) validnost NFP-a prema STVARNOM presjeku obrisa (mreža + uzorci uz rub) — 0 opasnih točaka je uvjet;
/// (4) cijeli tok (varijante → parovi → <c>Arrange</c>) i neovisna provjera rasporeda na STVARNIM proizvodnim
/// konturama (C1 NFP → položaj → stvarna geometrija → preklapanje / razmak). Upis nakon svakog koraka.</para>
/// </summary>
public sealed class NfpLubanjaC1Tests
{
    private const double Razmak = 5.0;
    private const double Margina = 10.0;
    private const double PovrsinaEps = 1e-6;
    private const int Mreza = 41;
    private const int UzorakRuba = 100;

    private static readonly double[] Kutovi = [0.0, 90.0];
    private static readonly double[] OdmaciRuba = [0.005, 0.02, 0.1];

    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void Lubanja_KrozProdukcijskiC1()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "N5-8-LUBANJA-C1.md");
        var sb = new StringBuilder();
        void Flush() => File.WriteAllText(izvjestaj, sb.ToString());

        sb.AppendLine("# N5.8 L1 — LUBANJA kroz produkcijski C1");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} — `NfpLubanjaC1Tests` (trait `Mjerenje`). **Produkcija nije mijenjana.** Razmak {Razmak:0} mm, tessellacija {NestingGeometryOptions.DefaultTessellationToleranceMm} mm, kutovi [0°, 90°]. Jedno pokretanje. Ref (jedna Clipperova unija) se ne pokreće: N4 — LUBANJA × LUBANJA nije završio ni nakon 122 s."));
        sb.AppendLine();
        Flush();

        var geometrija = new NestingGeometryService(Resolver(), Pipeline());
        var opcije = new NestingGeometryOptions
        {
            SpacingBetweenPartsMm = Razmak,
            TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
        };

        var lubanja = Dxf("LUBANJA_VW_200x190.dxf");
        var sub = Dxf("sub_93x51.dxf");
        var utor = Oblik("utor60x15", "std.slot", ("length", 60.0), ("width", 15.0));

        // ---- (1) Varijante ------------------------------------------------------------------------------------
        sb.AppendLine("## (1) Varijante");
        sb.AppendLine();
        sb.AppendLine("| dio | kut | status | vrhova (napuhano) | vrhova (sirovo) | okvir [mm] |");
        sb.AppendLine("|---|---|---|---|---|---|");
        var obrisi = new Dictionary<(string, double), NestingPolygon>();
        foreach (var d in new[] { lubanja, sub, utor })
        {
            foreach (var kut in Kutovi)
            {
                var r = geometrija.FromContours(d.Id, d.Konture, kut, opcije);
                var sirovo = geometrija.FromContours(d.Id, d.Konture, kut, opcije with { SpacingBetweenPartsMm = 0.0 });
                sb.AppendLine(FormattableString.Invariant(
                    $"| {d.Naziv} | {kut:0} | {r.Status} | {r.Polygon?.Outline.Count} | {sirovo.Polygon?.Outline.Count} | {r.Polygon?.Bounds.Width:0.#} × {r.Polygon?.Bounds.Height:0.#} |"));
                r.Status.ShouldNotBe(NestingOutlineStatus.Unresolved, d.Naziv);
                obrisi[(d.Naziv, kut)] = r.Polygon!;
            }
        }

        sb.AppendLine();
        Flush();

        // ---- (2) + (3) Parovi kroz C1 i validnost ------------------------------------------------------------
        sb.AppendLine("## (2) Parovi kroz produkcijski C1 i (3) validnost prema stvarnom presjeku");
        sb.AppendLine();
        sb.AppendLine("Validnost: ugovor danas (vanjski prsten popunjen). **Opasno** = NFP dopušta translaciju na kojoj se napuhani obrisi stvarno preklapaju (površina presjeka > 1e-6 mm²); konzervativno = NFP zabranjuje a slobodno je. Topologija iz `ClipperAdapter.MinkowskiDiffBlocks` (isti izračun), samo opisno.");
        sb.AppendLine();
        sb.AppendLine("| nepomični | pomični | vrhova | **C1 [ms]** | vrhova NFP | prstenova (vanj. / rupa / otok) | točaka provjereno | konzervativno | **opasno** |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|");
        Flush();

        var parovi = new (string S, double Ks, string M, double Km)[]
        {
            ("utor60x15", 0.0, "LUBANJA_VW_200x190", 0.0),
            ("LUBANJA_VW_200x190", 0.0, "utor60x15", 0.0),
            ("LUBANJA_VW_200x190", 0.0, "sub_93x51", 0.0),
            ("sub_93x51", 0.0, "LUBANJA_VW_200x190", 0.0),
            ("LUBANJA_VW_200x190", 0.0, "LUBANJA_VW_200x190", 0.0),
            ("LUBANJA_VW_200x190", 0.0, "LUBANJA_VW_200x190", 90.0),
        };

        var opasnihUkupno = 0;
        foreach (var (s, ks, m, km) in parovi)
        {
            var stac = obrisi[(s, ks)];
            var pom = obrisi[(m, km)];

            var sw = Stopwatch.StartNew();
            var nfp = new NestingCollisionService().GetForbiddenTranslations(stac, pom);
            var msC1 = sw.Elapsed.TotalMilliseconds;

            var prstenovi = ClipperAdapter.MinkowskiDiffBlocks(pom.Outline, stac.Outline);
            var predznak = Math.Sign(MjernaGeometrija.Povrsina([.. nfp.Outline]));
            var rupa = prstenovi.Count(p => Math.Sign(MjernaGeometrija.Povrsina(p)) != predznak);
            var otoka = prstenovi.Count - 1 - rupa;

            List<Point2> vanjski = [.. nfp.Outline];
            var tocke = MrezaTocaka(vanjski);
            foreach (var d in OdmaciRuba)
            {
                tocke.AddRange(TockeRuba(vanjski, d));
            }

            int konz = 0, opasno = 0;
            foreach (var t in tocke)
            {
                var zabranjeno = ClipperAdapter.PointInPolygon(vanjski, t) > 0;
                var sudar = Sudar(stac.Outline, pom.Outline, t);
                if (zabranjeno && !sudar)
                {
                    konz++;
                }
                else if (!zabranjeno && sudar)
                {
                    opasno++;
                }
            }

            opasnihUkupno += opasno;
            sb.AppendLine(FormattableString.Invariant(
                $"| {s}@{ks:0} | {m}@{km:0} | {stac.Outline.Count} + {pom.Outline.Count} | **{msC1:0}** | {nfp.Outline.Count} | 1 / {rupa} / {otoka} | {tocke.Count} | {konz} | **{opasno}** |"));
            Flush();
        }

        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant($"Opasnih točaka ukupno: **{opasnihUkupno}** {(opasnihUkupno == 0 ? "✓" : "✗")}."));
        sb.AppendLine();
        Flush();

        // ---- (4) Cijeli tok ------------------------------------------------------------------------------------
        var komadi = new List<(Dio Dio, int Komada)> { (lubanja, 3), (utor, 12), (sub, 2) };
        var sirina = 1500.0;
        var visina = 500.0;

        sb.AppendLine("## (4) Cijeli tok: 3 × LUBANJA + 12 × utor 60×15 + 2 × sub");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Lim {sirina:0} × {visina:0} mm, margina {Margina:0} mm. Produkcijski `ResolveVariants` → `PreparePairs` (C1) → `NfpSheetArrangeStrategy.Arrange`. Provjera na STVARNIM proizvodnim konturama (nenapuhani obrisi pod izabranim kutom, pomaknuti na izabrani položaj)."));
        sb.AppendLine();
        Flush();

        var konture = komadi.ToDictionary(k => k.Dio.Id, k => k.Dio.Konture);
        var lim = Guid.NewGuid();
        var placements = komadi
            .SelectMany(k => Enumerable.Repeat(k.Dio.Id, k.Komada))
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

        var producent = new PreparedNfpSetBuilder(geometrija, new NestingCollisionService());

        var swTok = Stopwatch.StartNew();
        var razrjesenje = producent.ResolveVariants(
            new NfpPreparationInput
            {
                Parts = [.. komadi.Select(k => new NfpPartContours { PartId = k.Dio.Id, Contours = k.Dio.Konture })],
                RotationsDegrees = Kutovi,
                Options = opcije,
            },
            CancellationToken.None);
        var msVarijante = swTok.Elapsed.TotalMilliseconds;
        razrjesenje.IsComplete.ShouldBeTrue();

        swTok.Restart();
        var skup = producent.PreparePairs(razrjesenje, null, CancellationToken.None);
        var msParovi = swTok.Elapsed.TotalMilliseconds;

        sb.AppendLine(FormattableString.Invariant(
            $"- varijante: {razrjesenje.Variants.Count}, **{msVarijante:0} ms**; parovi: {skup.NfpCount} NFP-ova, **{msParovi:0} ms** ({msParovi / Math.Max(1, skup.NfpCount):0.0} ms/par);"));
        Flush();

        swTok.Restart();
        var rezultat = new NfpSheetArrangeStrategy().Arrange(ulaz, skup);
        var msPretraga = swTok.Elapsed.TotalMilliseconds;

        sb.AppendLine(FormattableString.Invariant(
            $"- pretraga (`Arrange`): **{msPretraga:0} ms**, ishod `{rezultat.Outcome}`, postavljeno {rezultat.Placements.Count} / {placements.Count};"));
        sb.AppendLine(FormattableString.Invariant($"- **ukupno: {msVarijante + msParovi + msPretraga:0} ms**."));
        sb.AppendLine();
        Flush();

        rezultat.Outcome.ShouldBe(SheetArrangeOutcome.Success);

        // Neovisna provjera na stvarnoj geometriji.
        var bezRazmaka = opcije with { SpacingBetweenPartsMm = 0.0 };
        var postavljeni = rezultat.Placements
            .Select(p => MjernaGeometrija.Pomak(
                [.. geometrija.FromContours(p.PartId, konture[p.PartId], p.RotationDegrees, bezRazmaka).Polygon!.Outline],
                p.Position))
            .ToList();

        var najvecePreklapanje = 0.0;
        var najmanjiRazmak = double.PositiveInfinity;
        for (var i = 0; i < postavljeni.Count; i++)
        {
            for (var j = i + 1; j < postavljeni.Count; j++)
            {
                if (!Aabb.FromPoints(postavljeni[i]).Intersects(Aabb.FromPoints(postavljeni[j]), Razmak + 1.0))
                {
                    continue;   // okviri dalje od razmaka + 1 mm: ne mogu se ni preklapati ni biti bliže od razmaka
                }

                najvecePreklapanje = Math.Max(najvecePreklapanje, ClipperAdapter.IntersectionArea(postavljeni[i], postavljeni[j]));
                najmanjiRazmak = Math.Min(najmanjiRazmak, MjernaGeometrija.NajmanjaUdaljenost(postavljeni[i], postavljeni[j]));
            }
        }

        var ploha = ulaz.UsableSheetBounds;
        const double RubTol = 1e-6;   // dodir ruba plohe nije izlazak
        var izvan = postavljeni.Count(o =>
        {
            var b = Aabb.FromPoints(o);
            return b.MinX < ploha.MinX - RubTol || b.MinY < ploha.MinY - RubTol
                || b.MaxX > ploha.MaxX + RubTol || b.MaxY > ploha.MaxY + RubTol;
        });
        var okvirRasporeda = postavljeni.Select(Aabb.FromPoints).Aggregate(Aabb.Union);

        sb.AppendLine("Provjera rasporeda (stvarne proizvodne konture):");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant($"- najveća površina preklapanja: **{najvecePreklapanje:0.######} mm²**;"));
        sb.AppendLine(FormattableString.Invariant($"- najmanji razmak među komadima: **{najmanjiRazmak:0.###} mm** (zadano {Razmak:0}, prag ≥ {Razmak - 0.1:0.0});"));
        sb.AppendLine(FormattableString.Invariant($"- komada izvan korisne plohe: {izvan};"));
        sb.AppendLine(FormattableString.Invariant($"- okvir rasporeda: {okvirRasporeda.Width:0.#} × {okvirRasporeda.Height:0.#} mm."));
        sb.AppendLine();
        sb.AppendLine("> Samo mjerenje. Odluka o trajnom guardu i aplikacijskom smokeu je zaseban korak.");
        Flush();

        opasnihUkupno.ShouldBe(0, "C1 NFP ne smije dopustiti stvarni sudar");
        najvecePreklapanje.ShouldBeLessThan(1e-3);
        najmanjiRazmak.ShouldBeGreaterThanOrEqualTo(Razmak - 0.1);
        izvan.ShouldBe(0);
    }

    // ---- Pomoćno ---------------------------------------------------------------------------------------------

    private static bool Sudar(IReadOnlyList<Point2> stac, IReadOnlyList<Point2> pom, Point2 t)
    {
        var sb = Aabb.FromPoints(stac);
        var pb = Aabb.FromPoints(pom);
        if (pb.MaxX + t.X < sb.MinX || pb.MinX + t.X > sb.MaxX || pb.MaxY + t.Y < sb.MinY || pb.MinY + t.Y > sb.MaxY)
        {
            return false;
        }

        return ClipperAdapter.IntersectionArea(stac, [.. pom.Select(p => new Point2(p.X + t.X, p.Y + t.Y))]) > PovrsinaEps;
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

    private static List<Point2> TockeRuba(List<Point2> prsten, double d)
    {
        var tocke = new List<Point2>();
        var korak = Math.Max(1, prsten.Count / UzorakRuba);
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

            var mx = (p.X + q.X) / 2.0;
            var my = (p.Y + q.Y) / 2.0;
            tocke.Add(new Point2(mx + (dy / len * d), my - (dx / len * d)));
            tocke.Add(new Point2(mx - (dy / len * d), my + (dx / len * d)));
        }

        return tocke;
    }

    private sealed record Dio(Guid Id, string Naziv, IReadOnlyList<Contour> Konture);

    private static Dio Dxf(string datoteka)
    {
        var source = ProjectDxfSource.Create(datoteka, IntegrationChain.ByVendor(datoteka));
        var naziv = Path.GetFileNameWithoutExtension(datoteka);
        var part = new Part { Name = naziv, Source = PartSource.FromDxf(source.Id) };
        return new Dio(part.Id, naziv, Pipeline().Process(Resolver().Resolve(part.Source, [source]), ContourBuildSettings.Default).Contours);
    }

    private static Dio Oblik(string naziv, string templateId, params (string Kljuc, double Vrijednost)[] parametri)
    {
        var part = new Part
        {
            Name = naziv,
            Source = PartSource.FromShape(templateId, parametri.ToDictionary(p => p.Kljuc, p => p.Vrijednost)),
        };

        return new Dio(part.Id, naziv, Pipeline().Process(Resolver().Resolve(part.Source, []), ContourBuildSettings.Default).Contours);
    }

    private static PartGeometryResolver Resolver() => new(
        new NetDxfImporter(),
        new ShapeTemplateCatalog(new IShapeTemplate[] { new SlotTemplate() }));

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
