using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests.Cad;

/// <summary>BLOCK, INSERT i WBLOCK: stroj stanja alata (bez sučelja).</summary>
public sealed class CadBlockToolTests
{
    private static (CadDocument Doc, CadEntity Line) DocWithLine()
    {
        var doc = new CadDocument();
        var line = doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)));
        return (doc, line);
    }

    private static CadToolEnv Env(CadDocument doc, params CadEntity[] selected) => new(doc, "0", () => selected);

    [Fact]
    public void Block_replaces_selection_with_one_insert_and_defines_the_block()
    {
        var (doc, line) = DocWithLine();
        var env = Env(doc, line);
        var tool = new CadBlockTool([]);

        tool.Text(env, "PLOCA").Edit.ShouldBeNull();
        tool.Point(env, new Point2(0, 0)).Edit.ShouldBeNull();
        var outcome = tool.Finish(env);

        outcome.End.ShouldBeTrue();
        var edit = outcome.Edit.ShouldNotBeNull();
        edit.Remove.ShouldHaveSingleItem().ShouldBe(line.Id);
        var insert = edit.Add.ShouldHaveSingleItem().ShouldBeOfType<CadInsert>();
        insert.BlockName.ShouldBe("PLOCA");
        insert.Insertion.X.ShouldBe(0.0);
        doc.FindBlockDefinition("PLOCA").ShouldNotBeNull().Entities.Count.ShouldBe(1);
    }

    [Fact]
    public void Block_rejects_invalid_name_and_keeps_asking()
    {
        var (doc, _) = DocWithLine();
        var tool = new CadBlockTool([]);

        var outcome = tool.Text(Env(doc), "A/B");

        outcome.Message.ShouldNotBeNull();
        tool.Prompt.ShouldContain("naziv");
        doc.BlockDefinitions.ShouldBeEmpty();
    }

    [Fact]
    public void Block_with_preselected_objects_skips_the_selection_stage()
    {
        var (doc, line) = DocWithLine();
        var env = Env(doc);
        var tool = new CadBlockTool([line]);

        _ = tool.Text(env, "B2");
        var outcome = tool.Point(env, new Point2(5, 5));

        outcome.End.ShouldBeTrue();
        outcome.Edit.ShouldNotBeNull().Add.ShouldHaveSingleItem().ShouldBeOfType<CadInsert>().Insertion.X.ShouldBe(5.0);
    }

    [Fact]
    public void Insert_uses_name_point_scale_and_rotation()
    {
        var (doc, _) = DocWithLine();
        doc.DefineBlock(new CadBlockDefinition("PLOCA", new CadPoint(0, 0), [new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 0))]));
        var env = Env(doc);
        var tool = new CadInsertTool();

        _ = tool.Text(env, "ploca");
        _ = tool.Point(env, new Point2(10, 20));
        _ = tool.Number(env, 2.0);
        var outcome = tool.Number(env, 90.0);

        outcome.End.ShouldBeTrue();
        var insert = outcome.Edit.ShouldNotBeNull().Add.ShouldHaveSingleItem().ShouldBeOfType<CadInsert>();
        insert.Insertion.X.ShouldBe(10.0);
        insert.Insertion.Y.ShouldBe(20.0);
        insert.Scale.ShouldBe(2.0);
        insert.RotationDegrees.ShouldBe(90.0);
        insert.Mirrored.ShouldBeFalse();
    }

    [Fact]
    public void Insert_negative_scale_means_mirrored_and_enter_keeps_defaults()
    {
        var (doc, _) = DocWithLine();
        doc.DefineBlock(new CadBlockDefinition("PLOCA", new CadPoint(0, 0), [new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 0))]));
        var env = Env(doc);
        var mirroredTool = new CadInsertTool();
        _ = mirroredTool.Text(env, "PLOCA");
        _ = mirroredTool.Point(env, new Point2(0, 0));
        _ = mirroredTool.Number(env, -3.0);
        var mirrored = mirroredTool.Finish(env).Edit.ShouldNotBeNull().Add.ShouldHaveSingleItem().ShouldBeOfType<CadInsert>();

        mirrored.Scale.ShouldBe(3.0);
        mirrored.Mirrored.ShouldBeTrue();

        var defaultTool = new CadInsertTool();
        _ = defaultTool.Text(env, "PLOCA");
        _ = defaultTool.Point(env, new Point2(1, 1));
        _ = defaultTool.Finish(env); // mjerilo <1>
        var plain = defaultTool.Finish(env).Edit.ShouldNotBeNull().Add.ShouldHaveSingleItem().ShouldBeOfType<CadInsert>(); // kut <0>

        plain.Scale.ShouldBe(1.0);
        plain.RotationDegrees.ShouldBe(0.0);
    }

    [Fact]
    public void Insert_unknown_block_is_reported_and_lists_available_names()
    {
        var (doc, _) = DocWithLine();
        doc.DefineBlock(new CadBlockDefinition("PLOCA", new CadPoint(0, 0), [new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 0))]));
        var env = Env(doc);
        var tool = new CadInsertTool();

        tool.Text(env, "NEMA").Message.ShouldNotBeNull().ShouldContain("ne postoji");
        tool.Text(env, "?").Message.ShouldNotBeNull().ShouldContain("PLOCA");
    }

    [Fact]
    public void Wblock_writes_selection_with_default_dxf_extension()
    {
        var (doc, line) = DocWithLine();
        var env = Env(doc, line);
        string? writtenPath = null;
        IReadOnlyList<CadEntity>? writtenItems = null;
        var tool = new CadWblockTool([], (path, _, items) =>
        {
            writtenPath = path;
            writtenItems = items;
            return null;
        });

        _ = tool.Text(env, "izlaz");
        _ = tool.Point(env, new Point2(0, 0));
        var outcome = tool.Finish(env);

        outcome.End.ShouldBeTrue();
        outcome.Edit.ShouldBeNull();
        writtenPath.ShouldBe("izlaz.dwg");
        writtenItems.ShouldNotBeNull().Count.ShouldBe(1);
        outcome.Message.ShouldNotBeNull().ShouldContain("izlaz.dwg");
    }

    [Fact]
    public void Wblock_reports_writer_error()
    {
        var (doc, line) = DocWithLine();
        var env = Env(doc, line);
        var tool = new CadWblockTool([], (_, _, _) => "disk je pun");

        _ = tool.Text(env, "x.dwg");
        _ = tool.Point(env, new Point2(0, 0));
        var outcome = tool.Finish(env);

        outcome.Message.ShouldNotBeNull().ShouldContain("disk je pun");
    }

    [Fact]
    public void Aliases_b_i_w_map_to_block_commands()
    {
        CadAliasTable.DefaultAliases["B"].ShouldBe("BLOCK");
        CadAliasTable.DefaultAliases["I"].ShouldBe("INSERT");
        CadAliasTable.DefaultAliases["W"].ShouldBe("WBLOCK");
        CadAliasTable.Commands.ShouldContain("BLOCK");
        CadAliasTable.Commands.ShouldContain("INSERT");
        CadAliasTable.Commands.ShouldContain("WBLOCK");
    }
}
