using System.Text;
using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Zajedničko razlaganje DXF-a u retke mora dati točno isti popis kao raniji Latin1 + Split + TrimEnd, a skeneri isti rezultat bez obzira na ulaz.</summary>
public sealed class DxfTextLinesTests
{
    private static List<string> Old(byte[] bytes) =>
        Encoding.Latin1.GetString(bytes).Split('\n').Select(l => l.TrimEnd('\r')).ToList();

    [Theory]
    [InlineData("")]
    [InlineData("\n")]
    [InlineData("0\nSECTION\n2\nENTITIES\n")]
    [InlineData("0\r\nSECTION\r\n2\r\nENTITIES\r\n0\r\nEOF")]
    [InlineData("  0\r\r\nSECTION  \n\n\n2\nVeoma dugacak redak vise od osam znakova\n9\n$INSUNITS\n70\n 4\n")]
    [InlineData("a\nb\nc\nd\ne\nf\ng\nh\nčćžšđ\né\n")]
    public void Lines_equals_legacy_split(string text)
    {
        var bytes = Encoding.Latin1.GetBytes(text);
        DxfText.Lines(bytes).ShouldBe(Old(bytes));
    }

    [Fact]
    public void Lines_equals_legacy_split_for_many_distinct_short_values()
    {
        var sb = new StringBuilder();
        for (var i = 0; i < 9000; i++)
        {
            sb.Append("10\r\n").Append((i * 0.37).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Append("\r\n");
        }

        var bytes = Encoding.Latin1.GetBytes(sb.ToString());
        DxfText.Lines(bytes).ShouldBe(Old(bytes));
    }

    [Fact]
    public void Scanners_give_same_result_from_bytes_and_from_shared_lines()
    {
        const string Text =
            "0\r\nSECTION\r\n2\r\nHEADER\r\n9\r\n$INSUNITS\r\n70\r\n 4\r\n0\r\nENDSEC\r\n" +
            "0\r\nSECTION\r\n2\r\nENTITIES\r\n0\r\nLINE\r\n5\r\nA1\r\n8\r\nL1\r\n0\r\nPOLYLINE\r\n 70\r\n 1\r\n8\r\nL1\r\n0\r\nVERTEX\r\n8\r\nL1\r\n0\r\nSEQEND\r\n" +
            "0\r\nCIRCLE\r\n67\r\n1\r\n8\r\nL2\r\n0\r\nENDSEC\r\n0\r\nEOF\r\n";
        var bytes = Encoding.Latin1.GetBytes(Text);
        var lines = DxfText.Lines(bytes);

        DxfHeaderScanner.ReadInsUnits(lines).ShouldBe(DxfHeaderScanner.ReadInsUnits(bytes));
        DxfHeaderScanner.ReadInsUnits(lines).ShouldBe(4);
        DxfEntityScanner.ScanLines(lines).ShouldBe(DxfEntityScanner.Scan(bytes));
        DxfEntityScanner.ScanLines(lines).Select(e => (e.Type, e.Handle, e.Layer, e.PaperSpace, e.Flags))
            .ShouldBe([("LINE", "A1", "L1", false, 0), ("POLYLINE", null, "L1", false, 1), ("CIRCLE", null, "L2", true, 0)]);
    }
}
