using Inostvor.Core.Abstractions;
using Inostvor.Kernel.Primitives;
using static Inostvor.Geometry.Shapes.Kit;

namespace Inostvor.Geometry.Shapes;

/// <summary>Dekorativni oblici: srce, štit i „pločasti" krugovi s n režnjeva (scalloped).</summary>
internal static class DecorShapes
{
    private const ShapeCategory C = ShapeCategory.Decorative;

    public static List<DataShape> All()
    {
        var list = new List<DataShape>
        {
            S("lib.decor.heart", "Srce", C,
                [L("w", "Širina", 100, 4)],
                p =>
                {
                    var s = p["w"] / 32.0;
                    var pts = new Point2[144];
                    for (var i = 0; i < pts.Length; i++)
                    {
                        var t = i * Math.Tau / pts.Length;
                        var x = 16.0 * Math.Pow(Math.Sin(t), 3.0);
                        var y = (13.0 * Math.Cos(t)) - (5.0 * Math.Cos(2.0 * t)) - (2.0 * Math.Cos(3.0 * t)) - Math.Cos(4.0 * t);
                        pts[i] = P(x * s, y * s);
                    }

                    return [Poly(pts)];
                }),

            S("lib.decor.shield", "Štit", C,
                [L("w", "Širina", 80, 4), L("h", "Visina", 100, 4), L("shoulder", "Visina ramena", 55, 1)],
                p =>
                {
                    double w = p["w"], h = p["h"], sh = Math.Min(p["shoulder"], h - 1.0);
                    return [Poly(P(w / 2.0, 0), P(w, h - sh), P(w, h), P(0, h), P(0, h - sh))];
                }),
        };

        foreach (var n in new[] { 3, 4, 5, 6, 8, 10, 12, 16 })
        {
            var lobes = n;
            list.Add(S(Id("decor", "scallop", n), "Krug s " + N(n) + " režnjeva", C,
                [L("D", "Promjer kružnice vrhova", 100, 6)],
                p =>
                {
                    var r = p["D"] / 2.0;
                    var v = Ngon(lobes, r, r, r, 0.0);
                    var b = new PathB(v[0].X, v[0].Y);
                    for (var i = 0; i < lobes; i++)
                    {
                        var a = v[i];
                        var c = v[(i + 1) % lobes];
                        b.Arc((a.X + c.X) / 2.0, (a.Y + c.Y) / 2.0, c.X, c.Y);
                    }

                    return [b.Close("SHAPE/SCALLOP")];
                }));
        }

        return list;
    }
}
