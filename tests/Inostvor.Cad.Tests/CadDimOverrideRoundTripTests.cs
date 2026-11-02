using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Svojstva pojedine kote iz Svojstava (kotne/pomoćne linije, tekst, decimalni znak, razmaci) preživljavaju spremanje i ponovno otvaranje.</summary>
public sealed class CadDimOverrideRoundTripTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-dimovr-" + Guid.NewGuid().ToString("N"));

    public CadDimOverrideRoundTripTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void SvojstvaKote_PreživljavajuSpremanjeIOtvaranje()
    {
        var style = CadDimStyle.Default with
        {
            SuppressDimLine1 = true,
            SuppressExtension2 = true,
            TextAbove = false,
            TextAligned = false,
            DecimalSeparator = ',',
            SuppressTrailingZeros = true,
            DimLineExtend = 1.5,
        };
        var doc = new CadDocument();
        doc.Add(new CadDimension(0, "0", CadDimKind.Linear, style, new CadPoint(0, 0), new CadPoint(100, 0), new CadPoint(50, 10), default));

        var path = Path.Combine(_dir, "dim.dxf");
        CadDxfWriter.Write(doc, path, acknowledgeUnsupported: true).Error.ShouldBeNull();

        var read = CadDxfReader.Read(path);
        read.Error.ShouldBeNull();
        var s = read.Document!.Entities.OfType<CadDimension>().Single().Style;
        s.SuppressDimLine1.ShouldBeTrue();
        s.SuppressDimLine2.ShouldBeFalse();
        s.SuppressExtension2.ShouldBeTrue();
        s.SuppressExtension1.ShouldBeFalse();
        s.TextAbove.ShouldBeFalse();
        s.TextAligned.ShouldBeFalse();
        s.DecimalSeparator.ShouldBe(',');
        s.SuppressTrailingZeros.ShouldBeTrue();
        s.DimLineExtend.ShouldBe(1.5, 1e-9);
    }

    [Fact]
    public void DodatnaSvojstvaKote_DimdliPrekidFont_PreživljavajuSpremanjeIOtvaranje()
    {
        var style = CadDimStyle.Default with { BaselineSpacing = 5.5, BreakSize = 2.25, Font = CadDimFont.Italic, FontFamily = "Arial" };
        var doc = new CadDocument();
        doc.Add(new CadDimension(0, "0", CadDimKind.Linear, style, new CadPoint(0, 0), new CadPoint(100, 0), new CadPoint(50, 10), default));

        var path = Path.Combine(_dir, "extras.dxf");
        CadDxfWriter.Write(doc, path, acknowledgeUnsupported: true).Error.ShouldBeNull();

        var read = CadDxfReader.Read(path);
        read.Error.ShouldBeNull();
        var s = read.Document!.Entities.OfType<CadDimension>().Single().Style;
        s.BaselineSpacing.ShouldBe(5.5, 1e-9);
        s.BreakSize.ShouldBe(2.25, 1e-9);
        s.Font.ShouldBe(CadDimFont.Italic);
        s.FontFamily.ShouldBe("Arial");
    }

    [Theory]
    [InlineData(CadDimArrow.Oblique)]
    [InlineData(CadDimArrow.Dot)]
    public void OblikStrelicePoKoti_PreživljavaSpremanjeIOtvaranje(CadDimArrow arrow)
    {
        var doc = new CadDocument();
        doc.Add(new CadDimension(0, "0", CadDimKind.Linear, CadDimStyle.Default with { Arrow = arrow }, new CadPoint(0, 0), new CadPoint(100, 0), new CadPoint(50, 10), default));

        var path = Path.Combine(_dir, "arrow-" + arrow + ".dxf");
        CadDxfWriter.Write(doc, path, acknowledgeUnsupported: true).Error.ShouldBeNull();

        var read = CadDxfReader.Read(path);
        read.Error.ShouldBeNull();
        read.Document!.Entities.OfType<CadDimension>().Single().Style.Arrow.ShouldBe(arrow);
    }
}
