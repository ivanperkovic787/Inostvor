using Inostvor.Core.Abstractions;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Geometry.Shapes;

/// <summary>Razvoji lima: plašt (krnjeg) stošca, prijelaz kvadrat–krug (triangulacija), segment koljena. Mjere su neutralne (sredina lima).</summary>
internal static class ShopDevelopments
{
    private const ShapeCategory C = ShapeCategory.Developments;

    private static readonly string[] Measured = ["Srednje (neutralne)", "Vanjske", "Unutarnje"];
    private static readonly string[] ElbowKinds = ["Puni segment", "Krajnji (polovični) segment"];

    public static IEnumerable<ShopShape> Create()
    {
        yield return Shop.S(
            "dev.cone",
            "Razvoj plašta (krnjeg) stošca",
            C,
            [
                Shop.Len("D1", "Donji promjer", 400),
                Shop.Opt("D2", "Gornji promjer (0 = puni stožac)", 200),
                Shop.Len("h", "Visina", 300),
                Shop.Opt("t", "Debljina lima", 0),
                Shop.Choice("mj", "Promjeri su", Measured),
                Shop.Cnt("n", "Broj dijelova plašta", 1, 1, 12, Shop.GGeo),
            ],
            p =>
            {
                var c = Cone(p);
                if (c.Cylinder)
                {
                    var w = Math.PI * c.D1 / p.N("n");
                    return [Kit.Poly(Kit.P(0, 0), Kit.P(w, 0), Kit.P(w, p["h"]), Kit.P(0, p["h"]))];
                }

                double a0 = (Math.PI / 2) - (c.Theta / 2), a1 = (Math.PI / 2) + (c.Theta / 2);
                if (c.Ri < 1e-6)
                {
                    return
                    [
                        new PathB(0, 0).Line(c.Ro * Math.Cos(a0), c.Ro * Math.Sin(a0)).Arc(0, 0, c.Ro * Math.Cos(a1), c.Ro * Math.Sin(a1)).Close("SHAPE/CONE"),
                    ];
                }

                return [Kit.AnnSec(0, 0, c.Ri, c.Ro, a0, a1)];
            },
            p =>
            {
                var c = Cone(p);
                return c.D1 <= 0 ? "Promjer je premalen za zadanu debljinu." : null;
            },
            p =>
            {
                var c = Cone(p);
                if (c.Cylinder)
                {
                    var w = Math.PI * c.D1 / p.N("n");
                    return [Dm.Lin(0, 0, w, 0, -w * 0.08, "π·D1 / n = " + Shop.F(w)), Dm.Lin(0, p["h"], 0, 0, -w * 0.08, "h")];
                }

                var deg = c.Theta * 180 / Math.PI;
                var list = new List<ShapeDimension>
                {
                    Dm.Rad(0, 0, c.Ro, "R = " + Shop.F(c.Ro), 90),
                    Dm.Note(0, c.Ro * 0.25, "kut = " + Shop.F(deg) + "°"),
                };
                if (c.Ri > 1e-6)
                {
                    list.Add(Dm.Rad(0, 0, c.Ri, "r = " + Shop.F(c.Ri), 90 + (deg / 4)));
                }

                return list;
            },
            new Dictionary<string, Func<Pv, bool>>
            {
                ["mj"] = p => p["t"] > 0,
            });

        yield return Shop.S(
            "dev.sqround",
            "Razvoj prijelaza kvadrat – krug",
            C,
            [
                Shop.Len("a", "Stranica kvadrata", 400),
                Shop.Len("D", "Promjer kruga", 250),
                Shop.Len("h", "Visina", 300),
                Shop.Cnt("n", "Podjela četvrtine kruga", 8, 2, 48, Shop.GGeo),
            ],
            p => [Kit.Poly(SquareToRound(p["a"], p["D"], p["h"], p.N("n")))],
            p => p["D"] > p["a"] * 1.4 ? "Promjer kruga D je prevelik za kvadrat a." : null,
            p =>
            {
                var pts = SquareToRound(p["a"], p["D"], p["h"], p.N("n"));
                var c1 = pts[1];
                var c2 = pts[2];
                return
                [
                    Dm.Lin(c1.X, c1.Y, c2.X, c2.Y, -p["a"] * 0.08, "a"),
                    Dm.Note(pts[0].X, pts[0].Y, "šav"),
                    Dm.Note((c1.X + c2.X) / 2, (c1.Y + c2.Y) / 2, "D, h → razvoj"),
                ];
            });

        yield return Shop.S(
            "dev.elbow",
            "Razvoj segmenta koljena",
            C,
            [
                Shop.Len("D", "Promjer cijevi (neutralni)", 200),
                Shop.Len("R", "Radijus koljena", 300),
                Shop.Ang("a", "Kut koljena", 90, 1, 180),
                Shop.Cnt("n", "Broj segmenata (s 2 krajnja)", 4, 2, 24, Shop.GGeo),
                Shop.Choice("v", "Segment", ElbowKinds),
            ],
            p => [Kit.Poly(Elbow(p))],
            p => p["R"] <= p["D"] / 2 ? "Radijus koljena R mora biti veći od D/2." : null,
            p =>
            {
                var w = Math.PI * p["D"];
                return
                [
                    Dm.Lin(0, Bottom(p), w, Bottom(p), -w * 0.06, "π·D = " + Shop.F(w)),
                    Dm.Note(w / 2, 0, "kut segmenta = " + Shop.F(p["a"] / (p.N("n") - 1)) + "°"),
                ];
            });
    }

    private static (bool Cylinder, double D1, double Ro, double Ri, double Theta) Cone(Pv p)
    {
        var corr = p.N("mj") switch { 1 => -p["t"], 2 => p["t"], _ => 0.0 };
        var d1 = p["D1"] + corr;
        var d2 = p["D2"] > 0 ? p["D2"] + corr : 0.0;
        if (d2 > d1)
        {
            (d1, d2) = (d2, d1);
        }

        if (d1 - d2 < 0.01)
        {
            return (true, d1, 0, 0, 0);
        }

        var dr = (d1 - d2) / 2;
        var slant = Math.Sqrt((p["h"] * p["h"]) + (dr * dr));
        var ro = slant * d1 / (d1 - d2);
        var ri = ro - slant;
        var theta = Math.PI * d1 / ro / p.N("n");
        return (false, d1, ro, ri, theta);
    }

    /// <summary>Razvoj prijelaza triangulacijom; šav na sredini jedne stranice kvadrata. Vraća obris (donji brid, pa luk unatrag).</summary>
    internal static Point2[] SquareToRound(double a, double d, double h, int n)
    {
        var r = d / 2;
        var half = a / 2;
        (double X, double Y, double Z) s3 = (0, -half, 0);
        (double X, double Y, double Z)[] c3 = [(half, -half, 0), (half, half, 0), (-half, half, 0), (-half, -half, 0)];
        var m = 4 * n;
        var q3 = new (double X, double Y, double Z)[m + 1];
        for (var k = 0; k <= m; k++)
        {
            var phi = (-Math.PI / 2) + (k * (Math.PI / 2) / n);
            q3[k] = (r * Math.Cos(phi), r * Math.Sin(phi), h);
        }

        var q2 = new Point2[m + 1];
        var s2 = new Point2(0, 0);
        q2[0] = new Point2(0, D3(s3, q3[0]));
        var corners = new Point2[4];
        corners[0] = Place(s2, q2[0], D3(s3, c3[0]), D3(q3[0], c3[0]), new Point2(-1, q2[0].Y / 2));
        var prevRef = s2;
        for (var ci = 0; ci < 4; ci++)
        {
            for (var k = (ci * n) + 1; k <= (ci + 1) * n; k++)
            {
                q2[k] = Place(corners[ci], q2[k - 1], D3(c3[ci], q3[k]), D3(q3[k - 1], q3[k]), prevRef);
                prevRef = q2[k - 1];
            }

            if (ci < 3)
            {
                var km = (ci + 1) * n;
                corners[ci + 1] = Place(corners[ci], q2[km], D3(c3[ci], c3[ci + 1]), D3(q3[km], c3[ci + 1]), q2[km - 1]);
                prevRef = corners[ci];
            }
        }

        var sEnd = Place(corners[3], q2[m], D3(c3[3], s3), D3(q3[m], s3), q2[m - 1]);
        var outline = new List<Point2> { s2, corners[0], corners[1], corners[2], corners[3], sEnd };
        for (var k = m; k >= 0; k--)
        {
            outline.Add(q2[k]);
        }

        return [.. outline];
    }

    private static double D3((double X, double Y, double Z) p, (double X, double Y, double Z) q)
    {
        double dx = p.X - q.X, dy = p.Y - q.Y, dz = p.Z - q.Z;
        return Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
    }

    /// <summary>Točka udaljena ra od A i rb od B, s druge strane pravca AB od <paramref name="reference"/>.</summary>
    private static Point2 Place(Point2 a, Point2 b, double ra, double rb, Point2 reference)
    {
        var d = a.DistanceTo(b);
        var along = ((ra * ra) - (rb * rb) + (d * d)) / (2 * d);
        var hgt = Math.Sqrt(Math.Max(0, (ra * ra) - (along * along)));
        double ux = (b.X - a.X) / d, uy = (b.Y - a.Y) / d;
        double bx = a.X + (along * ux), by = a.Y + (along * uy);
        var p1 = new Point2(bx - (hgt * uy), by + (hgt * ux));
        var p2 = new Point2(bx + (hgt * uy), by - (hgt * ux));
        var sRef = Side(reference, a, b);
        return Side(p1, a, b) * sRef <= 0 ? p1 : p2;
    }

    private static double Side(Point2 p, Point2 a, Point2 b)
        => ((b.X - a.X) * (p.Y - a.Y)) - ((b.Y - a.Y) * (p.X - a.X));

    private static double Bottom(Pv p) => p.N("v") == 1 ? 0 : -Half(p, 0);

    private static double Half(Pv p, double phi)
    {
        var beta = p.Rad("a") / Math.Max(1, p.N("n") - 1);
        return Math.Tan(beta / 2) * (p["R"] - (p["D"] / 2 * Math.Cos(phi)));
    }

    private static Point2[] Elbow(Pv p)
    {
        const int Steps = 96;
        var r = p["D"] / 2;
        var endPiece = p.N("v") == 1;
        var pts = new List<Point2>();
        if (endPiece)
        {
            pts.Add(new Point2(0, 0));
            pts.Add(new Point2(Math.Tau * r, 0));
        }
        else
        {
            for (var i = 0; i <= Steps; i++)
            {
                var phi = i * Math.Tau / Steps;
                pts.Add(new Point2(r * phi, -Half(p, phi)));
            }
        }

        for (var i = Steps; i >= 0; i--)
        {
            var phi = i * Math.Tau / Steps;
            pts.Add(new Point2(r * phi, Half(p, phi)));
        }

        return [.. pts];
    }
}
