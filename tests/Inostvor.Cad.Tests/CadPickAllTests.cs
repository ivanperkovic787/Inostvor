using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>C1 izrez 5 (Ctrl+A): <see cref="CadHitTester.PickAll"/> uz isto pravilo odabirljivosti kao Pick/PickWindow.</summary>
public sealed class CadPickAllTests
{
    [Fact]
    public void PickAll_VracaSamoEntiteteNaVidljivimOtkljucanimSlojevima()
    {
        var d = new CadDocument();
        d.AddLayer(new CadLayer("HID", Visible: false));
        d.AddLayer(new CadLayer("FRZ", Frozen: true));
        d.AddLayer(new CadLayer("LOCK", Locked: true));
        var a = d.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 0)));
        d.Add(new CadLine(0, "HID", new CadPoint(0, 1), new CadPoint(1, 1)));
        d.Add(new CadLine(0, "FRZ", new CadPoint(0, 2), new CadPoint(1, 2)));
        d.Add(new CadLine(0, "LOCK", new CadPoint(0, 3), new CadPoint(1, 3)));
        var b = d.Add(new CadCircle(0, "0", new CadPoint(5, 5), 2));

        var all = CadHitTester.PickAll(d);

        all.Select(e => e.Id).ShouldBe(new[] { a.Id, b.Id });
    }

    [Fact]
    public void PickAll_PrazanDokument_PrazanPopis()
    {
        CadHitTester.PickAll(new CadDocument()).ShouldBeEmpty();
    }
}
