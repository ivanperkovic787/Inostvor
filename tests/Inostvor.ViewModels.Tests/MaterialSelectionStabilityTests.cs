using System;
using System.Collections.Generic;
using System.Linq;
using Inostvor.Core.Abstractions;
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
/// REGRESIJA iz A-8.3.6e: <c>RaiseTechnologyChoicesChanged</c> je počeo dizati i <c>AvailableMaterials</c>.
/// Getter je vraćao NOVU instancu liste, pa je WinUI ComboBox preslagivao <c>ItemsSource</c>, gubio
/// <c>SelectedItem</c> i preko TwoWay bindinga upisivao <c>null</c> natrag u <c>Material</c> — korisniku je
/// promjenom DEBLJINE nestajao MATERIJAL.
///
/// Popis materijala ovisi isključivo o biblioteci tehnologija, ne o klasifikaciji dijela. Zato:
/// (a) promjena materijala/debljine ga uopće ne notificira, (b) promjena biblioteke ga notificira SAMO kad se
/// sadržaj stvarno promijenio, (c) getter vraća STABILNU instancu dok se sadržaj ne promijeni.
/// </summary>
public sealed class MaterialSelectionStabilityTests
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

    private static TechnologyEntry Tech(string name, string material, double thickness)
        => new() { Name = name, Material = material, ThicknessMm = thickness, Settings = TechnologySettings.Default };

    private readonly FakeTechRepo _repo = new();

    private (JobViewModel Job, PartItemViewModel Part) Ready()
    {
        _repo.Save(Tech("Čelik-2mm", "Čelik", 2.0));
        _repo.Save(Tech("Čelik-5mm", "Čelik", 5.0));
        _repo.Save(Tech("Aluminij-2mm", "Aluminij", 2.0));

        var job = Build();
        var part = job.AddShapePart(RingId);
        part.Material = "Čelik";
        part.ThicknessMm = 2.0;
        return (job, part);
    }

    // ---- Jezgra regresije ----

    [Fact]
    public void PromjenaDebljine_NeBriseMaterijal()
    {
        var (_, part) = Ready();
        part.Material.ShouldBe("Čelik");

        part.ThicknessMm = 5.0;

        part.Material.ShouldBe("Čelik");
    }

    [Fact]
    public void PromjenaDebljine_NeNotificiraAvailableMaterials()
    {
        var (_, part) = Ready();

        var raised = new List<string?>();
        part.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        part.ThicknessMm = 5.0;

        raised.ShouldNotContain(nameof(PartItemViewModel.AvailableMaterials));
        raised.ShouldContain(nameof(PartItemViewModel.AvailableTechnologies)); // ponuda tehnologija SE mijenja
    }

    /// <summary>Uzrok rušenja odabira: nestabilna instanca liste pri svakom čitanju.</summary>
    [Fact]
    public void AvailableMaterials_VracaStabilnuInstancu()
    {
        var (_, part) = Ready();

        part.AvailableMaterials.ShouldBeSameAs(part.AvailableMaterials);
    }

    // ---- Notifikacija samo na stvarnu promjenu popisa ----

    [Fact]
    public void IzmjenaPostojeceTehnologije_NeNotificiraAvailableMaterials()
    {
        var (_, part) = Ready();
        var tech = _repo.GetAll().First(t => t.Name == "Čelik-2mm");

        var raised = new List<string?>();
        part.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        _repo.Save(tech with { Settings = tech.Settings with { FeedRate = 9999.0 } }); // materijali nepromijenjeni

        raised.ShouldNotContain(nameof(PartItemViewModel.AvailableMaterials));
    }

    [Fact]
    public void NoviMaterijalUBiblioteci_Notificira_IPojaviSeUPonudi()
    {
        var (_, part) = Ready();
        part.AvailableMaterials.ShouldNotContain("Inox");

        var raised = new List<string?>();
        part.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        _repo.Save(Tech("Inox-3mm", "Inox", 3.0));

        raised.ShouldContain(nameof(PartItemViewModel.AvailableMaterials));
        part.AvailableMaterials.ShouldContain("Inox");
    }

    [Fact]
    public void PromjenaMaterijala_NeBriseSamaSebe()
    {
        var (_, part) = Ready();

        part.Material = "Aluminij";

        part.Material.ShouldBe("Aluminij");
        part.AvailableMaterials.ShouldContain("Aluminij");
    }

    // ---- harness ----

    private JobViewModel Build()
    {
        var jobProcessor = Substitute.For<IJobProcessor>();
        jobProcessor.Process(Arg.Any<ProjectDocument>()).Returns(ci => new JobResult
        {
            Parts = ci.Arg<ProjectDocument>().Parts
                .Select(p => new JobPartResult
                {
                    Part = p,
                    Result = new PartResult { PartId = p.Id, Validation = new ValidationReport([]), Review = [] },
                })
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

        return new JobViewModel(jobProcessor, catalog, _repo, report, hash, new PartStageResolver());
    }
}
