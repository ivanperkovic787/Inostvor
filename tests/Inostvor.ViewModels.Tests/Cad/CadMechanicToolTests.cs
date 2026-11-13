using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests.Cad;

/// <summary>MECH naredbe: tolerancije ISO 286, hrapavost, baloni i sastavnica.</summary>
public sealed class CadMechanicToolTests
{
    private static CadToolEnv Env(CadDocument doc) => new(doc, "0", () => []);

    [Fact]
    public void DimFit_places_title_and_deviation_text()
    {
        var env = Env(new CadDocument());
        var tool = new CadDimFitTool();

        tool.Text(env, "25 H7/g6").Message.ShouldNotBeNull();
        var outcome = tool.Point(env, new Point2(10, 20));

        outcome.End.ShouldBeTrue();
        var texts = outcome.Edit.ShouldNotBeNull().Add;
        texts.Count.ShouldBe(2);
        texts[0].ShouldBeOfType<CadText>().Content.ShouldBe("Ø25 H7/g6");
    }

    [Fact]
    public void DimFit_rejects_invalid_text_and_keeps_asking()
    {
        var env = Env(new CadDocument());
        var tool = new CadDimFitTool();

        tool.Text(env, "abc").Message.ShouldNotBeNull();

        tool.Point(env, new Point2(0, 0)).Edit.ShouldBeNull();
    }

    [Fact]
    public void SurfText_defaults_to_Ra_3_2()
    {
        var env = Env(new CadDocument());
        var tool = new CadSurfaceTextTool();

        _ = tool.Text(env, string.Empty);
        var added = tool.Point(env, new Point2(0, 0)).Edit.ShouldNotBeNull().Add;

        added.Count.ShouldBe(4);
        added.OfType<CadText>().ShouldHaveSingleItem().Content.ShouldBe("Ra 3.2");
    }

    [Fact]
    public void SurfText_bare_number_becomes_Ra_value()
    {
        var env = Env(new CadDocument());
        var tool = new CadSurfaceTextTool();

        _ = tool.Text(env, "1.6");
        var added = tool.Point(env, new Point2(0, 0)).Edit.ShouldNotBeNull().Add;

        added.OfType<CadText>().ShouldHaveSingleItem().Content.ShouldBe("Ra 1.6");
    }

    [Fact]
    public void Balloon_numbers_increase_and_start_can_be_overridden()
    {
        var env = Env(new CadDocument());
        var tool = new CadBalloonTool();

        _ = tool.Number(env, 5);
        _ = tool.Point(env, new Point2(0, 0));
        var first = tool.Point(env, new Point2(30, 30)).Edit.ShouldNotBeNull().Add;
        _ = tool.Point(env, new Point2(0, 0));
        var second = tool.Point(env, new Point2(50, 30)).Edit.ShouldNotBeNull().Add;

        first.Count.ShouldBe(3);
        first.OfType<CadText>().Single().Content.ShouldBe("5");
        second.OfType<CadText>().Single().Content.ShouldBe("6");
    }

    [Fact]
    public void Bom_counts_inserts_per_block_name()
    {
        var doc = new CadDocument();
        var plate = new CadBlockDefinition("PLOCA", new CadPoint(0, 0), [new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 0))]);
        var rib = new CadBlockDefinition("REBRO", new CadPoint(0, 0), [new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 0))]);
        doc.DefineBlock(plate);
        doc.DefineBlock(rib);
        doc.Add(new CadInsert(0, "0", plate, new CadPoint(0, 0)));
        doc.Add(new CadInsert(0, "0", plate, new CadPoint(5, 0)));
        doc.Add(new CadInsert(0, "0", rib, new CadPoint(9, 0)));
        var tool = new CadBomTool();

        var outcome = tool.Point(Env(doc), new Point2(0, 100));

        outcome.End.ShouldBeTrue();
        var texts = outcome.Edit.ShouldNotBeNull().Add.OfType<CadText>().Select(t => t.Content).ToList();
        texts.ShouldContain("PLOCA");
        texts.ShouldContain("REBRO");
        texts.ShouldContain("2");
    }

    [Fact]
    public void Bom_without_inserts_reports_and_adds_nothing()
    {
        var outcome = new CadBomTool().Point(Env(new CadDocument()), new Point2(0, 0));

        outcome.Edit.ShouldBeNull();
        outcome.Message.ShouldNotBeNull();
    }
}
