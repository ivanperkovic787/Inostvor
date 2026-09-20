using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Data.Project;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Data.Tests;

/// <summary>
/// T2: <c>CutSequence.PierceTime</c> preživljava Save/Load kroz stvarni <see cref="ProjectStore"/>.
///
/// STARI ZAPISI: ne migriraju se. <c>CacheKey.PipelineVersion</c> je podignut na 11 upravo zato da sekvenca
/// spremljena bez ovog polja nikad ne uđe u runtime s defaultom umjesto stvarne tehnologije — postojeći test
/// <c>PipelineVersionMismatch_CijeliCacheOdbacen</c> pokriva to odbacivanje, pa se ovdje ne duplicira.
/// </summary>
public sealed class SequencePierceTimeRoundTripTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("inostvor_pierce_").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static ToolpathProgram ProgramWith(double pierceA, double pierceB)
    {
        CutSequence Seq(int id, double x, double pierce)
            => new(id, new Point2(x, 0),
                [new CutMove(new LineSeg(new Point2(x, 0), new Point2(x + 10, 0)), MoveKind.Cut, 3000)])
            {
                PierceTime = pierce,
            };

        var sequences = new[] { Seq(1, 0, pierceA), Seq(2, 100, pierceB) };

        // Vrijeme na razini programa je NAMJERNO drukčije od obiju sekvenci: da se odmah vidi ako bi
        // deserijalizacija ikad posegnula za njim umjesto za spremljenom vrijednošću.
        return new ToolpathProgram(
            sequences, [], TechnologySettings.Default with { PierceTime = 0.6 },
            new ToolpathStatistics(20, 0, 0.4, 0, pierceA + pierceB, 2));
    }

    [Fact]
    public async Task PerPartCache_CuvaPierceTimePoSekvenci()
    {
        var cache = new PartToolpathCache(CacheKey.PipelineVersion,
        [
            new PartToolpathEntry(
                Guid.NewGuid(), "fp-1", ProgramWith(1.25, 3.75), new SheetStatistics(20, 0, 0.4, 0, 5.0, 2, 1)),
        ]);
        var path = Path.Combine(_dir, "pierce.ino");

        await new ProjectStore([]).SaveAsync(new ProjectDocument { Name = "T2" }, path, null, cache, null);
        var loaded = await new ProjectStore([]).LoadAsync(path);

        var sequences = loaded.PartToolpaths.ShouldNotBeNull().Entries.ShouldHaveSingleItem().Program.Sequences;
        sequences[0].PierceTime.ShouldBe(1.25);
        sequences[1].PierceTime.ShouldBe(3.75);
    }

    [Fact]
    public async Task BaseToolpathCache_CuvaPierceTimePoSekvenci()
    {
        var snapshot = new BaseToolpathCacheSnapshot(CacheKey.PipelineVersion,
            [new BaseToolpathEntry("fp-base", ProgramWith(2.0, 5.0))]);
        var path = Path.Combine(_dir, "base.ino");

        await new ProjectStore([]).SaveAsync(new ProjectDocument { Name = "T2" }, path, null, null, snapshot);
        var loaded = await new ProjectStore([]).LoadAsync(path);

        var sequences = loaded.BaseToolpaths.ShouldNotBeNull().Entries.ShouldHaveSingleItem().Program.Sequences;
        sequences[0].PierceTime.ShouldBe(2.0);
        sequences[1].PierceTime.ShouldBe(5.0);
    }
}
