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
using Inostvor.Sdk.Post;
using Inostvor.ViewModels.Workspace;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// ADR-045 A-8.3.6f: Single Part dosad UOPĆE nije imao pojam zastarjele snimke tehnologije — ne radi se o
/// propuštenoj notifikaciji, nego o funkciji koja je postojala samo u <see cref="PartItemViewModel"/>.
/// To je ovdje ozbiljnije: iz Single Parta se IZVOZI G-kod, pa bi se program generirao iz stare snimke bez
/// ijedne naznake. Detekcija koristi isti Core invariant (<c>TechnologyApplication.IsStale</c>).
///
/// Osvježavanje ide preko <c>JobViewModel.TechnologyLibraryChanged</c>, NE preko <c>Reprocessed</c> — potonji
/// radi puni Rebuild panela i time gubi efemerno „putanja napravljena".
/// </summary>
public sealed class SinglePartTechnologyStaleTests
{
    private const string RingId = "inostvor.shape.ring";

    private sealed class FakeTechRepo : ITechnologyRepository
    {
        private readonly Dictionary<Guid, TechnologyEntry> _store = [];
        public event EventHandler? Changed;
        public IReadOnlyList<TechnologyEntry> GetAll() => _store.Values.OrderBy(e => e.Name).ToList();
        public void Save(TechnologyEntry entry) { _store[entry.Id] = entry; Changed?.Invoke(this, EventArgs.Empty); }
        public void Delete(Guid id) { _store.Remove(id); Changed?.Invoke(this, EventArgs.Empty); }
    }

    private static TechnologyEntry Technology(string name = "Aluminij 2 mm")
        => new()
        {
            Name = name,
            Material = "Aluminij",
            ThicknessMm = 2.0,
            Settings = TechnologySettings.Default,
        };

    private static ConditionRuleDef Rule(double maxSize, double feed)
        => new() { Kind = ContourKind.Hole, MaxSize = maxSize, FeedFactor = feed };

    /// <summary>Panel s odabranom pozicijom kojoj je primijenjena tehnologija — polazište svih provjera.</summary>
    private static (SinglePartPanelViewModel Panel, SinglePartViewModel Current, TechnologyEntry Tech) Ready(FakeTechRepo repo)
    {
        var tech = Technology();
        repo.Save(tech);

        var panel = Build(repo, out var job, out var selection);
        var item = job.AddShapePart(RingId);
        item.ApplyTechnology(tech);
        selection.SelectItem(item.Part);

        panel.Current.ShouldNotBeNull();
        return (panel, panel.Current!, tech);
    }

    // ---- Četiri obavezna slučaja ----

    [Fact]
    public void Primijenjeno_PaPromijenjeno_StaleJeTrue()
    {
        var repo = new FakeTechRepo();
        var (_, current, tech) = Ready(repo);
        current.IsTechnologyStale.ShouldBeFalse(); // preduvjet

        // Netko je u biblioteci primijenio Path Rules na tu tehnologiju.
        repo.Save(tech with
        {
            Settings = tech.Settings with
            {
                PathRules = new PathRuleSet { Name = "Male rupe", Rules = [Rule(15, 0.6)] },
            },
        });

        current.IsTechnologyStale.ShouldBeTrue();
    }

    [Fact]
    public void PonovnaPrimjena_GasiUpozorenje()
    {
        var repo = new FakeTechRepo();
        var (_, current, tech) = Ready(repo);
        repo.Save(tech with { Settings = tech.Settings with { FeedRate = 9999.0 } });
        current.IsTechnologyStale.ShouldBeTrue();

        current.ReapplyTechnologyCommand.Execute(null);

        current.IsTechnologyStale.ShouldBeFalse();
    }

    [Fact]
    public void NepovezanaTehnologija_NeMijenjaStale()
    {
        var repo = new FakeTechRepo();
        var (_, current, _) = Ready(repo);

        repo.Save(Technology("Čelik 5 mm"));

        current.IsTechnologyStale.ShouldBeFalse();
    }

    [Fact]
    public void BezTehnologije_NikadNijeStale()
    {
        var repo = new FakeTechRepo();
        var tech = Technology();
        repo.Save(tech);

        var panel = Build(repo, out var job, out var selection);
        var item = job.AddShapePart(RingId); // BEZ ApplyTechnology
        selection.SelectItem(item.Part);

        repo.Save(tech with { Settings = tech.Settings with { FeedRate = 9999.0 } });

        panel.Current!.IsTechnologyStale.ShouldBeFalse();
    }

    // ---- Mehanizam osvježavanja ----

    /// <summary>Promjena biblioteke NE smije rekreirati Current — to bi srušilo efemerno stanje panela.</summary>
    [Fact]
    public void PromjenaBiblioteke_NeRekreiraCurrent()
    {
        var repo = new FakeTechRepo();
        var (panel, current, tech) = Ready(repo);

        repo.Save(tech with { Settings = tech.Settings with { FeedRate = 9999.0 } });

        panel.Current.ShouldBeSameAs(current); // ista instanca, samo osvježeno izvedeno stanje
    }

    [Fact]
    public void PromjenaBiblioteke_BezOdabranePozicije_NePuca()
    {
        var repo = new FakeTechRepo();
        var tech = Technology();
        repo.Save(tech);
        var panel = Build(repo, out _, out _);
        panel.Current.ShouldBeNull();

        Should.NotThrow(() => repo.Save(tech with { Settings = tech.Settings with { FeedRate = 9999.0 } }));
    }

    // ---- harness ----

    private static SinglePartPanelViewModel Build(
        ITechnologyRepository technologies, out JobViewModel job, out SelectionService selection)
    {
        var jobProcessor = Substitute.For<IJobProcessor>();
        jobProcessor.Process(Arg.Any<ProjectDocument>()).Returns(ci => new JobResult
        {
            Parts = ci.Arg<ProjectDocument>().Parts
                .Select(p => new JobPartResult { Part = p, Result = Clean(p.Id) })
                .ToList(),
        });

        var ring = Substitute.For<IShapeTemplate>();
        ring.Id.Returns(RingId);
        ring.DisplayName.Returns("Prsten");
        ring.Parameters.Returns(new ShapeParameterDefinition[]
        {
            new() { Key = "outer", DisplayName = "Vanjski", Unit = "mm", Default = 100, Min = 10, Max = 500 },
        });
        var catalog = Substitute.For<IShapeTemplateCatalog>();
        catalog.Templates.Returns(new[] { ring });
        catalog.Find(Arg.Any<string>()).Returns(ci => ci.Arg<string>() == RingId ? ring : null);

        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });
        var hash = Substitute.For<IFileHashService>();
        hash.HashFile(Arg.Any<string>()).Returns(ci => ci.Arg<string>());

        job = new JobViewModel(jobProcessor, catalog, technologies, report, hash, new PartStageResolver());
        selection = new SelectionService();
        var session = new ProjectSession(new ProjectDocument { Name = "Posao" });
        var factory = new SinglePartViewModelFactory(
            FakePartProcessor(), new PartFingerprintService(),
            new SheetProgramComposer(new ToolpathTransformService()),
            Substitute.For<IPostProcessorCatalog>(), Substitute.For<IFileSaveService>());

        return new SinglePartPanelViewModel(selection, job, session, factory, Substitute.For<IOperatorPauseState>());
    }

    private static IPartProcessor FakePartProcessor()
    {
        var processor = Substitute.For<IPartProcessor>();
        processor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(ci => Clean(ci.Arg<Part>().Id));
        return processor;
    }

    private static PartResult Clean(Guid id) => new()
    {
        PartId = id,
        Validation = new ValidationReport([]),
        Review = [],
    };
}
