using System.Collections.Generic;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Data.Project;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Data.Tests;

/// <summary>
/// ADR-040 #5: Save/Open <c>.ino</c> čuva i PRAVILO (ruleset na tehnologiji dijela) i PREVIEW
/// (<see cref="PathRuleTag"/> na potezima kroz base-toolpath cache). Stvarni <see cref="ProjectStore"/>.
/// </summary>
public sealed class PathRulePersistenceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("inostvor_pathrule_").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    // ---- (a) preview: PathRuleTag na CutMove preživljava base-cache JSON ----

    [Fact]
    public async Task PathRuleTag_PrezivljavaSaveOpen_KrozBaseCache()
    {
        var tag = new PathRuleTag(PathRuleKind.SmallCircle, 20.0, 0.6, "Fini");
        var seq = new CutSequence(1, new Point2(0, 0),
        [
            new CutMove(new LineSeg(new Point2(0, 0), new Point2(10, 0)), MoveKind.Cut, 1800) { Rule = tag },
            new CutMove(new LineSeg(new Point2(10, 0), new Point2(10, 10)), MoveKind.LeadOut, 3000), // bez taga
        ]);
        var program = new ToolpathProgram([seq], [], TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 0));
        var snapshot = new BaseToolpathCacheSnapshot(CacheKey.PipelineVersion, [new BaseToolpathEntry("fp", program)]);
        var path = Path.Combine(_dir, "tag.ino");

        await new ProjectStore([]).SaveAsync(new ProjectDocument { Name = "Tag RT" }, path, null, null, snapshot);
        var loaded = await new ProjectStore([]).LoadAsync(path);

        var moves = loaded.BaseToolpaths.ShouldNotBeNull().Entries.ShouldHaveSingleItem().Program
            .Sequences.ShouldHaveSingleItem().Moves;
        moves[0].Rule.ShouldBe(tag);          // Kind + Threshold + Factor + RuleSetName svi preživjeli
        moves[1].Rule.ShouldBeNull();          // ne-pogođeni potez ostaje bez taga
    }

    // ---- (b) pravilo: ruleset na Part.Technology preživljava .ino ----

    [Fact]
    public async Task PathRuleSet_NaTehnologijiDijela_PrezivljavaSaveOpen()
    {
        var tech = TechnologySettings.Default with
        {
            PathRules = new PathRuleSet
            {
                Name = "Fini",
                Rules =
                [
                    new PathRuleDef(PathRuleKind.SmallCircle, 20.0, 0.6) { AppliesTo = RuleScope.Hole }, // A-7.2b scope
                    new PathRuleDef(PathRuleKind.SharpCorner, 90.0, 0.8),
                ],
            },
        };
        var doc = new ProjectDocument
        {
            Name = "Ruleset RT",
            Parts = [new Part { Name = "P", Source = PartSource.FromShape("x", new Dictionary<string, double>()), Technology = tech }],
        };
        var path = Path.Combine(_dir, "ruleset.ino");

        await new ProjectStore([]).SaveAsync(doc, path);
        var loaded = (await new ProjectStore([]).LoadAsync(path)).Document;

        var rules = loaded.Parts.ShouldHaveSingleItem().Technology.ShouldNotBeNull().PathRules;
        rules.Name.ShouldBe("Fini");
        rules.Rules.Count.ShouldBe(2);
        rules.Rules[0].Kind.ShouldBe(PathRuleKind.SmallCircle);
        rules.Rules[0].Threshold.ShouldBe(20.0);
        rules.Rules[0].FeedFactor.ShouldBe(0.6);
        rules.Rules[0].AppliesTo.ShouldBe(RuleScope.Hole); // A-7.2b scope preživio .ino
        rules.Rules[1].Kind.ShouldBe(PathRuleKind.SharpCorner);
        rules.Rules[1].AppliesTo.ShouldBe(RuleScope.All);   // bez polja → default All
    }
}
