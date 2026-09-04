using System;
using System.Collections.Generic;
using System.Linq;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// ADR-045 A-8.3.6e: <c>IsTechnologyStale</c> je IZVEDEN iz biblioteke tehnologija, koja se mijenja u DRUGOM panelu
/// (npr. primjenom Path Rules na tehnologiju). Bez pretplate na <see cref="ITechnologyRepository.Changed"/> getter
/// se nikad ne pročita ponovno, pa upozorenje „Primijeni ponovno" ostane nevidljivo — što je smoke i pokazao.
///
/// Isti razred greške već je popravljen na karici Biblioteka → Tehnologija; ovo je karika Tehnologija → Dio.
/// </summary>
public sealed class TechnologyStaleNotificationTests
{
    private sealed class FakeTechRepo : ITechnologyRepository
    {
        private readonly Dictionary<Guid, TechnologyEntry> _store = [];
        public event EventHandler? Changed;
        public IReadOnlyList<TechnologyEntry> GetAll() => _store.Values.OrderBy(e => e.Name).ToList();
        public void Save(TechnologyEntry entry) { _store[entry.Id] = entry; Changed?.Invoke(this, EventArgs.Empty); }
        public void Delete(Guid id) { _store.Remove(id); Changed?.Invoke(this, EventArgs.Empty); }
    }

    private static ConditionRuleDef Rule(double maxSize, double feed)
        => new() { Kind = ContourKind.Hole, MaxSize = maxSize, FeedFactor = feed };

    private static TechnologyEntry Technology(string name = "Aluminij 2 mm", PathRuleSet? rules = null)
        => new()
        {
            Name = name,
            Material = "Aluminij",
            ThicknessMm = 2.0,
            Settings = TechnologySettings.Default with { PathRules = rules ?? PathRuleSet.Empty },
        };

    private static JobViewModel Job(ITechnologyRepository technologies)
    {
        var jobProcessor = Substitute.For<IJobProcessor>();
        jobProcessor.Process(Arg.Any<ProjectDocument>()).Returns(ci => new JobResult
        {
            Parts = ci.Arg<ProjectDocument>().Parts
                .Select(p => new JobPartResult
                {
                    Part = p,
                    Result = new PartResult { PartId = p.Id, Validation = new ValidationReport([]) },
                })
                .ToList(),
        });

        var catalog = Substitute.For<IShapeTemplateCatalog>();
        catalog.Templates.Returns([]);

        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });

        var hash = Substitute.For<IFileHashService>();
        hash.HashFile(Arg.Any<string>()).Returns(ci => ci.Arg<string>());

        return new JobViewModel(jobProcessor, catalog, technologies, report, hash, new PartStageResolver());
    }

    /// <summary>Dio s primijenjenom tehnologijom — polazište za sve provjere.</summary>
    private static (JobViewModel Job, PartItemViewModel Part, TechnologyEntry Tech) Ready(FakeTechRepo repo)
    {
        var tech = Technology();
        repo.Save(tech);

        var job = Job(repo);
        var part = job.AddDxfPart(@"C:\parts\Nosac.dxf");
        part.ApplyTechnology(tech);

        return (job, part, tech);
    }

    // ---- Jezgra: izmjena tehnologije u biblioteci mora OSVIJESTITI dio ----

    [Fact]
    public void IzmjenaTehnologije_CiniDioZastarjelim()
    {
        var repo = new FakeTechRepo();
        var (_, part, tech) = Ready(repo);
        part.IsTechnologyStale.ShouldBeFalse(); // preduvjet: snapshot je svjež

        // Netko je u drugom panelu primijenio Path Rules na tu tehnologiju.
        repo.Save(tech with
        {
            Settings = tech.Settings with
            {
                PathRules = new PathRuleSet { Name = "Male rupe", Rules = [Rule(15, 0.6)] },
            },
        });

        part.IsTechnologyStale.ShouldBeTrue();
    }

    [Fact]
    public void IzmjenaTehnologije_PodizeNotifikaciju_BezIkakveRadnjeNaDijelu()
    {
        var repo = new FakeTechRepo();
        var (_, part, tech) = Ready(repo);

        var raised = new List<string?>();
        part.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        repo.Save(tech with { Settings = tech.Settings with { FeedRate = 9999.0 } });

        raised.ShouldContain(nameof(PartItemViewModel.IsTechnologyStale));
    }

    [Fact]
    public void PonovnaPrimjena_GasiUpozorenje()
    {
        var repo = new FakeTechRepo();
        var (_, part, tech) = Ready(repo);
        repo.Save(tech with { Settings = tech.Settings with { FeedRate = 9999.0 } });
        part.IsTechnologyStale.ShouldBeTrue();

        part.ReapplyTechnologyCommand.Execute(null);

        part.IsTechnologyStale.ShouldBeFalse();
    }

    [Fact]
    public void NepovezanaIzmjena_NeCiniDioZastarjelim()
    {
        var repo = new FakeTechRepo();
        var (_, part, _) = Ready(repo);

        repo.Save(Technology("Čelik 5 mm")); // druga tehnologija

        part.IsTechnologyStale.ShouldBeFalse();
    }

    [Fact]
    public void DioBezTehnologije_NikadNijeZastario()
    {
        var repo = new FakeTechRepo();
        var tech = Technology();
        repo.Save(tech);
        var job = Job(repo);
        var part = job.AddDxfPart(@"C:\parts\Bez.dxf");

        repo.Save(tech with { Settings = tech.Settings with { FeedRate = 9999.0 } });

        part.IsTechnologyStale.ShouldBeFalse();
    }

    /// <summary>Pretplata je JEDNA na razini posla — svaki dio mora dobiti obavijest, ne samo odabrani.</summary>
    [Fact]
    public void SviDijelovi_DobivajuObavijest()
    {
        var repo = new FakeTechRepo();
        var tech = Technology();
        repo.Save(tech);
        var job = Job(repo);

        var prvi = job.AddDxfPart(@"C:\parts\A.dxf");
        var drugi = job.AddDxfPart(@"C:\parts\B.dxf");
        prvi.ApplyTechnology(tech);
        drugi.ApplyTechnology(tech);

        repo.Save(tech with { Settings = tech.Settings with { FeedRate = 9999.0 } });

        prvi.IsTechnologyStale.ShouldBeTrue();
        drugi.IsTechnologyStale.ShouldBeTrue();
    }
}
