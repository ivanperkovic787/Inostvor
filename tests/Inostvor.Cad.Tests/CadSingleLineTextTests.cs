using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Vector Text s jednolinijskim fontom (otvoreni potezi, ne zatvoreni obrisi): model, EXPLODE i DXF.</summary>
public sealed class CadSingleLineTextTests : IDisposable
{
    private const string Stroke = "Stroke";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-single-line-" + Guid.NewGuid().ToString("N"));

    public CadSingleLineTextTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    /// <summary>Font „Stroke” crta slovo „L” dvama otvorenim potezima (bez zatvaranja), „Outline” isto slovo kao zatvoreni obris.</summary>
    private sealed class StrokeSource : ICadGlyphSource
    {
        public IReadOnlyList<string> Families { get; } = [Stroke, "Outline"];

        public bool IsSingleLine(string family) => family == Stroke;

        public CadGlyphOutline? GetOutline(string family, char ch)
        {
            if (ch != 'L')
            {
                return null;
            }

            IReadOnlyList<CadPoint> down = [new(0, 1), new(0, 0)];
            IReadOnlyList<CadPoint> across = [new(0, 0), new(0.5, 0)];
            IReadOnlyList<CadPoint> square = [new(0, 0), new(0.5, 0), new(0.5, 1), new(0, 1), new(0, 0)];
            return family == Stroke ? new CadGlyphOutline([down, across], 0.7) : new CadGlyphOutline([square], 0.7);
        }
    }

    private static CadVectorTextObject Make(string text, string family = Stroke)
    {
        var spec = new CadVectorTextSpec(text, family, 10, 1.0, CadVectorTextMode.Straight, CadTextAlignment.Left);
        return CadVectorTextObject.Create(new StrokeSource(), spec, "0", new CadPoint(5, 5), new CadPoint(1, 0), new CadPoint(0, 1), out var failure)
            .ShouldNotBeNull(failure);
    }

    [Fact]
    public void Izvor_javlja_koji_su_fontovi_jednolinijski()
    {
        var source = new StrokeSource();

        source.IsSingleLine(Stroke).ShouldBeTrue();
        source.IsSingleLine("Outline").ShouldBeFalse();
    }

    [Fact]
    public void Konture_jednolinijskog_fonta_su_otvoreni_potezi()
    {
        var text = Make("LL");

        text.IsSingleLine.ShouldBeTrue();
        text.ContoursClosed.ShouldBeFalse();
        text.Contours.Count.ShouldBe(4);
        text.Contours.ShouldAllBe(c => c.Count >= 2);
        Make("L", "Outline").IsSingleLine.ShouldBeFalse();
    }

    [Fact]
    public void Explode_daje_otvorene_polilinije()
    {
        var text = Make("L");

        var parts = text.ToPolylines("0").OfType<CadPolyline>().ToList();

        parts.Count.ShouldBe(text.Contours.Count);
        parts.ShouldAllBe(p => !p.Closed);
    }

    [Fact]
    public void DXF_zadrzava_otvorene_poteze_i_vraca_uredjiv_objekt()
    {
        var doc = new CadDocument();
        var text = Make("LL");
        doc.Add(text);

        var path = Path.Combine(_dir, "single.dxf");
        var written = CadDxfWriter.Write(doc, path, acknowledgeUnsupported: true);
        written.Success.ShouldBeTrue(written.Error);
        var read = CadDxfReader.Read(path);
        read.Success.ShouldBeTrue(read.Error);

        var back = read.Document!.Entities.OfType<CadVectorTextObject>().ShouldHaveSingleItem();
        read.Document.Entities.Count.ShouldBe(1);
        back.IsSingleLine.ShouldBeTrue();
        back.Spec.ShouldBe(text.Spec);
        back.Contours.Count.ShouldBe(text.Contours.Count);
    }
}
