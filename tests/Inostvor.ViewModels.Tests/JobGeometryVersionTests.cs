using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Data.Project;
using Inostvor.Geometry.Contours;
using Inostvor.Kernel.Primitives;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// G5 — verzije geometrije u JOB-u (ROADMAP-FAZE §2.4). Zamjena geometrije mijenja VERZIJU izvora, nikad
/// identitet dijela ni njegove odluke; stare verzije ostaju dostupne Undo povijesti; spremljeni <c>.ino</c> je
/// samodostatan i bez nekorištenih izvora.
///
/// Sve ide kroz STVARNE dijelove: <see cref="DxfWorkingCopyStore"/>, <see cref="ProjectStore"/>,
/// <see cref="UndoRedoService"/> + <see cref="UndoCoordinator"/>, <see cref="JobViewModel"/>. Zamijenjen je samo
/// CAM: zamjenski procesor čita bajtove s <c>SourcePath</c> (isto mjesto kao <c>PartGeometryResolver</c>) i iz
/// sadržaja „SQ:n" gradi kvadrat stranice n mm — pa test vidi točno koju verziju je obrada dobila.
/// </summary>
public sealed class JobGeometryVersionTests : IDisposable
{
    private static readonly MachineProfile Plazma = new()
    {
        Id = Guid.Parse("44444444-4444-4444-4444-444444444444"),
        Name = "Plazma",
        PostProcessorId = "inostvor.post.mach3",
    };

    private static readonly int[] Excluded0 = [0];
    private static readonly int[] Excluded1 = [1];
    private static readonly int[] Excluded03 = [0, 3];

    private readonly string _root = Directory.CreateTempSubdirectory("inostvor_g5_").FullName;
    private readonly DxfWorkingCopyStore _store;
    private readonly List<string> _reads = [];
    private bool _failProcessing;

    private UndoRedoService _undo = null!;
    private UndoCoordinator _coordinator = null!;
    private ProjectSession _session = null!;
    private IJobProcessor _processor = null!;

    public JobGeometryVersionTests() => _store = new DxfWorkingCopyStore(Path.Combine(_root, "radno"));

    public void Dispose()
    {
        _session?.Dispose();
        _store.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private sealed class RealHash : IFileHashService
    {
        public string HashFile(string path) => CacheKey.HashFile(path);
    }

    private static byte[] Bytes(string content) => System.Text.Encoding.UTF8.GetBytes(content);

    private static IReadOnlyList<Contour> Square(double size)
    {
        var entities = new[]
        {
            new ImportedEntity(
            [
                new LineSeg(new Point2(0, 0), new Point2(size, 0)),
                new LineSeg(new Point2(size, 0), new Point2(size, size)),
                new LineSeg(new Point2(size, size), new Point2(0, size)),
                new LineSeg(new Point2(0, size), new Point2(0, 0)),
            ], "0", "TEST", null),
        };

        return new ContourClassifier().Classify(
            new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours);
    }

    private JobViewModel Build(IDxfWorkingCopyStore? store = null, IFileHashService? hash = null)
    {
        _processor = Substitute.For<IJobProcessor>();
        _processor.Process(Arg.Any<ProjectDocument>()).Returns(ci =>
        {
            if (_failProcessing)
            {
                throw new InvalidOperationException("Simulirani pad obrade.");
            }

            var doc = ci.Arg<ProjectDocument>();
            return new JobResult
            {
                Parts = doc.Parts.Select(p =>
                {
                    var source = doc.DxfSources.Single(s => s.Id == p.Source.DxfSourceId);
                    var content = File.ReadAllText(source.SourcePath);
                    _reads.Add(content);
                    var size = double.Parse(content.Split(':')[1], System.Globalization.CultureInfo.InvariantCulture);
                    return new JobPartResult
                    {
                        Part = p,
                        Result = new PartResult
                        {
                            PartId = p.Id,
                            Validation = new ValidationReport([]),
                            Contours = Square(size),
                            Review = [],
                        },
                    };
                }).ToList(),
            };
        });

        var catalog = Substitute.For<IShapeTemplateCatalog>();
        catalog.Templates.Returns([]);
        var technologies = Substitute.For<ITechnologyRepository>();
        technologies.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });

        var job = new JobViewModel(
            _processor, catalog, technologies, report, hash ?? new RealHash(), new PartStageResolver(),
            machines: null, workingCopies: store ?? _store);

        _undo = new UndoRedoService();
        _session = new ProjectSession(new ProjectDocument { Name = "G5" });
        job.Reprocessed += (_, _) => _session.MarkDirty();
        _coordinator = new UndoCoordinator(
            _undo, job, _session,
            () => job.ToDocument(new ProjectDocument { Name = job.ProjectName }),
            doc =>
            {
                _session.Update(doc);
                job.LoadDocument(doc);
            });
        return job;
    }

    /// <summary>Dio s POTPUNIM odlukama — da se vidi da zamjena geometrije ne dira ništa osim verzije.</summary>
    private Part LoadPart(JobViewModel job, string content, int[]? excluded = null)
    {
        var original = Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "izvor", Guid.NewGuid().ToString("N")[..6])).FullName, "Nosac.dxf");
        File.WriteAllText(original, content);
        var copy = _store.CopyIn(original);
        var source = ProjectDxfSource.Create("Nosac.dxf", copy, CacheKey.HashFile(copy));
        var part = new Part
        {
            Name = "Nosac",
            Source = PartSource.FromDxf(source.Id),
            Machine = Plazma,
            Material = "Čelik",
            ThicknessMm = 5.0,
            Quantity = 7,
            TechnologyId = Guid.Parse("55555555-5555-5555-5555-555555555555"),
            Technology = TechnologySettings.Default with { KerfWidth = 1.7 },
            Provenance = new GeometryProvenance { OriginalPath = original, Sha256 = source.Sha256 },
            OriginOffset = new Point2(3, 4),
            RotationDegrees = 90,
            ExcludedContourIds = (excluded ?? []).Select(i => new ContourId(i)).ToList(),
        };

        job.LoadDocument(new ProjectDocument
        {
            Name = "G5",
            DxfSources = [source],
            Parts = [part],
            Sheets = [new SheetStock { Material = "Čelik", ThicknessMm = 5.0, Width = 500, Height = 500, Quantity = 1 }],
        });
        _coordinator.Reset();
        return part;
    }

    private static ProjectDxfSource SourceOf(JobViewModel job, PartItemViewModel item)
        => job.DxfSources.Single(s => s.Id == item.Part.Source.DxfSourceId);

    private static ProjectDocument Doc(JobViewModel job) => job.ToDocument(new ProjectDocument { Name = "G5" });

    // ---------------------------------------------------------------- zamjena: identitet i odluke

    [Fact]
    public void Zamjena_MijenjaSamoVerziju_IdentitetIOdlukeOstaju()
    {
        var job = Build();
        var before = LoadPart(job, "SQ:100");
        var item = job.Parts.Single();
        var oldSource = SourceOf(job, item);
        _reads.Clear();

        job.ReplacePartGeometry(item, "Nosac.dxf", Bytes("SQ:200"));

        var after = item.Part;
        var newSource = SourceOf(job, item);
        newSource.Id.ShouldNotBe(oldSource.Id);
        newSource.Sha256.ShouldNotBe(oldSource.Sha256);
        newSource.Sha256.ShouldBe(CacheKey.HashFile(newSource.SourcePath));
        // Polje po polje, ne cijeli zapis: jednakost recorda uspoređuje kolekcije (ShapeParameters, ExcludedContourIds)
        // po REFERENCI, pa bi nova PartSource instanca pala iako su sve vrijednosti iste.
        after.Source.Kind.ShouldBe(PartSourceKind.Dxf);
        after.Source.DxfSourceId.ShouldBe(newSource.Id);
        after.Name.ShouldBe(before.Name);
        after.Material.ShouldBe(before.Material);
        after.ThicknessMm.ShouldBe(before.ThicknessMm);
        after.Machine.ShouldBe(before.Machine);
        after.TechnologyId.ShouldBe(before.TechnologyId);
        after.Id.ShouldBe(before.Id);
        after.Technology.ShouldBe(before.Technology);
        after.Quantity.ShouldBe(7);
        after.Provenance.ShouldBe(before.Provenance);   // podrijetlo ide uz dio, ne uz verziju
        after.OriginOffset.ShouldBe(new Point2(3, 4));  // D2
        after.RotationDegrees.ShouldBe(90);             // D2
        _reads.ShouldBe(new List<string> { "SQ:200" }); // obrada je dobila NOVU verziju
        File.ReadAllText(oldSource.SourcePath).ShouldBe("SQ:100"); // stara verzija nije dirana
    }

    [Fact]
    public void Zamjena_JedanKorakPovijesti_UndoRedoViseCiklusa()
    {
        var job = Build();
        LoadPart(job, "SQ:100");
        var oldId = job.Parts.Single().Part.Source.DxfSourceId;

        job.ReplacePartGeometry(job.Parts.Single(), "Nosac.dxf", Bytes("SQ:200"));
        var newId = job.Parts.Single().Part.Source.DxfSourceId;
        _undo.CanUndo.ShouldBeTrue();

        for (var cycle = 0; cycle < 3; cycle++)
        {
            _reads.Clear();
            _coordinator.Undo();
            job.Parts.Single().Part.Source.DxfSourceId.ShouldBe(oldId);
            _reads.ShouldBe(new List<string> { "SQ:100" });
            _undo.CanUndo.ShouldBeFalse(); // zamjena je bila TOČNO jedan korak

            _reads.Clear();
            _coordinator.Redo();
            job.Parts.Single().Part.Source.DxfSourceId.ShouldBe(newId);
            _reads.ShouldBe(new List<string> { "SQ:200" });
        }

        job.Parts.Single().Part.Quantity.ShouldBe(7);
    }

    [Fact]
    public void Zamjena_DvaDijela_DrugiNetaknut()
    {
        var job = Build();
        LoadPart(job, "SQ:100");
        var original = Path.Combine(_root, "Drugi.dxf");
        File.WriteAllText(original, "SQ:50");
        var second = job.AddDxfPart(original);
        var secondBefore = second.Part;
        var secondSource = SourceOf(job, second);

        job.ReplacePartGeometry(job.Parts.First(), "Nosac.dxf", Bytes("SQ:200"));

        second.Part.ShouldBe(secondBefore);
        SourceOf(job, second).ShouldBe(secondSource);
    }

    // ---------------------------------------------------------------- namjena konture

    [Fact]
    public void Namjena_PostavljanjeJeJedanKorakPovijesti_UndoRedoVracaOznake()
    {
        var job = Build();
        LoadPart(job, "SQ:100");
        var item = job.Parts.Single();
        item.Part.KeepSheetContourIds.ShouldBeEmpty();
        item.ContourPurposeValue.ShouldBe(ContourPurpose.KeepPiece);

        item.SetContourPurpose(ContourPurpose.KeepSheet);

        job.Parts.Single().Part.KeepSheetContourIds.Count.ShouldBe(1);
        job.Parts.Single().ContourPurposeValue.ShouldBe(ContourPurpose.KeepSheet);
        _undo.CanUndo.ShouldBeTrue();

        for (var cycle = 0; cycle < 2; cycle++)
        {
            _coordinator.Undo();
            job.Parts.Single().Part.KeepSheetContourIds.ShouldBeEmpty();
            job.Parts.Single().ContourPurposeValue.ShouldBe(ContourPurpose.KeepPiece);
            _undo.CanUndo.ShouldBeFalse(); // točno jedan korak

            _coordinator.Redo();
            job.Parts.Single().Part.KeepSheetContourIds.Count.ShouldBe(1);
            job.Parts.Single().ContourPurposeValue.ShouldBe(ContourPurpose.KeepSheet);
        }
    }

    [Fact]
    public void Namjena_ZamjenaVrste_JedinaAktivnaVrsta_RezPoLinijiMijenjaZadrziLim()
    {
        var job = Build();
        LoadPart(job, "SQ:100");
        var item = job.Parts.Single();

        item.SetContourPurpose(ContourPurpose.KeepSheet);
        item.SetContourPurpose(ContourPurpose.CutOnLine);

        var part = job.Parts.Single().Part;
        part.KeepSheetContourIds.ShouldBeEmpty();
        part.CutOnLineContourIds.Count.ShouldBe(1);
        job.Parts.Single().ContourPurposeValue.ShouldBe(ContourPurpose.CutOnLine);

        job.Parts.Single().SetContourPurpose(ContourPurpose.KeepPiece);
        job.Parts.Single().Part.CutOnLineContourIds.ShouldBeEmpty();
    }

    [Fact]
    public async Task Namjena_SpremiIUcitaj_OznakeOstajuISuNaIstojKonturi()
    {
        var job = Build();
        LoadPart(job, "SQ:100");
        var item = job.Parts.Single();
        item.SetContourPurpose(ContourPurpose.KeepSheet);
        var expectedId = job.Parts.Single().Part.KeepSheetContourIds.Single().Value;

        var path = Path.Combine(_root, "namjena.ino");
        var store = new ProjectStore([]);
        await store.SaveAsync(Doc(job), path);
        var loaded = (await store.LoadAsync(path)).Document;

        var part = loaded.Parts.Single();
        part.KeepSheetContourIds.Single().Value.ShouldBe(expectedId);
        part.CutOnLineContourIds.ShouldBeEmpty();
        part.PurposeOf(expectedId).ShouldBe(ContourPurpose.KeepSheet);

        // ponovno učitani JOB daje istu namjenu u modelu pogleda
        var reloaded = Build();
        reloaded.LoadDocument(loaded);
        reloaded.Parts.Single().ContourPurposeValue.ShouldBe(ContourPurpose.KeepSheet);
    }

    [Fact]
    public void Namjena_PropertiesNadSelekcijom_BatchJednaTransakcija_MixedKadSeRazlikuju()
    {
        var job = Build();
        LoadPart(job, "SQ:100");
        var original = Path.Combine(_root, "Drugi.dxf");
        File.WriteAllText(original, "SQ:50");
        var second = job.AddDxfPart(original);
        var first = job.Parts.First();
        var selection = new SelectionPropertiesViewModel(job, [first, second]);

        selection.CanSetContourPurpose.ShouldBeTrue();
        selection.ContourPurposeIndex.ShouldBe(0);

        selection.ContourPurposeIndex = (int)ContourPurpose.KeepSheet;

        first.Part.KeepSheetContourIds.Count.ShouldBe(1);
        second.Part.KeepSheetContourIds.Count.ShouldBe(1);
        selection.ContourPurposeIndex.ShouldBe((int)ContourPurpose.KeepSheet);

        second.SetContourPurpose(ContourPurpose.CutOnLine);
        var mixed = new SelectionPropertiesViewModel(job, [first, second]);
        mixed.ContourPurposeMixed.ShouldBeTrue();
        mixed.ContourPurposeIndex.ShouldBe(-1);
        first.Part.PurposeOf(first.Part.KeepSheetContourIds[0].Value).ShouldBe(ContourPurpose.KeepSheet); // prva netaknuta
    }

    [Fact]
    public void Namjena_ZamjenaGeometrije_BrisaOznakeStareGeometrije()
    {
        var job = Build();
        LoadPart(job, "SQ:100");
        var item = job.Parts.Single();
        item.SetContourPurpose(ContourPurpose.KeepSheet);

        job.ReplacePartGeometry(job.Parts.Single(), "Nosac.dxf", Bytes("SQ:200"));

        job.Parts.Single().Part.KeepSheetContourIds.ShouldBeEmpty();
        job.Parts.Single().Part.CutOnLineContourIds.ShouldBeEmpty();
    }

    // ---------------------------------------------------------------- strana lead-in/out

    [Fact]
    public void StranaLeada_PostavljanjeJeJedanKorak_UndoRedo_NeDiraNamjenu()
    {
        var job = Build();
        LoadPart(job, "SQ:100");
        var item = job.Parts.Single();
        item.SetContourPurpose(ContourPurpose.CutOnLine);
        item.LeadSideValue.ShouldBe(LeadSide.Auto);

        item.SetLeadSide(LeadSide.Inside);

        job.Parts.Single().LeadSideValue.ShouldBe(LeadSide.Inside);
        job.Parts.Single().ContourPurposeValue.ShouldBe(ContourPurpose.CutOnLine); // neovisno o namjeni
        job.Parts.Single().Part.CutOnLineContourIds.Count.ShouldBe(1);

        _coordinator.Undo();
        job.Parts.Single().LeadSideValue.ShouldBe(LeadSide.Auto);
        job.Parts.Single().ContourPurposeValue.ShouldBe(ContourPurpose.CutOnLine);   // Undo je samo strana leada

        _coordinator.Redo();
        job.Parts.Single().LeadSideValue.ShouldBe(LeadSide.Inside);
    }

    [Fact]
    public async Task StranaLeada_SpremiIUcitaj_Ostaje()
    {
        var job = Build();
        LoadPart(job, "SQ:100");
        job.Parts.Single().SetLeadSide(LeadSide.Outside);

        var path = Path.Combine(_root, "strana_leada.ino");
        var store = new ProjectStore([]);
        await store.SaveAsync(Doc(job), path);
        var loaded = (await store.LoadAsync(path)).Document;

        loaded.Parts.Single().LeadSide.ShouldBe(LeadSide.Outside);
        var reloaded = Build();
        reloaded.LoadDocument(loaded);
        reloaded.Parts.Single().LeadSideValue.ShouldBe(LeadSide.Outside);
        reloaded.Parts.Single().LeadSideIndex.ShouldBe((int)LeadSide.Outside);
    }

    [Fact]
    public void StranaLeada_PropertiesNadSelekcijom_BatchIMixed()
    {
        var job = Build();
        LoadPart(job, "SQ:100");
        var original = Path.Combine(_root, "Drugi.dxf");
        File.WriteAllText(original, "SQ:50");
        var second = job.AddDxfPart(original);
        var first = job.Parts.First();
        var selection = new SelectionPropertiesViewModel(job, [first, second]);

        selection.LeadSideIndex.ShouldBe((int)LeadSide.Auto);

        selection.LeadSideIndex = (int)LeadSide.Inside;

        first.LeadSideValue.ShouldBe(LeadSide.Inside);
        second.LeadSideValue.ShouldBe(LeadSide.Inside);

        second.SetLeadSide(LeadSide.Outside);
        var mixed = new SelectionPropertiesViewModel(job, [first, second]);
        mixed.LeadSideMixed.ShouldBeTrue();
        mixed.LeadSideIndex.ShouldBe(-1);
        first.LeadSideValue.ShouldBe(LeadSide.Inside); // prva netaknuta
    }

    // ---------------------------------------------------------------- D1 / O17

    [Fact]
    public void D1_Zamjena_BriseSveIzostavljeneKonture_VracaBroj()
    {
        var job = Build();
        LoadPart(job, "SQ:100", Excluded03);

        var cleared = job.ReplacePartGeometry(job.Parts.Single(), "Nosac.dxf", Bytes("SQ:100 "));

        cleared.ShouldBe(2);
        job.Parts.Single().Part.ExcludedContourIds.ShouldBeEmpty();
    }

    [Fact]
    public void D1_UndoZamjene_VracaIzostavljeneKonture()
    {
        var job = Build();
        LoadPart(job, "SQ:100", Excluded03);
        job.ReplacePartGeometry(job.Parts.Single(), "Nosac.dxf", Bytes("SQ:200"));

        _coordinator.Undo();

        job.Parts.Single().Part.ExcludedContourIds.Select(c => c.Value).ShouldBe(new List<int> { 0, 3 });
    }

    /// <summary>
    /// O17 — testni slučajevi za BUDUĆE preslikavanje izostavljenih kontura. Danas je sigurno ponašanje za
    /// SVE slučajeve isto: oznake se brišu (D1), jer sekvencijalni Id ne jamči da stara oznaka pogađa istu
    /// konturu. Kad se O17 odluči, ovi slučajevi dobivaju vlastita očekivanja (koja kontura ostaje izostavljena).
    /// </summary>
    [Theory]
    [InlineData("identicne", "SQ:100")]   // ista geometrija, nova verzija (npr. ponovno spremanje)
    [InlineData("duplicirane", "SQ:100 ")] // ista kontura se pojavljuje dvaput
    [InlineData("pomaknute", "SQ:100  ")]  // ista kontura na drugom mjestu
    [InlineData("promijenjene", "SQ:120")] // kontura drugih dimenzija
    [InlineData("obrisane", "SQ:80")]      // izostavljena kontura više ne postoji
    public void O17_SviSlucajevi_DanasSigurnoBrisanjeOznaka(string slucaj, string novaGeometrija)
    {
        var job = Build();
        LoadPart(job, "SQ:100", Excluded0);

        var cleared = job.ReplacePartGeometry(job.Parts.Single(), slucaj + ".dxf", Bytes(novaGeometrija));

        cleared.ShouldBe(1);
        job.Parts.Single().Part.ExcludedContourIds.ShouldBeEmpty();
    }

    // ---------------------------------------------------------------- fingerprint i cache

    [Fact]
    public void Fingerprint_NovaVerzija_PromasajCachea_StaraOstajeValjanaZaUndo()
    {
        var fingerprints = TestFingerprints.Create();
        var inner = Substitute.For<IPartProcessor>();
        inner.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(ci => new PartResult { PartId = ci.Arg<Part>().Id, Validation = new ValidationReport([]) });
        var caching = new CachingPartProcessor(inner, fingerprints);

        var v1 = ProjectDxfSource.Create("Nosac.dxf", "v1", "sha-1");
        var v2 = ProjectDxfSource.Create("Nosac.dxf", "v2", "sha-2");
        var part1 = new Part { Name = "N", Source = PartSource.FromDxf(v1.Id), Material = "Čelik" };
        var part2 = part1 with { Source = PartSource.FromDxf(v2.Id) };

        var fp1 = fingerprints.Compute(part1, [v1]);
        var fp2 = fingerprints.Compute(part2, [v2]);
        fp2.ShouldNotBe(fp1);

        caching.Process(part1, [v1]);
        caching.Process(part2, [v2]);
        caching.Process(part1, [v1]); // Undo: stara verzija pogađa svoj zapis
        inner.ReceivedCalls().Count().ShouldBe(2);

        // Layer-2 (Single Part) ključ valjanosti ovisi o istom otisku → stari zapis ne vrijedi za novu verziju.
        var placement = new Placement { PartId = part1.Id, SheetId = Guid.Empty };
        var validity1 = SinglePartFingerprint.ToolpathValidity(
            SinglePartFingerprint.SheetProgram(fp1.Value, placement), "Čelik", CacheKey.PipelineVersion);
        var validity2 = SinglePartFingerprint.ToolpathValidity(
            SinglePartFingerprint.SheetProgram(fp2.Value, placement), "Čelik", CacheKey.PipelineVersion);
        validity2.ShouldNotBe(validity1);
    }

    // ---------------------------------------------------------------- atomarnost

    private sealed class FailingWrite : IDxfWorkingCopyStore
    {
        public string CopyIn(string originalPath) => throw new NotSupportedException();

        public string NewPath(string fileName) => throw new NotSupportedException();

        public string Write(string fileName, ReadOnlySpan<byte> content) => throw new IOException("Disk pun.");
    }

    [Fact]
    public void Atomarnost_ZapisPadne_PosaoNetaknut_BezKoraka()
    {
        var job = Build(store: new FailingWrite());
        LoadPart(job, "SQ:100", Excluded1);
        var before = Doc(job);

        Should.Throw<IOException>(() => job.ReplacePartGeometry(job.Parts.Single(), "Nosac.dxf", Bytes("SQ:200")));

        Doc(job).Parts.ShouldBe(before.Parts);
        Doc(job).DxfSources.ShouldBe(before.DxfSources);
        _undo.CanUndo.ShouldBeFalse();
    }

    [Fact]
    public void Atomarnost_HashPadne_PosaoNetaknut_BezKoraka()
    {
        var hash = Substitute.For<IFileHashService>();
        var job = Build(hash: hash);
        LoadPart(job, "SQ:100", Excluded1);
        var before = Doc(job);
        hash.HashFile(Arg.Any<string>()).Returns(_ => throw new IOException("Nečitljivo."));

        Should.Throw<IOException>(() => job.ReplacePartGeometry(job.Parts.Single(), "Nosac.dxf", Bytes("SQ:200")));

        Doc(job).Parts.ShouldBe(before.Parts);
        Doc(job).DxfSources.ShouldBe(before.DxfSources);
        _undo.CanUndo.ShouldBeFalse();
    }

    [Fact]
    public void Atomarnost_ObradaPadne_ZamjenaVracena_BezKoraka_IducaIzmjenaRadi()
    {
        var job = Build();
        LoadPart(job, "SQ:100", Excluded1);
        var before = Doc(job);
        var item = job.Parts.Single();

        _failProcessing = true;
        Should.Throw<InvalidOperationException>(() => job.ReplacePartGeometry(item, "Nosac.dxf", Bytes("SQ:200")));
        _failProcessing = false;

        Doc(job).Parts.ShouldBe(before.Parts);
        Doc(job).DxfSources.ShouldBe(before.DxfSources);
        _undo.CanUndo.ShouldBeFalse();

        // Iduća izmjena je normalan, jedan korak — i Undo je vraća na STARU geometriju (ne na pola zamjene).
        job.ReplacePartGeometry(item, "Nosac.dxf", Bytes("SQ:300"));
        _reads.Clear();
        _coordinator.Undo();
        _reads.ShouldBe(new List<string> { "SQ:100" });
    }

    [Fact]
    public void BezRadnogSpremista_Iznimka_PosaoNetaknut()
    {
        var hash = new RealHash();
        _processor = Substitute.For<IJobProcessor>();
        _processor.Process(Arg.Any<ProjectDocument>()).Returns(new JobResult());
        var catalog = Substitute.For<IShapeTemplateCatalog>();
        catalog.Templates.Returns([]);
        var technologies = Substitute.For<ITechnologyRepository>();
        technologies.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });
        var job = new JobViewModel(_processor, catalog, technologies, report, hash, new PartStageResolver());
        var source = ProjectDxfSource.Create("A.dxf", "A.dxf", "sha");
        job.LoadDocument(new ProjectDocument
        {
            Name = "x",
            DxfSources = [source],
            Parts = [new Part { Name = "A", Source = PartSource.FromDxf(source.Id) }],
        });
        var before = Doc(job);

        Should.Throw<InvalidOperationException>(() => job.ReplacePartGeometry(job.Parts.Single(), "A.dxf", Bytes("SQ:1")));

        Doc(job).Parts.ShouldBe(before.Parts);
        Doc(job).DxfSources.ShouldBe(before.DxfSources);
    }

    // ---------------------------------------------------------------- čišćenje dokumenta i .ino

    [Fact]
    public void Dokument_SadrziSamoReferenciraneVerzije_DatotekeOstajuNaDisku()
    {
        var job = Build();
        LoadPart(job, "SQ:100");
        var v1 = SourceOf(job, job.Parts.Single());

        job.ReplacePartGeometry(job.Parts.Single(), "Nosac.dxf", Bytes("SQ:200"));
        job.ReplacePartGeometry(job.Parts.Single(), "Nosac.dxf", Bytes("SQ:300"));

        var doc = Doc(job);
        doc.DxfSources.ShouldHaveSingleItem().Id.ShouldBe(job.Parts.Single().Part.Source.DxfSourceId);
        File.Exists(v1.SourcePath).ShouldBeTrue(); // čišćenje dokumenta nikad ne briše datoteke sesije
        Directory.GetFiles(_store.Root, "*.dxf", SearchOption.AllDirectories).Length.ShouldBe(3);
    }

    [Fact]
    public async Task Ino_Zamjena_Spremi_Undo_Spremi_SvakiSamodostatan()
    {
        var job = Build();
        LoadPart(job, "SQ:100");
        var projectStore = new ProjectStore([], _store);
        var path1 = Path.Combine(_root, "nakon-zamjene.ino");
        var path2 = Path.Combine(_root, "nakon-undo.ino");

        job.ReplacePartGeometry(job.Parts.Single(), "Nosac.dxf", Bytes("SQ:200"));
        await projectStore.SaveAsync(Doc(job), path1);

        _coordinator.Undo();
        await projectStore.SaveAsync(Doc(job), path2);

        var loaded1 = (await projectStore.LoadAsync(path1)).Document;
        var loaded2 = (await projectStore.LoadAsync(path2)).Document;
        File.ReadAllText(loaded1.DxfSources.ShouldHaveSingleItem().SourcePath).ShouldBe("SQ:200");
        File.ReadAllText(loaded2.DxfSources.ShouldHaveSingleItem().SourcePath).ShouldBe("SQ:100");
        loaded1.Parts.ShouldHaveSingleItem().Source.DxfSourceId.ShouldBe(loaded1.DxfSources[0].Id);
        loaded2.Parts.ShouldHaveSingleItem().Source.DxfSourceId.ShouldBe(loaded2.DxfSources[0].Id);
    }

    [Fact]
    public async Task Ino_Ucitaj_Zamijeni_Undo_Redo_Spremi_Ucitaj()
    {
        var projectStore = new ProjectStore([], _store);
        var job = Build();
        LoadPart(job, "SQ:100");
        var start = Path.Combine(_root, "start.ino");
        await projectStore.SaveAsync(Doc(job), start);

        // Nova sesija posla nad učitanim projektom.
        var reopened = Build();
        reopened.LoadDocument((await projectStore.LoadAsync(start)).Document);
        _coordinator.Reset();
        var item = reopened.Parts.Single();

        reopened.ReplacePartGeometry(item, "Nosac.dxf", Bytes("SQ:200"));
        _coordinator.Undo();
        _coordinator.Redo();
        reopened.ReplacePartGeometry(reopened.Parts.Single(), "Nosac.dxf", Bytes("SQ:300"));

        var end = Path.Combine(_root, "end.ino");
        await projectStore.SaveAsync(Doc(reopened), end);
        var loaded = (await projectStore.LoadAsync(end)).Document;

        File.ReadAllText(loaded.DxfSources.ShouldHaveSingleItem().SourcePath).ShouldBe("SQ:300");
        var part = loaded.Parts.ShouldHaveSingleItem();
        part.Id.ShouldBe(item.Part.Id);
        part.Quantity.ShouldBe(7);
        part.Technology.ShouldNotBeNull().KerfWidth.ShouldBe(1.7);

        // I nakon učitanja Undo dvaput unazad radi (povijest ove sesije).
        _coordinator.Undo();
        _reads.Clear();
        _coordinator.Undo();
        _reads.ShouldBe(new List<string> { "SQ:100" });
    }

    [Fact]
    public void BrisanjeDijelaNakonZamjene_Undo_VracaIspravnuVerziju()
    {
        var job = Build();
        LoadPart(job, "SQ:100");
        job.ReplacePartGeometry(job.Parts.Single(), "Nosac.dxf", Bytes("SQ:200"));
        var replacedId = job.Parts.Single().Part.Source.DxfSourceId;

        job.RemovePart(job.Parts.Single());
        Doc(job).DxfSources.ShouldBeEmpty();
        _reads.Clear();
        _coordinator.Undo();

        job.Parts.Single().Part.Source.DxfSourceId.ShouldBe(replacedId);
        _reads.ShouldBe(new List<string> { "SQ:200" });
    }

    [Fact]
    public void MigracijaStarogProjekta_DuplikatiNestaju_GeometrijaIReferenceIste()
    {
        // Stari „samo DxfSources" projekt: migracija (ADR-024) stvara dio po izvoru preko kopije. Stari izvori
        // više nemaju dio → ne ulaze u dokument; svaki dio i dalje čita ISTE bajtove.
        var job = Build();
        var a = Path.Combine(_root, "A.dxf");
        var b = Path.Combine(_root, "B.dxf");
        File.WriteAllText(a, "SQ:10");
        File.WriteAllText(b, "SQ:20");
        var legacyA = ProjectDxfSource.Create("A.dxf", _store.CopyIn(a), CacheKey.HashFile(a));
        var legacyB = ProjectDxfSource.Create("B.dxf", _store.CopyIn(b), CacheKey.HashFile(b));
        job.LoadDocument(new ProjectDocument { Name = "stari", DxfSources = [legacyA, legacyB] });

        job.AddDxfPartFromProjectCopy(legacyA.SourcePath);
        job.AddDxfPartFromProjectCopy(legacyB.SourcePath);

        var doc = Doc(job);
        doc.DxfSources.Count.ShouldBe(2);
        doc.Parts.Count.ShouldBe(2);
        foreach (var part in doc.Parts)
        {
            doc.DxfSources.ShouldContain(s => s.Id == part.Source.DxfSourceId); // nijedna referenca nije prekinuta
        }

        doc.DxfSources.Select(s => File.ReadAllText(s.SourcePath)).OrderBy(x => x)
            .ShouldBe(new List<string> { "SQ:10", "SQ:20" });
    }

    // ---------------------------------------------------------------- D3 nesting

    [Fact]
    public void D3_ZamjenaVecimObrisom_KomadKojiViseNeStane_SkinutSLimaUzUpozorenje()
    {
        var job = Build();
        LoadPart(job, "SQ:100");
        var nesting = new NestingViewModel(job);
        nesting.OpenSheetFor(nesting.Groups[0], job.Sheets[0]);
        foreach (var strip in nesting.OpenSheetParts.ToList())
        {
            nesting.PlaceOnOpenSheet(strip);
        }

        var placedBefore = nesting.OpenSheetPlacements.Count;
        placedBefore.ShouldBeGreaterThan(0);
        nesting.OpenSheetPlacements.ShouldAllBe(p => !p.IsOutsideSheet);

        job.ReplacePartGeometry(job.Parts.Single(), "Nosac.dxf", Bytes("SQ:800"));

        // Nova geometrija ne stane na lim: komad se skida s lima, korisnik dobiva upozorenje i traženo preslagivanje.
        nesting.OpenSheetPlacements.Count.ShouldBe(0);
        job.RearrangeRequiredPieces.ShouldBe(placedBefore);
        nesting.ArrangeStatus.ShouldContain("preslagivanje");
    }

    [Fact]
    public void Uvoz_Klasifikacija_NePreuzimaStrojOstalihPozicija()
    {
        var job = Build();
        var postojeci = LoadPart(job, "SQ:100");
        var doc = Doc(job);
        var novi = new Part { Name = "Novi", Source = postojeci.Source, Quantity = 1 };
        job.LoadDocument(doc with { Parts = [.. doc.Parts, novi] });

        var item = job.Parts.Single(p => p.Part.Id == novi.Id);
        job.ClassifyImportedParts([item], new ImportClassification { Material = "Inox", ThicknessMm = 2.0, Quantity = 3 });

        // Stroj se bira u dijalogu: bez izbora ostaje prazan, iako postojeća pozicija ima stroj.
        item.Machine.ShouldBeNull();
        item.Material.ShouldBe("Inox");
        item.ThicknessMm.ShouldBe(2.0);
        item.Quantity.ShouldBe(3);
        job.Parts.Single(p => p.Part.Id == postojeci.Id).Machine.ShouldNotBeNull();
    }

    [Fact]
    public void D3_ZamjenaManjimObrisom_KomadOstajeNaIstomMjestuSNovomGeometrijom()
    {
        var job = Build();
        LoadPart(job, "SQ:100");
        var nesting = new NestingViewModel(job);
        nesting.OpenSheetFor(nesting.Groups[0], job.Sheets[0]);
        foreach (var strip in nesting.OpenSheetParts.ToList())
        {
            nesting.PlaceOnOpenSheet(strip);
        }

        var positionsBefore = job.NestingLayout!.Sheets.SelectMany(s => s.Placements).Select(p => p.Position).ToList();
        positionsBefore.Count.ShouldBeGreaterThan(0);

        job.ReplacePartGeometry(job.Parts.Single(), "Nosac.dxf", Bytes("SQ:50"));

        // Manja geometrija stane: komadi ostaju na istim mjestima, bez traženog preslagivanja.
        job.NestingLayout!.Sheets.SelectMany(s => s.Placements).Select(p => p.Position).ToList().ShouldBe(positionsBefore);
        job.RearrangeRequiredPieces.ShouldBe(0);
        nesting.ArrangeStatus.ShouldNotContain("preslagivanje");
    }
}
