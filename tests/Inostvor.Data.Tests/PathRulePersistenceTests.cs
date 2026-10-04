using System.Collections.Generic;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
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
        // ADR-045 A-8.2b.3: storage je sada ConditionRuleDef (WHEN→THEN); v2 round-trip čuva sve uvjete/akciju.
        var tech = TechnologySettings.Default with
        {
            PathRules = new PathRuleSet
            {
                Name = "Fini",
                Rules =
                [
                    new ConditionRuleDef { Kind = ContourKind.Hole, MaxArcDiameter = 20.0, FeedFactor = 0.6 },
                    new ConditionRuleDef { MaxCornerAngleDeg = 90.0, FeedFactor = 0.8, DistanceBeforeMm = 10.0, DistanceAfterMm = 8.0 },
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
        rules.Rules[0].Kind.ShouldBe(ContourKind.Hole);
        rules.Rules[0].MaxArcDiameter.ShouldBe(20.0);
        rules.Rules[0].FeedFactor.ShouldBe(0.6);
        rules.Rules[1].MaxCornerAngleDeg.ShouldBe(90.0);
        rules.Rules[1].DistanceBeforeMm.ShouldBe(10.0);
        rules.Rules[1].DistanceAfterMm.ShouldBe(8.0);
        rules.Rules[1].Kind.ShouldBeNull(); // bez WHEN Kind → null (bilo koja kontura)
    }

    // ---- (c) migracija: STARI v1 .ino (legacy PathRuleDef) → migration → v2 ConditionRuleDef → save/reload ----

    [Fact]
    public async Task V1Ino_LegacyPathRuleDef_MigriraNaV2_ISacuvaSemantiku()
    {
        // Sagradi v1 .ino RUČNO: manifest formatVersion=1 + project.json s legacy PathRuleDef zapisima (oba mjesta).
        var doc = new ProjectDocument
        {
            Name = "Legacy",
            Technology = TechnologySettings.Default, // top-level tehnologija
            Parts = [new Part { Name = "P", Source = PartSource.FromShape("x", new Dictionary<string, double>()), Technology = TechnologySettings.Default }],
        };
        var node = JsonSerializer.SerializeToNode(doc, ProjectJson.Options)!.AsObject();

        // legacy PathRuleDef JSON (SmallCircle → MaxArcDiameter; SmallHole → Kind=Hole + MinSize).
        static JsonObject LegacyRules(string legacyKind, double threshold)
            => new()
            {
                ["Name"] = "R",
                ["Rules"] = new JsonArray(new JsonObject
                {
                    ["Kind"] = legacyKind,
                    ["Threshold"] = threshold,
                    ["FeedFactor"] = 0.6,
                    ["DistanceBeforeMm"] = 0,
                    ["DistanceAfterMm"] = 0,
                    ["AppliesTo"] = "All",
                }),
            };

        node["Technology"]!.AsObject()["PathRules"] = LegacyRules("SmallCircle", 20);
        node["Parts"]!.AsArray()[0]!.AsObject()["Technology"]!.AsObject()["PathRules"] = LegacyRules("SmallHole", 15);

        var path = Path.Combine(_dir, "legacy_v1.ino");
        await using (var stream = File.Create(path))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            await using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
            {
                await w.WriteAsync("{ \"formatVersion\": 1 }");
            }

            await using (var w = new StreamWriter(zip.CreateEntry("project.json").Open()))
            {
                await w.WriteAsync(node.ToJsonString(ProjectJson.Options));
            }
        }

        // Učitaj kroz store S REGISTRIRANOM migracijom (kao u DI).
        var loaded = await new ProjectStore([new PathRulesV1ToV2Migration(), new SheetNestingParametersV2ToV3Migration()]).LoadAsync(path);

        // Top-level SmallCircle(20) → MaxArcDiameter=20; part-level SmallHole(15) → Kind=Hole + MinSize=15.
        var top = loaded.Document.Technology.PathRules;
        top.Rules.ShouldHaveSingleItem().MaxArcDiameter.ShouldBe(20.0);

        var part = loaded.Document.Parts.ShouldHaveSingleItem().Technology.ShouldNotBeNull().PathRules;
        part.Rules.ShouldHaveSingleItem();
        part.Rules[0].Kind.ShouldBe(ContourKind.Hole);
        part.Rules[0].MinSize.ShouldBe(15.0);

        // Re-save migriranog dokumenta → v2 manifest + reload bez ponovne migracije (idempotentno, čista v2).
        var v2Path = Path.Combine(_dir, "resaved_v2.ino");
        await new ProjectStore([]).SaveAsync(loaded.Document, v2Path);
        var reloaded = (await new ProjectStore([]).LoadAsync(v2Path)).Document;
        reloaded.Parts.ShouldHaveSingleItem().Technology.ShouldNotBeNull().PathRules.Rules[0].MinSize.ShouldBe(15.0);
    }
}
