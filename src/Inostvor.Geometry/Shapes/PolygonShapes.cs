using Inostvor.Core.Abstractions;
using static Inostvor.Geometry.Shapes.Kit;

namespace Inostvor.Geometry.Shapes;

/// <summary>Osnovni oblici, pravilni poligoni, zvijezde, trokuti i četverokuti.</summary>
internal static class PolygonShapes
{
    public static List<DataShape> All()
    {
        var list = new List<DataShape>();

        // ---- Osnovni (Standard) ----
        list.Add(S("lib.std.square", "Kvadrat", ShapeCategory.Standard,
            [L("side", "Stranica", 100, 1), L("corner", "Radijus kuta", 0, 0, 2500)],
            p => [RRect(0, 0, p["side"], p["side"], p["corner"])]));

        list.Add(S("lib.std.chamfered", "Pravokutnik sa skošenim kutovima", ShapeCategory.Standard,
            [L("w", "Širina", 100), L("h", "Visina", 60), L("c", "Skošenje", 10, 0.5, 2500)],
            p =>
            {
                double w = p["w"], h = p["h"], c = Math.Min(p["c"], Math.Min(w, h) / 2.0);
                return [Poly(P(c, 0), P(w - c, 0), P(w, c), P(w, h - c), P(w - c, h), P(c, h), P(0, h - c), P(0, c))];
            }));

        list.Add(S("lib.std.cornercut", "Pravokutnik s odrezanim kutom", ShapeCategory.Standard,
            [L("w", "Širina", 100), L("h", "Visina", 60), L("c", "Odrez kuta", 20, 0.5, 2500)],
            p =>
            {
                double w = p["w"], h = p["h"], c = Math.Min(p["c"], Math.Min(w, h) - 0.5);
                return [Poly(P(0, 0), P(w, 0), P(w, h - c), P(w - c, h), P(0, h))];
            }));

        list.Add(S("lib.std.round1", "Pravokutnik s jednim zaobljenim kutom", ShapeCategory.Standard,
            [L("w", "Širina", 100), L("h", "Visina", 60), L("r", "Radijus", 25, 0.5, 2500)],
            p =>
            {
                double w = p["w"], h = p["h"], r = Math.Min(p["r"], Math.Min(w, h) - 0.5);
                return [new PathB(0, 0).Line(w, 0).Line(w, h - r).Arc(w - r, h - r, w - r, h).Line(0, h).Close()];
            }));

        list.Add(S("lib.std.roundtop", "Pravokutnik sa zaobljenim gornjim kutovima", ShapeCategory.Standard,
            [L("w", "Širina", 100), L("h", "Visina", 70), L("r", "Radijus", 20, 0.5, 2500)],
            p =>
            {
                double w = p["w"], h = p["h"], r = Math.Min(p["r"], Math.Min(w / 2.0, h - 0.5));
                return
                [
                    new PathB(0, 0).Line(w, 0).Line(w, h - r).Arc(w - r, h - r, w - r, h)
                        .Line(r, h).Arc(r, h - r, 0, h - r).Close(),
                ];
            }));

        // ---- Pravilni poligoni ----
        foreach (var n in new[] { 3, 5, 7, 8, 9, 10, 11, 12, 14, 16 })
        {
            var sides = n;
            list.Add(S(Id("poly", "ngon", n), "Pravilni " + N(n) + "-kut", ShapeCategory.Polygons,
                [L("diameter", "Opisana kružnica (promjer)", 100, 2)],
                p =>
                {
                    var r = p["diameter"] / 2.0;
                    return [Poly(Ngon(sides, r, r, r, (-Math.PI / 2.0) + (Math.PI / sides)))];
                }));
        }

        // ---- Zvijezde ----
        foreach (var n in new[] { 3, 4, 5, 6, 7, 8, 9, 10, 12, 16 })
        {
            var arms = n;
            var inner = n == 5 ? 38.0 : (n <= 4 ? 40.0 : 50.0);
            list.Add(S(Id("poly", "star", n), "Zvijezda s " + N(n) + " krakova", ShapeCategory.Polygons,
                [L("outer", "Vanjski promjer", 100, 2), Ct("innerPct", "Unutarnji polumjer (% vanjskog)", inner, 10, 90)],
                p =>
                {
                    var ro = p["outer"] / 2.0;
                    return [Poly(StarPts(arms, ro, ro, ro, ro * p["innerPct"] / 100.0, Math.PI / 2.0))];
                }));
        }

        // ---- Trokuti ----
        list.Add(S("lib.poly.tri.equilateral", "Trokut jednakostraničan", ShapeCategory.Polygons,
            [L("side", "Stranica", 100)],
            p => [Poly(P(0, 0), P(p["side"], 0), P(p["side"] / 2.0, p["side"] * Math.Sqrt(3.0) / 2.0))]));

        list.Add(S("lib.poly.tri.isosceles", "Trokut jednakokračan", ShapeCategory.Polygons,
            [L("base", "Osnovica", 100), L("height", "Visina", 80)],
            p => [Poly(P(0, 0), P(p["base"], 0), P(p["base"] / 2.0, p["height"]))]));

        list.Add(S("lib.poly.tri.right", "Trokut pravokutni", ShapeCategory.Polygons,
            [L("a", "Kateta a", 100), L("b", "Kateta b", 60)],
            p => [Poly(P(0, 0), P(p["a"], 0), P(0, p["b"]))]));

        list.Add(S("lib.poly.tri.scalene", "Trokut raznostraničan", ShapeCategory.Polygons,
            [L("a", "Stranica a (osnovica)", 100), L("b", "Stranica b", 80), L("c", "Stranica c", 60)],
            p =>
            {
                double a = p["a"], b = p["b"], c = p["c"];
                var x = ((b * b) + (a * a) - (c * c)) / (2.0 * a);
                var y = Math.Sqrt(Math.Max(0.0, (b * b) - (x * x)));
                return [Poly(P(0, 0), P(a, 0), P(x, y))];
            },
            p => (p["a"] + p["b"] > p["c"] && p["a"] + p["c"] > p["b"] && p["b"] + p["c"] > p["a"])
                ? null
                : "Stranice ne tvore trokut (zbroj dviju mora biti veći od treće)."));

        // ---- Četverokuti ----
        list.Add(S("lib.poly.parallelogram", "Paralelogram", ShapeCategory.Polygons,
            [L("w", "Osnovica", 100), L("h", "Visina", 50), L("shift", "Pomak vrha", 25, 0, 2500)],
            p => [Poly(P(0, 0), P(p["w"], 0), P(p["w"] + p["shift"], p["h"]), P(p["shift"], p["h"]))]));

        list.Add(S("lib.poly.rhombus", "Romb", ShapeCategory.Polygons,
            [L("d1", "Dijagonala 1", 100), L("d2", "Dijagonala 2", 60)],
            p => [Poly(P(p["d1"] / 2.0, 0), P(p["d1"], p["d2"] / 2.0), P(p["d1"] / 2.0, p["d2"]), P(0, p["d2"] / 2.0))]));

        list.Add(S("lib.poly.trapezoid", "Trapez jednakokračan", ShapeCategory.Polygons,
            [L("bottom", "Donja osnovica", 100), L("top", "Gornja osnovica", 60), L("h", "Visina", 50)],
            p =>
            {
                var o = (p["bottom"] - p["top"]) / 2.0;
                return [Poly(P(0, 0), P(p["bottom"], 0), P(p["bottom"] - o, p["h"]), P(o, p["h"]))];
            }));

        list.Add(S("lib.poly.rtrapezoid", "Trapez pravokutni", ShapeCategory.Polygons,
            [L("bottom", "Donja osnovica", 100), L("top", "Gornja osnovica", 60), L("h", "Visina", 50)],
            p => [Poly(P(0, 0), P(p["bottom"], 0), P(p["top"], p["h"]), P(0, p["h"]))]));

        list.Add(S("lib.poly.kite", "Zmaj (deltoid)", ShapeCategory.Polygons,
            [L("w", "Širina", 70), L("hb", "Visina donjeg dijela", 40), L("ht", "Visina gornjeg dijela", 80)],
            p => [Poly(P(p["w"] / 2.0, 0), P(p["w"], p["hb"]), P(p["w"] / 2.0, p["hb"] + p["ht"]), P(0, p["hb"]))]));

        list.Add(S("lib.poly.house", "Kućica (peterokut)", ShapeCategory.Polygons,
            [L("w", "Širina", 80), L("wall", "Visina zida", 50), L("roof", "Visina krova", 30)],
            p => [Poly(P(0, 0), P(p["w"], 0), P(p["w"], p["wall"]), P(p["w"] / 2.0, p["wall"] + p["roof"]), P(0, p["wall"]))]));

        return list;
    }
}
