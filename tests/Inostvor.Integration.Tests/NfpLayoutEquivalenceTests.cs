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
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>Kolekcija bez paralelizma: testovi u njoj mijenjaju globalnu zastavicu <c>NfpShadow.ConvolutionOverride</c>.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class NfpGlobalFlagDefinition
{
    public const string Name = "NfpGlobalFlag";
}

/// <summary>
/// TEST CIJELOG RASPOREDA: isti posao se rasporedi (a) Clipperovim putem (blok-unija, referenca) i (b) konvolucijom s vlastitim praćenjem obrisa
/// (<c>INOSTVOR_NFP_CONV=1</c> put), pa se usporedi SVAKI komad: identitet, kut, zrcaljenje, lim, X i Y te redoslijed izbora. Kriterij je jednak
/// raspored na razini komada — ne samo ista ukupna iskoristivost.
///
/// <para><b>Tolerancija položaja</b> je 0,01 mm: oba puta računaju NFP na rešetki od 1 µm, pa se vrhovi smiju razlikovati za µm. Drukčiji IZBOR
/// kandidata pomiče komad za razmake vrhova (mm), pa ga ova tolerancija ne skriva. Izvještaj navodi koliko je komada točno jednako, koliko unutar
/// tolerancije i najveći otklon.</para>
///
/// <para>Tri posla: (1) malo vrhova (pravokutnik i prsten), (2) složeni konkavni obrisi s rupama i splineovima (stvarni DXF-ovi),
/// (3) mnogo komada i pet rotacija. Izvještaj: <c>artifacts/nfp-spike/NFP-EKVIVALENCIJA.md</c>.</para>
/// </summary>
[Collection(NfpGlobalFlagDefinition.Name)]
[Trait("Kategorija", "Ekvivalencija")]
public sealed class NfpLayoutEquivalenceTests
{
    private const double PositionToleranceMm = 0.01;
    private const double Margina = 10.0;

    private sealed record PartSpec(string Name, Guid Id, IReadOnlyList<Contour> Contours, int Count);

    private sealed record JobSpec(string Name, double Width, double Height, double Spacing, double[] Rotations, IReadOnlyList<PartSpec> Parts);

    private sealed record RunResult(SheetArrangeResult Result, double Ms);

    // ---- Tri posla -------------------------------------------------------------------------------------

    [Fact]
    public void Posao1_MaloVrhova_PravokutnikIPrsten_JednakRasporedPoKomadu()
    {
        var job = new JobSpec(
            "1. malo vrhova: pravokutnik 100x60 x6 + prsten 80/40 x4, rotacije 0/90",
            600.0, 400.0, 4.0, [0.0, 90.0],
            [
                Oblik("Pravokutnik", "std.rectangle", new() { ["width"] = 100.0, ["height"] = 60.0, ["corner"] = 0.0 }, 6),
                Oblik("Prsten", "inostvor.shape.ring", new() { ["outer"] = 80.0, ["inner"] = 40.0 }, 4),
            ]);

        ProvjeriPosao(job);
    }

    [Fact]
    public void Posao2_KonkavniObrisiIRupe_JednakRasporedPoKomadu()
    {
        var job = new JobSpec(
            "2. konkavni obrisi i rupe: sub_93x51 x4 + fi55 x4 + 1.dxf x3 + test1.dxf x3, rotacije 0/90",
            1000.0, 600.0, 5.0, [0.0, 90.0],
            [
                Ucitaj("sub_93x51.dxf", 4),
                Ucitaj("fi55.dxf", 4),
                Ucitaj("1.dxf", 3),
                Ucitaj("test1.dxf", 3),
            ]);

        ProvjeriPosao(job);
    }

    [Fact]
    public void Posao3_MnogoKomadaIRotacija_JednakRasporedPoKomadu()
    {
        var job = new JobSpec(
            "3. mnogo komada i rotacija: sub_93x51 x4 + fi55 x6 + 1.dxf x5 + test1.dxf x6 + DXFPUNC0 x2 + DXFPART0 x2, rotacije 0/45/90/180/270",
            1500.0, 800.0, 5.0, [0.0, 45.0, 90.0, 180.0, 270.0],
            [
                Ucitaj("sub_93x51.dxf", 4),
                Ucitaj("fi55.dxf", 6),
                Ucitaj("1.dxf", 5),
                Ucitaj("test1.dxf", 6),
                Ucitaj("DXF/DXFPUNC0.dxf", 2),
                Ucitaj("DXF/DXFPART0.dxf", 2),
            ]);

        ProvjeriPosao(job);
    }

    /// <summary>Kontrola: Clipperov put dvaput daje ISTI raspored. Bez toga razlika u gornjim testovima ne bi bila tumačiva.</summary>
    [Fact]
    public void Kontrola_ClipperDvaputDajeIstiRaspored()
    {
        var job = new JobSpec(
            "kontrola: pravokutnik 100x60 x6 + prsten 80/40 x4, rotacije 0/90",
            600.0, 400.0, 4.0, [0.0, 90.0],
            [
                Oblik("Pravokutnik", "std.rectangle", new() { ["width"] = 100.0, ["height"] = 60.0, ["corner"] = 0.0 }, 6),
                Oblik("Prsten", "inostvor.shape.ring", new() { ["outer"] = 80.0, ["inner"] = 40.0 }, 4),
            ]);
        var placements = Placements(job);

        var prvi = Izvedi(job, placements, convolution: false);
        var drugi = Izvedi(job, placements, convolution: false);

        var razlike = new List<string>();
        Usporedi(prvi.Result, drugi.Result, job, razlike, out _, out _, out _);
        razlike.ShouldBeEmpty(string.Join(Environment.NewLine, razlike));
    }

    // ---- Provjera jednog posla -------------------------------------------------------------------------

    private static void ProvjeriPosao(JobSpec job)
    {
        var placements = Placements(job);

        // Test uspoređuje DVA NFP puta (Clipper i konvolucija), ne heuristiku izbora rotacije. Uz prag „ležećih" komada 1,5:1 posao 3 ima
        // izjednačenja koja dva puta razrješavaju različito na razini µm, pa se ovdje usporedba radi uz isključenu prednost ležećeg položaja.
        var flat = NfpSheetArrangeStrategy.FlatPreferenceOverride;
        NfpSheetArrangeStrategy.FlatPreferenceOverride = false;
        RunResult clipper;
        RunResult conv;
        try
        {
            clipper = Izvedi(job, placements, convolution: false);
            conv = Izvedi(job, placements, convolution: true);
        }
        finally
        {
            NfpSheetArrangeStrategy.FlatPreferenceOverride = flat;
        }

        clipper.Result.Outcome.ShouldBe(SheetArrangeOutcome.Success, "posao mora stati na lim, inače usporedba ništa ne dokazuje");
        conv.Result.Outcome.ShouldBe(SheetArrangeOutcome.Success, "konvolucijski put nije složio sve komade koje je Clipperov složio");

        var razlike = new List<string>();
        Usporedi(clipper.Result, conv.Result, job, razlike, out var egzaktno, out var uToleranciji, out var maxOtklon);

        var gabaritClipper = Gabarit(clipper.Result, job);
        var gabaritConv = Gabarit(conv.Result, job);

        var sb = new StringBuilder();
        sb.AppendLine(FormattableString.Invariant($"### {job.Name}"));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Lim {job.Width:0} x {job.Height:0} mm, razmak {job.Spacing:0.#} mm, margina {Margina:0} mm, tolerancija položaja {PositionToleranceMm} mm."));
        sb.AppendLine();
        sb.AppendLine("| | Clipper (referenca) | konvolucija + praćenje |");
        sb.AppendLine("|---|---|---|");
        sb.AppendLine(FormattableString.Invariant($"| ishod | {clipper.Result.Outcome} | {conv.Result.Outcome} |"));
        sb.AppendLine(FormattableString.Invariant($"| postavljeno komada | {clipper.Result.Placements.Count} | {conv.Result.Placements.Count} |"));
        sb.AppendLine(FormattableString.Invariant($"| gabarit [mm] | {gabaritClipper.Width:0.###} x {gabaritClipper.Height:0.###} | {gabaritConv.Width:0.###} x {gabaritConv.Height:0.###} |"));
        sb.AppendLine(FormattableString.Invariant($"| vrijeme izvedbe | {clipper.Ms:0} ms | {conv.Ms:0} ms |"));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Po komadu: točno jednako {egzaktno}, unutar {PositionToleranceMm} mm {uToleranciji}, najveći otklon {maxOtklon:0.######} mm, razlika u odluci {razlike.Count}."));
        sb.AppendLine();
        foreach (var r in razlike.Take(20))
        {
            sb.AppendLine("- " + r);
        }

        sb.AppendLine();
        File.AppendAllText(IzvjestajPutanja(), sb.ToString());

        razlike.ShouldBeEmpty(string.Join(Environment.NewLine, razlike));
        gabaritConv.Width.ShouldBe(gabaritClipper.Width, PositionToleranceMm * 2);
        gabaritConv.Height.ShouldBe(gabaritClipper.Height, PositionToleranceMm * 2);
    }

    /// <summary>Usporedba po komadu. Svaka razlika u odluci (identitet, kut, zrcaljenje, lim, položaj izvan tolerancije, broj, redoslijed) ide u <paramref name="razlike"/>.</summary>
    private static void Usporedi(
        SheetArrangeResult a, SheetArrangeResult b, JobSpec job, List<string> razlike, out int egzaktno, out int uToleranciji, out double maxOtklon)
    {
        egzaktno = 0;
        uToleranciji = 0;
        maxOtklon = 0.0;

        if (a.Outcome != b.Outcome)
        {
            razlike.Add(FormattableString.Invariant($"ishod {a.Outcome} naspram {b.Outcome}"));
        }

        if (a.Placements.Count != b.Placements.Count)
        {
            razlike.Add(FormattableString.Invariant($"broj postavljenih {a.Placements.Count} naspram {b.Placements.Count}"));
        }

        var n = Math.Min(a.Placements.Count, b.Placements.Count);
        var konture = job.Parts.ToDictionary(p => p.Id, p => p.Contours);
        for (var i = 0; i < n; i++)
        {
            var pa = a.Placements[i];
            var pb = b.Placements[i];
            var oznaka = FormattableString.Invariant($"komad {i} (dio {job.Parts.First(p => p.Id == pa.PartId).Name})");

            if (pa.Id != pb.Id || pa.PartId != pb.PartId)
            {
                razlike.Add($"{oznaka}: drukčiji identitet ili redoslijed izbora");
                continue;
            }

            if (pa.SheetId != pb.SheetId)
            {
                razlike.Add($"{oznaka}: drugi lim");
                continue;
            }

            if (pa.RotationDegrees != pb.RotationDegrees || pa.Mirror != pb.Mirror)
            {
                razlike.Add(FormattableString.Invariant($"{oznaka}: kut {pa.RotationDegrees} naspram {pb.RotationDegrees}, zrcaljenje {pa.Mirror} naspram {pb.Mirror}"));
                continue;
            }

            var otklon = Math.Max(Math.Abs(pa.Position.X - pb.Position.X), Math.Abs(pa.Position.Y - pb.Position.Y));
            maxOtklon = Math.Max(maxOtklon, otklon);
            if (otklon == 0.0)
            {
                egzaktno++;
            }
            else if (otklon <= PositionToleranceMm)
            {
                uToleranciji++;
            }
            else
            {
                razlike.Add(FormattableString.Invariant(
                    $"{oznaka}: položaj ({pa.Position.X:0.####}; {pa.Position.Y:0.####}) naspram ({pb.Position.X:0.####}; {pb.Position.Y:0.####}), otklon {otklon:0.####} mm"));
            }
        }

        // Pripadnost unutarnjoj poziciji: komad čiji je okvir unutar okvira drugog komada (part-in-part kandidat). Iste pozicije daju iste pripadnosti;
        // provjera ipak izričito uspoređuje pripadnost, ne samo koordinate.
        var unutarA = Unutra(a, konture);
        var unutarB = Unutra(b, konture);
        for (var i = 0; i < Math.Min(unutarA.Length, unutarB.Length); i++)
        {
            if (unutarA[i] != unutarB[i])
            {
                razlike.Add(FormattableString.Invariant($"komad {i}: pripadnost unutarnjoj poziciji {unutarA[i]} naspram {unutarB[i]}"));
            }
        }
    }

    private static int[] Unutra(SheetArrangeResult r, Dictionary<Guid, IReadOnlyList<Contour>> konture)
    {
        var okviri = r.Placements.Select(p => PlacementOrientation.Bounds(p, konture[p.PartId])!.Value).ToList();
        var result = new int[okviri.Count];
        for (var i = 0; i < okviri.Count; i++)
        {
            result[i] = -1;
            for (var j = 0; j < okviri.Count; j++)
            {
                if (i != j
                    && okviri[i].MinX >= okviri[j].MinX && okviri[i].MaxX <= okviri[j].MaxX
                    && okviri[i].MinY >= okviri[j].MinY && okviri[i].MaxY <= okviri[j].MaxY)
                {
                    result[i] = j;
                    break;
                }
            }
        }

        return result;
    }

    private static Aabb Gabarit(SheetArrangeResult r, JobSpec job)
    {
        var konture = job.Parts.ToDictionary(p => p.Id, p => p.Contours);
        return r.Placements
            .Select(p => PlacementOrientation.Bounds(p, konture[p.PartId])!.Value)
            .Aggregate(Aabb.Union);
    }

    // ---- Izvedba ---------------------------------------------------------------------------------------

    private static List<Placement> Placements(JobSpec job)
    {
        var lim = Guid.NewGuid();
        return [.. job.Parts.SelectMany(p => Enumerable.Repeat(p.Id, p.Count)).Select(id => new Placement { PartId = id, SheetId = lim })];
    }

    private static RunResult Izvedi(JobSpec job, IReadOnlyList<Placement> placements, bool convolution)
    {
        NfpShadow.ConvolutionOverride = convolution;
        try
        {
            var sw = Stopwatch.StartNew();
            var konture = job.Parts.ToDictionary(p => p.Id, p => p.Contours);

            var okviri = new Dictionary<SheetArrangeOrientationKey, Aabb>();
            foreach (var p in placements)
            {
                foreach (var kut in job.Rotations)
                {
                    okviri[new SheetArrangeOrientationKey(p.Id, kut)] =
                        PlacementOrientation.Bounds(p with { Position = Point2.Origin, RotationDegrees = kut }, konture[p.PartId])!.Value;
                }
            }

            var ulaz = new SheetArrangeInput
            {
                UsableSheetBounds = new Aabb(Margina, Margina, job.Width - Margina, job.Height - Margina),
                SpacingBetweenPartsMm = job.Spacing,
                AllowedRotationsDegrees = job.Rotations,
                Placements = placements,
                OrientedBounds = okviri,
            };

            var opcije = new NestingGeometryOptions
            {
                SpacingBetweenPartsMm = job.Spacing,
                TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
            };

            var geometrija = new NestingGeometryService(Resolver(), Pipeline());
            var producent = new PreparedNfpSetBuilder(geometrija, new NestingCollisionService());
            var razrjesenje = producent.ResolveVariants(
                new NfpPreparationInput
                {
                    Parts = [.. konture.Select(k => new NfpPartContours { PartId = k.Key, Contours = k.Value })],
                    RotationsDegrees = job.Rotations,
                    Options = opcije,
                },
                CancellationToken.None);
            razrjesenje.IsComplete.ShouldBeTrue();

            var skup = producent.PreparePairs(razrjesenje, null, CancellationToken.None);
            var rezultat = new NfpSheetArrangeStrategy().Arrange(ulaz, skup);
            return new RunResult(rezultat, sw.Elapsed.TotalMilliseconds);
        }
        finally
        {
            NfpShadow.ConvolutionOverride = null;
        }
    }

    // ---- Ulazni dijelovi -------------------------------------------------------------------------------

    private static PartSpec Ucitaj(string fileName, int count)
    {
        var source = ProjectDxfSource.Create(fileName, IntegrationChain.ByVendor(fileName));
        var part = new Part { Name = fileName, Source = PartSource.FromDxf(source.Id) };
        var entities = Resolver().Resolve(part.Source, [source]);
        var contours = Pipeline().Process(entities, ContourBuildSettings.Default).Contours;
        contours.Count.ShouldBeGreaterThan(0, $"{fileName}: nema kontura");
        return new PartSpec(fileName, part.Id, contours, count);
    }

    private static PartSpec Oblik(string name, string shapeId, Dictionary<string, double> parameters, int count)
    {
        var part = new Part { Name = name, Source = PartSource.FromShape(shapeId, parameters) };
        var contours = Pipeline().Process(Resolver().Resolve(part.Source, []), ContourBuildSettings.Default).Contours;
        contours.Count.ShouldBeGreaterThan(0, $"{name}: nema kontura");
        return new PartSpec(name, part.Id, contours, count);
    }

    private static PartGeometryResolver Resolver() => new(
        new NetDxfImporter(),
        new ShapeTemplateCatalog(new IShapeTemplate[] { new RingTemplate(), new RectangleTemplate() }));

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

    private static string IzvjestajPutanja()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Inostvor.sln")))
        {
            dir = dir.Parent;
        }

        dir.ShouldNotBeNull("korijen repozitorija nije pronađen");
        var path = Path.Combine(dir.FullName, "artifacts", "nfp-spike");
        Directory.CreateDirectory(path);
        return Path.Combine(path, "NFP-EKVIVALENCIJA.md");
    }
}
