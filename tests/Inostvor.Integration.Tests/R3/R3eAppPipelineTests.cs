using System.Security.Cryptography;
using Inostvor.Cam.Fitting;
using Inostvor.Cam.Generation;
using Inostvor.Cam.Offset;
using Inostvor.Cam.Review;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Inostvor.Data;
using Inostvor.Geometry.Contours;
using Inostvor.Geometry.Rules;
using Inostvor.Geometry.Shapes;
using Inostvor.Geometry.Validation;
using Inostvor.Import.AcadSharp;
using Inostvor.Import.NetDxf;
using Inostvor.Sdk;
using Inostvor.Sdk.Import;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests.R3;

/// <summary>
/// R3-E E2 (docs/design/R3-DWG-PLAN.md §16.6, §16.10): DWG kroz STVARNI aplikacijski lanac.
/// E-T6 DWG → <see cref="PartProcessor"/> (resolver + pipeline + generator) → <see cref="Part"/> s tehnologijom i
/// G-kodom, jednako DXF paru; E-T7 spremanje i ponovno otvaranje <c>.ino</c> projekta s DWG izvorom (pravi
/// <c>ProjectStore</c>), izvornik netaknut; E-T8 nepodržano — razlog i sažetak SVIH preskočenih entiteta u logu pri svakom
/// uvozu, uključujući ponovnu obradu. R3-D15: DWG elipse kroz isti lanac kao DXF (E-T6); primjer nepodržanog entiteta za
/// E-T8 je stari (3D) POLYLINE iz DWG-a (polyline3D_2018.dwg, 3DPOLY), jer ELLIPSE više nije nepodržan.
/// </summary>
public sealed class R3eAppPipelineTests
{
    private static string Dopuna(string name) => Path.Combine(IntegrationChain.ByVendor("dwg dopuna"), name);

    private static ImportRouter Router(ILogger? logger = null) => new([new NetDxfImportPlugin(), new AcadSharpImportPlugin()], logger);

    private static readonly TechnologySettings Technology =
        TechnologySettings.Default with { KerfWidth = 1.5, LeadInStyle = LeadStyle.Arc, LeadInLength = 4.0 };

    private static PartProcessor BuildProcessor(IDxfImporter importer)
        => new(
            new PartGeometryResolver(importer, new ShapeTemplateCatalog(Array.Empty<IShapeTemplate>())),
            new GeometryPipeline(
                new ContourBuilder(),
                new ContourClassifier(),
                new ToolpathValidator([new OpenContourRule(), new JoinedGapsRule(), new SelfIntersectionRule(), new DuplicateGeometryRule()])),
            new ToolpathGenerator(
                new KerfOffsetService(),
                new ArcFitter(),
                new OvercutService(),
                new CutOrderStrategyProvider([new DefaultCutOrderStrategy()])),
            [new KerfTopologyReviewer(new KerfOffsetService())],
            new LeadDiagnostics());

    private static (Part Part, ProjectDxfSource Source) PartFrom(string path)
    {
        var source = ProjectDxfSource.Create(Path.GetFileName(path), path, Sha(path));
        var part = new Part
        {
            Name = Path.GetFileNameWithoutExtension(path),
            Source = PartSource.FromDxf(source.Id),
            Material = "S235",
            ThicknessMm = 3.0,
            Technology = Technology,
        };
        return (part, source);
    }

    // ------------------------------------------------------------------ E-T6

    [Theory]
    [InlineData("insert_scale2_rot90")]
    [InlineData("N2_mjesovito")]
    [InlineData("S1_Closed")]
    [InlineData("ellipse_full")]
    [InlineData("ellipse_arc")]
    [InlineData("LUBANJA_sub_200x190_no_regions")]
    public void ET6_DwgKrozStvarniLanac_PartTehnologijaGKod_KaoDxfPar(string name)
    {
        var router = Router();
        var processor = BuildProcessor(router);
        var dwgPath = Dopuna(name + ".dwg");
        var shaBefore = Sha(dwgPath);

        var (dwgPart, dwgSource) = PartFrom(dwgPath);
        var (dxfPart, dxfSource) = PartFrom(Dopuna(name + ".dxf"));
        var dwg = processor.Process(dwgPart, [dwgSource]);
        var dxf = processor.Process(dxfPart, [dxfSource]);

        dwg.PartId.ShouldBe(dwgPart.Id);
        dwg.HasToolpath.ShouldBeTrue();
        dwg.Contours.ShouldNotBeEmpty();
        foreach (var kind in new[] { ContourKind.Outer, ContourKind.Hole, ContourKind.Open })
        {
            dwg.Contours.Count(c => c.Kind == kind).ShouldBe(dxf.Contours.Count(c => c.Kind == kind), kind.ToString());
        }

        dwg.Toolpaths.Sum(t => t.Program.Sequences.Count).ShouldBe(dxf.Toolpaths.Sum(t => t.Program.Sequences.Count));

        // G-kod kroz isti postprocesor kao ostali integracijski testovi.
        var dwgChain = IntegrationChain.RunFull(dwgPath, Technology, router);
        var dxfChain = IntegrationChain.RunFull(Dopuna(name + ".dxf"), Technology, router);
        dwgChain.GCode.ShouldNotBeNullOrWhiteSpace();
        dwgChain.Program.Sequences.Count.ShouldBe(dxfChain.Program.Sequences.Count);
        Lines(dwgChain.GCode).ShouldBe(Lines(dxfChain.GCode));

        Sha(dwgPath).ShouldBe(shaBefore, "izvorni DWG promijenjen");
    }

    // ------------------------------------------------------------------ E-T7

    [Fact]
    public async Task ET7_ProjektSDwgIzvorom_SpremiOtvori_FormatIdentitetGeometrijaSacuvani()
    {
        var original = Dopuna("insert_scale2_rot90.dwg");
        var originalSha = Sha(original);
        var temp = Path.Combine(Path.GetTempPath(), "inostvor-r3e2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var copy = Path.Combine(temp, "Nosac.DWG"); // velika slova ekstenzije kroz cijeli tok
            File.Copy(original, copy);

            using (var provider = new ServiceCollection()
                .AddInostvorData(Path.Combine(temp, "app"))
                .AddInostvorImport()
                .AddInostvorDwgImport()
                .BuildServiceProvider())
            {
                var store = provider.GetRequiredService<IProjectStore>();
                var router = provider.GetRequiredService<ImportRouter>();
                provider.GetRequiredService<IImportIdentityProvider>().ShouldBeSameAs(router);

                var (part, source) = PartFrom(copy);
                part = part with { Provenance = new GeometryProvenance { OriginalPath = original, Format = "DWG", Sha256 = originalSha } };
                var document = new ProjectDocument { Name = "R3-E2", DxfSources = [source], Parts = [part] };
                var ino = Path.Combine(temp, "r3e2.ino");

                await store.SaveAsync(document, ino);
                var loaded = await store.LoadAsync(ino);

                var loadedSource = loaded.Document.DxfSources.ShouldHaveSingleItem();
                loadedSource.FileName.ShouldBe("Nosac.DWG");
                Path.GetExtension(loadedSource.SourcePath).ShouldBe(".DWG");
                File.Exists(loadedSource.SourcePath).ShouldBeTrue();
                Sha(loadedSource.SourcePath).ShouldBe(originalSha);

                var loadedPart = loaded.Document.Parts.ShouldHaveSingleItem();
                loadedPart.Provenance!.Format.ShouldBe("DWG");
                router.GetIdentity(loadedSource).Canonical().ShouldBe("import=DWG:ACadSharp.a2@r5+3.8.0");
                CacheKey.ComputeInputHash([loadedSource], Technology, router)
                    .ShouldNotBe(CacheKey.ComputeInputHash([loadedSource with { FileName = "Nosac.dxf" }], Technology, router));

                var processor = BuildProcessor(router);
                var before = processor.Process(part, [source]);
                var after = processor.Process(loadedPart, loaded.Document.DxfSources);
                Signature(after.Contours).ShouldBe(Signature(before.Contours));
                after.HasToolpath.ShouldBeTrue();
            }
        }
        finally
        {
            TryDelete(temp);
        }

        Sha(original).ShouldBe(originalSha, "izvorni DWG promijenjen");
    }

    // ------------------------------------------------------------------ E-T8

    /// <summary>
    /// R3-D21: DWG s nepodržanim entitetom (stari 3D POLYLINE, polyline3D_2018.dwg) — uvoz uspijeva, entitet se ne aproksimira, a razlog i
    /// sažetak su u logu pri PRVOM uvozu i pri svakoj PONOVNOJ obradi (resolver dijela zove usmjerivač iznova).
    /// R3-D15: prije je primjer bio ellipse_full.dwg; elipsa se sada uvozi (E-T6, T-C2).
    /// </summary>
    [Fact]
    public void ET8_NepodrzanoIzDwga_RazlogUSazetkuPriSvakojObradi_BezZamjenskeGeometrije()
    {
        var log = new ListLogger();
        var router = Router(log);
        var path = Dopuna("polyline3D_2018.dwg");

        var first = router.Import(path);
        first.Success.ShouldBeTrue(first.Error);
        first.Entities.ShouldNotContain(e => e.SourceType.Contains("POLYLINE", StringComparison.OrdinalIgnoreCase) && !e.SourceType.Contains("LWPOLYLINE", StringComparison.OrdinalIgnoreCase));
        var skipped = ImportWarningSummary.CountSkipped(first);
        skipped.ShouldBeGreaterThan(0);

        var (part, source) = PartFrom(path);
        var resolver = new PartGeometryResolver(router, new ShapeTemplateCatalog(Array.Empty<IShapeTemplate>()));
        _ = resolver.Resolve(part.Source, [source]);
        _ = resolver.Resolve(part.Source, [source]);

        log.Messages.Count(m => m.Contains("polyline3D_2018.dwg: preskočeno entiteta: " + skipped, StringComparison.Ordinal)).ShouldBe(3);
        log.Messages.Count(m => m.Contains("[UNSUPPORTED_ENTITY]", StringComparison.Ordinal)
            && m.Contains("stari POLYLINE iz DWG-a, neprovjereno", StringComparison.Ordinal)).ShouldBe(3);
    }

    /// <summary>R3-D21: sažetak broji SVE preskočene (ne samo prvih 20) i čuva razlog po grupi.</summary>
    [Fact]
    public void ET8_SazetakBrojiSvePreskocene_ViseOd20()
    {
        var log = new ListLogger();
        var router = new ImportRouter([new ManyWarningsPlugin(25)], log);
        var result = router.Import("x.many");

        ImportWarningSummary.CountSkipped(result).ShouldBe(25);
        ImportWarningSummary.IsTruncated(result).ShouldBeFalse();
        log.Messages.ShouldContain(m => m.Contains("x.many: preskočeno entiteta: 25", StringComparison.Ordinal));
        log.Messages.ShouldContain(m => m.Contains("25× [UNSUPPORTED_ENTITY] razlog A", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ pomoćno

    private static string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static int Lines(string text) => text.Split('\n').Length;

    private static string Signature(IReadOnlyList<Contour> contours)
        => string.Join("|", contours.Select(c => c.Kind + ":" + c.SegmentCount + ":" + FormattableString.Invariant($"{c.Length:R}")));

    private static void TryDelete(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
            // Privremena mapa testa; zaključana datoteka (SQLite pool) ne smije srušiti test.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class ListLogger : ILogger
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Messages)
            {
                Messages.Add(formatter(state, exception));
            }
        }
    }

    private sealed class ManyWarningsPlugin(int count) : IImportPlugin, IImportIdentitySource
    {
        public string Id => "test.many";

        public string Name => "test.many";

        public Version Version => new(1, 0, 0);

        public IReadOnlyList<string> FileExtensions { get; } = [".many"];

        public void Initialize(IPluginHost host)
        {
        }

        public IDxfImporter CreateImporter() => new ManyWarningsImporter(count);

        public IImportIdentityProvider CreateIdentityProvider() => new FixedIdentity();
    }

    private sealed class ManyWarningsImporter(int count) : IDxfImporter
    {
        public string Name => "test.many";

        public ImportResult Import(string filePath)
            => ImportResult.Ok(
                [],
                Enumerable.Range(0, count).Select(i => new ImportWarning(ImportWarningCodes.UnsupportedEntity, "razlog A", i.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToList(),
                "Millimeters",
                1.0,
                []);
    }

    private sealed class FixedIdentity : IImportIdentityProvider
    {
        public ImportIdentity GetIdentity(ProjectDxfSource source) => new("TEST", "many", 1, "0.0.1");
    }
}
