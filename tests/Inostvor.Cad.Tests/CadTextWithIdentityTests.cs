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

    [Fact]
    public void Copies_of_same_text_at_other_positions_and_angles_have_exact_independent_strokes()
    {
        // Prvi tekst puni spremnik rasporeda slova; drugi (drugi položaj, zakret, mjerilo širine, isti redak/font/visina) ga koristi.
        // Rezultat mora biti jednak onome što daje tekst s nepoznatim retkom (isti sadržaj, a drugačija visina nije u spremniku).
        var first = new CadText(1, "TEXT", new CadPoint(0, 0), "ARRAY 12", 4, 0, string.Empty);
        _ = first.Strokes;
        var second = new CadText(2, "TEXT", new CadPoint(50, -30), "ARRAY 12", 4, 37, string.Empty, 1.3, 5);
        var viaCache = second.Strokes;

        // Isti tekst s neznatno različitom visinom ne smije koristiti isti unos: potezi se moraju razlikovati.
        var other = new CadText(3, "TEXT", new CadPoint(50, -30), "ARRAY 12", 4.5, 37, string.Empty, 1.3, 5);
        other.Strokes.Count.ShouldBe(viaCache.Count);
        other.Strokes.SelectMany(s => s.Points).ToList().ShouldNotBe(viaCache.SelectMany(s => s.Points).ToList());

        // Ponovno čitanje istog zapisa daje istu geometriju točku po točku.
        var again = new CadText(2, "TEXT", new CadPoint(50, -30), "ARRAY 12", 4, 37, string.Empty, 1.3, 5).Strokes;
        again.Count.ShouldBe(viaCache.Count);
        for (var s = 0; s < again.Count; s++)
        {
            again[s].Closed.ShouldBe(viaCache[s].Closed);
            again[s].Points.ShouldBe(viaCache[s].Points);
        }
    }
}
