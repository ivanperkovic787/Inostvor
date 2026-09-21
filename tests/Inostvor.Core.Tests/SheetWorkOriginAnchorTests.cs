using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// C: 9 sidara nul-točke na okviru LIMA.
///
/// Okvir je lim 500×600 s donjim lijevim kutom u ishodištu — isti oblik koji operater ima pred sobom.
/// „Gore" je MaxY (CAD konvencija, Y+ prema gore), isto kao u Single Partu.
///
/// Lim se ne rotira, pa ovdje nema nikakve trigonometrije — <c>AnchorPoint</c> je čista funkcija nad okvirom.
/// </summary>
public sealed class SheetWorkOriginAnchorTests
{
    private const double Tol = 1e-9;

    private static readonly Aabb Sheet = new(0, 0, 500, 600);

    private static void ShouldBeAt(Point2 actual, double x, double y)
    {
        actual.X.ShouldBe(x, Tol);
        actual.Y.ShouldBe(y, Tol);
    }

    [Theory]
    [InlineData(OriginAnchor.BottomLeft, 0.0, 0.0)]
    [InlineData(OriginAnchor.BottomCenter, 250.0, 0.0)]
    [InlineData(OriginAnchor.BottomRight, 500.0, 0.0)]
    [InlineData(OriginAnchor.MiddleLeft, 0.0, 300.0)]
    [InlineData(OriginAnchor.Center, 250.0, 300.0)]
    [InlineData(OriginAnchor.MiddleRight, 500.0, 300.0)]
    [InlineData(OriginAnchor.TopLeft, 0.0, 600.0)]
    [InlineData(OriginAnchor.TopCenter, 250.0, 600.0)]
    [InlineData(OriginAnchor.TopRight, 500.0, 600.0)]
    public void SvihDevetSidara(OriginAnchor anchor, double x, double y)
        => ShouldBeAt(OriginAnchorService.AnchorPoint(Sheet, anchor), x, y);

    /// <summary>Donji lijevi kut je ishodište lima — sidro i „reset" moraju dati istu točku.</summary>
    [Fact]
    public void DonjiLijeviKut_JeIshodisteLima()
        => OriginAnchorService.AnchorPoint(Sheet, OriginAnchor.BottomLeft).ShouldBe(Point2.Origin);

    /// <summary>Okvir koji ne počinje u ishodištu (virtualni radni okvir) — sidra ga prate.</summary>
    [Fact]
    public void PomaknutOkvir_SidraGaPrate()
    {
        var shifted = new Aabb(100, 200, 600, 800);

        ShouldBeAt(OriginAnchorService.AnchorPoint(shifted, OriginAnchor.BottomLeft), 100, 200);
        ShouldBeAt(OriginAnchorService.AnchorPoint(shifted, OriginAnchor.Center), 350, 500);
        ShouldBeAt(OriginAnchorService.AnchorPoint(shifted, OriginAnchor.TopRight), 600, 800);
    }
}
