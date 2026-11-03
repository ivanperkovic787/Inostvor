using Inostvor.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Objekt POINT: pomak, stil točaka u korisničkim postavkama, sloj POINTS.</summary>
public sealed class CadPointMarkTests
{
    [Fact]
    public void Pomak_MijenjaPolozajTocke()
    {
        var point = new CadPointMark(1, CadPointMark.PointLayerName, new CadPoint(2, 3));

        var moved = CadTransforms.Move(point, 10, -1).ShouldBeOfType<CadPointMark>();

        moved.Position.X.ShouldBe(12, 1e-9);
        moved.Position.Y.ShouldBe(2, 1e-9);
        point.Bounds.MinX.ShouldBe(2, 1e-9);
    }

    [Fact]
    public void SlojTocaka_JeNarancastBroj30()
    {
        CadPointMark.PointLayerName.ShouldBe("POINTS");
        CadPointMark.PointLayer.ColorIndex.ShouldBe(30);
    }

    [Fact]
    public void StilTocaka_PamtiSeUKorisnickimPostavkama()
    {
        var path = Path.Combine(Path.GetTempPath(), "inostvor-pt-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var style = new CadPointStyle(CadPointShape.Cross, Circle: true, Square: false, Size: 7.5);
            new CadUserOptions(CadUserOptions.FactorySnapKinds) { PointStyle = style }.Save(path);

            CadUserOptions.LoadOrCreate(path).PointStyle.ShouldBe(style);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ZadaniStilTocaka_NijeUJsonu()
    {
        CadUserOptions.Defaults.ToJson().ShouldNotContain("pointStyle");
        CadUserOptions.Defaults.PointStyle.ShouldBe(CadPointStyle.Default);
    }

    [Fact]
    public void Node_HvataPolozajTocke_SamoKadJeUkljucen()
    {
        var doc = new CadDocument();
        doc.AddLayer(CadPointMark.PointLayer);
        doc.Add(new CadPointMark(0, CadPointMark.PointLayerName, new CadPoint(5, 5)));

        var hit = CadSnap.Find(doc, new CadPoint(5.1, 5.1), 0.5, CadSnapKinds.Node).ShouldNotBeNull();
        hit.Kind.ShouldBe(CadSnapKinds.Node);
        hit.Point.X.ShouldBe(5, 1e-9);
        hit.Point.Y.ShouldBe(5, 1e-9);

        CadSnap.Find(doc, new CadPoint(5.1, 5.1), 0.5, CadSnapKinds.Endpoint).ShouldBeNull();
    }
}
