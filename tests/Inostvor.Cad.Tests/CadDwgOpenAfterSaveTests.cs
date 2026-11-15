using Inostvor.Cad.Dwg;
using Inostvor.Import.AcadSharp;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>DWG zapisan Save As-om mora se otvoriti istim putem kao i svaki drugi DWG (uvoz s konfiguracijom čitača).</summary>
public sealed class CadDwgOpenAfterSaveTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-dwg-open-" + Guid.NewGuid().ToString("N"));

    public CadDwgOpenAfterSaveTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void ZapisanDwg_OtvaraSeKrozUvozCadModula()
    {
        var doc = new CadDocument();
        doc.SetSourceUnits(CadDrawingUnits.Millimeters);
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 50)));
        doc.Add(new CadCircle(0, "0", new CadPoint(20, 20), 7.5));
        doc.Add(new CadArc(0, "0", new CadPoint(50, 25), 12, 10, 200));
        doc.Add(new CadPolyline(0, "0", [new CadVertex(0, 0, 0), new CadVertex(40, 0, 0.4), new CadVertex(40, 20, 0)], true));

        var path = Path.Combine(_dir, "cad.dwg");
        var saved = new DwgCadDocumentSaver().Save(doc, path, new CadSaveRequest(CadSaveMode.ExportCopy, false));
        saved.Success.ShouldBeTrue(saved.Error);

        var dxf = Path.Combine(_dir, "cad.dxf");
        DwgDxfConverter.ConvertToDxf(path, dxf).ShouldBeNull();
        File.Exists(dxf).ShouldBeTrue();
    }
}
