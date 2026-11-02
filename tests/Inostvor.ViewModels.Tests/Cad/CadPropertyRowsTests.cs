using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>Properties panel: geometrija po tipu entiteta, izračunata iz postojećeg modela.</summary>
public sealed class CadPropertyRowsTests
{
    private static string V(CadEntity e, string name)
        => CadPropertyRows.Geometry(e, "mm").First(r => r.Name == name).Value;

    [Fact]
    public void Linija_DeltaDuljinaKut()
    {
        var l = new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(30, 40));

        V(l, "Delta X").ShouldBe("30");
        V(l, "Delta Y").ShouldBe("40");
        V(l, "Duljina").ShouldBe("50 mm");
        V(l, "Kut").ShouldBe("53.13°");
    }

    [Fact]
    public void Kruznica_PromjerOpsegPovrsina()
    {
        var c = new CadCircle(1, "0", new CadPoint(5, 5), 10);

        V(c, "Promjer").ShouldBe("20 mm");
        V(c, "Opseg").ShouldBe("62.832 mm");
        V(c, "Površina").ShouldBe("314.159 mm²");
    }

    [Fact]
    public void Luk_UkupniKutDuljinaKrajnjeTocke()
    {
        var a = new CadArc(1, "0", new CadPoint(0, 0), 10, 0, 90);

        V(a, "Ukupni kut").ShouldBe("90°");
        V(a, "Duljina luka").ShouldBe("15.708 mm");
        V(a, "Početak X").ShouldBe("10");
        V(a, "Kraj Y").ShouldBe("10");
    }

    [Fact]
    public void ZatvorenaPolilinija_DuljinaIPovrsina()
    {
        var p = new CadPolyline(1, "0", [new CadVertex(0, 0, 0), new CadVertex(10, 0, 0), new CadVertex(10, 10, 0), new CadVertex(0, 10, 0)], true);

        V(p, "Vrhova").ShouldBe("4");
        V(p, "Zatvorena").ShouldBe("Da");
        V(p, "Duljina").ShouldBe("40 mm");
        V(p, "Površina").ShouldBe("100 mm²");
    }

    [Fact]
    public void Polilinija_SirinaIVisinaPoVrhovima()
    {
        var p = new CadPolyline(1, "0", [new CadVertex(0, 0, 0), new CadVertex(30, 5, 0), new CadVertex(10, 20, 0)], false);

        V(p, "Širina (vrhovi)").ShouldBe("30 mm");
        V(p, "Visina (vrhovi)").ShouldBe("20 mm");
    }

    [Fact]
    public void OtvorenaPolilinijaSLukom_DuljinaBezPovrsine()
    {
        // Polukrug: tetiva 20, bulge 1 (središnji kut 180°) → luk = π · 10.
        var p = new CadPolyline(1, "0", [new CadVertex(0, 0, 1), new CadVertex(20, 0, 0)], false);

        V(p, "Duljina").ShouldBe("31.416 mm");
        V(p, "Zaobljenih segmenata").ShouldBe("1");
        CadPropertyRows.Geometry(p, "mm").Any(r => r.Name == "Površina").ShouldBeFalse();
    }

    [Fact]
    public void PunaElipsa_PovrsinaIOmjer()
    {
        var e = new CadEllipse(1, "0", new CadPoint(0, 0), new CadPoint(10, 0), 0.5, 0, 2 * Math.PI);

        V(e, "Velika poluos").ShouldBe("10 mm");
        V(e, "Mala poluos").ShouldBe("5 mm");
        V(e, "Površina").ShouldBe("157.08 mm²");
        V(e, "Puna elipsa").ShouldBe("Da");
    }

    [Fact]
    public void Spline_StupanjIBrojevi()
    {
        var pts = new[] { new CadPoint(0, 0), new CadPoint(10, 0) };
        var s = new CadSpline(1, "0", 1, [0, 0, 1, 1], pts, null, false, pts, 0.01);

        V(s, "Stupanj").ShouldBe("1");
        V(s, "Kontrolnih točaka").ShouldBe("2");
        V(s, "Racionalna").ShouldBe("Ne");
        V(s, "Duljina (približno)").ShouldBe("10 mm");
    }
}
