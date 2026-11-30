using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Kernel;

namespace Inostvor.Geometry.Shapes;

/// <summary>Pravokutne ploče: vrsta kuta po kutu, rupe, nizovi, mreže, utori, izrezi na rubu, vilica, okvir.</summary>
internal static class ShopRectPlates
{
    private const ShapeCategory C = ShapeCategory.RectPlates;

    private static readonly string[] NotchKinds = ["Pravokutni", "U-utor", "Lučni"];
    private static readonly string[] OpeningKinds = ["Pravokutni", "Okrugli"];

    public static IEnumerable<ShopShape> Create()
    {
        yield return Shop.S(
            "rect.plate",
            "Pravokutna ploča",
            C,
            Shop.Concat(
                [Shop.Len("b", "Širina", 200), Shop.Len("h", "Visina", 100)],
                Shop.CornerPars(),
                [Shop.Opt("d1", "Središnja rupa", 0, group: Shop.GHoles)]),
            p =>
            {
                var list = new List<ImportedEntity> { Shop.Plate(p, p["b"], p["h"]) };
                Shop.HoleIf(list, p["b"] / 2, p["h"] / 2, p["d1"]);
                return list;
            },
            p => Shop.CheckCorners(p, p["b"], p["h"])
                ?? (p["d1"] >= Math.Min(p["b"], p["h"]) - 2 ? "Rupa d1 mora biti manja od ploče." : null),
            p =>
            {
                var d = Shop.PlateDims(p["b"], p["h"]);
                if (p["d1"] > 0)
                {
                    d.Add(Dm.Dia(p["b"] / 2, p["h"] / 2, p["d1"], "d1"));
                }

                return d;
            });

        yield return Shop.S(
            "rect.cornerholes",
            "Ploča s rupama u kutovima",
            C,
            Shop.Concat(
                [Shop.Len("b", "Širina", 300), Shop.Len("h", "Visina", 200)],
                Shop.CornerPars(1),
                [
                    Shop.Len("d1", "Promjer rupa u kutovima", 18, group: Shop.GHoles),
                    Shop.Len("x", "Razmak rupe od lijevog/desnog ruba", 30, 0.5, group: Shop.GHoles),
                    Shop.Len("y", "Razmak rupe od donjeg/gornjeg ruba", 30, 0.5, group: Shop.GHoles),
                    Shop.Opt("d2", "Središnja rupa", 0, group: Shop.GHoles),
                ]),
            p =>
            {
                double w = p["b"], h = p["h"], x = p["x"], y = p["y"];
                var list = new List<ImportedEntity> { Shop.Plate(p, w, h) };
                list.Add(Shop.Hole(x, y, p["d1"]));
                list.Add(Shop.Hole(w - x, y, p["d1"]));
                list.Add(Shop.Hole(w - x, h - y, p["d1"]));
                list.Add(Shop.Hole(x, h - y, p["d1"]));
                Shop.HoleIf(list, w / 2, h / 2, p["d2"]);
                return list;
            },
            p => Shop.CheckCorners(p, p["b"], p["h"])
                ?? (p["x"] - (p["d1"] / 2) < 0.5 || p["y"] - (p["d1"] / 2) < 0.5 ? "Rupa d1 izlazi preko ruba (povećaj x/y)." : null)
                ?? ((2 * p["x"]) + p["d1"] >= p["b"] || (2 * p["y"]) + p["d1"] >= p["h"] ? "Rupe se preklapaju (smanji x/y ili d1)." : null),
            p =>
            {
                double w = p["b"], h = p["h"], k = Math.Max(w, h) * 0.08;
                var d = Shop.PlateDims(w, h);
                d.Add(Dm.Lin(0, h, p["x"], h, k, "x"));
                d.Add(Dm.Lin(w, 0, w, p["y"], -k, "y"));
                d.Add(Dm.Dia(p["x"], p["y"], p["d1"], "d1"));
                if (p["d2"] > 0)
                {
                    d.Add(Dm.Dia(w / 2, h / 2, p["d2"], "d2"));
                }

                return d;
            });

        yield return Shop.S(
            "rect.holerow",
            "Ploča s nizom rupa",
            C,
            Shop.Concat(
                [Shop.Len("b", "Širina", 400), Shop.Len("h", "Visina", 100)],
                Shop.CornerPars(),
                [
                    Shop.Len("d1", "Promjer rupa", 14, group: Shop.GHoles),
                    Shop.Cnt("n", "Broj rupa u redu", 5, 1, 200),
                    Shop.Len("x", "Prva/zadnja rupa od ruba", 30, 0.5, group: Shop.GHoles),
                    Shop.Len("y", "Red rupa od donjeg ruba", 50, 0.5, group: Shop.GHoles),
                    Shop.Flag("r2", "Drugi red (zrcalno od gornjeg ruba)", false, Shop.GHoles),
                ]),
            p =>
            {
                double w = p["b"], h = p["h"];
                var list = new List<ImportedEntity> { Shop.Plate(p, w, h) };
                foreach (var cx in Row(p.N("n"), p["x"], w - p["x"]))
                {
                    list.Add(Shop.Hole(cx, p["y"], p["d1"]));
                    if (p["r2"] > 0.5)
                    {
                        list.Add(Shop.Hole(cx, h - p["y"], p["d1"]));
                    }
                }

                return list;
            },
            p => Shop.CheckCorners(p, p["b"], p["h"])
                ?? (p["x"] - (p["d1"] / 2) < 0.5 || (2 * p["x"]) > p["b"] ? "x mora biti između d1/2 i b/2." : null)
                ?? (p["y"] - (p["d1"] / 2) < 0.5 || p["y"] + (p["d1"] / 2) > p["h"] - 0.5 ? "Red rupa izlazi preko ruba (y)." : null)
                ?? (p["r2"] > 0.5 && (2 * p["y"]) - p["d1"] < 0.5 ? "Dva reda se preklapaju (smanji y)." : null)
                ?? (p.N("n") > 1 && (p["b"] - (2 * p["x"])) / (p.N("n") - 1) <= p["d1"] + 0.5 ? "Rupe u redu se preklapaju." : null),
            p =>
            {
                double w = p["b"], h = p["h"], k = Math.Max(w, h) * 0.08;
                var d = Shop.PlateDims(w, h);
                d.Add(Dm.Lin(0, h, p["x"], h, k, "x"));
                d.Add(Dm.Lin(w, 0, w, p["y"], -k, "y"));
                d.Add(Dm.Dia(p["x"], p["y"], p["d1"], "d1"));
                d.Add(Dm.Note(w / 2, p["y"] + p["d1"], "n = " + Kit.N(p.N("n"))));
                return d;
            });

        yield return Shop.S(
            "rect.holegrid",
            "Ploča s mrežom rupa",
            C,
            Shop.Concat(
                [Shop.Len("b", "Širina", 400), Shop.Len("h", "Visina", 300)],
                Shop.CornerPars(),
                [
                    Shop.Len("d1", "Promjer rupa", 14, group: Shop.GHoles),
                    Shop.Cnt("nx", "Broj rupa vodoravno", 4, 1, 200),
                    Shop.Cnt("ny", "Broj rupa okomito", 3, 1, 200),
                    Shop.Len("x", "Krajnje rupe od lijevog/desnog ruba", 40, 0.5, group: Shop.GHoles),
                    Shop.Len("y", "Krajnje rupe od donjeg/gornjeg ruba", 40, 0.5, group: Shop.GHoles),
                ]),
            p =>
            {
                double w = p["b"], h = p["h"];
                var list = new List<ImportedEntity> { Shop.Plate(p, w, h) };
                foreach (var cy in Row(p.N("ny"), p["y"], h - p["y"]))
                {
                    foreach (var cx in Row(p.N("nx"), p["x"], w - p["x"]))
                    {
                        list.Add(Shop.Hole(cx, cy, p["d1"]));
                    }
                }

                return list;
            },
            p => Shop.CheckCorners(p, p["b"], p["h"])
                ?? (p["x"] - (p["d1"] / 2) < 0.5 || p["y"] - (p["d1"] / 2) < 0.5 ? "Rupe izlaze preko ruba (povećaj x/y)." : null)
                ?? (p.N("nx") > 1 && (p["b"] - (2 * p["x"])) / (p.N("nx") - 1) <= p["d1"] + 0.5 ? "Rupe se vodoravno preklapaju." : null)
                ?? (p.N("ny") > 1 && (p["h"] - (2 * p["y"])) / (p.N("ny") - 1) <= p["d1"] + 0.5 ? "Rupe se okomito preklapaju." : null),
            p =>
            {
                double w = p["b"], h = p["h"], k = Math.Max(w, h) * 0.08;
                var d = Shop.PlateDims(w, h);
                d.Add(Dm.Lin(0, h, p["x"], h, k, "x"));
                d.Add(Dm.Lin(w, 0, w, p["y"], -k, "y"));
                d.Add(Dm.Dia(p["x"], p["y"], p["d1"], "d1"));
                d.Add(Dm.Note(w / 2, h / 2, Kit.N(p.N("nx")) + " × " + Kit.N(p.N("ny"))));
                return d;
            });

        yield return Shop.S(
            "rect.slots",
            "Ploča s utorima",
            C,
            Shop.Concat(
                [Shop.Len("b", "Širina", 400), Shop.Len("h", "Visina", 200)],
                Shop.CornerPars(),
                [
                    Shop.Cnt("n", "Broj utora u redu", 3, 1, 100),
                    Shop.Len("l", "Duljina utora", 60, group: Shop.GHoles),
                    Shop.Len("s", "Širina utora", 14, group: Shop.GHoles),
                    Shop.Len("x", "Krajnji utori (središte) od ruba", 60, 0.5, group: Shop.GHoles),
                    Shop.Len("y", "Red utora (središte) od donjeg ruba", 50, 0.5, group: Shop.GHoles),
                    Shop.Flag("ok", "Okomiti utori", false, Shop.GHoles),
                    Shop.Flag("r2", "Drugi red (zrcalno od gornjeg ruba)", false, Shop.GHoles),
                ]),
            p =>
            {
                double w = p["b"], h = p["h"];
                var ang = p["ok"] > 0.5 ? Math.PI / 2 : 0.0;
                var len = Math.Max(p["l"], p["s"]);
                var list = new List<ImportedEntity> { Shop.Plate(p, w, h) };
                foreach (var cx in Row(p.N("n"), p["x"], w - p["x"]))
                {
                    list.Add(Kit.Slot(cx, p["y"], len, p["s"], ang));
                    if (p["r2"] > 0.5)
                    {
                        list.Add(Kit.Slot(cx, h - p["y"], len, p["s"], ang));
                    }
                }

                return list;
            },
            p =>
            {
                var c = Shop.CheckCorners(p, p["b"], p["h"]);
                if (c is not null)
                {
                    return c;
                }

                var vert = p["ok"] > 0.5;
                var len = Math.Max(p["l"], p["s"]);
                double hx = (vert ? p["s"] : len) / 2, hy = (vert ? len : p["s"]) / 2;
                if (p["x"] - hx < 0.5 || p["y"] - hy < 0.5 || p["y"] + hy > p["h"] - 0.5)
                {
                    return "Utori izlaze preko ruba (provjeri x, y, l).";
                }

                if (p.N("n") > 1 && (p["b"] - (2 * p["x"])) / (p.N("n") - 1) <= (2 * hx) + 0.5)
                {
                    return "Utori se u redu preklapaju.";
                }

                return p["r2"] > 0.5 && (p["h"] - (2 * p["y"])) <= (2 * hy) + 0.5 ? "Dva reda utora se preklapaju." : null;
            },
            p =>
            {
                double w = p["b"], h = p["h"], k = Math.Max(w, h) * 0.08;
                var vert = p["ok"] > 0.5;
                var len = Math.Max(p["l"], p["s"]);
                var d = Shop.PlateDims(w, h);
                d.Add(Dm.Lin(0, h, p["x"], h, k, "x"));
                d.Add(Dm.Lin(w, 0, w, p["y"], -k, "y"));
                if (vert)
                {
                    d.Add(Dm.Lin(p["x"] + (p["s"] / 2), p["y"] - (len / 2), p["x"] + (p["s"] / 2), p["y"] + (len / 2), -k * 0.6, "l"));
                }
                else
                {
                    d.Add(Dm.Lin(p["x"] - (len / 2), p["y"] + (p["s"] / 2), p["x"] + (len / 2), p["y"] + (p["s"] / 2), k * 0.6, "l"));
                }

                d.Add(Dm.Note(p["x"], p["y"] - p["s"] - (vert ? len / 2 : 0), "s"));
                d.Add(Dm.Note(w / 2, p["y"] + p["s"] + (vert ? len / 2 : 0), "n = " + Kit.N(p.N("n"))));
                return d;
            });

        yield return Shop.S(
            "rect.notch",
            "Ploča s izrezom na rubu",
            C,
            Shop.Concat(
                [
                    Shop.Len("b", "Širina", 300),
                    Shop.Len("h", "Visina", 150),
                    Shop.Choice("v", "Vrsta izreza", NotchKinds),
                    Shop.Len("b1", "Širina izreza", 60),
                    Shop.Len("h1", "Dubina izreza", 40),
                    Shop.Off("e", "Pomak izreza od sredine (0 = centrirano)", 0),
                    Shop.Flag("ob", "Izrez i na donjem rubu", false),
                ],
                Shop.CornerPars()),
            p =>
            {
                double w = p["b"], h = p["h"];
                var (t, s) = Shop.Corners(p);
                var xc = (w / 2) + p["e"];
                var kind = p.N("v");
                var both = p["ob"] > 0.5;
                var plate = Shop.CornerRect(
                    w,
                    h,
                    t,
                    s,
                    top: b => Notch(b, kind, xc, p["b1"], p["h1"], h, -1),
                    bottom: both ? b => Notch(b, kind, xc, p["b1"], p["h1"], 0, +1) : null);
                return [plate];
            },
            p =>
            {
                var c = Shop.CheckCorners(p, p["b"], p["h"]);
                if (c is not null)
                {
                    return c;
                }

                var (_, s) = Shop.Corners(p);
                var xc = (p["b"] / 2) + p["e"];
                var half = p["b1"] / 2;
                if (xc - half < Math.Max(s[2], s[3]) + 0.5 || xc + half > p["b"] - Math.Max(s[2], s[3]) - 0.5
                    || xc - half < Math.Max(s[0], s[1]) + 0.5 || xc + half > p["b"] - Math.Max(s[0], s[1]) - 0.5)
                {
                    return "Izrez ne stane između kutova (provjeri b1 i e).";
                }

                var maxDepth = p["ob"] > 0.5 ? (p["h"] / 2) - 0.5 : p["h"] - 0.5;
                if (p["h1"] >= maxDepth)
                {
                    return "Izrez je predubok (h1).";
                }

                return p.N("v") == 1 && p["h1"] < half ? "Kod U-utora dubina h1 mora biti barem b1/2." : null;
            },
            p =>
            {
                double w = p["b"], h = p["h"], k = Math.Max(w, h) * 0.08;
                var xc = (w / 2) + p["e"];
                var d = Shop.PlateDims(w, h);
                d.Add(Dm.Lin(xc - (p["b1"] / 2), h, xc + (p["b1"] / 2), h, k, "b1"));
                d.Add(Dm.Lin(w, h - p["h1"], w, h, -k, "h1"));
                if (Math.Abs(p["e"]) > Tolerance.Geometric)
                {
                    d.Add(Dm.Lin(w / 2, h, xc, h, k * 1.8, "e"));
                }

                return d;
            });

        yield return Shop.S(
            "rect.fork",
            "Vilica (otvoreni utor)",
            C,
            [
                Shop.Len("b", "Ukupna duljina", 200),
                Shop.Len("h", "Širina (promjer glave)", 80),
                Shop.Len("s", "Širina utora", 30),
                Shop.Len("l", "Dubina utora od ruba", 70),
                Shop.Opt("d1", "Rupa u glavi", 30, group: Shop.GHoles),
            ],
            p =>
            {
                double w = p["b"], h = p["h"], s = p["s"], l = p["l"], r = h / 2;
                var list = new List<ImportedEntity>
                {
                    new PathB(0, 0)
                        .Line(w - r, 0).Arc(w - r, r, w - r, h)
                        .Line(0, h).Line(0, r + (s / 2))
                        .Line(l - (s / 2), r + (s / 2)).Arc(l - (s / 2), r, l - (s / 2), r - (s / 2), ccw: false)
                        .Line(0, r - (s / 2))
                        .Close("SHAPE/FORK"),
                };
                Shop.HoleIf(list, w - r, r, p["d1"]);
                return list;
            },
            p => p["s"] >= p["h"] - 2 ? "Utor s mora biti uži od h."
                : p["l"] < p["s"] / 2 ? "Dubina l mora biti barem s/2."
                : p["b"] < p["h"] ? "Duljina b mora biti barem h."
                : p["l"] + 2 > p["b"] - (p["h"] / 2) - (p["d1"] / 2) ? "Utor dolazi do rupe u glavi (smanji l ili d1)."
                : p["d1"] >= p["h"] - 2 ? "Rupa d1 mora biti manja od h." : null,
            p =>
            {
                double w = p["b"], h = p["h"], k = Math.Max(w, h) * 0.08;
                var d = Shop.PlateDims(w, h);
                d.Add(Dm.Lin(0, h, p["l"], h, k, "l"));
                d.Add(Dm.Lin(-k * 0.3, (h / 2) - (p["s"] / 2), -k * 0.3, (h / 2) + (p["s"] / 2), k * 0.5, "s"));
                if (p["d1"] > 0)
                {
                    d.Add(Dm.Dia(w - (h / 2), h / 2, p["d1"], "d1"));
                }

                return d;
            });

        yield return Shop.S(
            "rect.cutcorners",
            "Ploča s odrezanim kutovima (osmerokut)",
            C,
            [
                Shop.Len("b", "Širina", 200),
                Shop.Len("h", "Visina", 150),
                Shop.Len("x", "Odrez kuta vodoravno", 40, 0),
                Shop.Len("y", "Odrez kuta okomito", 40, 0),
                Shop.Opt("d1", "Središnja rupa", 0, group: Shop.GHoles),
            ],
            p =>
            {
                double w = p["b"], h = p["h"], x = p["x"], y = p["y"];
                var list = new List<ImportedEntity>
                {
                    Kit.Poly(Kit.P(x, 0), Kit.P(w - x, 0), Kit.P(w, y), Kit.P(w, h - y), Kit.P(w - x, h), Kit.P(x, h), Kit.P(0, h - y), Kit.P(0, y)),
                };
                Shop.HoleIf(list, w / 2, h / 2, p["d1"]);
                return list;
            },
            p => (2 * p["x"]) > p["b"] || (2 * p["y"]) > p["h"] ? "Odrezi x/y ne smiju biti veći od pola stranice."
                : p["d1"] >= Math.Min(p["b"], p["h"]) - 2 ? "Rupa d1 je prevelika." : null,
            p =>
            {
                double w = p["b"], h = p["h"], k = Math.Max(w, h) * 0.08;
                var d = Shop.PlateDims(w, h);
                d.Add(Dm.Lin(0, h, p["x"], h, k, "x"));
                d.Add(Dm.Lin(w, 0, w, p["y"], -k, "y"));
                if (p["d1"] > 0)
                {
                    d.Add(Dm.Dia(w / 2, h / 2, p["d1"], "d1"));
                }

                return d;
            });

        yield return Shop.S(
            "rect.frame",
            "Okvir (ploča s otvorom)",
            C,
            Shop.Concat(
                [
                    Shop.Len("b", "Vanjska širina", 400),
                    Shop.Len("h", "Vanjska visina", 300),
                    Shop.Choice("v", "Oblik otvora", OpeningKinds),
                    Shop.Len("b1", "Širina otvora", 300),
                    Shop.Len("h1", "Visina otvora", 200),
                    Shop.Opt("r1", "Radijus kutova otvora", 10),
                    Shop.Len("d1", "Promjer okruglog otvora", 200),
                ],
                Shop.CornerPars()),
            p =>
            {
                double w = p["b"], h = p["h"];
                var list = new List<ImportedEntity> { Shop.Plate(p, w, h) };
                list.Add(p.N("v") == 1
                    ? Kit.Circ(w / 2, h / 2, p["d1"])
                    : Kit.RRect((w - p["b1"]) / 2, (h - p["h1"]) / 2, p["b1"], p["h1"], p["r1"]));
                return list;
            },
            p => Shop.CheckCorners(p, p["b"], p["h"])
                ?? (p.N("v") == 1
                    ? (p["d1"] >= Math.Min(p["b"], p["h"]) - 2 ? "Otvor d1 mora biti manji od okvira." : null)
                    : (p["b1"] >= p["b"] - 2 || p["h1"] >= p["h"] - 2 ? "Otvor b1×h1 mora biti manji od okvira." : null)),
            p =>
            {
                double w = p["b"], h = p["h"], k = Math.Max(w, h) * 0.08;
                var d = Shop.PlateDims(w, h);
                if (p.N("v") == 1)
                {
                    d.Add(Dm.Dia(w / 2, h / 2, p["d1"], "d1"));
                }
                else
                {
                    double x0 = (w - p["b1"]) / 2, y0 = (h - p["h1"]) / 2;
                    d.Add(Dm.Lin(x0, y0 + p["h1"], x0 + p["b1"], y0 + p["h1"], -k * 0.6, "b1"));
                    d.Add(Dm.Lin(x0 + p["b1"], y0, x0 + p["b1"], y0 + p["h1"], k * 0.6, "h1"));
                }

                return d;
            },
            new Dictionary<string, Func<Pv, bool>>
            {
                ["b1"] = p => p.N("v") == 0,
                ["h1"] = p => p.N("v") == 0,
                ["r1"] = p => p.N("v") == 0,
                ["d1"] = p => p.N("v") == 1,
            });
    }

    /// <summary>n jednako razmaknutih položaja od a do b (n = 1 → sredina).</summary>
    internal static IEnumerable<double> Row(int n, double a, double b)
    {
        if (n <= 1)
        {
            yield return (a + b) / 2;
            yield break;
        }

        for (var i = 0; i < n; i++)
        {
            yield return a + ((b - a) * i / (n - 1));
        }
    }

    /// <summary>
    /// Izrez na vodoravnom bridu y = <paramref name="y0"/>. <paramref name="sgn"/> = −1: gornji brid (put s desna na lijevo, dubina prema dolje);
    /// +1: donji brid (put s lijeva na desno, dubina prema gore).
    /// </summary>
    private static void Notch(PathB b, int kind, double xc, double b1, double h1, double y0, int sgn)
    {
        var half = b1 / 2;
        double xFirst = sgn < 0 ? xc + half : xc - half;
        double xSecond = sgn < 0 ? xc - half : xc + half;
        b.Line(xFirst, y0);
        switch (kind)
        {
            case 1:
                {
                    var cy = y0 + (sgn * (h1 - half));
                    b.Line(xFirst, cy).Arc(xc, cy, xSecond, cy, ccw: false).Line(xSecond, y0);
                    break;
                }

            case 2:
                {
                    var rr = ((half * half) + (h1 * h1)) / (2 * h1);
                    var cy = y0 + (sgn * (h1 - rr));
                    b.Arc(xc, cy, xSecond, y0, ccw: false);
                    break;
                }

            default:
                b.Line(xFirst, y0 + (sgn * h1)).Line(xSecond, y0 + (sgn * h1)).Line(xSecond, y0);
                break;
        }
    }
}
