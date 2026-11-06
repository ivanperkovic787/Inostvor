using ACadSharp.Entities;
using ACadSharp.IO;
using Inostvor.Cad.Dwg;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Vector Text u DWG-u: konture + parametri u proširenim podacima (XDATA); provjera ponovnim čitanjem je dio spremanja.</summary>
public sealed class CadVectorTextDwgTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-vtext-dwg-" + Guid.NewGuid().ToString("N"));
    private readonly DwgCadDocumentSaver _saver = new();

    public CadVectorTextDwgTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private sealed class SquareSource : ICadGlyphSource
    {
        public IReadOnlyList<string> Families { get; } = ["Fake"];

        public CadGlyphOutline? GetOutline(string family, char ch)
        {
            if (ch != 'A')
            {
                return null;
            }

            IReadOnlyList<CadPoint> shape = [new(0, 0), new(0.6, 0), new(0.6, 1), new(0, 1), new(0, 0)];
            return new CadGlyphOutline([shape], 0.8);
        }
    }

    private static CadVectorTextSpec Spec(string text) => new(text, "Fake", 10, 1.0, CadVectorTextMode.Straight, CadTextAlignment.Left);

    private static CadVectorTextObject Make(CadVectorTextSpec spec)
        => CadVectorTextObject.Create(new SquareSource(), spec, "0", new CadPoint(5, 5), new CadPoint(1, 0), new CadPoint(0, 1), out var failure).ShouldNotBeNull(failure);

    private ACadSharp.CadDocument Save(CadDocument doc, string name, bool ack = false)
    {
        var path = Path.Combine(_dir, name);
        var r = _saver.Save(doc, path, new CadSaveRequest(CadSaveMode.ExportCopy, ack));
        r.Success.ShouldBeTrue(r.Error);
        return DwgReader.Read(path, null);
    }

    private static List<LwPolyline> Tagged(ACadSharp.CadDocument back)
        => [.. back.Entities.OfType<LwPolyline>().Where(p => p.ExtendedData.TryGet(DwgDocumentMapper.VectorTextApp, out _))];

    [Fact]
    public void Parametri_teksta_preživljavaju_zapis_u_DWG()
    {
        var spec = Spec("A A") with { Alignment = CadTextAlignment.Middle, Margin = CadBoxMargin.Normal };
        var text = Make(spec);
        var doc = new CadDocument();
        doc.Add(text);

        var back = Save(doc, "tekst.dwg");

        var tagged = Tagged(back);
        tagged.Count.ShouldBe(text.Contours.Count);
        back.Entities.OfType<LwPolyline>().Count().ShouldBe(text.Contours.Count);
        var first = tagged.Select(p =>
        {
            p.ExtendedData.TryGet(DwgDocumentMapper.VectorTextApp, out var data).ShouldBeTrue();
            return CadVectorTextCodec.ReadFields(data!.Records.Select(r => r.RawValue).OfType<string>());
        }).First(f => f.ContainsKey("T"));
        CadVectorTextCodec.ParseSpec(first, out var origin, out _, out _).ShouldBe(spec);
        origin.X.ShouldBe(5, 1e-9);
    }

    [Fact]
    public void Tekst_na_dužini_sprema_i_krivulju()
    {
        var curve = new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(200, 0));
        var text = Make(Spec("AA") with { Mode = CadVectorTextMode.Curve, Curve = curve });
        var doc = new CadDocument();
        doc.Add(text);

        var back = Save(doc, "krivulja.dwg");

        Tagged(back).Count.ShouldBe(text.Contours.Count);
    }

    [Fact]
    public void Tekst_na_nezapisivoj_krivulji_sprema_samo_konture_uz_potvrdu()
    {
        var ellipse = new CadEllipse(0, "0", new CadPoint(0, 0), new CadPoint(100, 0), 0.5, 0, Math.PI * 2);
        var spec = Spec("AA") with { Mode = CadVectorTextMode.Curve, Curve = ellipse };
        var text = new CadVectorTextObject(0, "0", spec, new CadPoint(0, 0), new CadPoint(1, 0), new CadPoint(0, 1), Make(Spec("AA")).Contours);
        var doc = new CadDocument();
        doc.Add(text);

        var refused = _saver.Save(doc, Path.Combine(_dir, "bez.dwg"), new CadSaveRequest(CadSaveMode.ExportCopy));
        refused.Success.ShouldBeFalse();

        var back = Save(doc, "potvrdeno.dwg", ack: true);

        Tagged(back).ShouldBeEmpty();
        back.Entities.OfType<LwPolyline>().Count().ShouldBe(text.Contours.Count);
    }
}
