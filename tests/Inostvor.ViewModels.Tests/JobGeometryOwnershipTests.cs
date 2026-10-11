using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// G2 / G3 / G4 na razini posla: JOB ima vlastitu kopiju geometrije od trenutka uvoza (G2), pamti podrijetlo
/// (G3) i samo OZNAČAVA promjenu izvora, bez diranja geometrije (G4, O18).
///
/// Radi s pravim datotekama u privremenom direktoriju. Obrada je zamijenjena: zamjenski procesor ČITA bajtove
/// s <c>ProjectDxfSource.SourcePath</c> — isto mjesto s kojeg ih čita <c>PartGeometryResolver</c> — pa test
/// vidi točno ono što bi cjevovod uvezao.
/// </summary>
public sealed class JobGeometryOwnershipTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("inostvor_g2_").FullName;
    private readonly List<string> _readContents = [];

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private sealed class RealHash : IFileHashService
    {
        public string HashFile(string path) => CacheKey.HashFile(path);
    }

    /// <summary>Testno radno spremište — isto ponašanje kao produkcijsko (nova jedinstvena putanja po kopiji).</summary>
    private sealed class TempWorkingCopies(string root) : IDxfWorkingCopyStore
    {
        public string CopyIn(string originalPath)
        {
            var target = NewPath(Path.GetFileName(originalPath));
            File.Copy(originalPath, target, overwrite: false);
            return target;
        }

        public string NewPath(string fileName)
        {
            var dir = Directory.CreateDirectory(Path.Combine(root, Guid.NewGuid().ToString("N"))).FullName;
            return Path.Combine(dir, fileName);
        }

        public string Write(string fileName, ReadOnlySpan<byte> content)
        {
            var target = NewPath(fileName);
            File.WriteAllBytes(target, content.ToArray());
            return target;
        }
    }

    private string WriteSource(string name, string content)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_dir, "izvor", Guid.NewGuid().ToString("N")[..6])).FullName;
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    private JobViewModel Build(out IJobProcessor processor, bool withWorkingCopies = true)
    {
        processor = Substitute.For<IJobProcessor>();
        processor.Process(Arg.Any<ProjectDocument>()).Returns(ci =>
        {
            var doc = ci.Arg<ProjectDocument>();
            foreach (var part in doc.Parts.Where(p => p.Source.Kind == PartSourceKind.Dxf))
            {
                var source = doc.DxfSources.Single(s => s.Id == part.Source.DxfSourceId);
                _readContents.Add(File.ReadAllText(source.SourcePath));
            }

            return new JobResult
            {
                Parts = doc.Parts.Select(p => new JobPartResult
                {
                    Part = p,
                    Result = new PartResult
                    {
                        PartId = p.Id,
                        Validation = new ValidationReport([]),
                        Review = [],
                    },
                }).ToList(),
            };
        });

        var catalog = Substitute.For<IShapeTemplateCatalog>();
        catalog.Templates.Returns([]);
        var technologies = Substitute.For<ITechnologyRepository>();
        technologies.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });

        return new JobViewModel(
            processor, catalog, technologies, report, new RealHash(), new PartStageResolver(),
            machines: null,
            workingCopies: withWorkingCopies ? new TempWorkingCopies(Path.Combine(_dir, "radno")) : null);
    }

    private static ProjectDxfSource SourceOf(JobViewModel vm, PartItemViewModel item)
        => vm.DxfSources.Single(s => s.Id == item.Part.Source.DxfSourceId);

    // ---------------------------------------------------------------- G2

    [Fact]
    public void G2_Uvoz_JobDobivaVlastituKopiju_OdmahPriUvozu()
    {
        var original = WriteSource("Nosac.dxf", "VERZIJA-1");
        var vm = Build(out _);

        var item = vm.AddDxfPart(original);

        var source = SourceOf(vm, item);
        source.SourcePath.ShouldNotBe(original);
        File.ReadAllText(source.SourcePath).ShouldBe("VERZIJA-1");
        source.FileName.ShouldBe("Nosac.dxf");
        source.Sha256.ShouldBe(CacheKey.HashFile(source.SourcePath)); // Sha opisuje bajtove koje JOB koristi
    }

    [Fact]
    public void G2_IzmjenaIzvoraNakonUvoza_ObradaCitaKopiju_ShaNepromijenjen()
    {
        var original = WriteSource("Nosac.dxf", "VERZIJA-1");
        var vm = Build(out _);
        var item = vm.AddDxfPart(original);
        var shaBefore = SourceOf(vm, item).Sha256;

        File.WriteAllText(original, "IZMIJENJENO IZVANA");
        _readContents.Clear();
        item.Quantity = 7; // izmjena dijela → nova obrada (kod pravog procesora: promašaj cachea nakon izmjene)

        _readContents.ShouldNotBeEmpty();
        _readContents.ShouldAllBe(c => c == "VERZIJA-1");
        SourceOf(vm, item).Sha256.ShouldBe(shaBefore);
    }

    [Fact]
    public void G2_BrisanjeIzvoraNakonUvoza_ObradaRadiDalje()
    {
        var original = WriteSource("Nosac.dxf", "VERZIJA-1");
        var vm = Build(out _);
        var item = vm.AddDxfPart(original);

        File.Delete(original);
        _readContents.Clear();
        vm.Reprocess();

        _readContents.ShouldHaveSingleItem().ShouldBe("VERZIJA-1");
    }

    [Fact]
    public void G2_DvaIstoimenaIzvora_SvakiSVlastitomKopijom()
    {
        var a = WriteSource("Ploca.dxf", "SADRZAJ-A");
        var b = WriteSource("Ploca.dxf", "SADRZAJ-B");
        var vm = Build(out _);

        var itemA = vm.AddDxfPart(a);
        var itemB = vm.AddDxfPart(b);

        itemA.ShouldNotBeSameAs(itemB);
        File.ReadAllText(SourceOf(vm, itemA).SourcePath).ShouldBe("SADRZAJ-A");
        File.ReadAllText(SourceOf(vm, itemB).SourcePath).ShouldBe("SADRZAJ-B");
        SourceOf(vm, itemA).SourcePath.ShouldNotBe(SourceOf(vm, itemB).SourcePath);
    }

    [Fact]
    public void G2_BezRadnogSpremista_StaroPonasanje_SourcePathJeIzvor()
    {
        // Zaštita od tihe promjene: bez spremišta (stari pozivatelji) ništa se ne kopira.
        var original = WriteSource("Nosac.dxf", "VERZIJA-1");
        var vm = Build(out _, withWorkingCopies: false);

        var item = vm.AddDxfPart(original);

        SourceOf(vm, item).SourcePath.ShouldBe(original);
    }

    // ---------------------------------------------------------------- G3

    [Fact]
    public void G3_Uvoz_ZapisujePodrijetlo()
    {
        var original = WriteSource("Nosac.dxf", "VERZIJA-1");
        var vm = Build(out _);

        var item = vm.AddDxfPart(original);

        var provenance = item.Part.Provenance.ShouldNotBeNull();
        provenance.OriginalPath.ShouldBe(original);
        provenance.Format.ShouldBe("DXF");
        provenance.Sha256.ShouldBe(CacheKey.HashFile(original));
        item.SourceLabel.ShouldBe(original);
    }

    [Fact]
    public void G3_PodrijetloPutujeKrozDokument()
    {
        var original = WriteSource("Nosac.dxf", "VERZIJA-1");
        var vm = Build(out _);
        vm.AddDxfPart(original);

        var doc = vm.ToDocument(new ProjectDocument { Name = "P" });

        doc.Parts.ShouldHaveSingleItem().Provenance.ShouldNotBeNull().OriginalPath.ShouldBe(original);
    }

    [Fact]
    public void G3_DioBezPodrijetla_IzvorNepoznat_BezGreske()
    {
        var vm = Build(out _);
        var copy = WriteSource("Stari.dxf", "STARO");
        var source = ProjectDxfSource.Create("Stari.dxf", copy, CacheKey.HashFile(copy));
        vm.LoadDocument(new ProjectDocument
        {
            Name = "Stari",
            DxfSources = [source],
            Parts = [new Part { Name = "Stari", Source = PartSource.FromDxf(source.Id) }],
        });

        var item = vm.Parts.ShouldHaveSingleItem();
        item.Part.Provenance.ShouldBeNull();
        item.SourceLabel.ShouldBe("Izvor nepoznat (stariji projekt)");
        vm.CheckSources().ShouldBe(0);
        item.SourceState.ShouldBe(SourceChangeState.Unknown);
        item.SourceStateText.ShouldBeEmpty();
    }

    // ---------------------------------------------------------------- G4

    [Fact]
    public void G4_IzvorNepromijenjen_OznakaNepromijenjen()
    {
        var original = WriteSource("Nosac.dxf", "VERZIJA-1");
        var vm = Build(out _);
        var item = vm.AddDxfPart(original);

        vm.CheckSources().ShouldBe(0);

        item.SourceState.ShouldBe(SourceChangeState.Unchanged);
        item.HasSourceWarning.ShouldBeFalse();
    }

    [Fact]
    public void G4_IzvorPromijenjen_SamoOznaka_JobINijeDiran()
    {
        var original = WriteSource("Nosac.dxf", "VERZIJA-1");
        var vm = Build(out var processor);
        var item = vm.AddDxfPart(original);
        var before = vm.ToDocument(new ProjectDocument { Name = "P" });
        var edited = 0;
        var reprocessed = 0;
        vm.EditedWithoutReprocess += (_, _) => edited++;
        vm.Reprocessed += (_, _) => reprocessed++;
        processor.ClearReceivedCalls();

        File.WriteAllText(original, "IZMIJENJENO IZVANA");
        vm.CheckSources().ShouldBe(1);

        item.SourceState.ShouldBe(SourceChangeState.Changed);
        item.HasSourceWarning.ShouldBeTrue();
        var after = vm.ToDocument(new ProjectDocument { Name = "P" });
        after.Parts.ShouldBe(before.Parts);           // dio (izvor, podrijetlo, tehnologija) isti
        after.DxfSources.ShouldBe(before.DxfSources); // JOB-ova kopija i njezin Sha isti
        File.ReadAllText(SourceOf(vm, item).SourcePath).ShouldBe("VERZIJA-1");
        processor.DidNotReceive().Process(Arg.Any<ProjectDocument>()); // nema obrade
        edited.ShouldBe(0);                          // nije korak povijesti
        reprocessed.ShouldBe(0);
    }

    [Fact]
    public void G4_IzvorObrisan_OznakaNedostaje()
    {
        var original = WriteSource("Nosac.dxf", "VERZIJA-1");
        var vm = Build(out _);
        var item = vm.AddDxfPart(original);

        File.Delete(original);
        vm.CheckSources().ShouldBe(1);

        item.SourceState.ShouldBe(SourceChangeState.Missing);
        item.SourceStateText.ShouldContain("nije pronađena");
    }

    [Fact]
    public void G4_ProvjeraJednogDijela_KrozNaredbu()
    {
        var original = WriteSource("Nosac.dxf", "VERZIJA-1");
        var vm = Build(out _);
        var item = vm.AddDxfPart(original);

        File.WriteAllText(original, "IZMIJENJENO");
        item.CheckSourceCommand.Execute(null);

        item.SourceState.ShouldBe(SourceChangeState.Changed);
    }

    [Fact]
    public void G4_OznakaPreziviPonovnoUcitavanjeDokumenta()
    {
        // Undo/Redo idu kroz LoadDocument, koji gradi NOVE stavke — oznaka ne smije nestati.
        var original = WriteSource("Nosac.dxf", "VERZIJA-1");
        var vm = Build(out _);
        vm.AddDxfPart(original);
        File.WriteAllText(original, "IZMIJENJENO");
        vm.CheckSources();

        vm.LoadDocument(vm.ToDocument(new ProjectDocument { Name = "P" }));

        vm.Parts.ShouldHaveSingleItem().SourceState.ShouldBe(SourceChangeState.Changed);
    }
}
