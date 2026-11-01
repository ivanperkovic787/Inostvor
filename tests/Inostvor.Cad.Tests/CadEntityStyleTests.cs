using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

public sealed class CadEntityStyleTests
{
    [Fact]
    public void Zadano_JeByLayer()
    {
        var line = new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(10, 0));
        line.Color.ShouldBe(CadEntity.ByLayerColor);
        line.Linetype.ShouldBe(CadEntity.ByLayerLinetype);
        line.LinetypeScale.ShouldBe(1.0);
        line.Lineweight.ShouldBe(CadEntity.ByLayerLineweight);
    }

    [Fact]
    public void CopyFrom_PrenosiStil_AliNeSlojIGeometriju()
    {
        var source = new CadLine(1, "A", new CadPoint(0, 0), new CadPoint(1, 1)) { Color = 1, Linetype = "Dashed", LinetypeScale = 2.5, Lineweight = 50 };
        var target = new CadLine(2, "B", new CadPoint(5, 5), new CadPoint(6, 6));

        var copy = CadEntityStyle.CopyFrom(target, source);

        copy.Color.ShouldBe(1);
        copy.Linetype.ShouldBe("Dashed");
        copy.LinetypeScale.ShouldBe(2.5);
        copy.Lineweight.ShouldBe(50);
        copy.Layer.ShouldBe("B");
        copy.Id.ShouldBe(2);
    }

    [Fact]
    public void CanonicalLinetype_NeovisnoOVelikimSlovima_NepoznatJeNull()
    {
        CadEntityStyle.CanonicalLinetype("dashed").ShouldBe("Dashed");
        CadEntityStyle.CanonicalLinetype("Nepoznat").ShouldBeNull();
    }
}
