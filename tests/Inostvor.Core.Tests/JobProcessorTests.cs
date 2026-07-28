using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// Obrada posla (ADR-010 korak 3): JobProcessor poziva PartProcessor po dijelu, prosljeđuje
/// DXF izvore projekta i pari definiciju s rezultatom, čuvajući redoslijed.
/// </summary>
public sealed class JobProcessorTests
{
    private sealed class FakePartProcessor : IPartProcessor
    {
        public List<(Part Part, IReadOnlyList<ProjectDxfSource> Dxf)> Calls { get; } = [];

        public PartResult Process(Part part, IReadOnlyList<ProjectDxfSource> dxfSources)
        {
            Calls.Add((part, dxfSources));
            return new PartResult { PartId = part.Id, Validation = new ValidationReport([]) };
        }
    }

    private static Part ShapePart(string name)
        => new() { Name = name, Source = PartSource.FromShape("x", new Dictionary<string, double>()) };

    [Fact]
    public void Process_ObradiSvakiDio_ParoviIRedoslijed()
    {
        var p1 = ShapePart("A");
        var p2 = ShapePart("B");
        var dxf = ProjectDxfSource.Create("f.dxf", @"C:\f.dxf");
        var project = new ProjectDocument { Name = "Posao", Parts = [p1, p2], DxfSources = [dxf] };
        var fake = new FakePartProcessor();

        var result = new JobProcessor(fake).Process(project);

        result.Parts.Count.ShouldBe(2);
        result.Parts[0].Part.Id.ShouldBe(p1.Id);
        result.Parts[1].Part.Id.ShouldBe(p2.Id);
        result.Parts[0].Result.PartId.ShouldBe(p1.Id);

        fake.Calls.Count.ShouldBe(2);
        fake.Calls[0].Dxf.ShouldBeSameAs(project.DxfSources); // DXF izvori projekta proslijeđeni
    }

    [Fact]
    public void Process_BezDijelova_PrazanRezultat()
    {
        var result = new JobProcessor(new FakePartProcessor()).Process(new ProjectDocument { Name = "Prazan" });

        result.Parts.ShouldBeEmpty();
    }
}
