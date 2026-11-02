using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Pogled pri spremanju (DXF VPORT *Active) vraća se pri ponovnom čitanju; pogled ne mijenja reviziju dokumenta.</summary>
public sealed class CadSavedViewTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-view-" + Guid.NewGuid().ToString("N"));

    public CadSavedViewTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void ZapisanPogled_VracaSePriCitanju_BezPromjeneRevizije()
    {
        var doc = new CadDocument();
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 50)));
        var revision = doc.Revision;
        doc.SavedView = new CadSavedView(40.5, 20.25, 75);
        doc.Revision.ShouldBe(revision);

        var path = Path.Combine(_dir, "view.dxf");
        var written = CadDxfWriter.Write(doc, path, acknowledgeUnsupported: true);
        written.Error.ShouldBeNull();

        var read = CadDxfReader.Read(path);
        read.Error.ShouldBeNull();
        var view = read.Document!.SavedView;
        view.ShouldNotBeNull();
        view.CenterX.ShouldBe(40.5, 1e-6);
        view.CenterY.ShouldBe(20.25, 1e-6);
        view.Height.ShouldBe(75, 1e-6);
    }
}
