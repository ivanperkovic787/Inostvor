using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Geometry.Contours;
using Inostvor.Kernel.Primitives;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// N5.4 4.4e — izbor raspoređivača u PROFILU POSLA.
///
/// <para>Zaključano (B1): izbor je vlastiti korak povijesti; isti izbor ne stvara korak; Undo vraća prethodni
/// izbor; nepoznat id prikazuje rezervni (Row); s odabranim NFP-om naredba ide NFP putem. Harness je stvaran
/// (pravi <see cref="UndoCoordinator"/>), kao u <c>NestingUndoTests</c>.</para>
/// </summary>
public sealed class NestingArrangeStrategySelectionTests : IDisposable
{
    private static readonly MachineProfile Plazma = new() { Name = "Plazma", PostProcessorId = "inostvor.post.uccnc" };

    private ProjectSession _session = null!;
    private JobViewModel _job = null!;
    private NestingViewModel _nesting = null!;
    private UndoCoordinator _coordinator = null!;
    private UndoRedoService _undo = null!;
    private NfpStrategija _nfp = null!;

    public void Dispose() => _session?.Dispose();

    // ---- Testovi ---------------------------------------------------------------------------------------

    [Fact]
    public void BezIzboraUProfilu_PrikazujeRow()
    {
        Create();

        _nesting.SelectedArrangeStrategyId.ShouldBe(RowSheetArrangeStrategy.StrategyId);
        _nesting.HasArrangeStrategies.ShouldBeTrue();
        _nesting.ArrangeStrategies.Select(s => s.Id)
            .ShouldBe(new[] { RowSheetArrangeStrategy.StrategyId, NfpStrategija.StrategyId }, ignoreOrder: false);
    }

    [Fact]
    public void IzborNfp_ZapisujeSeUProfil_IOznacavaPosao()
    {
        Create();
        var profilPromijenjen = 0;
        _job.NestingProfileChanged += (_, _) => profilPromijenjen++;

        _nesting.SelectedArrangeStrategyId = NfpStrategija.StrategyId;

        profilPromijenjen.ShouldBe(1);

        _job.NestingProfile.Settings[NestingProfile.ArrangeStrategySettingKey].ShouldBe(NfpStrategija.StrategyId);
        _nesting.SelectedArrangeStrategyId.ShouldBe(NfpStrategija.StrategyId);
        _session.IsDirty.ShouldBeTrue();
    }

    /// <summary>Row → NFP → Undo → Row: izbor je vlastiti korak, i to JEDAN (ponovni isti izbor ne dodaje korak).</summary>
    [Fact]
    public void Undo_VracaPrethodniIzbor_IstiIzborNeStvaraKorak()
    {
        Create();
        var promjena = 0;
        _job.EditedWithoutReprocess += (_, _) => promjena++;

        _nesting.SelectedArrangeStrategyId = NfpStrategija.StrategyId;
        _nesting.SelectedArrangeStrategyId = NfpStrategija.StrategyId;   // isti izbor
        promjena.ShouldBe(1);

        _coordinator.Undo();

        _nesting.SelectedArrangeStrategyId.ShouldBe(RowSheetArrangeStrategy.StrategyId);
        _undo.CanUndo.ShouldBeFalse("izbor je bio jedini korak");
    }

    [Fact]
    public void NepoznatIdUProfilu_PrikazujeRow()
    {
        Create(profil: NestingProfile.Default with
        {
            Settings = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [NestingProfile.ArrangeStrategySettingKey] = "nepostojeci.rasporedivac",
            },
        });

        _nesting.SelectedArrangeStrategyId.ShouldBe(RowSheetArrangeStrategy.StrategyId);
    }

    /// <summary>S odabranim NFP-om naredba ide NFP putem: priprema pa <c>Arrange(input, prepared)</c>.</summary>
    [Fact]
    public async Task OdabranNfp_NaredbaIdeNfpPutem()
    {
        Create();
        _nesting.SelectedArrangeStrategyId = NfpStrategija.StrategyId;

        (await _nesting.ArrangeOpenSheetAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)))
            .ShouldBe(SheetArrangeOperationOutcome.Success);

        _nfp.Poziva.ShouldBe(1);
    }

    // ---- Harness ---------------------------------------------------------------------------------------

    private void Create(NestingProfile? profil = null)
    {
        var stock = new SheetStock { Material = "Čelik", ThicknessMm = 5.0, Width = 2000, Height = 1000, Quantity = 1 };
        var part = new Part
        {
            Name = "Kvadrat",
            Source = PartSource.FromDxf(Guid.NewGuid()),
            Machine = Plazma,
            Material = "Čelik",
            ThicknessMm = 5.0,
            Quantity = 2,
        };

        var processor = Substitute.For<IJobProcessor>();
        processor.Process(Arg.Any<ProjectDocument>()).Returns(ci => new JobResult
        {
            Parts = ci.Arg<ProjectDocument>().Parts
                .Select(p => new JobPartResult
                {
                    Part = p,
                    Result = new PartResult
                    {
                        PartId = p.Id,
                        Validation = new ValidationReport([]),
                        Contours = Kvadrat(),
                        Review = [],
                        Toolpaths = [],
                    },
                })
                .ToList(),
        });

        var catalog = Substitute.For<IShapeTemplateCatalog>();
        catalog.Templates.Returns([]);
        var technologies = Substitute.For<ITechnologyRepository>();
        technologies.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });

        _job = new JobViewModel(
            processor, catalog, technologies, report, Substitute.For<IFileHashService>(), new PartStageResolver());
        _session = new ProjectSession(new ProjectDocument { Name = "Test" });

        // Zrcali MainViewModel: profil posla je trajno stanje, njegova promjena prlja projekt.
        _job.NestingProfileChanged += (_, _) => _session.MarkDirty();

        _nfp = new NfpStrategija();
        _nesting = new NestingViewModel(
            _job,
            arrange: new SheetArrangeStrategyProvider([new RowSheetArrangeStrategy(), _nfp]),
            nfpBuilder: new PreparedNfpSetBuilder(new LaznaGeometrija(), new LaznaKolizija()));

        _job.LoadDocument(new ProjectDocument
        {
            Name = "Test",
            Parts = [part],
            Sheets = [stock],
            NestingProfile = profil ?? NestingProfile.Default,
        });

        _nesting.OpenSheetFor(_nesting.Groups[0], stock);
        _nesting.PlaceOnOpenSheet(_nesting.OpenSheetParts[0]);
        _nesting.PlaceOnOpenSheet(_nesting.OpenSheetParts[0]);
        NamjernoNepravilno(_job, _nesting);   // prije Reset-a: pomaknuti raspored je polazno stanje povijesti

        // Koordinator se veže TEK SADA i resetira: polazno stanje povijesti je „komadi su složeni".
        _undo = new UndoRedoService();
        _coordinator = new UndoCoordinator(_undo, _job, _session, Capture, Apply);
        _coordinator.Reset();
        _session.MarkClean();
    }

    private ProjectDocument Capture() => _job.ToDocument(new ProjectDocument { Name = _job.ProjectName });

    private void Apply(ProjectDocument document)
    {
        _session.Update(document);
        _job.LoadDocument(document);
    }

    private static IReadOnlyList<Contour> Kvadrat()
    {
        var entities = new[]
        {
            new ImportedEntity(
            [
                new LineSeg(new Point2(0, 0), new Point2(100, 0)),
                new LineSeg(new Point2(100, 0), new Point2(100, 100)),
                new LineSeg(new Point2(100, 100), new Point2(0, 100)),
                new LineSeg(new Point2(0, 100), new Point2(0, 0)),
            ], "0", "TEST", null),
        };

        return new ContourClassifier().Classify(
            new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours);
    }

    /// <summary>NFP dvojnik: provjerava ugovor, broji pozive, rezultat daje pravi Row.</summary>
    private sealed class NfpStrategija : INfpSheetArrangeStrategy
    {
        public const string StrategyId = "test.nfp";

        private readonly RowSheetArrangeStrategy _row = new();

        public int Poziva { get; private set; }

        public string Id => StrategyId;

        public string DisplayName => "Testni NFP";

        public SheetArrangeResult Arrange(SheetArrangeInput input)
            => throw new InvalidOperationException("NFP bez pripreme.");

        public SheetArrangeResult Arrange(SheetArrangeInput input, PreparedNfpSet prepared)
            => throw new InvalidOperationException("N5.10: VM mora predati izvor NFP-ova, ne pripremljeni skup.");

        /// <summary>N5.10 (harness, B): VM predaje izvor; tvrdnje testova se ne mijenjaju.</summary>
        public SheetArrangeResult Arrange(
            SheetArrangeInput input,
            INfpProvider provider,
            IProgress<SheetArrangeProgress>? progress,
            CancellationToken cancellationToken)
        {
            NfpArrangeContract.EnsureValid(input, provider);
            Poziva++;
            return _row.Arrange(input);
        }
    }

    private sealed class LaznaGeometrija : INestingGeometryService
    {
        public NestingPolygon? Resolve(Part part, IReadOnlyList<ProjectDxfSource> dxfSources, NestingGeometryOptions options)
            => throw new InvalidOperationException("Ne smije se zvati.");

        public NestingOutlineResult FromContours(Guid partId, IReadOnlyList<Contour> contours, double rotationDegrees, NestingGeometryOptions options)
        {
            var kut = ((rotationDegrees % 360.0) + 360.0) % 360.0;
            Point2[] obris = [new(0, 0), new(10, 0), new(10, 10), new(0, 10)];
            return NestingOutlineResult.Outline(new NestingPolygon
            {
                PartId = partId,
                Outline = obris,
                Bounds = Aabb.FromPoints(obris),
                Key = new NestingGeometryKey(
                    new NestingGeometryFingerprint(FormattableString.Invariant($"{partId}")),
                    kut,
                    options.SpacingBetweenPartsMm,
                    options.TessellationToleranceMm),
            });
        }
    }

    private sealed class LaznaKolizija : INestingCollisionService
    {
        public NfpRegion GetForbiddenTranslations(NestingPolygon stationary, NestingPolygon moving)
        {
            Point2[] obris = [new(-10, -10), new(10, -10), new(10, 10), new(-10, 10)];
            return new NfpRegion
            {
                Stationary = stationary.Key,
                Moving = moving.Key,
                Outline = obris,
                Bounds = Aabb.FromPoints(obris),
            };
        }
    }

    /// <summary>
    /// N5.3: ručni smještaj (<c>PlaceOnOpenSheet</c>) sada koristi marginu i razmak iz profila, pa za jednake
    /// komade daje ISTI raspored kao Row — raspoređivač bi vratio <c>NoChange</c>. Ovi testovi trebaju početni
    /// raspored koji raspoređivač MIJENJA, pa se komadi namjerno pomaknu (+40, +30) — kroz raspored posla
    /// (autoritet), ne kroz kopiju lima. Provjere testova se time ne mijenjaju.
    /// </summary>
    private static void NamjernoNepravilno(JobViewModel job, NestingViewModel nesting)
    {
        if (job.NestingLayout is not { } layout || nesting.OpenSheet is not { } open || open.Placements.Count == 0)
        {
            return;
        }

        job.NestingLayout = layout with
        {
            Sheets = [.. layout.Sheets.Select(s => s.Id != open.Id ? s : s with
            {
                Placements = [.. s.Placements.Select(p => p with
                {
                    Position = new Point2(p.Position.X + 40.0, p.Position.Y + 30.0),
                    BoundingBox = new Aabb(
                        p.BoundingBox.MinX + 40.0, p.BoundingBox.MinY + 30.0,
                        p.BoundingBox.MaxX + 40.0, p.BoundingBox.MaxY + 30.0),
                })],
            })],
        };
        nesting.Refresh();
    }
}
