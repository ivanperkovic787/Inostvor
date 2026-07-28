using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// Orkestracija nestinga (ADR-011 korak 3): NestingService razriješi strategiju iz profila i
/// pozove je s otiscima dijelova. Fakeovi izoliraju orkestraciju (nepoznata strategija baca;
/// bez dijelova prazan raspored s ispravnim profilom).
/// </summary>
public sealed class NestingServiceTests
{
    private sealed class FakeResolver : IPartGeometryResolver
    {
        public IReadOnlyList<ImportedEntity> Resolve(PartSource source, IReadOnlyList<ProjectDxfSource> dxfSources) => [];
    }

    private sealed class FakePipeline : IGeometryPipeline
    {
        public GeometryPipelineResult Process(IReadOnlyList<ImportedEntity> entities, ContourBuildSettings settings)
            => new([], [], new ValidationReport([]));
    }

    private static NestingService Service(params INestingStrategy[] strategies)
        => new(new FakeResolver(), new FakePipeline(), new NestingStrategyProvider(strategies));

    [Fact]
    public void NepoznataStrategija_Baca()
    {
        var project = new ProjectDocument
        {
            Name = "P",
            NestingProfile = NestingProfile.Default with { StrategyId = "nepostoji" },
        };

        Should.Throw<InvalidOperationException>(() => Service(new ShelfNestingStrategy()).Nest(project));
    }

    [Fact]
    public void BezDijelova_PrazanRaspored_TocanProfil()
    {
        var project = new ProjectDocument { Name = "P" }; // default profil = shelf, bez dijelova

        var layout = Service(new ShelfNestingStrategy()).Nest(project);

        layout.Sheets.ShouldBeEmpty();
        layout.Unplaced.ShouldBeEmpty();
        layout.NestingProfileId.ShouldBe(project.NestingProfile.Id);
    }
}
