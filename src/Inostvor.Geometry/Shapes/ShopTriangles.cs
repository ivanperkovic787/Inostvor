using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Geometry.Shapes;

/// <summary>Trokuti, trapezi, rebra te opći trokut/četverokut po stranicama i kutovima.</summary>
internal static class ShopTriangles
{
    private const ShapeCategory C = ShapeCategory.Triangles;

    private static readonly string[] TopKinds = ["Izrez", "Jezičak"];
    private static readonly string[] ClipKinds = ["Skošen", "Lučni"];

    public static IEnumerable<ShopShape> Create()
    {
        yield return Shop.S(
            "tri.iso",
            "Jednakokračni trokut",
            C,
            [Shop.Len("b", "Baza", 200), Shop.Len("h", "Visina", 150), Shop.Opt("ds", "Odrez vrha (ravni vrh)", 0)],
            p =>
            {
                double b = p["b"], h = p["h"], ds = p["ds"];
                return ds > 0
                    ? [Kit.Poly(Kit.P(0, 0), Kit.P(b, 0), Kit.P((b + ds) / 2, h), Kit.P((b - ds) / 2, h))]
                    : [Kit.Poly(Kit.P(0, 0), Kit.P(b, 0), Kit.P(b / 2, h))];
            },
            p => p["ds"] >= p["b"] - 1 ? "Ravni vrh ds mora biti manji od baze." : null,
            p => Dims(p["b"], p["h"]));

        yield return Shop.S(
            "tri.right",
            "Pravokutni trokut",
            C,
            [Shop.Len("b", "Kateta vodoravno", 200), Shop.Len("h", "Kateta okomito", 150)],
            p => [Kit.Poly(Kit.P(0, 0), Kit.P(p["b"], 0), Kit.P(0, p["h"]))],
            null,
            p => Dims(p["b"], p["h"]));

        yield return Shop.S(
            "tri.trapez",
            "Trapez",
            C,
            [
                Shop.Len("b", "Donja stranica", 300),
                Shop.Len("b1", "Gornja stranica", 150),
                Shop.Len("h", "Visina", 120),
                Shop.Off("e", "Pomak gornje stranice od sredine", 0),
            ],
            p =>
            {
                double b = p["b"], b1 = p["b1"], h = p["h"], c = (b / 2) + p["e"];
                return [Kit.Poly(Kit.P(0, 0), Kit.P(b, 0), Kit.P(c + (b1 / 2), h), Kit.P(c - (b1 / 2), h))];
            },
            null,
            p =>
            {
                double b = p["b"], h = p["h"], c = (b / 2) + p["e"], k = Math.Max(b, h) * 0.08;
                var d = Dims(b, h);
                d.Add(Dm.Lin(c - (p["b1"] / 2), h, c + (p["b1"] / 2), h, k, "b1"));
                return d;
            });

        yield return Shop.S(
            "tri.trapeztop",
            "Trapez s izrezom ili jezičkom",
            C,
            [
                Shop.Len("b", "Donja stranica", 300),
                Shop.Len("b1", "Gornja stranica", 180),
                Shop.Len("h", "Visina", 120),
                Shop.Choice("v", "Na vrhu", TopKinds),
                Shop.Len("b2", "Širina izreza/jezička", 60),
                Shop.Len("h2", "Dubina izreza / visina jezička", 30),
            ],
            p =>
            {
                double b = p["b"], b1 = p["b1"], h = p["h"], b2 = p["b2"], c = b / 2;
                var y2 = p.N("v") == 1 ? h + p["h2"] : h - p["h2"];
                return
                [
                    Kit.Poly(
                        Kit.P(0, 0), Kit.P(b, 0), Kit.P(c + (b1 / 2), h), Kit.P(c + (b2 / 2), h), Kit.P(c + (b2 / 2), y2),
                        Kit.P(c - (b2 / 2), y2), Kit.P(c - (b2 / 2), h), Kit.P(c - (b1 / 2), h)),
                ];
            },
            p => p["b2"] >= p["b1"] - 1 ? "Širina b2 mora biti manja od gornje stranice b1."
                : p.N("v") == 0 && p["h2"] >= p["h"] - 1 ? "Izrez je predubok (h2)." : null,
            p =>
            {
                double b = p["b"], h = p["h"], c = b / 2, k = Math.Max(b, h) * 0.08;
                var top = p.N("v") == 1 ? h + p["h2"] : h;
                var d = Dims(b, h);
                d.Add(Dm.Lin(c - (p["b2"] / 2), top, c + (p["b2"] / 2), top, k, "b2"));
                var x2 = c + (p["b2"] / 2);
                d.Add(p.N("v") == 1
                    ? Dm.Lin(x2, h, x2, h + p["h2"], -k * 0.6, "h2")
                    : Dm.Lin(x2, h - p["h2"], x2, h, -k * 0.6, "h2"));
                d.Add(Dm.Note(c + (p["b1"] / 2) + k, h, "b1"));
                return d;
            });

        yield return Shop.S(
            "tri.rib",
            "Rebro s izrezom za zavar",
            C,
            [
                Shop.Len("b", "Baza", 150),
                Shop.Len("h", "Visina", 150),
                Shop.Opt("b1", "Ravni vrh (gore)", 20),
                Shop.Opt("c", "Ravni kraj (na bazi)", 0),
                Shop.Opt("k", "Izrez za zavar u kutu", 15),
                Shop.Choice("v", "Oblik izreza", ClipKinds),
                Shop.Opt("d1", "Rupa za olakšanje", 0, group: Shop.GHoles),
                Shop.Len("x", "Rupa od okomitog ruba", 45, 0.5, group: Shop.GHoles),
                Shop.Len("y", "Rupa od baze", 45, 0.5, group: Shop.GHoles),
            ],
            p =>
            {
                double b = p["b"], h = p["h"], b1 = p["b1"], c = p["c"], k = p["k"];
                var path = new PathB(k, 0).Line(b, 0).Line(b, c).Line(b1, h).Line(0, h).Line(0, k);
                if (p.N("v") == 1)
                {
                    path.Arc(0, 0, k, 0, ccw: false);
                }

                var list = new List<ImportedEntity> { path.Close("SHAPE/RIB") };
                Shop.HoleIf(list, p["x"], p["y"], p["d1"]);
                return list;
            },
            p =>
            {
                double b = p["b"], h = p["h"], b1 = p["b1"], c = p["c"];
                if (b1 >= b - 1 || c >= h - 1)
                {
                    return "Ravni vrh b1 mora biti manji od b, a ravni kraj c manji od h.";
                }

                if (p["k"] >= Math.Min(b, h) / 2)
                {
                    return "Izrez za zavar k je prevelik.";
                }

                if (p["d1"] > 0)
                {
                    var r = (p["d1"] / 2) + 2;
                    var dist = DistToLine(new Point2(p["x"], p["y"]), new Point2(b, c), new Point2(b1, h));
                    if (p["x"] < r || p["y"] < r || dist < r || Side(new Point2(p["x"], p["y"]), new Point2(b, c), new Point2(b1, h)) < 0)
                    {
                        return "Rupa d1 ne stane u rebro (provjeri x, y, d1).";
                    }
                }

                return null;
            },
            p =>
            {
                double b = p["b"], h = p["h"], k = Math.Max(b, h) * 0.08;
                var d = Dims(b, h);
                if (p["b1"] > 0)
                {
                    d.Add(Dm.Lin(0, h, p["b1"], h, k, "b1"));
                }

                if (p["c"] > 0)
                {
                    d.Add(Dm.Lin(b, 0, b, p["c"], -k, "c"));
                }

                if (p["k"] > 0)
                {
                    d.Add(Dm.Note(p["k"] * 1.3, p["k"] * 1.3, "k"));
                }

                if (p["d1"] > 0)
                {
                    d.Add(Dm.Dia(p["x"], p["y"], p["d1"], "d1"));
                }

                return d;
            },
            new Dictionary<string, Func<Pv, bool>>
            {
                ["x"] = p => p["d1"] > 0,
                ["y"] = p => p["d1"] > 0,
                ["v"] = p => p["k"] > 0,
            });

        yield return Shop.S(
            "tri.sides",
            "Trokut po stranicama",
            C,
            [Shop.Len("a", "Baza", 200), Shop.Len("b", "Lijeva stranica", 150), Shop.Len("c", "Desna stranica", 180)],
            p =>
            {
                var apex = Apex(p["a"], p["b"], p["c"]);
                return [Kit.Poly(Kit.P(0, 0), Kit.P(p["a"], 0), apex)];
            },
            p => p["a"] >= p["b"] + p["c"] - 0.01 || p["b"] >= p["a"] + p["c"] - 0.01 || p["c"] >= p["a"] + p["b"] - 0.01
                ? "Stranice ne zatvaraju trokut (svaka mora biti kraća od zbroja ostalih dviju)." : null,
            p =>
            {
                var apex = Apex(p["a"], p["b"], p["c"]);
                var k = p["a"] * 0.08;
                return
                [
                    Dm.Lin(0, 0, p["a"], 0, -k, "a"),
                    Dm.Lin(apex.X, apex.Y, 0, 0, -k, "b"),
                    Dm.Lin(p["a"], 0, apex.X, apex.Y, -k, "c"),
                ];
            });

        yield return Shop.S(
            "tri.angles",
            "Trokut po bazi i kutovima",
            C,
            [Shop.Len("a", "Baza", 200), Shop.Ang("a1", "Kut lijevo", 60, 1, 178), Shop.Ang("a2", "Kut desno", 50, 1, 178)],
            p => [Kit.Poly(Kit.P(0, 0), Kit.P(p["a"], 0), ApexByAngles(p))],
            p => p["a1"] + p["a2"] >= 179.5 ? "Zbroj kutova a1 + a2 mora biti manji od 180°." : null,
            p =>
            {
                var k = p["a"] * 0.08;
                return
                [
                    Dm.Lin(0, 0, p["a"], 0, -k, "a"),
                    Dm.Note(k * 1.6, k * 0.5, "a1"),
                    Dm.Note(p["a"] - (k * 1.6), k * 0.5, "a2"),
                ];
            });

        yield return Shop.S(
            "tri.quad",
            "Četverokut po stranicama i kutovima",
            C,
            [
                Shop.Len("b", "Donja stranica", 300),
                Shop.Len("l1", "Lijeva stranica", 150),
                Shop.Ang("a1", "Kut lijevo (dolje)", 80, 1, 179),
                Shop.Len("l2", "Desna stranica", 150),
                Shop.Ang("a2", "Kut desno (dolje)", 70, 1, 179),
            ],
            p =>
            {
                var q = Quad(p);
                return [Kit.Poly(q[0], q[1], q[2], q[3])];
            },
            p =>
            {
                var q = Quad(p);
                return SegmentsCross(q[1], q[2], q[3], q[0]) || SegmentsCross(q[2], q[3], q[0], q[1])
                    ? "Stranice se sijeku — promijeni kutove ili duljine." : null;
            },
            p =>
            {
                var q = Quad(p);
                var k = p["b"] * 0.08;
                return
                [
                    Dm.Lin(0, 0, p["b"], 0, -k, "b"),
                    Dm.Lin(q[3].X, q[3].Y, 0, 0, -k, "l1"),
                    Dm.Lin(q[1].X, q[1].Y, q[2].X, q[2].Y, -k, "l2"),
                    Dm.Note(k * 1.6, k * 0.5, "a1"),
                    Dm.Note(p["b"] - (k * 1.6), k * 0.5, "a2"),
                ];
            });
    }

    private static List<ShapeDimension> Dims(double b, double h)
    {
        var k = Math.Max(b, h) * 0.08;
        return [Dm.Lin(0, 0, b, 0, -k, "b"), Dm.Lin(0, h, 0, 0, -k, "h")];
    }

    private static Point2 Apex(double a, double b, double c)
    {
        var x = ((a * a) + (b * b) - (c * c)) / (2 * a);
        var y = Math.Sqrt(Math.Max(0, (b * b) - (x * x)));
        return new Point2(x, y);
    }

    private static Point2 ApexByAngles(Pv p)
    {
        var a1 = p.Rad("a1");
        var a2 = p.Rad("a2");
        var left = p["a"] * Math.Sin(a2) / Math.Sin(a1 + a2);
        return new Point2(left * Math.Cos(a1), left * Math.Sin(a1));
    }

    private static Point2[] Quad(Pv p)
    {
        double b = p["b"], a1 = p.Rad("a1"), a2 = p.Rad("a2");
        return
        [
            new Point2(0, 0),
            new Point2(b, 0),
            new Point2(b + (p["l2"] * Math.Cos(Math.PI - a2)), p["l2"] * Math.Sin(Math.PI - a2)),
            new Point2(p["l1"] * Math.Cos(a1), p["l1"] * Math.Sin(a1)),
        ];
    }

    private static double Side(Point2 p, Point2 a, Point2 b)
        => ((b.X - a.X) * (p.Y - a.Y)) - ((b.Y - a.Y) * (p.X - a.X));

    private static double DistToLine(Point2 p, Point2 a, Point2 b)
        => Math.Abs(Side(p, a, b)) / Math.Max(1e-12, a.DistanceTo(b));

    private static bool SegmentsCross(Point2 a, Point2 b, Point2 c, Point2 d)
    {
        double d1 = Side(c, a, b), d2 = Side(d, a, b), d3 = Side(a, c, d), d4 = Side(b, c, d);
        return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
    }
}
