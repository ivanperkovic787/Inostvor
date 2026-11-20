using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Services;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>Prekidači rotacija rasporeda: profil posla, barem jedna rotacija, Undo.</summary>
public sealed class NestingRotationToggleTests
{
    private static (JobViewModel Job, NestingViewModel Nesting) Build()
    {
        var processor = Substitute.For<IJobProcessor>();
        processor.Process(Arg.Any<ProjectDocument>()).Returns(new JobResult { Parts = [] });
        var catalog = Substitute.For<IShapeTemplateCatalog>();
        catalog.Templates.Returns([]);
        var technologies = Substitute.For<ITechnologyRepository>();
        technologies.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });

        var job = new JobViewModel(
            processor, catalog, technologies, report,
            Substitute.For<IFileHashService>(), new PartStageResolver());
        job.LoadDocument(new ProjectDocument { Name = "T" });

        var nesting = new NestingViewModel(
            job, sheetDialog: null, composer: new SheetProgramComposer(new ToolpathTransformService()));
        return (job, nesting);
    }

    [Fact]
    public void Zadano_su_dopustene_0_90_i_180()
    {
        var (_, n) = Build();

        n.Rotation0.ShouldBeTrue();
        n.Rotation90.ShouldBeTrue();
        n.Rotation180.ShouldBeTrue();
        n.Rotation270.ShouldBeFalse();
    }

    [Fact]
    public void Ukljucivanje_270_mijenja_profil_sortirano()
    {
        var (job, n) = Build();

        n.Rotation270 = true;

        n.Rotation270.ShouldBeTrue();
        job.NestingProfile.AllowedRotations.ShouldBe([0, 90, 180, 270]);
    }

    [Fact]
    public void Posljednja_rotacija_se_ne_moze_iskljuciti()
    {
        var (job, n) = Build();
        n.Rotation90 = false;
        n.Rotation180 = false;

        n.Rotation0 = false;

        n.Rotation0.ShouldBeTrue();
        job.NestingProfile.AllowedRotations.ShouldBe([0]);
    }
}
