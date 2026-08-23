using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-035 (2·C-3b1d): 9-pozicijski origin picker računa OriginOffset iz sidra ROTIRANOG okvira.
/// Ključno: pri θ=0 to je klasični „kut = min, središte = centar"; pri rotaciji sidro se vraća u
/// source frame preko R(−θ), tako da odabrano zaslonsko sidro postane stvarna nul-točka.
/// </summary>
public sealed class OriginAnchorServiceTests
{
    private const double Tol = 1e-9;

    private static void ShouldBePoint(Point2 actual, double x, double y)
    {
        actual.X.ShouldBe(x, Tol);
        actual.Y.ShouldBe(y, Tol);
    }

    [Fact]
    public void Theta0_SvaSidra_NaOkviru()
    {
        var b = new Aabb(10, 20, 110, 220); // 100×200
        var o = Point2.Origin;

        ShouldBePoint(OriginAnchorService.FromAnchor(o, b, 0, OriginAnchor.BottomLeft), 10, 20);
        ShouldBePoint(OriginAnchorService.FromAnchor(o, b, 0, OriginAnchor.BottomRight), 110, 20);
        ShouldBePoint(OriginAnchorService.FromAnchor(o, b, 0, OriginAnchor.TopLeft), 10, 220);
        ShouldBePoint(OriginAnchorService.FromAnchor(o, b, 0, OriginAnchor.TopRight), 110, 220);
        ShouldBePoint(OriginAnchorService.FromAnchor(o, b, 0, OriginAnchor.Center), 60, 120);
        ShouldBePoint(OriginAnchorService.FromAnchor(o, b, 0, OriginAnchor.TopCenter), 60, 220);
        ShouldBePoint(OriginAnchorService.FromAnchor(o, b, 0, OriginAnchor.BottomCenter), 60, 20);
        ShouldBePoint(OriginAnchorService.FromAnchor(o, b, 0, OriginAnchor.MiddleLeft), 10, 120);
        ShouldBePoint(OriginAnchorService.FromAnchor(o, b, 0, OriginAnchor.MiddleRight), 110, 120);
    }

    [Fact]
    public void Theta0_UkljucujeTrenutniOrigin()
    {
        // OriginOffset je kumulativan: sidro se dodaje na trenutnu nul-točku.
        var b = new Aabb(0, 0, 100, 50);
        ShouldBePoint(OriginAnchorService.FromAnchor(new Point2(5, 7), b, 0, OriginAnchor.BottomLeft), 5, 7);
        ShouldBePoint(OriginAnchorService.FromAnchor(new Point2(5, 7), b, 0, OriginAnchor.TopRight), 105, 57);
    }

    [Fact]
    public void Theta90_ZaslonskiKut_MapiraNaPraviSourceKut()
    {
        // Dio (0,0)..(100,50), rotiran 90° CCW → na zaslonu (tijesni okvir) zauzima (-50,0)..(0,100).
        // Pozivatelj prosljeđuje VEĆ rotirane (tijesne) granice; sidro se vraća u source frame preko R(−θ).
        var rotated90 = new Aabb(-50, 0, 0, 100);
        // „Donji-lijevo NA ZASLONU" = izvorni gornji-lijevi kut (0,50).
        ShouldBePoint(OriginAnchorService.FromAnchor(Point2.Origin, rotated90, 90, OriginAnchor.BottomLeft), 0, 50);
        // „Gornji-lijevo na zaslonu" = izvorni gornji-desni (100,50).
        ShouldBePoint(OriginAnchorService.FromAnchor(Point2.Origin, rotated90, 90, OriginAnchor.TopLeft), 100, 50);
        // Centar: (-25,50) → R(−90) → (50,25).
        ShouldBePoint(OriginAnchorService.FromAnchor(Point2.Origin, rotated90, 90, OriginAnchor.Center), 50, 25);
    }

    [Fact]
    public void FromDelta_ZaslonskiPomak_PoRotaciji()
    {
        ShouldBePoint(OriginAnchorService.FromDelta(Point2.Origin, 0, 5, 7), 5, 7);
        // θ=90: zaslonski (5,7) → source R(−90)·(5,7) = (7,−5).
        ShouldBePoint(OriginAnchorService.FromDelta(Point2.Origin, 90, 5, 7), 7, -5);
        // Kumulativno na trenutnu nul-točku.
        ShouldBePoint(OriginAnchorService.FromDelta(new Point2(1, 2), 0, 5, 7), 6, 9);
    }
}
