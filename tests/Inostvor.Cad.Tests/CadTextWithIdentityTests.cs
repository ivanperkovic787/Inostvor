using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Kopija s drugim Id-em/slojem mora imati točno iste poteze kao nezavisno izračunata kopija.</summary>
public sealed class CadTextWithIdentityTests
{
    [Fact]
    public void WithIdentity_strokes_equal_independently_built_copy()
    {
        var text = new CadText(1, "TEXT", new CadPoint(3, -2), "Inostvor 123", 5, 30, string.Empty, 1.2, 10);
        var shared = text.WithIdentity(7, "L1");
        var independent = text with { Id = 7, Layer = "L1" };

        shared.Id.ShouldBe(7);
        shared.Layer.ShouldBe("L1");
        shared.Strokes.Count.ShouldBe(independent.Strokes.Count);
        for (var s = 0; s < shared.Strokes.Count; s++)
        {
            shared.Strokes[s].Closed.ShouldBe(independent.Strokes[s].Closed);
            shared.Strokes[s].Points.ShouldBe(independent.Strokes[s].Points);
        }
    }
}
