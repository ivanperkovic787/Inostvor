using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Primitivi INSERT-a (predalocirana lista, dijelovi upisani izravno) moraju biti točno isti i istim redoslijedom kao slijed primitiva dijelova.</summary>
public sealed class CadSnapPrimsOfInsertTests
{
    [Fact]
    public void Insert_prims_equal_concatenated_part_prims_in_order()
    {
        var entities = new List<CadEntity>
        {
            new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(5, 1)),
            new CadText(2, "0", new CadPoint(1, 1), "Inostvor 12", 3, 10, string.Empty),
            new CadCircle(3, "0", new CadPoint(2, 2), 1.5),
            new CadText(4, "0", new CadPoint(-4, 2), "ARRAY", 2, 0, string.Empty, 1.2, 5),
        };
        var definition = new CadBlockDefinition("B", new CadPoint(0, 0), entities);
        var insert = new CadInsert(9, "0", definition, new CadPoint(10, -5), 1.5, 30, false);

        var expected = new List<CadSnap.Prim>();
        foreach (var part in insert.Explode())
        {
            expected.AddRange(CadSnap.PrimsOfUncached(part));
        }

        var actual = CadSnap.PrimsOfUncached(insert);
        actual.Count.ShouldBeGreaterThan(entities.Count);
        actual.ShouldBe(expected);
        CadSnap.PrimsOf(insert).ShouldBe(expected);
    }
}
