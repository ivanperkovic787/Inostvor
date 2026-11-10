using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>
/// Predfilter snapa (<see cref="CadSnapIndex"/>) ne smije promijeniti NIJEDAN rezultat: za svaki pokazivac, vrstu snapa i bazu rezultat mora biti
/// jednak onom kad se prolaze svi entiteti. Pokriva sve ogranicene vrste, luk/kruznicu (sredista izvan okvira luka), bulge polilinije,
/// zatvorene likove (tezista), XLINE/RAY i tocke (uvijek kandidati) te promjenu dokumenta (osvjezavanje predmemorije).
/// </summary>
public sealed class CadSnapIndexTests
{
    private static CadDocument RandomDocument(int seed, int count)
    {
        var rnd = new Random(seed);
        var doc = new CadDocument();
        double R(double lo, double hi) => lo + (rnd.NextDouble() * (hi - lo));
        CadPoint P() => new(R(-100, 100), R(-100, 100));

        for (var i = 0; i < count; i++)
        {
            switch (rnd.Next(8))
            {
                case 0:
                    doc.Add(new CadLine(0, "0", P(), P()));
                    break;
                case 1:
                    doc.Add(new CadCircle(0, "0", P(), R(0.5, 30)));
                    break;
                case 2:
                    doc.Add(new CadArc(0, "0", P(), R(0.5, 30), R(0, 360), R(0, 360)));
                    break;
                case 3:
                    doc.Add(new CadPolyline(0, "0", [new CadVertex(R(-100, 100), R(-100, 100), R(-1, 1)), new CadVertex(R(-100, 100), R(-100, 100), R(-1, 1)), new CadVertex(R(-100, 100), R(-100, 100), 0)], false));
                    break;
                case 4:
                    doc.Add(new CadPolyline(0, "0", [new CadVertex(R(-100, 100), R(-100, 100), R(-0.8, 0.8)), new CadVertex(R(-100, 100), R(-100, 100), 0), new CadVertex(R(-100, 100), R(-100, 100), R(-0.8, 0.8))], true));
                    break;
                case 5:
                    doc.Add(new CadConstructionLine(0, "0", P(), new CadPoint(1, R(-1, 1)), rnd.Next(2) == 0));
                    break;
                case 6:
                    doc.Add(new CadPointMark(0, "0", P()));
                    break;
                default:
                    doc.Add(new CadLine(0, "0", P(), P()));
                    break;
            }
        }

        return doc;
    }

    private static void AssertSame(CadDocument doc, CadPoint cursor, double tol, CadSnapKinds kinds, CadPoint? basePoint)
    {
        var indexed = CadSnap.Find(doc, cursor, tol, kinds, basePoint);
        var full = CadSnap.FindUnindexed(doc, cursor, tol, kinds, basePoint);
        indexed.ShouldBe(full, $"kursor {cursor}, tol {tol}, vrste {kinds}");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void IndeksiraniSnap_DajeIstiRezultatKaoPunProlaz_NaNasumicnimCrtezima(int seed)
    {
        var doc = RandomDocument(seed, 120);
        var rnd = new Random(seed + 100);
        var kindSets = new[] { CadSnapKinds.All, CadSnapKinds.Endpoint | CadSnapKinds.Midpoint, CadSnapKinds.Center | CadSnapKinds.GeometricCenter | CadSnapKinds.Quadrant, CadSnapKinds.Nearest | CadSnapKinds.Perpendicular | CadSnapKinds.Tangent, CadSnapKinds.Intersection | CadSnapKinds.ApparentIntersection };

        for (var i = 0; i < 400; i++)
        {
            var cursor = new CadPoint(-110 + (rnd.NextDouble() * 220), -110 + (rnd.NextDouble() * 220));
            var tol = new[] { 0.3, 1.0, 4.0 }[rnd.Next(3)];
            CadPoint? basePoint = rnd.Next(2) == 0 ? null : new CadPoint(rnd.NextDouble() * 50, rnd.NextDouble() * 50);
            AssertSame(doc, cursor, tol, kindSets[rnd.Next(kindSets.Length)], basePoint);
        }
    }

    [Fact]
    public void IndeksiraniSnap_NaKrajevimaICentrima_DajeIstiRezultat()
    {
        var doc = RandomDocument(7, 80);
        // Pokazivac tocno na svakom krajnjem/srednjem/sredisnjem polozaju entiteta (najosjetljiviji slucaj za predfilter).
        foreach (var e in doc.Entities.ToArray())
        {
            var probes = new List<CadPoint>();
            switch (e)
            {
                case CadLine l:
                    probes.Add(l.Start);
                    probes.Add(l.End);
                    probes.Add(new CadPoint((l.Start.X + l.End.X) / 2, (l.Start.Y + l.End.Y) / 2));
                    break;
                case CadCircle c:
                    probes.Add(c.Center);
                    probes.Add(new CadPoint(c.Center.X + c.Radius, c.Center.Y));
                    break;
                case CadArc a:
                    probes.Add(a.Center);
                    break;
                case CadPolyline p:
                    probes.Add(new CadPoint(p.Vertices[0].X, p.Vertices[0].Y));
                    break;
            }

            foreach (var probe in probes)
            {
                AssertSame(doc, new CadPoint(probe.X + 0.05, probe.Y - 0.05), 0.5, CadSnapKinds.All, null);
            }
        }
    }

    [Fact]
    public void IndeksiraniSnap_NakonPromjeneDokumenta_NemaZastarjelePredmemorije()
    {
        var doc = RandomDocument(11, 60);
        var cursor = new CadPoint(10, 10);
        AssertSame(doc, cursor, 1.0, CadSnapKinds.All, null);

        // Novi entiteti tocno uz pokazivac: indeks ih mora vidjeti odmah.
        doc.Add(new CadLine(0, "0", new CadPoint(9.8, 10.1), new CadPoint(30, 40)));
        doc.Add(new CadCircle(0, "0", new CadPoint(10.2, 9.9), 3));
        AssertSame(doc, cursor, 1.0, CadSnapKinds.All, null);
        CadSnap.Find(doc, cursor, 1.0, CadSnapKinds.Endpoint).ShouldNotBeNull();

        var last = doc.Entities[^1];
        doc.Remove(last.Id);
        AssertSame(doc, cursor, 1.0, CadSnapKinds.All, null);
    }
}
