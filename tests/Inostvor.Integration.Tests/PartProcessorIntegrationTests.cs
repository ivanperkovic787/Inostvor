using Inostvor.Cam.Fitting;
using Inostvor.Cam.Generation;
using Inostvor.Cam.Offset;
using Inostvor.Cam.Review;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Inostvor.Geometry.Contours;
using Inostvor.Geometry.Rules;
using Inostvor.Geometry.Shapes;
using Inostvor.Geometry.Validation;
using Inostvor.Import.NetDxf;
using Inostvor.Kernel.Primitives;
using Inostvor.Post;
using Inostvor.Post.Plugins;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// End-to-end obrada jednog dijela (ADR-010 korak 2) kroz PRAVI graf komponenata:
/// oblik i DXF, isti PartProcessor, oboje daje PartResult s klasificiranim konturama i
/// toolpathom (lead uključen). Dokaz da per-dio servis radi bez posebnih grana.
/// </summary>
public sealed class PartProcessorIntegrationTests
{
    private static PartProcessor BuildProcessor()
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

        var generator = new ToolpathGenerator(
            new KerfOffsetService(),
            new ArcFitter(),
            new OvercutService(),
            new CutOrderStrategyProvider([new DefaultCutOrderStrategy()]));

        return new PartProcessor(
            resolver,
            pipeline,
            generator,
            [new KerfTopologyReviewer(new KerfOffsetService())],
            new LeadDiagnostics());
    }

    [Fact]
    public void Oblik_DajePartResultSKonturamaIToolpathom()
    {
        var part = new Part
        {
            Name = "Prsten",
            Source = PartSource.FromShape(
                "inostvor.shape.ring",
                new Dictionary<string, double> { ["outer"] = 80.0, ["inner"] = 40.0 }),
            Material = "S235",
            ThicknessMm = 3.0,
            Technology = TechnologySettings.Default with { KerfWidth = 1.5, LeadInStyle = LeadStyle.Arc, LeadInLength = 4.0 },
        };

        var result = BuildProcessor().Process(part, []);

        result.PartId.ShouldBe(part.Id);
        result.Contours.Count(c => c.Kind == ContourKind.Outer).ShouldBe(1);
        result.Contours.Count(c => c.Kind == ContourKind.Hole).ShouldBe(1);

        var toolpath = result.Toolpaths.ShouldHaveSingleItem();
        toolpath.Program.Sequences.ShouldNotBeEmpty();
        toolpath.Program.Sequences.Any(s => s.Moves.Any(m => m.Kind == MoveKind.LeadIn)).ShouldBeTrue();
    }

    [Fact]
    public void ExcludedContour_OstajeUGeometriji_AliSeNeReze()
    {
        // ADR-024 „NE REZATI": kontura ostaje u geometriji/prikazu, ali se za nju NE generira putanja.
        var part = new Part
        {
            Name = "Prsten",
            Source = PartSource.FromShape(
                "inostvor.shape.ring",
                new Dictionary<string, double> { ["outer"] = 80.0, ["inner"] = 40.0 }),
            Technology = TechnologySettings.Default with { KerfWidth = 1.5, LeadInStyle = LeadStyle.Arc, LeadInLength = 4.0 },
        };
        var processor = BuildProcessor();

        var full = processor.Process(part, []);
        var holeId = full.Contours.First(c => c.Kind == ContourKind.Hole).Id;

        var excluded = processor.Process(part with { ExcludedContourIds = [new ContourId(holeId)] }, []);

        excluded.Contours.Count(c => c.Kind == ContourKind.Hole).ShouldBe(1);          // geometrija ostaje
        full.Toolpaths[0].Program.Sequences.ShouldContain(s => s.SourceContourId == holeId);
        excluded.Toolpaths[0].Program.Sequences.ShouldNotContain(s => s.SourceContourId == holeId); // nema reza
    }

    private static Part KeepSheetPart(string shape, Dictionary<string, double> parameters)
        => new()
        {
            Name = "KS",
            Source = PartSource.FromShape(shape, parameters),
            Technology = TechnologySettings.Default with { KerfWidth = 1.5, LeadInStyle = LeadStyle.Arc, LeadInLength = 4.0 },
        };

    private static (double MinX, double MaxX) CutXExtent(CutSequence sequence)
    {
        double min = double.MaxValue, max = double.MinValue;
        foreach (var move in sequence.Moves.Where(m => m.Kind == MoveKind.Cut))
        {
            for (var i = 0; i <= 32; i++)
            {
                var x = move.Geometry.PointAt(i / 32.0).X;
                min = Math.Min(min, x);
                max = Math.Max(max, x);
            }
        }

        return (min, max);
    }

    private static string Post(ToolpathProgram program)
    {
        var plugin = new Mach3PostPlugin();
        return plugin.Create(plugin.DefaultDialect, BuiltInMachineProfiles.Uc300EthPlasma).Generate(program).GCode;
    }

    [Fact]
    public void KeepSheet_SamostalnaKontura_RezeSeKaoOtvorULimu_KerfSMaterijalneStrane_LeadUSlug()
    {
        var part = KeepSheetPart("inostvor.shape.ring", new() { ["outer"] = 80.0, ["inner"] = 0.0 });
        var processor = BuildProcessor();

        var keepPiece = processor.Process(part, []);
        var outerId = keepPiece.Contours.Single(c => c.Kind == ContourKind.Outer).Id;
        var keepSheet = processor.Process(part with { KeepSheetContourIds = [new ContourId(outerId)] }, []);

        var pieceSeq = keepPiece.Toolpaths[0].Program.Sequences.Single();
        var sheetSeq = keepSheet.Toolpaths[0].Program.Sequences.Single();
        var (pMin, pMax) = CutXExtent(pieceSeq);
        var (sMin, sMax) = CutXExtent(sheetSeq);

        (pMax - pMin).ShouldBe(81.5, 0.05);   // komad: kerf VAN nominalnog oblika
        (sMax - sMin).ShouldBe(78.5, 0.05);   // otvor u limu: kerf UNUTAR (materijalna strana je vani)
        CutSignedArea(sheetSeq).ShouldBeLessThan(0.0);   // CW kao rupa
        var radius = (sMax - sMin) / 2.0;
        sheetSeq.PiercePoint.DistanceTo(CutCentroid(sheetSeq)).ShouldBeLessThan(radius); // lead u slugu (unutra)
        keepSheet.Review.ShouldContain(f => f.Code == "KEEPSHEET_AS_OPENING");
        keepSheet.Contours.Single().Kind.ShouldBe(ContourKind.Outer); // geometrija i klasifikacija netaknute
    }

    [Fact]
    public void KeepSheet_VanjskaSJednomRupom_SamoRupaSeReze_KerfKaoInace()
    {
        var part = KeepSheetPart("inostvor.shape.ring", new() { ["outer"] = 80.0, ["inner"] = 40.0 });
        var processor = BuildProcessor();
        var full = processor.Process(part, []);
        var outerId = full.Contours.Single(c => c.Kind == ContourKind.Outer).Id;
        var holeId = full.Contours.Single(c => c.Kind == ContourKind.Hole).Id;

        var result = processor.Process(part with { KeepSheetContourIds = [new ContourId(outerId)] }, []);

        full.Toolpaths[0].Program.Sequences.Count.ShouldBe(2);
        var sequence = result.Toolpaths[0].Program.Sequences.ShouldHaveSingleItem();
        sequence.SourceContourId.ShouldBe(holeId);
        result.Review.ShouldContain(f => f.Code == "KEEPSHEET_OUTER_SKIPPED");
        result.Contours.Count.ShouldBe(full.Contours.Count); // geometrija netaknuta

        // rupa se reže ISTO kao i bez namjene (kerf s materijalne strane, smjer CW): ništa se ne preokreće
        var fullHole = full.Toolpaths[0].Program.Sequences.Single(s => s.SourceContourId == holeId);
        var (hMin, hMax) = CutXExtent(sequence);
        var (fMin, fMax) = CutXExtent(fullHole);
        (hMax - hMin).ShouldBe(fMax - fMin, 0.001);
        (hMax - hMin).ShouldBeLessThan(40.0);              // rupa: kerf unutar nominalnog promjera
        CutSignedArea(sequence).ShouldBeLessThan(0.0);     // CW kao rupa
    }

    [Fact]
    public void KeepSheet_PločaSViseRupa_SveRupeSeRezu_PločaNe()
    {
        var part = KeepSheetPart("inostvor.shape.plate4holes", new());
        var processor = BuildProcessor();
        var full = processor.Process(part, []);
        var outerId = full.Contours.Single(c => c.Kind == ContourKind.Outer).Id;

        var result = processor.Process(part with { KeepSheetContourIds = [new ContourId(outerId)] }, []);

        full.Toolpaths[0].Program.Sequences.Count.ShouldBe(5);
        var sequences = result.Toolpaths[0].Program.Sequences;
        sequences.Count.ShouldBe(4);
        sequences.ShouldNotContain(s => s.SourceContourId == outerId);
        result.Review.Single(f => f.Code == "KEEPSHEET_OUTER_SKIPPED").Message.ShouldContain("4");
        sequences.ShouldAllBe(s => CutSignedArea(s) < 0.0); // sve su rupe: CW
    }

    [Fact]
    public void KeepSheet_IdKojiNijeVanjska_IgnoriraSeUzUpozorenje()
    {
        var part = KeepSheetPart("inostvor.shape.ring", new() { ["outer"] = 80.0, ["inner"] = 40.0 });
        var processor = BuildProcessor();
        var full = processor.Process(part, []);
        var holeId = full.Contours.Single(c => c.Kind == ContourKind.Hole).Id;

        var result = processor.Process(part with { KeepSheetContourIds = [new ContourId(holeId), new ContourId(9999)] }, []);

        result.Review.Count(f => f.Code == "KEEPSHEET_IGNORED").ShouldBe(2);
        Post(result.Toolpaths[0].Program).ShouldBe(Post(full.Toolpaths[0].Program)); // ponašanje nepromijenjeno
    }

    [Fact]
    public void KeepSheet_GKod_ZadanoJeIdenticnoPrazno_AZadrziLimSeRazlikuje()
    {
        var part = KeepSheetPart("inostvor.shape.plate4holes", new());
        var processor = BuildProcessor();
        var baseline = processor.Process(part, []);
        var explicitEmpty = processor.Process(part with { KeepSheetContourIds = [] }, []);
        var outerId = baseline.Contours.Single(c => c.Kind == ContourKind.Outer).Id;
        var keepSheet = processor.Process(part with { KeepSheetContourIds = [new ContourId(outerId)] }, []);

        var gBase = Post(baseline.Toolpaths[0].Program);
        Post(explicitEmpty.Toolpaths[0].Program).ShouldBe(gBase);
        var gSheet = Post(keepSheet.Toolpaths[0].Program);
        gSheet.ShouldNotBe(gBase);
        gSheet.Length.ShouldBeLessThan(gBase.Length); // četiri reza umjesto pet
    }

    private static readonly int[] OuterOnly = [0];

    private static double CutSignedArea(CutSequence sequence)
    {
        var points = new List<Point2>();
        foreach (var move in sequence.Moves.Where(m => m.Kind == MoveKind.Cut))
        {
            for (var i = 0; i < 16; i++)
            {
                points.Add(move.Geometry.PointAt(i / 16.0));
            }
        }

        var area = 0.0;
        for (var i = 0; i < points.Count; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Count];
            area += (a.X * b.Y) - (b.X * a.Y);
        }

        return area / 2.0;
    }

    private static Point2 CutCentroid(CutSequence sequence)
    {
        double x = 0, y = 0;
        var n = 0;
        foreach (var move in sequence.Moves.Where(m => m.Kind == MoveKind.Cut))
        {
            for (var i = 0; i < 16; i++)
            {
                var p = move.Geometry.PointAt(i / 16.0);
                x += p.X;
                y += p.Y;
                n++;
            }
        }

        return new Point2(x / n, y / n);
    }

    private static PartProcessor BuildCachingProcessor(InMemoryBaseToolpathCache cache, PartFingerprintService fingerprints)
    {
        // Isti graf kao BuildProcessor, ali s Layer-1 cacheom (ključ = PartProcessingFingerprint).
        var resolver = new PartGeometryResolver(
            new NetDxfImporter(),
            new ShapeTemplateCatalog(new IShapeTemplate[] { new RingTemplate(), new PlateWith4HolesTemplate() }));
        var pipeline = new GeometryPipeline(
            new ContourBuilder(),
            new ContourClassifier(),
            new ToolpathValidator([new OpenContourRule(), new JoinedGapsRule(), new SelfIntersectionRule(), new DuplicateGeometryRule()]));
        var generator = new ToolpathGenerator(
            new KerfOffsetService(), new ArcFitter(), new OvercutService(),
            new CutOrderStrategyProvider([new DefaultCutOrderStrategy()]));
        return new PartProcessor(
            resolver, pipeline, generator, [new KerfTopologyReviewer(new KerfOffsetService())], new LeadDiagnostics(),
            fingerprints, cache);
    }

    [Fact]
    public void RezPoLiniji_ObicnaVanjska_PutanjaNaNominalnojGeometriji_LeadVani_BezPomakaZaKerf()
    {
        var part = KeepSheetPart("inostvor.shape.ring", new() { ["outer"] = 80.0, ["inner"] = 0.0 });
        var processor = BuildProcessor();
        var normal = processor.Process(part, []);
        var onLine = processor.Process(part.WithPurpose(OuterOnly, ContourPurpose.CutOnLine), []);

        var (min, max) = CutXExtent(onLine.Toolpaths[0].Program.Sequences.Single());
        var (nMin, nMax) = CutXExtent(normal.Toolpaths[0].Program.Sequences.Single());

        (max - min).ShouldBe(80.0, 0.05);            // nominalna mjera, bez ±kerf/2
        (nMax - nMin).ShouldBe(81.5, 0.05);          // zadano ostaje: komad = +kerf/2
        var sequence = onLine.Toolpaths[0].Program.Sequences.Single();
        sequence.PiercePoint.DistanceTo(CutCentroid(sequence)).ShouldBeGreaterThan(40.0); // lead-in u otpadu IZVAN nominalnog kruga
        CutSignedArea(onLine.Toolpaths[0].Program.Sequences.Single()).ShouldBeGreaterThan(0.0); // CCW kao vanjska
        onLine.Review.ShouldNotContain(f => f.Code.StartsWith("KERF", StringComparison.Ordinal));
        onLine.Contours.Single().Kind.ShouldBe(ContourKind.Outer); // geometrija/klasifikacija netaknute
    }

    [Fact]
    public void RezPoLiniji_PrstenSRupom_ObjeKontureNominalno_RupaIVanjskaOstajuUIstomRedoslijedu()
    {
        var part = KeepSheetPart("inostvor.shape.ring", new() { ["outer"] = 80.0, ["inner"] = 40.0 });
        var processor = BuildProcessor();
        var full = processor.Process(part, []);
        var holeId = full.Contours.Single(c => c.Kind == ContourKind.Hole).Id;
        var outerId = full.Contours.Single(c => c.Kind == ContourKind.Outer).Id;

        var onLine = processor.Process(part.WithPurpose([holeId, outerId], ContourPurpose.CutOnLine), []);

        var sequences = onLine.Toolpaths[0].Program.Sequences;
        sequences.Count.ShouldBe(2);
        sequences[0].SourceContourId.ShouldBe(holeId);   // rupa prije vanjske — pravilo redoslijeda ne ovisi o namjeni
        sequences[1].SourceContourId.ShouldBe(outerId);
        var (hMin, hMax) = CutXExtent(sequences[0]);
        var (oMin, oMax) = CutXExtent(sequences[1]);
        // Rez rupe se zatvara prije krajnje točke (lead-out), pa mjereni raspon može biti ~0,2 manji od 40;
        // zadano bi bilo 38,5 (rupa −kerf/2), pa prag 39,5 jasno razlikuje nominalno od kerf-kompenzirano.
        (hMax - hMin).ShouldBeInRange(39.5, 40.05);
        (oMax - oMin).ShouldBe(80.0, 0.05);
        CutSignedArea(sequences[0]).ShouldBeLessThan(0.0);    // rupa CW
        CutSignedArea(sequences[1]).ShouldBeGreaterThan(0.0); // vanjska CCW
    }

    [Fact]
    public void ZadrziLim_RupeSeRezuUOtpad_CW_ZadanoZaVanjskuJeCCW()
    {
        var part = KeepSheetPart("inostvor.shape.ring", new() { ["outer"] = 80.0, ["inner"] = 40.0 });
        var processor = BuildProcessor();
        var full = processor.Process(part, []);
        var outerId = full.Contours.Single(c => c.Kind == ContourKind.Outer).Id;
        var holeId = full.Contours.Single(c => c.Kind == ContourKind.Hole).Id;

        var pieceOuter = full.Toolpaths[0].Program.Sequences.Single(s => s.SourceContourId == outerId);
        var sheet = processor.Process(part.WithPurpose([outerId], ContourPurpose.KeepSheet), []).Toolpaths[0].Program.Sequences.Single();

        CutSignedArea(pieceOuter).ShouldBeGreaterThan(0.0); // vanjska kao komad: CCW
        sheet.SourceContourId.ShouldBe(holeId);
        CutSignedArea(sheet).ShouldBeLessThan(0.0);         // preostala je samo rupa: CW
    }

    [Fact]
    public void ZadrziKomad_IzričitoVracanje_GKodBajtIdentičanZadanom()
    {
        var part = KeepSheetPart("inostvor.shape.plate4holes", new());
        var processor = BuildProcessor();
        var baseline = processor.Process(part, []);

        var changedAndReverted = part
            .WithPurpose(OuterOnly, ContourPurpose.KeepSheet)
            .WithPurpose(OuterOnly, ContourPurpose.KeepPiece);

        Post(processor.Process(changedAndReverted, []).Toolpaths[0].Program).ShouldBe(Post(baseline.Toolpaths[0].Program));
    }

    [Fact]
    public void Namjena_PromjenaNeKoristiZastarjeliToolpath_CacheKljucSeMijenja()
    {
        var part = KeepSheetPart("inostvor.shape.ring", new() { ["outer"] = 80.0, ["inner"] = 40.0 });
        var cache = new InMemoryBaseToolpathCache();
        var fingerprints = new PartFingerprintService(new FixedIdentity());
        var processor = BuildCachingProcessor(cache, fingerprints);

        var piece = processor.Process(part, []);
        var outerId = piece.Contours.Single(c => c.Kind == ContourKind.Outer).Id;
        var holeId = piece.Contours.Single(c => c.Kind == ContourKind.Hole).Id;
        var sheet = processor.Process(part.WithPurpose([outerId], ContourPurpose.KeepSheet), []);
        var onLine = processor.Process(part.WithPurpose([holeId], ContourPurpose.CutOnLine), []);
        var pieceAgain = processor.Process(part, []);

        piece.Toolpaths[0].Program.Sequences.Count.ShouldBe(2);
        sheet.Toolpaths[0].Program.Sequences.Count.ShouldBe(1);          // nije dobio komad (2 reza) iz cachea
        pieceAgain.Toolpaths[0].Program.Sequences.Count.ShouldBe(2);     // povratak na zadano = pogodak za zadano

        var holeWidth = CutXExtent(piece.Toolpaths[0].Program.Sequences.Single(s => s.SourceContourId == holeId));
        var lineWidth = CutXExtent(onLine.Toolpaths[0].Program.Sequences.Single(s => s.SourceContourId == holeId));
        (holeWidth.MaxX - holeWidth.MinX).ShouldBeLessThan(39.0);        // kerf unutar nominalnog promjera
        (lineWidth.MaxX - lineWidth.MinX).ShouldBeGreaterThan(39.5);     // „po liniji": nominalno, kerf 0
    }

    [Fact]
    public void StranaLeada_Unutra_ProbodUnutarKruga_KerfIsti_AutoJeVani()
    {
        var part = KeepSheetPart("inostvor.shape.ring", new() { ["outer"] = 80.0, ["inner"] = 0.0 });
        var processor = BuildProcessor();

        var auto = processor.Process(part, []).Toolpaths[0].Program.Sequences.Single();
        var inside = processor.Process(part with { LeadSide = LeadSide.Inside }, []).Toolpaths[0].Program.Sequences.Single();
        var outside = processor.Process(part with { LeadSide = LeadSide.Outside }, []).Toolpaths[0].Program.Sequences.Single();

        var radius = (CutXExtent(auto).MaxX - CutXExtent(auto).MinX) / 2.0;       // kerf-prsten komada (~40,75)
        auto.PiercePoint.DistanceTo(CutCentroid(auto)).ShouldBeGreaterThan(radius);     // zadano: otpad vani
        inside.PiercePoint.DistanceTo(CutCentroid(inside)).ShouldBeLessThan(radius);    // odabrano: unutra
        outside.PiercePoint.DistanceTo(CutCentroid(outside)).ShouldBeGreaterThan(radius);

        // strana kerfa se NE mijenja: ista kompenzirana mjera i isti smjer rezanja u sva tri slučaja
        var (iMin, iMax) = CutXExtent(inside);
        (iMax - iMin).ShouldBe(CutXExtent(auto).MaxX - CutXExtent(auto).MinX, 0.001);
        (iMax - iMin).ShouldBe(81.5, 0.05);
        CutSignedArea(inside).ShouldBeGreaterThan(0.0);
        CutSignedArea(auto).ShouldBeGreaterThan(0.0);
    }

    [Fact]
    public void StranaLeada_RupaIzvana_ProbodIzvanRupe_KerfIsti_AutoJeUnutra()
    {
        var part = KeepSheetPart("inostvor.shape.ring", new() { ["outer"] = 80.0, ["inner"] = 40.0 });
        var processor = BuildProcessor();
        var full = processor.Process(part, []);
        var holeId = full.Contours.Single(c => c.Kind == ContourKind.Hole).Id;

        var auto = full.Toolpaths[0].Program.Sequences.Single(s => s.SourceContourId == holeId);
        var outside = processor.Process(part with { LeadSide = LeadSide.Outside }, []).Toolpaths[0].Program.Sequences.Single(s => s.SourceContourId == holeId);

        var holeRadius = (CutXExtent(auto).MaxX - CutXExtent(auto).MinX) / 2.0;
        auto.PiercePoint.DistanceTo(CutCentroid(auto)).ShouldBeLessThan(holeRadius);     // rupa: slug unutra
        outside.PiercePoint.DistanceTo(CutCentroid(outside)).ShouldBeGreaterThan(holeRadius);
        // Raspon reza ovisi i o položaju proboda (rez se zatvara malo prije kraja), pa je tolerancija 0,2 mm; bitno je da
        // oba ostaju na kerf-kompenziranoj mjeri rupe (~38,5), a ne na nominalnih 40.
        (CutXExtent(outside).MaxX - CutXExtent(outside).MinX).ShouldBe(38.5, 0.2);
        (CutXExtent(auto).MaxX - CutXExtent(auto).MinX).ShouldBe(38.5, 0.2);
        CutSignedArea(outside).ShouldBeLessThan(0.0); // smjer rupe (CW) nepromijenjen
    }

    [Fact]
    public void StranaLeada_NemaProstora_LeadSeNePrebacujeNaSuprotnuStranu_UzNalaz()
    {
        // Sićušan krug: prsten kerfa (r≈1,25) je premalen da bi unutra stao lead s razmakom kerf/2 do reza.
        var part = KeepSheetPart("inostvor.shape.ring", new() { ["outer"] = 1.0, ["inner"] = 0.0 });
        var processor = BuildProcessor();

        var auto = processor.Process(part, []);
        var forced = processor.Process(part with { LeadSide = LeadSide.Inside }, []);

        auto.Toolpaths[0].Program.Sequences.Single().Moves.ShouldContain(m => m.Kind == MoveKind.LeadIn); // vani ima mjesta
        var sequence = forced.Toolpaths[0].Program.Sequences.Single();
        var leadIn = sequence.Moves.Any(m => m.Kind == MoveKind.LeadIn);
        if (leadIn)
        {
            // ako je lead stao, MORA biti unutra — nikad tiho s vanjske strane
            var ringRadius = (CutXExtent(sequence).MaxX - CutXExtent(sequence).MinX) / 2.0;
            sequence.PiercePoint.DistanceTo(CutCentroid(sequence)).ShouldBeLessThan(ringRadius);
        }
        else
        {
            forced.Review.ShouldContain(f => f.Code == "LEAD_OMITTED" && f.Message.Contains("Odabrana strana", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void StranaLeada_Cache_PromjenaSeNeKoristiZastarjeloStaroPonasanje()
    {
        var part = KeepSheetPart("inostvor.shape.ring", new() { ["outer"] = 80.0, ["inner"] = 0.0 });
        var cache = new InMemoryBaseToolpathCache();
        var processor = BuildCachingProcessor(cache, new PartFingerprintService(new FixedIdentity()));

        var auto = processor.Process(part, []).Toolpaths[0].Program.Sequences.Single();
        var inside = processor.Process(part with { LeadSide = LeadSide.Inside }, []).Toolpaths[0].Program.Sequences.Single();
        var autoAgain = processor.Process(part, []).Toolpaths[0].Program.Sequences.Single();

        var radius = (CutXExtent(auto).MaxX - CutXExtent(auto).MinX) / 2.0;
        inside.PiercePoint.DistanceTo(CutCentroid(inside)).ShouldBeLessThan(radius);      // nije dobio „auto" iz cachea
        autoAgain.PiercePoint.DistanceTo(CutCentroid(autoAgain)).ShouldBeGreaterThan(radius);
    }

    private sealed class FixedIdentity : IImportIdentityProvider
    {
        public ImportIdentity GetIdentity(ProjectDxfSource source) => new("DXF", "test", 1, "0");
    }

    [Fact]
    public void OriginOffset_PomicheGeometriju()
    {
        // ADR-021: OriginOffset pomiče geometriju za −offset (referentna točka postaje (0,0)).
        var basePart = new Part
        {
            Name = "R",
            Source = PartSource.FromShape("inostvor.shape.ring", new Dictionary<string, double> { ["outer"] = 80.0, ["inner"] = 0.0 }),
        };
        var shifted = basePart with { OriginOffset = new Point2(40.0, 40.0) }; // centar kruga na (0,0)

        var processor = BuildProcessor();
        var (baseX, baseY) = MinCorner(processor.Process(basePart, []).Contours);
        var (shiftX, shiftY) = MinCorner(processor.Process(shifted, []).Contours);

        shiftX.ShouldBe(baseX - 40.0, 1e-6);
        shiftY.ShouldBe(baseY - 40.0, 1e-6);
    }

    private static (double MinX, double MinY) MinCorner(IReadOnlyList<Contour> contours)
    {
        var minX = double.PositiveInfinity;
        var minY = double.PositiveInfinity;
        foreach (var contour in contours)
        {
            for (var i = 0; i < contour.Polyline.Count; i++)
            {
                var b = contour.Polyline[i].Bounds;
                minX = Math.Min(minX, b.MinX);
                minY = Math.Min(minY, b.MinY);
            }
        }

        return (minX, minY);
    }

    [Fact]
    public void Dxf_DajePartResult()
    {
        var dxf = ProjectDxfSource.Create("fi55.dxf", IntegrationChain.ByVendor("fi55.dxf"));
        var part = new Part
        {
            Name = "fi55",
            Source = PartSource.FromDxf(dxf.Id),
            Technology = TechnologySettings.Default with { KerfWidth = 1.5 },
        };

        var result = BuildProcessor().Process(part, [dxf]);

        result.Contours.ShouldNotBeEmpty();
        result.Toolpaths.ShouldHaveSingleItem().Program.Sequences.ShouldNotBeEmpty();
    }
}
