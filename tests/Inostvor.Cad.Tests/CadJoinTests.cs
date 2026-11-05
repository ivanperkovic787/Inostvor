using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>JOIN: spajanje dužina, lukova i polilinija u polilinije (orijentacija, bulge, širine, zatvaranje, odbijanje).</summary>
public sealed class CadJoinTests : IDisposable
{
    private const double Tol = 1e-9;
    private static readonly double QuarterBulge = Math.Tan(Math.PI / 8);
    private static readonly int[] Ids12 = [1, 2];
    private static readonly int[] Ids1234 = [1, 2, 3, 4];

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-join-" + Guid.NewGuid().ToString("N"));

    public CadJoinTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    private static CadLine L(int id, double x1, double y1, double x2, double y2) => new(id, "0", new CadPoint(x1, y1), new CadPoint(x2, y2));

    private static CadPolyline P(int id, params CadVertex[] vertices) => new(id, "0", vertices, false);

    private static void V(CadVertex v, double x, double y, double bulge, double sw, double ew)
    {
        v.X.ShouldBe(x, Tol);
        v.Y.ShouldBe(y, Tol);
        v.Bulge.ShouldBe(bulge, Tol);
        v.StartWidth.ShouldBe(sw, Tol);
        v.EndWidth.ShouldBe(ew, Tol);
    }

    private static CadJoinGroup Single(CadJoinOutcome outcome)
    {
        outcome.Groups.Count.ShouldBe(1, string.Join(" | ", outcome.Notes));
        return outcome.Groups[0];
    }

    private static bool Noted(CadJoinOutcome outcome, string text) => outcome.Notes.Any(n => n.Contains(text, StringComparison.Ordinal));

    [Fact]
    public void LineLine_SpajaUJednuPolilineju()
    {
        var group = Single(CadJoin.Join([L(1, 0, 0, 10, 0), L(2, 10, 0, 10, 10)]));

        group.SourceIds.ToArray().ShouldBe(Ids12);
        group.Result.Id.ShouldBe(1);
        group.Result.Closed.ShouldBeFalse();
        group.Result.Vertices.Count.ShouldBe(3);
        V(group.Result.Vertices[0], 0, 0, 0, 0, 0);
        V(group.Result.Vertices[1], 10, 0, 0, 0, 0);
        V(group.Result.Vertices[2], 10, 10, 0, 0, 0);
    }

    [Fact]
    public void LineLine_BiloKojaOrijentacija_AutomatskiSeOkrece()
    {
        var secondFlipped = Single(CadJoin.Join([L(1, 0, 0, 10, 0), L(2, 10, 10, 10, 0)]));
        var firstFlipped = Single(CadJoin.Join([L(1, 10, 0, 0, 0), L(2, 10, 0, 10, 10)]));
        var bothFlipped = Single(CadJoin.Join([L(1, 10, 0, 0, 0), L(2, 10, 10, 10, 0)]));

        foreach (var group in new[] { secondFlipped, firstFlipped, bothFlipped })
        {
            group.Result.Vertices.Count.ShouldBe(3);
            V(group.Result.Vertices[0], 0, 0, 0, 0, 0);
            V(group.Result.Vertices[1], 10, 0, 0, 0, 0);
            V(group.Result.Vertices[2], 10, 10, 0, 0, 0);
        }
    }

    [Fact]
    public void LineArc_LukOstajeLukKaoBulge()
    {
        var arc = new CadArc(2, "0", new CadPoint(10, 10), 10, 270, 360); // od (10,0) do (20,10)

        var group = Single(CadJoin.Join([L(1, 0, 0, 10, 0), arc]));

        group.Result.Vertices.Count.ShouldBe(3);
        V(group.Result.Vertices[0], 0, 0, 0, 0, 0);
        V(group.Result.Vertices[1], 10, 0, QuarterBulge, 0, 0);
        V(group.Result.Vertices[2], 20, 10, 0, 0, 0);
    }

    [Fact]
    public void ArcArc_ObrnutiLuk_PreracunavaBulgeSuprotnogPredznaka()
    {
        var upperLeft = new CadArc(1, "0", new CadPoint(0, 0), 10, 90, 180);
        var upperRight = new CadArc(2, "0", new CadPoint(0, 0), 10, 0, 90);

        var group = Single(CadJoin.Join([upperLeft, upperRight]));

        // Put ide od (-10,0) preko (0,10) do (10,0): u smjeru kazaljke na satu, pa su oba bulgea negativna.
        group.Result.Vertices.Count.ShouldBe(3);
        V(group.Result.Vertices[0], -10, 0, -QuarterBulge, 0, 0);
        V(group.Result.Vertices[1], 0, 10, -QuarterBulge, 0, 0);
        V(group.Result.Vertices[2], 10, 0, 0, 0, 0);
    }

    [Fact]
    public void PolylinePolyline_PrenosiSirinePoSegmentu()
    {
        var a = P(1, new CadVertex(0, 0, 0, 2, 2), new CadVertex(10, 0, 0, 0, 0));
        var b = P(2, new CadVertex(10, 0, 0.3, 2, 2), new CadVertex(10, 10, 0, 0, 0));

        var group = Single(CadJoin.Join([a, b]));

        group.Result.Vertices.Count.ShouldBe(3);
        V(group.Result.Vertices[0], 0, 0, 0, 2, 2);
        V(group.Result.Vertices[1], 10, 0, 0.3, 2, 2);
        V(group.Result.Vertices[2], 10, 10, 0, 0, 0);
    }

    [Fact]
    public void RazliceSirineNaSpoju_ZadanoOdbija_KeepSpajaBezGubitkaSirine()
    {
        var a = P(1, new CadVertex(0, 0, 0, 2, 2), new CadVertex(10, 0, 0, 0, 0));
        var b = P(2, new CadVertex(10, 0, 0, 5, 5), new CadVertex(10, 10, 0, 0, 0));

        var refused = CadJoin.Join([a, b]);
        var kept = Single(CadJoin.Join([a, b], widths: CadJoinWidthMode.Keep));

        refused.Groups.ShouldBeEmpty();
        Noted(refused, "Širine").ShouldBeTrue();
        V(kept.Result.Vertices[0], 0, 0, 0, 2, 2);
        V(kept.Result.Vertices[1], 10, 0, 0, 5, 5);
    }

    [Fact]
    public void DuzinaSaSirokomPolilinijom_Odbija_ASuzenomKrajuSpaja()
    {
        var wide = P(1, new CadVertex(0, 0, 0, 4, 4), new CadVertex(10, 0, 0, 0, 0));
        var tapered = P(1, new CadVertex(0, 0, 0, 4, 0), new CadVertex(10, 0, 0, 0, 0));
        var line = L(2, 10, 0, 10, 10);

        CadJoin.Join([wide, line]).Groups.ShouldBeEmpty();
        var group = Single(CadJoin.Join([tapered, line]));

        V(group.Result.Vertices[0], 0, 0, 0, 4, 0);
        V(group.Result.Vertices[1], 10, 0, 0, 0, 0);
    }

    [Fact]
    public void ZatvaraKonturu_CetiriDuzineUBiloKojojOrijentaciji()
    {
        var group = Single(CadJoin.Join([L(1, 0, 0, 10, 0), L(2, 10, 10, 10, 0), L(3, 10, 10, 0, 10), L(4, 0, 10, 0, 0)]));

        group.Result.Closed.ShouldBeTrue();
        group.SourceIds.ToArray().ShouldBe(Ids1234);
        group.Result.Vertices.Count.ShouldBe(4);
        V(group.Result.Vertices[0], 0, 0, 0, 0, 0);
        V(group.Result.Vertices[1], 10, 0, 0, 0, 0);
        V(group.Result.Vertices[2], 10, 10, 0, 0, 0);
        V(group.Result.Vertices[3], 0, 10, 0, 0, 0);
    }

    [Fact]
    public void ZatvaraKonturu_DuzineILukoviOstajuLukovi()
    {
        var group = Single(CadJoin.Join(
        [
            L(1, 0, 0, 10, 0),
            new CadArc(2, "0", new CadPoint(10, 5), 5, 270, 90),
            L(3, 10, 10, 0, 10),
            new CadArc(4, "0", new CadPoint(0, 5), 5, 90, 270),
        ]));

        group.Result.Closed.ShouldBeTrue();
        group.Result.Vertices.Count.ShouldBe(4);
        group.Result.Vertices[0].Bulge.ShouldBe(0, Tol);
        group.Result.Vertices[1].Bulge.ShouldBe(1, Tol);
        group.Result.Vertices[2].Bulge.ShouldBe(0, Tol);
        group.Result.Vertices[3].Bulge.ShouldBe(1, Tol);
    }

    [Fact]
    public void DvosmislenSpoj_TriKrajaUIstojTocki_NeSpaja()
    {
        var outcome = CadJoin.Join([L(1, 0, 0, 10, 0), L(2, 0, 0, 0, 10), L(3, 0, 0, -10, 0)]);

        outcome.Groups.ShouldBeEmpty();
        Noted(outcome, "Dvosmislen").ShouldBeTrue();
    }

    [Fact]
    public void Razmak_IzvanTolerancijeNeSpaja_SaVecomToleranciomSpaja()
    {
        var a = L(1, 0, 0, 10, 0);
        var b = L(2, 10.01, 0, 10.01, 10);

        CadJoin.Join([a, b]).Groups.ShouldBeEmpty();
        var group = Single(CadJoin.Join([a, b], tolerance: 0.1));

        V(group.Result.Vertices[1], 10, 0, 0, 0, 0);
        V(group.Result.Vertices[2], 10.01, 10, 0, 0, 0);
    }

    [Fact]
    public void NepodrzaniObjekti_SePreskacuIPrijavljuju_OriginaliSeNeDiraju()
    {
        var closed = new CadPolyline(2, "0", [new CadVertex(0, 0, 0), new CadVertex(5, 0, 0), new CadVertex(5, 5, 0)], true);
        var entities = new CadEntity[] { new CadCircle(1, "0", new CadPoint(0, 0), 5), closed, L(3, 0, 0, 1, 1) };

        var outcome = CadJoin.Join(entities);

        outcome.Groups.ShouldBeEmpty();
        Noted(outcome, "CIRCLE ×1").ShouldBeTrue();
        Noted(outcome, "zatvorena polilinija ×1").ShouldBeTrue();
        entities.Length.ShouldBe(3);
    }

    [Fact]
    public void RezultatNasljedjujeSloj_BojuITipLinijePrvogObjekta()
    {
        var first = new CadLine(1, "A", new CadPoint(0, 0), new CadPoint(10, 0)) { Color = 3, Linetype = "Dashed" };
        var second = new CadLine(2, "B", new CadPoint(10, 0), new CadPoint(10, 10)) { Color = 5 };

        var group = Single(CadJoin.Join([first, second]));

        group.Result.Layer.ShouldBe("A");
        group.Result.Color.ShouldBe(3);
        group.Result.Linetype.ShouldBe("Dashed");
    }

    [Fact]
    public void Polilinija_ZavrsetkomNaPocetku_SeZatvaraSama()
    {
        var open = P(1, new CadVertex(0, 0, 0, 1, 1), new CadVertex(10, 0, 0, 1, 1), new CadVertex(10, 10, 0.2, 1, 1), new CadVertex(0, 0, 0, 0, 0));

        var group = Single(CadJoin.Join([open]));

        group.Result.Closed.ShouldBeTrue();
        group.Result.Vertices.Count.ShouldBe(3);
        V(group.Result.Vertices[2], 10, 10, 0.2, 1, 1);
    }

    [Fact]
    public void JoinTo_SpajaSamoNaCiljnuPolilineju()
    {
        var target = P(1, new CadVertex(0, 0, 0), new CadVertex(10, 0, 0));
        var others = new CadEntity[] { L(2, 10, 0, 10, 10), L(3, 50, 0, 60, 0), L(4, 60, 0, 60, 10) };

        var outcome = CadJoin.JoinTo(target, others);

        var group = Single(outcome);
        group.SourceIds.ToArray().ShouldBe(Ids12);
        group.Result.Id.ShouldBe(1);
        group.Result.Vertices.Count.ShouldBe(3);
    }

    [Fact]
    public void Dxf_SpojenaZatvorenaKonturaSLukovima_Prezivljava()
    {
        var group = Single(CadJoin.Join(
        [
            L(1, 0, 0, 10, 0),
            new CadArc(2, "0", new CadPoint(10, 5), 5, 270, 90),
            L(3, 10, 10, 0, 10),
            new CadArc(4, "0", new CadPoint(0, 5), 5, 90, 270),
        ]));
        var doc = new CadDocument();
        doc.Add(group.Result);
        var path = Path.Combine(_dir, "joined.dxf");

        var written = CadDxfWriter.Write(doc, path, acknowledgeUnsupported: true);
        written.Success.ShouldBeTrue(written.Error);
        var read = CadDxfReader.Read(path);
        read.Success.ShouldBeTrue(read.Error);

        var back = read.Document!.Entities.OfType<CadPolyline>().ShouldHaveSingleItem();
        back.Closed.ShouldBeTrue();
        back.Vertices.Count.ShouldBe(4);
        back.Vertices[1].Bulge.ShouldBe(1, 1e-6);
        back.Vertices[3].Bulge.ShouldBe(1, 1e-6);
    }
}
