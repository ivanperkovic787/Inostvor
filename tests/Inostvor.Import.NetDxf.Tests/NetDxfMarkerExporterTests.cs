using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Validation;
using Inostvor.Kernel.Primitives;
using netDxf;
using netDxf.Entities;
using Shouldly;
using Xunit;

namespace Inostvor.Import.NetDxf.Tests;

/// <summary>
/// ADR-029: izvoz DXF-a s oznakama grešaka. Dokaz kroz ROUND-TRIP — izvezi pa učitaj natrag:
/// geometrija na editabilnom layeru, oznake (kružić = gap, kvadrat = samopresjek) + mali unutarnji
/// kružić s TOČNOM lokacijom na ZAKLJUČANIM layerima, greške bez lokacije preskočene. Poseban test:
/// ponovni UVOZ preskače marker-layere (uvozi se samo geometrija).
/// </summary>
public sealed class NetDxfMarkerExporterTests
{
    private static Contour Square(int id)
    {
        var poly = new Polyline2(
        [
            new LineSeg(new Point2(0, 0), new Point2(10, 0)),
            new LineSeg(new Point2(10, 0), new Point2(10, 10)),
            new LineSeg(new Point2(10, 10), new Point2(0, 10)),
            new LineSeg(new Point2(0, 10), new Point2(0, 0)),
        ]);
        return new Contour(id, poly, "0", ContourKind.Outer, false);
    }

    private static ValidationIssue[] SampleIssues() =>
    [
        new(ValidationSeverity.Error, "SELF_INTERSECTION", "x", 3, new Point2(5, 5)),
        new(ValidationSeverity.Warning, "OPEN_CONTOUR", "y", 4, new Point2(1, 2)),
        new(ValidationSeverity.Info, "AUTO_JOINED_GAP", "z", 5, new Point2(8, 9)),
        new(ValidationSeverity.Info, "NO_LOCATION", "n"), // bez lokacije → preskočeno
    ];

    private static bool Near(Vector3 v, double x, double y)
        => Math.Abs(v.X - x) < 1e-6 && Math.Abs(v.Y - y) < 1e-6;

    private static string Temp() => Path.Combine(Path.GetTempPath(), $"inostvor_marker_{Guid.NewGuid():N}.dxf");

    [Fact]
    public void Export_GeometryEditable_MarkersLockedByType_WithPinpoint()
    {
        var path = Temp();
        try
        {
            new NetDxfMarkerExporter().Export(path, [Square(0)], SampleIssues());

            var doc = DxfDocument.Load(path);
            var all = doc.Entities.All.ToList();

            // Geometrijski layer editabilan; svi marker-layeri zaključani.
            doc.Layers[InostvorMarkerLayers.Geometry].IsLocked.ShouldBeFalse();
            doc.Layers[InostvorMarkerLayers.SelfIntersection].IsLocked.ShouldBeTrue();
            doc.Layers[InostvorMarkerLayers.Gap].IsLocked.ShouldBeTrue();
            doc.Layers[InostvorMarkerLayers.GapClosed].IsLocked.ShouldBeTrue();

            // Svaka od 3 označene greške: veliki marker + mali UNUTARNJI kružić (točna lokacija).
            // gap(1,2): kružić+pinpoint = 2; healed(8,9): 2; samopresjek(5,5): kvadrat + pinpoint = 1 kružić.
            var circles = all.OfType<Circle>().ToList();
            circles.Count.ShouldBe(5);
            circles.ShouldContain(c => Near(c.Center, 1, 2)); // gap
            circles.ShouldContain(c => Near(c.Center, 8, 9)); // healed
            circles.ShouldContain(c => Near(c.Center, 5, 5)); // pinpoint samopresjeka

            // Samopresjek = kvadrat (4 linije) na svom layeru.
            all.OfType<Line>().Count(l => string.Equals(l.Layer.Name, InostvorMarkerLayers.SelfIntersection, StringComparison.Ordinal))
                .ShouldBe(4);

            // Geometrija (4 linije kvadrata) na editabilnom geometrijskom layeru.
            all.OfType<Line>().Count(l => string.Equals(l.Layer.Name, InostvorMarkerLayers.Geometry, StringComparison.Ordinal))
                .ShouldBe(4);

            // Tekst-oznaka za svaku od 3 označene greške (ne za onu bez lokacije).
            all.OfType<Text>().Count().ShouldBe(3);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Theory]
    [InlineData("INOSTVOR_GAP", true)]              // stariji naziv (prije prefiksa) — mora se preskočiti
    [InlineData("INOSTVOR_SAMOPRESJEK", true)]      // stariji naziv
    [InlineData("INOSTVOR_GAP_ZATVOREN", true)]     // stariji naziv
    [InlineData("INOSTVOR_GRESKE_GAP", true)]       // novi prefiksirani naziv
    [InlineData("INOSTVOR_GRESKE_SAMOPRESJEK", true)]
    [InlineData("INOSTVOR_GEOMETRIJA", false)]      // geometrija — UVIJEK se uvozi
    [InlineData("0", false)]
    [InlineData("MojLayer", false)]
    public void IsMarkerLayer_SkipsAllInostvorExceptGeometry(string layer, bool expected)
        => InostvorMarkerLayers.IsMarkerLayer(layer).ShouldBe(expected);

    [Fact]
    public void Reimport_SkipsMarkerLayers_KeepsOnlyGeometry()
    {
        // ADR-029: popravljeni DXF se vrati s NAŠIM (zaključanim) marker-layerima; uvoz ih preskače,
        // uvozi se SAMO geometrija — korisnik ne mora ručno brisati oznake u CAD-u.
        var path = Temp();
        try
        {
            new NetDxfMarkerExporter().Export(path, [Square(0)], SampleIssues());

            var result = new NetDxfImporter().Import(path);

            result.Success.ShouldBeTrue(result.Error);
            result.Entities.Count.ShouldBe(4); // 4 linije kvadrata (geometrija)
            result.Entities.ShouldAllBe(e => e.Layer == InostvorMarkerLayers.Geometry);
            result.Entities.ShouldAllBe(e => e.SourceType == "LINE");
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
