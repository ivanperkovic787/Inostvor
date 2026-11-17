using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Viewport;
using Shouldly;
using Xunit;

namespace Inostvor.Rendering.Tests;

/// <summary>Rotacija POGLEDA u koracima od 90° (samo prikaz): 0 je stara transformacija, ostali koraci su dosljedni pri zumu, panu i uklapanju.</summary>
public sealed class Camera2DQuarterTurnTests
{
    private static Camera2D Camera(int quarterTurns)
    {
        var c = new Camera2D();
        c.SetViewportSize(800, 600);
        c.SetQuarterTurns(quarterTurns);
        return c;
    }

    [Fact]
    public void NulaKoraka_JeStaraTransformacija()
    {
        var camera = Camera(0);
        camera.CenterOn(new Point2(10, 20), 2.0);

        var s = camera.WorldToScreen(new Point2(15, 30));

        s.X.ShouldBe(((15 - 10) * 2.0) + 400.0, 1e-12);
        s.Y.ShouldBe(300.0 - ((30 - 20) * 2.0), 1e-12);
    }

    [Fact]
    public void JedanKorak_OsXSvijetaIdeNaZaslonuGore()
    {
        var camera = Camera(1);
        camera.CenterOn(new Point2(0, 0), 1.0);

        var o = camera.WorldToScreen(new Point2(0, 0));
        var x = camera.WorldToScreen(new Point2(10, 0));

        x.X.ShouldBe(o.X, 1e-12);
        x.Y.ShouldBeLessThan(o.Y);   // zaslonski Y je obrnut: manji = gore
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void WorldScreen_RoundTrip(int q)
    {
        var camera = Camera(q);
        camera.ZoomAt(new Point2(200, 100), 3.7);
        camera.PanScreen(55, -23);

        var world = new Point2(12.345, -67.89);
        var back = camera.ScreenToWorld(camera.WorldToScreen(world));

        back.X.ShouldBe(world.X, 1e-9);
        back.Y.ShouldBe(world.Y, 1e-9);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ZoomAt_TockaPodKursoromOstajeFiksna(int q)
    {
        var camera = Camera(q);
        var screenPoint = new Point2(123, 456);
        var worldBefore = camera.ScreenToWorld(screenPoint);

        camera.ZoomAt(screenPoint, 2.5);

        var after = camera.WorldToScreen(worldBefore);
        after.X.ShouldBe(screenPoint.X, 1e-9);
        after.Y.ShouldBe(screenPoint.Y, 1e-9);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Pan_SadrzajPratiPokazivac(int q)
    {
        var camera = Camera(q);
        camera.ZoomAt(new Point2(300, 200), 1.8);
        var world = new Point2(40, -15);
        var before = camera.WorldToScreen(world);

        camera.PanScreen(37, -21);

        var after = camera.WorldToScreen(world);
        (after.X - before.X).ShouldBe(37, 1e-9);
        (after.Y - before.Y).ShouldBe(-21, 1e-9);
    }

    [Fact]
    public void ZoomExtents_PriRotacijiOdDevedesetZamijeniDimenzije()
    {
        // Lim 2000 × 6000: bez rotacije stane po visini (600 px / 6000), uz jedan korak leži vodoravno pa stane po širini (800 px / 6000).
        var bounds = new Aabb(0, 0, 2000, 6000);

        var plain = Camera(0);
        plain.ZoomExtents(bounds, 0.0);
        var turned = Camera(1);
        turned.ZoomExtents(bounds, 0.0);

        plain.Scale.ShouldBe(600.0 / 6000.0, 1e-12);
        turned.Scale.ShouldBe(800.0 / 6000.0, 1e-12);
        turned.Scale.ShouldBeGreaterThan(plain.Scale);
    }

    [Fact]
    public void VidljiviOkvir_PriNepartnomBrojuKorakaZamijeniOsi()
    {
        var camera = Camera(1);
        camera.CenterOn(new Point2(0, 0), 1.0);

        var box = camera.VisibleWorldBounds();

        box.Width.ShouldBe(600.0, 1e-12);
        box.Height.ShouldBe(800.0, 1e-12);
    }

    [Fact]
    public void SetQuarterTurns_ModuloCetiri()
    {
        var camera = Camera(0);

        camera.SetQuarterTurns(5);
        camera.QuarterTurns.ShouldBe(1);

        camera.SetQuarterTurns(-1);
        camera.QuarterTurns.ShouldBe(3);
    }
}
