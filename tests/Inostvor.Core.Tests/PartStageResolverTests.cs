using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-016: faza dijela je IZVEDENA iz (Part, PartResult?), determinističko preslikavanje.
/// Odluka se temelji na eksplicitnom <see cref="PartResult.HasToolpath"/>, ne na Toolpaths.Count.
/// </summary>
public sealed class PartStageResolverTests
{
    private readonly PartStageResolver _resolver = new();

    private static Part Part(bool withTechnology) => new()
    {
        Name = "P",
        Source = PartSource.FromShape("x", new Dictionary<string, double>()),
        Technology = withTechnology ? TechnologySettings.Default : null,
    };

    private static PartResult Result(bool hasToolpath, params ValidationIssue[] issues) => new()
    {
        PartId = Guid.NewGuid(),
        Validation = new ValidationReport(issues),
        Contours = [],
        Review = [],
        Toolpaths = [],
        HasToolpath = hasToolpath,
    };

    [Fact]
    public void BezRezultata_JeDraft()
        => _resolver.Resolve(Part(withTechnology: false), null).ShouldBe(PartStage.Draft);

    [Fact]
    public void GeometrijaBezTehnologije_JeGeometryReady()
        => _resolver.Resolve(Part(withTechnology: false), Result(hasToolpath: false))
            .ShouldBe(PartStage.GeometryReady);

    [Fact]
    public void TehnologijaBezPutanje_JeAwaitingToolpath()
        => _resolver.Resolve(Part(withTechnology: true), Result(hasToolpath: false))
            .ShouldBe(PartStage.AwaitingToolpath);

    [Fact]
    public void TehnologijaIPutanja_JeToolpathReady()
        => _resolver.Resolve(Part(withTechnology: true), Result(hasToolpath: true))
            .ShouldBe(PartStage.ToolpathReady);

    [Fact]
    public void GreskaValidacije_JeError_NadjacavaFazu()
    {
        var error = new ValidationIssue(ValidationSeverity.Error, "OPEN_CONTOUR", "greška");

        _resolver.Resolve(Part(withTechnology: true), Result(hasToolpath: true, error))
            .ShouldBe(PartStage.Error);
    }

    // ---- Nalaz 7.3a: kompatibilnost snimke s klasifikacijom (ADR-033/034) ----

    /// <summary>Dio kakav nastane primjenom profila: proveniencija bilježi klasifikaciju u trenutku primjene.</summary>
    private static Part Applied(double thicknessAtApply, double currentThickness, string material = "Čelik") => new()
    {
        Name = "P",
        Source = PartSource.FromShape("x", new Dictionary<string, double>()),
        Material = material,
        ThicknessMm = currentThickness,
        Technology = TechnologySettings.Default,
        TechnologyProvenance = new TechnologyProvenance
        {
            ProfileId = Guid.NewGuid(),
            ProfileNameAtApply = "Čelik-2mm",
            ProfileVersion = 1,
            AppliedAtUtc = DateTime.UtcNow,
            MaterialAtApply = material,
            ThicknessMmAtApply = thicknessAtApply,
        },
    };

    /// <summary>
    /// JEZGRA 7.3a: dio je dobio tehnologiju na 2 mm, pa mu je debljina promijenjena na 8 mm. Putanja u
    /// rezultatu i dalje postoji (izračunata je s parametrima za 2 mm), ali dio NIJE spreman za rez.
    ///
    /// Prije popravka faza je bila <see cref="PartStage.ToolpathReady"/> → badge u stablu, galerija i Properties
    /// tvrdili su „Spremno za rez" dok je Single Part istovremeno blokirao izvoz.
    /// </summary>
    [Fact]
    public void NekompatibilnaSnimka_JeAwaitingToolpath()
        => _resolver.Resolve(Applied(thicknessAtApply: 2.0, currentThickness: 8.0), Result(hasToolpath: true))
            .ShouldBe(PartStage.AwaitingToolpath);

    [Fact]
    public void NekompatibilanMaterijal_JeAwaitingToolpath()
    {
        var part = Applied(2.0, 2.0) with { Material = "Aluminij" }; // proveniencija pamti „Čelik"

        _resolver.Resolve(part, Result(hasToolpath: true)).ShouldBe(PartStage.AwaitingToolpath);
    }

    [Fact]
    public void KompatibilnaSnimka_OstajeToolpathReady()
        => _resolver.Resolve(Applied(thicknessAtApply: 2.0, currentThickness: 2.0), Result(hasToolpath: true))
            .ShouldBe(PartStage.ToolpathReady);

    /// <summary>
    /// Legacy: dio s tehnologijom ali BEZ proveniencije (stariji projekti). <c>TechnologyCompatibility</c> ga
    /// namjerno ne blokira — nema s čime usporediti. Ovaj test čuva da 7.3a ne obori postojeće projekte.
    /// </summary>
    [Fact]
    public void BezProveniencije_OstajeToolpathReady()
        => _resolver.Resolve(Part(withTechnology: true), Result(hasToolpath: true))
            .ShouldBe(PartStage.ToolpathReady);

    /// <summary>Greška validacije i dalje nadjačava — kompatibilnost je ispod nje u redoslijedu odluka.</summary>
    [Fact]
    public void GreskaNadjacavaINekompatibilnost()
    {
        var error = new ValidationIssue(ValidationSeverity.Error, "OPEN_CONTOUR", "greška");

        _resolver.Resolve(Applied(2.0, 8.0), Result(hasToolpath: true, error)).ShouldBe(PartStage.Error);
    }
}
