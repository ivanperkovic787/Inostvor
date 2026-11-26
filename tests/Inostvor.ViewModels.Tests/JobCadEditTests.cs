using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Data.Project;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// „Uredi u CAD-u" / „Dodaj crtež u JOB" na razini JOB-a: nova pozicija iz CAD-a (prazan JOB, bez podrijetla), kopija klasifikacije
/// izvorne pozicije, dedup po sadržaju i pretvorba parametarske pozicije u DXF poziciju uz zadržan <c>Part.Id</c>.
/// </summary>
public sealed class JobCadEditTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("inostvor_cadedit_").FullName;
    private readonly DxfWorkingCopyStore _store;

    public JobCadEditTests() => _store = new DxfWorkingCopyStore(Path.Combine(_root, "radno"));

    public void Dispose()
    {
        _store.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private sealed class RealHash : IFileHashService
    {
        public string HashFile(string path) => CacheKey.HashFile(path);
    }

    private JobViewModel BuildJob()
    {
        var processor = Substitute.For<IJobProcessor>();
        processor.Process(Arg.Any<ProjectDocument>()).Returns(new JobResult());
        var catalog = Substitute.For<IShapeTemplateCatalog>();
        catalog.Templates.Returns([]);
        var technologies = Substitute.For<ITechnologyRepository>();
        technologies.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });
        return new JobViewModel(
            processor, catalog, technologies, report, new RealHash(), new PartStageResolver(),
            machines: null, workingCopies: _store);
    }

    private string WriteDxf(string name, string content)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_root, "izvor", Guid.NewGuid().ToString("N")[..8])).FullName;
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void DodajCrtez_PrazanJob_NovaPozicijaBezPodrijetla_ISamostalnaKopija()
    {
        var job = BuildJob();
        job.Parts.Count.ShouldBe(0);
        var temp = WriteDxf("Crtez.dxf", "CRTEZ");

        var items = job.AddDrawingParts([temp]);

        items.Count.ShouldBe(1);
        var part = job.Parts.Single().Part;
        part.Provenance.ShouldBeNull();
        part.Source.Kind.ShouldBe(PartSourceKind.Dxf);
        part.Name.ShouldBe("Crtez");

        // JOB ima vlastitu kopiju: brisanje privremene datoteke ga ne dira.
        Directory.Delete(Path.GetDirectoryName(temp)!, recursive: true);
        File.Exists(job.DxfSources.Single().SourcePath).ShouldBeTrue();
    }

    [Fact]
    public void UobicajeniUvoz_BiljeziPodrijetlo_DodajCrtez_Ne()
    {
        var job = BuildJob();

        var imported = job.AddDxfParts([WriteDxf("A.dxf", "AAA")]).Single();
        var drawn = job.AddDrawingParts([WriteDxf("B.dxf", "BBB")]).Single();

        imported.Part.Provenance.ShouldNotBeNull();
        drawn.Part.Provenance.ShouldBeNull();
        job.Parts.Count.ShouldBe(2);
    }

    [Fact]
    public void NovaPozicijaIzIzmjene_PreuzimaKlasifikaciju_IzvornaNetaknuta()
    {
        var job = BuildJob();
        var original = job.AddDxfParts([WriteDxf("Nosac.dxf", "ORIG")]).Single();
        original.Quantity = 5;
        original.Material = "Inox";
        original.ThicknessMm = 3.0;
        var before = original.Part;

        var (copy, isNew) = job.AddPartCopyOf(original, WriteDxf("Nosac (izmjena).dxf", "NOVO"), "Nosac (izmjena)");

        isNew.ShouldBeTrue();
        job.Parts.Count.ShouldBe(2);
        copy.Part.Id.ShouldNotBe(before.Id);
        copy.Part.Name.ShouldBe("Nosac (izmjena)");
        copy.Part.Material.ShouldBe("Inox");
        copy.Part.ThicknessMm.ShouldBe(3.0);
        copy.Part.Quantity.ShouldBe(5);
        copy.Part.Provenance.ShouldBeNull();

        // Prikaz (Properties veže na ova svojstva) mora odgovarati zapisu, ne zadanim vrijednostima konstruktora.
        copy.Material.ShouldBe("Inox");
        copy.ThicknessMm.ShouldBe(3.0);
        copy.Quantity.ShouldBe(5);

        original.Part.Id.ShouldBe(before.Id);
        original.Part.Source.DxfSourceId.ShouldBe(before.Source.DxfSourceId);
        original.Part.Name.ShouldBe("Nosac");
    }

    [Fact]
    public void NovaPozicijaIzIdenticnogSadrzaja_VracaPostojecu_BezNove()
    {
        var job = BuildJob();
        var original = job.AddDxfParts([WriteDxf("Nosac.dxf", "ISTO")]).Single();

        var (item, isNew) = job.AddPartCopyOf(original, WriteDxf("Kopija.dxf", "ISTO"), "Kopija");

        isNew.ShouldBeFalse();
        item.ShouldBeSameAs(original);
        job.Parts.Count.ShouldBe(1);
    }

    [Fact]
    public void ParametarskaPozicija_ObicnaZamjenaOdbijena_PretvorbaPostajeDxfUzIstiId()
    {
        var job = BuildJob();
        var shape = new Part
        {
            Name = "Prsten",
            Source = PartSource.FromShape("inostvor.shape.ring", new Dictionary<string, double> { ["a"] = 1.0 }),
            Material = "Čelik",
            ThicknessMm = 5.0,
            Quantity = 4,
        };
        job.LoadDocument(new ProjectDocument { Name = "T", Parts = [shape] });
        var item = job.Parts.Single();
        var bytes = System.Text.Encoding.UTF8.GetBytes("NOVA GEOMETRIJA");

        Should.Throw<InvalidOperationException>(() => job.ReplacePartGeometry(item, "Prsten.dxf", bytes));
        item.Part.Source.Kind.ShouldBe(PartSourceKind.Shape);

        job.ReplaceOrConvertPartGeometry(item, "Prsten.dxf", bytes);

        item.Part.Id.ShouldBe(shape.Id);
        item.Part.Source.Kind.ShouldBe(PartSourceKind.Dxf);
        item.Part.Quantity.ShouldBe(4);
        item.Part.Material.ShouldBe("Čelik");
        job.DxfSources.Count.ShouldBe(1);
        File.ReadAllBytes(job.DxfSources.Single().SourcePath).ShouldBe(bytes);
    }
}
