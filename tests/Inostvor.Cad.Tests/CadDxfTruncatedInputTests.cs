using System.Diagnostics;
using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Regresija: odrezani DXF (bez EOF) tjera netDxf u beskonacno cekanje; CAD citac mora pasti odmah s greskom.</summary>
public sealed class CadDxfTruncatedInputTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-t-" + Guid.NewGuid().ToString("N"));

    public CadDxfTruncatedInputTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void OdrezanDxf_BezEof_PadaOdmahSPorukom()
    {
        var path = Path.Combine(_dir, "truncated.dxf");
        File.WriteAllText(path, "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1015\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n0\nLINE\n8\n0\n10\n0\n20\n0\n");

        var sw = Stopwatch.StartNew();
        var r = CadDxfReader.Read(path, null);
        sw.Stop();

        r.Document.ShouldBeNull();
        r.Error.ShouldNotBeNull().ShouldContain("EOF");
        sw.ElapsedMilliseconds.ShouldBeLessThan(2000);
    }

    [Fact]
    public void HasEofMarker_PrazanIDobar()
    {
        CadDxfReader.HasEofMarker([]).ShouldBeFalse();
        CadDxfReader.HasEofMarker("0\nENDSEC\n0\nEOF\n"u8.ToArray()).ShouldBeTrue();
        CadDxfReader.HasEofMarker("0\r\nEOF"u8.ToArray()).ShouldBeTrue();
    }
}
