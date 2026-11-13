using Inostvor.Core.Abstractions;
using Inostvor.Kernel.Primitives;
using static Inostvor.Geometry.Shapes.Kit;

namespace Inostvor.Geometry.Shapes;

/// <summary>Krivulje i lukovi: elipse, isječci, prstenasti isječci, polumjesec, leća, kapljica, luk-prorez…</summary>
internal static class CurveShapes
{
    public static List<DataShape> All()
    {
        var list = new List<DataShape>
        {
            S("lib.curve.ellipse", "Elipsa", ShapeCategory.Curves,
                [L("w", "Širina", 100), L("h", "Visina", 60)],
                p => [Ellipse(p["w"] / 2.0, p["h"] / 2.0, p["w"] / 2.0, p["h"] / 2.0)]),

            S("lib.curve.halfellipse", "Poluelipsa", ShapeCategory.Curves,
                [L("w", "Širina", 100), L("h", "Visina", 40)],
                p =>
                {
                    var pts = new List<Point2>();
                    for (var i = 0; i <= 60; i++)
                    {
                        var t = i * Math.PI / 60.0;
                        pts.Add(P((p["w"] / 2.0) + (p["w"] / 2.0 * Math.Cos(t)), p["h"] * Math.Sin(t)));
                    }

                    return [Poly([.. pts])];
                }),

            S("lib.curve.semicircle", "Polukrug", ShapeCategory.Curves,
                [L("d", "Promjer", 100)],
                p => [new PathB(0, 0).Line(p["d"], 0).Arc(p["d"] / 2.0, 0, 0, 0).Close("SHAPE/SEMI")]),

            S("lib.curve.quarter", "Četvrtina kruga", ShapeCategory.Curves,
                [L("r", "Polumjer", 80)],
                p => [new PathB(0, 0).Line(p["r"], 0).Arc(0, 0, 0, p["r"]).Close("SHAPE/QUARTER")]),

            S("lib.curve.sector", "Kružni isječak", ShapeCategory.Curves,
                [L("r", "Polumjer", 80), An("angle", "Kut isječka", 60, 5, 355)],
                p =>
                {
                    var a = p.Rad("angle");
                    return [new PathB(0, 0).Line(p["r"], 0).Arc(0, 0, p["r"] * Math.Cos(a), p["r"] * Math.Sin(a)).Close("SHAPE/SECTOR")];
                }),

            S("lib.curve.segment", "Kružni odsječak", ShapeCategory.Curves,
                [L("d", "Promjer kruga", 100), Ct("cutPct", "Udaljenost reza od središta (% polumjera)", 50, 0, 95)],
                p =>
                {
                    var r = p["d"] / 2.0;
                    var k = r * p["cutPct"] / 100.0;
                    var half = Math.Sqrt((r * r) - (k * k));
                    return [new PathB(r - half, r - k).Line(r + half, r - k).Arc(r, r, r - half, r - k).Close("SHAPE/SEGMENT")];
                }),

            AnnularSector("lib.curve.bend90", "Zavoj 90° (četvrt prstena)", 90),
            AnnularSector("lib.curve.halfring", "Polukružni prsten", 180),
            AnnularSector("lib.curve.cring", "Prsten otvoren (C)", 300),

            S("lib.curve.crescent", "Polumjesec", ShapeCategory.Curves,
                [L("outer", "Vanjski promjer", 100, 2), L("inner", "Unutarnji promjer", 80, 1), L("offset", "Pomak središta", 25, 0.5)],
                p =>
                {
                    double r = p["outer"] / 2.0, ri = p["inner"] / 2.0, dx = p["offset"];
                    var x0 = ((dx * dx) + (r * r) - (ri * ri)) / (2.0 * dx);
                    var y0 = Math.Sqrt(Math.Max(0.0, (r * r) - (x0 * x0)));
                    return [new PathB(x0, y0).Arc(0, 0, x0, -y0).Arc(dx, 0, x0, y0, false).Close("SHAPE/CRESCENT")];
                },
                p => (p["offset"] > Math.Abs((p["outer"] / 2.0) - (p["inner"] / 2.0)) && p["offset"] < (p["outer"] / 2.0) + (p["inner"] / 2.0))
                    ? null
                    : "Pomak mora biti između razlike i zbroja polumjera (krugovi se moraju sjeći)."),

            S("lib.curve.lens", "Leća (vesica)", ShapeCategory.Curves,
                [L("chord", "Tetiva (duljina)", 100, 2), L("sag", "Debljina/2 (strelica)", 25, 0.5)],
                p =>
                {
                    double c = p["chord"], s = p["sag"];
                    var r = ((c * c / 4.0) + (s * s)) / (2.0 * s);
                    return [new PathB(c, 0).Arc(c / 2.0, s - r, 0, 0).Arc(c / 2.0, r - s, c, 0).Close("SHAPE/LENS")];
                },
                p => p["sag"] < (p["chord"] / 2.0) ? null : "Strelica mora biti manja od pola tetive."),

            S("lib.curve.doubled", "Krug s dva ravna reza (dvostruki D)", ShapeCategory.Curves,
                [L("d", "Promjer", 100, 2), L("across", "Razmak ravnina", 80, 1)],
                p =>
                {
                    var r = p["d"] / 2.0;
                    var f = p["across"] / 2.0;
                    var hx = Math.Sqrt(Math.Max(0.0, (r * r) - (f * f)));
                    return [new PathB(r + f, r + hx).Arc(r, r, r - f, r + hx).Line(r - f, r - hx).Arc(r, r, r + f, r - hx).Close("SHAPE/DOUBLED")];
                },
                p => p["across"] < p["d"] ? null : "Razmak ravnina mora biti manji od promjera."),

            S("lib.curve.teardrop", "Kapljica", ShapeCategory.Curves,
                [L("d", "Promjer kruga", 60, 2), L("tip", "Udaljenost vrha od središta", 80, 2)],
                p =>
                {
                    double r = p["d"] / 2.0, l = p["tip"];
                    var phi = Math.Acos(r / l);
                    double q1x = r * Math.Cos((Math.PI / 2.0) - phi), q1y = r * Math.Sin((Math.PI / 2.0) - phi);
                    double q2x = r * Math.Cos((Math.PI / 2.0) + phi), q2y = r * Math.Sin((Math.PI / 2.0) + phi);
                    return [new PathB(q1x, q1y).Line(0, l).Line(q2x, q2y).Arc(0, 0, q1x, q1y).Close("SHAPE/DROP")];
                },
                p => p["tip"] > (p["d"] / 2.0) ? null : "Vrh mora biti dalje od ruba kruga."),

            S("lib.curve.arch", "Luk (portal)", ShapeCategory.Curves,
                [L("w", "Širina", 80), L("h", "Ukupna visina", 120)],
                p =>
                {
                    double w = p["w"], h = p["h"], r = w / 2.0;
                    return [new PathB(0, 0).Line(w, 0).Line(w, h - r).Arc(r, h - r, 0, h - r).Close("SHAPE/ARCH")];
                },
                p => p["h"] > (p["w"] / 2.0) ? null : "Visina mora biti veća od pola širine."),

            S("lib.curve.arcslot", "Prorez po luku", ShapeCategory.Curves,
                [L("rm", "Srednji polumjer", 60, 2), L("w", "Širina proreza", 12, 1), An("angle", "Kut luka", 90, 5, 350)],
                p =>
                {
                    double rm = p["rm"], hw = p["w"] / 2.0, th = p.Rad("angle");
                    double ro = rm + hw, ri = rm - hw;
                    double c1x = rm * Math.Cos(th), c1y = rm * Math.Sin(th);
                    return
                    [
                        new PathB(ro, 0)
                            .Arc(0, 0, ro * Math.Cos(th), ro * Math.Sin(th))
                            .Arc(c1x, c1y, ri * Math.Cos(th), ri * Math.Sin(th))
                            .Arc(0, 0, ri, 0, false)
                            .Arc(rm, 0, ro, 0)
                            .Close("SHAPE/ARCSLOT"),
                    ];
                },
                p => p["rm"] > (p["w"] / 2.0) + 0.5 ? null : "Srednji polumjer mora biti veći od pola širine."),
        };

        return list;
    }

    private static DataShape AnnularSector(string id, string name, double defaultAngle)
        => S(id, name, ShapeCategory.Curves,
            [L("outer", "Vanjski polumjer", 60, 2), L("inner", "Unutarnji polumjer", 40, 0.5), An("angle", "Kut", defaultAngle, 5, 355)],
            p =>
            {
                double ro = p["outer"], ri = p["inner"], a = p.Rad("angle");
                return
                [
                    new PathB(ri, 0)
                        .Line(ro, 0)
                        .Arc(0, 0, ro * Math.Cos(a), ro * Math.Sin(a))
                        .Line(ri * Math.Cos(a), ri * Math.Sin(a))
                        .Arc(0, 0, ri, 0, false)
                        .Close("SHAPE/ANNSECTOR"),
                ];
            },
            p => p["inner"] < p["outer"] ? null : "Unutarnji polumjer mora biti manji od vanjskog.");
}
