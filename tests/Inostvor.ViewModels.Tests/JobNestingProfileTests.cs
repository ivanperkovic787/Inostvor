using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Services;
using Inostvor.ViewModels;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// N5.2b-1 — nesting profil mora preživjeti put kroz <see cref="JobViewModel"/>.
///
/// <para>Dosad nije: <c>ProjectDocument.NestingProfile</c> je postojao, ali ga ni <c>LoadDocument</c> nije
/// čitao ni <c>ToDocument</c> pisao. Zato nesting UI nije imao odakle uzeti razmak i dopuštene rotacije,
/// a ne zato što ih je ignorirao — razlika je bitna, jer bez profila automatski raspored nema ulaz.</para>
///
/// <para>Isti razred kvara koji je N2b-1 imao s <c>NestingLayout</c>: polje u modelu postoji, nitko ga ne
/// prenosi, i tiho se izgubi pri spremanju.</para>
/// </summary>
public sealed class JobNestingProfileTests
{
    private static readonly int[] SamoNula = [0];

    [Fact]
    public void Profil_PrezivljavaLoadDocument()
    {
        var job = Job();
        var profil = Profil();

        job.LoadDocument(new ProjectDocument { Name = "posao", NestingProfile = profil });

        job.NestingProfile.Id.ShouldBe(profil.Id);
        job.NestingProfile.MarginFromEdge.ShouldBe(12.5);
        job.NestingProfile.SpacingBetweenParts.ShouldBe(7.5);
        job.NestingProfile.AllowedRotations.ShouldBe(SamoNula);
    }

    /// <summary>
    /// KLJUČNI test: baza za <c>ToDocument</c> je SVJEŽ dokument, ne učitani.
    ///
    /// <para>Taj put postoji u aplikaciji (<c>ToDocument(new ProjectDocument { Name = … })</c>), i bez
    /// eksplicitnog prenošenja profil bi se tada tiho vratio na default — dakle spremanje bi pojelo
    /// korisnikove postavke rasporeda.</para>
    /// </summary>
    [Fact]
    public void Profil_PrezivljavaRoundTrip_IKrozSvjezuBazu()
    {
        var job = Job();
        var profil = Profil();

        job.LoadDocument(new ProjectDocument { Name = "posao", NestingProfile = profil });
        var spremljen = job.ToDocument(new ProjectDocument { Name = "posao" });

        spremljen.NestingProfile.Id.ShouldBe(profil.Id);
        spremljen.NestingProfile.SpacingBetweenParts.ShouldBe(7.5);
    }

    /// <summary>
    /// Stariji dokument bez profila.
    ///
    /// <para>U modelu stanje „nema profila" NE POSTOJI: <c>ProjectDocument.NestingProfile</c> je nenullable s
    /// početnom vrijednošću <see cref="NestingProfile.Default"/>. Zato migracija nije potrebna, a ovaj test
    /// tu činjenicu zaključava — da se pretpostavka o potrebnoj migraciji ne vrati.</para>
    /// </summary>
    [Fact]
    public void DokumentBezProfila_DobivaDefault()
    {
        var job = Job();

        job.LoadDocument(new ProjectDocument { Name = "stari" });

        job.NestingProfile.StrategyId.ShouldBe(NestingProfile.Default.StrategyId);
        job.NestingProfile.MarginFromEdge.ShouldBe(NestingProfile.Default.MarginFromEdge);
        job.NestingProfile.SpacingBetweenParts.ShouldBe(NestingProfile.Default.SpacingBetweenParts);
    }

    [Fact]
    public void PrijeUcitavanja_ProfilJeDefault()
        => Job().NestingProfile.SpacingBetweenParts.ShouldBe(NestingProfile.Default.SpacingBetweenParts);

    // ---- Graditelji ---------------------------------------------------------------------------------

    private static NestingProfile Profil()
        => new()
        {
            Name = "Gusto",
            MarginFromEdge = 12.5,
            SpacingBetweenParts = 7.5,
            AllowedRotations = SamoNula,
        };

    private static JobViewModel Job()
    {
        // Prazan rezultat: ovi testovi ne dodaju ni jedan dio, pa obrada nije predmet. Graditi
        // `JobPartResult` po dijelu značilo bi vezati test na oblik `PartResult` bez ikakve koristi.
        var processor = Substitute.For<IJobProcessor>();
        processor.Process(Arg.Any<ProjectDocument>()).Returns(new JobResult { Parts = [] });

        var catalog = Substitute.For<IShapeTemplateCatalog>();
        catalog.Templates.Returns([]);

        var technologies = Substitute.For<ITechnologyRepository>();
        technologies.GetAll().Returns([]);

        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });

        var hash = Substitute.For<IFileHashService>();

        return new JobViewModel(processor, catalog, technologies, report, hash, new PartStageResolver());
    }
}
