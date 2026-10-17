using Inostvor.Cam.Fitting;
using Inostvor.Cam.Generation;
using Inostvor.Cam.Leads;
using Inostvor.Cam.Offset;
using Inostvor.Cam.Review;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Geometry.Contours;
using Inostvor.Geometry.Rules;
using Inostvor.Geometry.Validation;
using Inostvor.Import.NetDxf;
using Inostvor.Post;
using Inostvor.Post.Plugins;

namespace Inostvor.Integration.Tests;

/// <summary>Rezultat punog lanca za jednu DXF datoteku.</summary>
internal sealed record ChainResult(
    ImportResult Import,
    IReadOnlyList<Contour> Contours,
    ValidationReport Report,
    IReadOnlyList<ManufacturingFinding> Review,
    IReadOnlyList<ManufacturingFinding> LeadFindings,
    ToolpathProgram Program,
    string GCode);

/// <summary>
/// PUNI produkcijski lanac (import → konture → klasifikacija → validacija →
/// putanja → G-kod) sastavljen od ISTIH implementacija koje aplikacija
/// registrira kroz AddInostvorX() — bez mockova. Integracijski testovi nad
/// stvarnim proizvodnim DXF-ovima (tests/TestData/ByVendor) voze ovaj lanac.
/// </summary>
internal static class IntegrationChain
{
    /// <summary>Pronalazi tests/TestData penjanjem do korijena repozitorija (Inostvor.sln).</summary>
    private static readonly Lazy<string> TestDataRoot = new(() =>
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Inostvor.sln")))
            {
                return Path.Combine(dir.FullName, "tests", "TestData");
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException(
            "Korijen repozitorija (Inostvor.sln) nije pronađen iznad " + AppContext.BaseDirectory);
    });

    public static string ByVendor(string fileName)
        => Path.Combine(TestDataRoot.Value, "ByVendor", fileName);

    public static ImportResult ImportFile(string path)
        => new NetDxfImporter().Import(path);

    /// <summary>Puni lanac s tehnologijom aplikacijskog defaulta (isto što korisnik dobije bez podešavanja).</summary>
    public static ChainResult RunFull(string path) => RunFull(path, TechnologySettings.Default);

    public static ChainResult RunFull(string path, TechnologySettings technology) => RunFull(path, technology, null);

    /// <summary>R3-E (E-T6): isti lanac kroz zadani importer (npr. usmjerivač s DWG-om); <c>null</c> = netDxf kao prije.</summary>
    public static ChainResult RunFull(string path, TechnologySettings technology, Inostvor.Core.Abstractions.IDxfImporter? importer)
    {
        var import = importer?.Import(path) ?? ImportFile(path);
        if (!import.Success)
        {
            throw new InvalidOperationException("Import neočekivano neuspješan: " + import.Error);
        }

        var builder = new ContourBuilder();
        var classifier = new ContourClassifier();
        var built = builder.Build(import.Entities, ContourBuildSettings.Default);
        var contours = classifier.Classify(built.Contours);

        var validator = new ToolpathValidator(
        [
            new OpenContourRule(),
            new JoinedGapsRule(),
            new SelfIntersectionRule(),
            new DuplicateGeometryRule(),
        ]);
        var report = validator.Validate(new ValidationContext(contours, built.Joins, ContourBuildSettings.Default));

        // Manufacturing Review (ADR-007) — isti kerf servis kao generator.
        var review = new KerfTopologyReviewer(new KerfOffsetService()).Review(contours, technology);

        var generator = new ToolpathGenerator(
            new KerfOffsetService(),
            new ArcFitter(),
            new OvercutService(),
            new CutOrderStrategyProvider([new DefaultCutOrderStrategy(), new NearestNeighborCutOrderStrategy()]));
        var program = generator.Generate(contours, technology);

        var leadFindings = new LeadDiagnostics().Analyze(program, technology, contours);

        var plugin = new Mach3PostPlugin();
        var gcode = plugin.Create(plugin.DefaultDialect, BuiltInMachineProfiles.Uc300EthPlasma)
            .Generate(program).GCode;

        return new ChainResult(import, contours, report, review, leadFindings, program, gcode);
    }
}
