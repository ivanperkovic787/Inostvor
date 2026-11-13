using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>CENTERAXES, CENTERMARK i MECH_ZIGZAG: alati i aliasi.</summary>
public sealed class CadDrawExtraToolsTests
{
    private static CadToolEnv Env() => new(new CadDocument("a.dxf"), "AXIS", () => []);

    [Fact]
    public void Aliasi_i_naredbe_su_registrirani()
    {
        CadAliasTable.DefaultAliases["CAX"].ShouldBe("CENTERAXES");
        CadAliasTable.DefaultAliases["CMK"].ShouldBe("CENTERMARK");
        CadAliasTable.DefaultAliases["ZZ"].ShouldBe("MECH_ZIGZAG");
        CadAliasTable.Commands.ShouldContain("CENTERAXES");
        CadAliasTable.Commands.ShouldContain("MECH_ZIGZAG");
    }

    [Fact]
    public void CenterAxes_DuljinaOsiJeUdaljenostPokazivacaOdSredista()
    {
        var env = Env();
        var tool = new CadCenterAxesTool();
        var circle = new CadCircle(5, "0", new CadPoint(10, 20), 3);

        tool.Pick(env, circle, new Point2(13, 20));
        var outcome = tool.Point(env, new Point2(10, 28));

        outcome.End.ShouldBeTrue();
        var lines = outcome.Edit!.Add.OfType<CadLine>().ToList();
        lines.Count.ShouldBe(2);
        lines.ShouldAllBe(l => l.Layer == "AXIS");
        lines[0].Start.X.ShouldBe(2, 1e-9);
        lines[0].End.X.ShouldBe(18, 1e-9);
        lines[1].Start.Y.ShouldBe(12, 1e-9);
        lines[1].End.Y.ShouldBe(28, 1e-9);
    }

    [Fact]
    public void CenterMark_KrizicImaVelicinuTocke()
    {
        var tool = new CadCenterMarkTool(() => 2.5);

        var outcome = tool.Pick(Env(), new CadCircle(1, "0", new CadPoint(0, 0), 10), new Point2(10, 0));

        var lines = outcome.Edit!.Add.OfType<CadLine>().ToList();
        lines.Count.ShouldBe(2);
        lines[0].Start.X.ShouldBe(-2.5, 1e-9);
        lines[0].End.X.ShouldBe(2.5, 1e-9);
        outcome.End.ShouldBeFalse();
    }

    [Fact]
    public void Zigzag_JednaPolilinijaSProduzetkom()
    {
        var env = Env();
        var tool = new CadZigzagTool(new CadZigzagSettings { Size = 4, Extension = 3 });

        tool.Point(env, new Point2(0, 0));
        var outcome = tool.Point(env, new Point2(40, 0));

        outcome.End.ShouldBeTrue();
        var poly = outcome.Edit!.Add.OfType<CadPolyline>().Single();
        poly.Closed.ShouldBeFalse();
        poly.Vertices[0].X.ShouldBe(-3, 1e-9);
        poly.Vertices[^1].X.ShouldBe(43, 1e-9);
    }
}
