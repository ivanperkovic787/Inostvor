using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;

namespace Inostvor.Geometry.Shapes;

/// <summary>Ušice za dizanje/zavarivanje te spojnice, poluge, ovali i motorne ploče.</summary>
internal static class ShopLugsLinks
{
    private static readonly string[] TaperKinds = ["Obostrano", "Jednostrano"];

    public static IEnumerable<ShopShape> Create()
    {
        const ShapeCategory L = ShapeCategory.Lugs;
        const ShapeCategory K = ShapeCategory.Links;

        yield return Shop.S(
            "lug.straight",
            "Ravna ušica",
            L,
            [
                Shop.Len("b", "Širina", 80),
                Shop.Len("h", "Visina do središta rupe", 100),
                Shop.Len("d1", "Promjer rupe", 40, group: Shop.GHoles),
            ],
            p =>
            {
                double b = p["b"], h = p["h"];
                return
                [
                    new PathB(0, 0).Line(b, 0).Line(b, h).Arc(b / 2, h, 0, h).Close("SHAPE/LUG"),
                    Shop.Hole(b / 2, h, p["d1"]),
                ];
            },
            p => p["d1"] >= p["b"] - 4 ? "Rupa d1 mora biti barem 4 mm manja od širine b."
                : p["h"] < (p["d1"] / 2) + 2 ? "Visina h je premala za rupu." : null,
            p =>
            {
                double b = p["b"], h = p["h"], k = Math.Max(b, h) * 0.08;
                return [Dm.Lin(0, 0, b, 0, -k, "b"), Dm.Lin(0, 0, 0, h, k, "h"), Dm.Dia(b / 2, h, p["d1"], "d1")];
            });

        yield return Shop.S(
            "lug.tapered",
            "Sužena ušica",
            L,
            [
                Shop.Len("b", "Širina baze", 120),
                Shop.Len("h", "Visina do središta rupe", 110),
                Shop.Len("r", "Radijus glave", 35),
                Shop.Len("d1", "Promjer rupe", 35, group: Shop.GHoles),
                Shop.Choice("v", "Suženje", TaperKinds),
                Shop.Opt("c", "Ravni (okomiti) dio uz bazu", 0),
            ],
            p => [Shop.Chain(TaperChain(p)), Shop.Hole(TaperCx(p), p["h"], p["d1"])],
            p => p["c"] >= p["h"] - p["r"] ? "Ravni dio c mora biti niži od h − r."
                : !Shop.ChainValid(TaperChain(p)) || p["h"] <= p["r"] ? "Glava r je prevelika za bazu i visinu."
                : p["d1"] >= (2 * p["r"]) - 4 ? "Rupa d1 mora biti barem 4 mm manja od 2·r."
                : (2 * p["r"]) > p["b"] && p.N("v") == 1 ? "Kod jednostranog suženja 2·r ne smije biti veće od b." : null,
            p =>
            {
                double b = p["b"], h = p["h"], k = Math.Max(b, h) * 0.08, cx = TaperCx(p);
                return
                [
                    Dm.Lin(0, 0, b, 0, -k, "b"),
                    Dm.Lin(0, 0, 0, h, k, "h"),
                    Dm.Rad(cx, h, p["r"], "r", 60),
                    Dm.Dia(cx, h, p["d1"], "d1", 200),
                    Dm.Lin(b, 0, b, Math.Max(p["c"], 0), -k * 0.6, "c"),
                ];
            });

        yield return Shop.S(
            "lug.teardrop",
            "Kapljica",
            L,
            [
                Shop.Len("r", "Radijus", 40),
                Shop.Len("l", "Razmak središta do vrha", 100),
                Shop.Opt("r1", "Radijus vrha", 0),
                Shop.Opt("d1", "Promjer rupe", 40, group: Shop.GHoles),
            ],
            p =>
            {
                var list = new List<ImportedEntity> { Shop.Chain([(0, 0, p["r"]), (0, p["l"], p["r1"])]) };
                Shop.HoleIf(list, 0, 0, p["d1"]);
                return list;
            },
            p => p["l"] <= p["r"] + p["r1"] + 1 ? "Razmak l mora biti veći od r + r1."
                : p["r1"] >= p["r"] ? "Radijus vrha r1 mora biti manji od r."
                : p["d1"] >= (2 * p["r"]) - 4 ? "Rupa d1 mora biti barem 4 mm manja od 2·r." : null,
            p =>
            [
                Dm.Rad(0, 0, p["r"], "r", 225),
                Dm.Lin(p["r"] * 1.3, 0, p["r"] * 1.3, p["l"], -p["r"] * 0.3, "l"),
                Dm.Dia(0, 0, p["d1"], "d1", 315),
            ]);

        yield return Shop.S(
            "lug.base",
            "Ušica na pravokutnoj podlozi",
            L,
            [
                Shop.Len("b", "Širina podloge", 160),
                Shop.Len("h1", "Visina podloge", 30),
                Shop.Len("b2", "Širina ušice", 70),
                Shop.Len("h2", "Visina ušice do središta rupe", 80),
                Shop.Len("d1", "Promjer rupe", 35, group: Shop.GHoles),
            ],
            p =>
            {
                double b = p["b"], h1 = p["h1"], b2 = p["b2"], h2 = p["h2"], c = b / 2;
                return
                [
                    new PathB(0, 0).Line(b, 0).Line(b, h1).Line(c + (b2 / 2), h1).Line(c + (b2 / 2), h1 + h2)
                        .Arc(c, h1 + h2, c - (b2 / 2), h1 + h2).Line(c - (b2 / 2), h1).Line(0, h1).Close("SHAPE/LUGBASE"),
                    Shop.Hole(c, h1 + h2, p["d1"]),
                ];
            },
            p => p["b2"] > p["b"] ? "Ušica b2 ne smije biti šira od podloge b."
                : p["d1"] >= p["b2"] - 4 ? "Rupa d1 mora biti barem 4 mm manja od b2."
                : p["h2"] < (p["d1"] / 2) + 2 ? "Visina h2 je premala za rupu." : null,
            p =>
            {
                double b = p["b"], h1 = p["h1"], b2 = p["b2"], h2 = p["h2"], c = b / 2, k = Math.Max(b, h1 + h2) * 0.08;
                return
                [
                    Dm.Lin(0, 0, b, 0, -k, "b"),
                    Dm.Lin(b, 0, b, h1, -k, "h1"),
                    Dm.Lin(c + (b2 / 2), h1, c + (b2 / 2), h1 + h2, -k * 1.5, "h2"),
                    Dm.Lin(c - (b2 / 2), h1 + h2 + (b2 / 2), c + (b2 / 2), h1 + h2 + (b2 / 2), k, "b2"),
                    Dm.Dia(c, h1 + h2, p["d1"], "d1"),
                ];
            });

        yield return Shop.S(
            "link.two",
            "Spojnica s dvije rupe",
            K,
            [
                Shop.Len("l", "Razmak rupa", 150),
                Shop.Len("r", "Radijus krajeva", 30),
                Shop.Len("d1", "Promjer rupa", 25, group: Shop.GHoles),
            ],
            p => [Shop.Chain([(0, 0, p["r"]), (p["l"], 0, p["r"])]), Shop.Hole(0, 0, p["d1"]), Shop.Hole(p["l"], 0, p["d1"])],
            p => p["d1"] >= (2 * p["r"]) - 4 ? "Rupe d1 moraju biti barem 4 mm manje od 2·r."
                : p["l"] < p["d1"] + 2 ? "Rupe se preklapaju (povećaj l)." : null,
            p =>
            [
                Dm.Lin(0, 0, p["l"], 0, -p["r"] * 1.4, "l"),
                Dm.Rad(p["l"], 0, p["r"], "r", 45),
                Dm.Dia(0, 0, p["d1"], "d1", 135),
            ]);

        yield return Shop.S(
            "link.taper",
            "Sužena spojnica",
            K,
            [
                Shop.Len("l", "Razmak rupa", 150),
                Shop.Len("r1", "Radijus većeg kraja", 40),
                Shop.Len("r2", "Radijus manjeg kraja", 25),
                Shop.Len("d1", "Rupa većeg kraja", 40, group: Shop.GHoles),
                Shop.Len("d2", "Rupa manjeg kraja", 25, group: Shop.GHoles),
            ],
            p => [Shop.Chain([(0, 0, p["r1"]), (p["l"], 0, p["r2"])]), Shop.Hole(0, 0, p["d1"]), Shop.Hole(p["l"], 0, p["d2"])],
            p => p["l"] <= Math.Abs(p["r1"] - p["r2"]) + 1 ? "Razmak l je premalen za zadane radijuse."
                : p["d1"] >= (2 * p["r1"]) - 4 || p["d2"] >= (2 * p["r2"]) - 4 ? "Rupe moraju biti barem 4 mm manje od promjera krajeva."
                : p["l"] < ((p["d1"] + p["d2"]) / 2) + 2 ? "Rupe se preklapaju (povećaj l)." : null,
            p =>
            [
                Dm.Lin(0, 0, p["l"], 0, -Math.Max(p["r1"], p["r2"]) * 1.4, "l"),
                Dm.Rad(0, 0, p["r1"], "r1", 135),
                Dm.Rad(p["l"], 0, p["r2"], "r2", 45),
                Dm.Dia(0, 0, p["d1"], "d1", 225),
                Dm.Dia(p["l"], 0, p["d2"], "d2", 315),
            ]);

        yield return Shop.S(
            "link.lever3",
            "Trokutasta poluga s 3 rupe",
            K,
            [
                Shop.Len("l1", "Krak 1 (vodoravno)", 120),
                Shop.Len("l2", "Krak 2", 100),
                Shop.Ang("a", "Kut između krakova", 90, 20, 170),
                Shop.Len("r1", "Radijus glavine", 35),
                Shop.Len("r2", "Radijus krajeva", 22),
                Shop.Len("d1", "Rupa glavine", 30, group: Shop.GHoles),
                Shop.Len("d2", "Rupe krajeva", 16, group: Shop.GHoles),
            ],
            p =>
            {
                var cs = LeverChain(p);
                return
                [
                    Shop.Chain(cs),
                    Shop.Hole(cs[0].X, cs[0].Y, p["d1"]),
                    Shop.Hole(cs[1].X, cs[1].Y, p["d2"]),
                    Shop.Hole(cs[2].X, cs[2].Y, p["d2"]),
                ];
            },
            p => !Shop.ChainValid(LeverChain(p)) ? "Oblik nije ispravan — povećaj krakove ili smanji radijuse."
                : p["d1"] >= (2 * p["r1"]) - 4 || p["d2"] >= (2 * p["r2"]) - 4 ? "Rupe moraju biti barem 4 mm manje od promjera."
                : Math.Min(p["l1"], p["l2"]) < ((p["d1"] + p["d2"]) / 2) + 2 ? "Rupe se preklapaju (povećaj krakove)." : null,
            p =>
            {
                var cs = LeverChain(p);
                return
                [
                    Dm.Lin(0, 0, p["l1"], 0, -p["r1"] * 1.5, "l1"),
                    Dm.Lin(0, 0, cs[2].X, cs[2].Y, p["r1"] * 1.5, "l2"),
                    Dm.Note(p["r1"] * 1.3, p["r1"] * 0.6, "a"),
                    Dm.Dia(0, 0, p["d1"], "d1", 225),
                    Dm.Rad(cs[1].X, cs[1].Y, p["r2"], "r2", 45),
                ];
            });

        yield return Shop.S(
            "link.angled",
            "Kutna spojnica",
            K,
            [
                Shop.Len("l1", "Krak 1 (vodoravno)", 120),
                Shop.Len("l2", "Krak 2", 100),
                Shop.Ang("a", "Kut između krakova", 90, 20, 170),
                Shop.Len("r", "Radijus (pola širine kraka)", 25),
                Shop.Len("d1", "Promjer rupa", 20, group: Shop.GHoles),
            ],
            p =>
            {
                double l1 = p["l1"], l2 = p["l2"], a = p.Rad("a"), r = p["r"];
                double ux = Math.Cos(a), uy = Math.Sin(a), nx = Math.Sin(a), ny = -Math.Cos(a);
                double ex = l2 * ux, ey = l2 * uy;
                var t = r * (1 + Math.Cos(a)) / Math.Sin(a);
                double ix = (r * nx) + (t * ux), iy = r;
                var outline = new PathB(l1, -r)
                    .Arc(l1, 0, l1, r)
                    .Line(ix, iy)
                    .Line(ex + (nx * r), ey + (ny * r))
                    .Arc(ex, ey, ex - (nx * r), ey - (ny * r))
                    .Line(-nx * r, -ny * r)
                    .Arc(0, 0, 0, -r)
                    .Close("SHAPE/ANGLELINK");
                return [outline, Shop.Hole(0, 0, p["d1"]), Shop.Hole(l1, 0, p["d1"]), Shop.Hole(ex, ey, p["d1"])];
            },
            p =>
            {
                double a = p.Rad("a"), r = p["r"];
                var t = r * (1 + Math.Cos(a)) / Math.Sin(a);
                var ix = (r * Math.Sin(a)) + (t * Math.Cos(a));
                return ix >= p["l1"] - 1 || t >= p["l2"] - 1 ? "Krakovi su prekratki za zadanu širinu i kut."
                    : p["d1"] >= (2 * r) - 4 ? "Rupe d1 moraju biti barem 4 mm manje od 2·r."
                    : Math.Min(p["l1"], p["l2"]) < p["d1"] + 2 ? "Rupe se preklapaju." : null;
            },
            p =>
            {
                double a = p.Rad("a"), r = p["r"];
                return
                [
                    Dm.Lin(0, 0, p["l1"], 0, -r * 1.6, "l1"),
                    Dm.Lin(0, 0, p["l2"] * Math.Cos(a), p["l2"] * Math.Sin(a), r * 1.6, "l2"),
                    Dm.Note(r * 1.6, r * 1.2, "a"),
                    Dm.Rad(p["l1"], 0, r, "r", 45),
                    Dm.Dia(0, 0, p["d1"], "d1", 225),
                ];
            });

        yield return Shop.S(
            "link.oval",
            "Ovalna ploča",
            K,
            [
                Shop.Len("b", "Duljina", 200),
                Shop.Len("h", "Širina", 80),
                Shop.Opt("d1", "Rupe u središtima lukova", 20, group: Shop.GHoles),
                Shop.Opt("d2", "Središnja rupa", 0, group: Shop.GHoles),
            ],
            p =>
            {
                double b = p["b"], h = p["h"];
                var list = new List<ImportedEntity> { Kit.Slot(b / 2, h / 2, b, h, 0) };
                if (p["d1"] > 0)
                {
                    list.Add(Shop.Hole(h / 2, h / 2, p["d1"]));
                    list.Add(Shop.Hole(b - (h / 2), h / 2, p["d1"]));
                }

                Shop.HoleIf(list, b / 2, h / 2, p["d2"]);
                return list;
            },
            p => p["b"] < p["h"] ? "Duljina b mora biti barem jednaka širini h."
                : p["d1"] >= p["h"] - 4 || p["d2"] >= p["h"] - 4 ? "Rupe moraju biti barem 4 mm manje od širine h."
                : p["d1"] > 0 && p["d2"] > 0 && (p["b"] / 2) - (p["h"] / 2) < ((p["d1"] + p["d2"]) / 2) + 2 ? "Rupe se preklapaju." : null,
            p =>
            {
                var d = Shop.PlateDims(p["b"], p["h"]);
                if (p["d1"] > 0)
                {
                    d.Add(Dm.Dia(p["h"] / 2, p["h"] / 2, p["d1"], "d1"));
                }

                if (p["d2"] > 0)
                {
                    d.Add(Dm.Dia(p["b"] / 2, p["h"] / 2, p["d2"], "d2"));
                }

                return d;
            });

        yield return Shop.S(
            "link.motor",
            "Motorna ploča s utorima",
            K,
            Shop.Concat(
                [
                    Shop.Len("b", "Širina", 300),
                    Shop.Len("h", "Visina", 250),
                    Shop.Len("l", "Duljina utora", 50, group: Shop.GHoles),
                    Shop.Len("s", "Širina utora", 14, group: Shop.GHoles),
                    Shop.Len("x", "Središte utora od lijevog/desnog ruba", 50, 0.5, group: Shop.GHoles),
                    Shop.Len("y", "Središte utora od donjeg/gornjeg ruba", 40, 0.5, group: Shop.GHoles),
                    Shop.Flag("ok", "Okomiti utori", false, Shop.GHoles),
                    Shop.Opt("d1", "Središnja rupa", 0, group: Shop.GHoles),
                ],
                Shop.CornerPars(1)),
            p =>
            {
                double w = p["b"], h = p["h"], x = p["x"], y = p["y"];
                var ang = p["ok"] > 0.5 ? Math.PI / 2 : 0.0;
                var len = Math.Max(p["l"], p["s"]);
                var list = new List<ImportedEntity>
                {
                    Shop.Plate(p, w, h),
                    Kit.Slot(x, y, len, p["s"], ang),
                    Kit.Slot(w - x, y, len, p["s"], ang),
                    Kit.Slot(w - x, h - y, len, p["s"], ang),
                    Kit.Slot(x, h - y, len, p["s"], ang),
                };
                Shop.HoleIf(list, w / 2, h / 2, p["d1"]);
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
                return p["x"] - hx < 0.5 || p["y"] - hy < 0.5 ? "Utori izlaze preko ruba (provjeri x, y, l)."
                    : (2 * p["x"]) - (2 * hx) < 0.5 || (2 * p["y"]) - (2 * hy) < 0.5 ? "Utori se preklapaju." : null;
            },
            p =>
            {
                double w = p["b"], h = p["h"], k = Math.Max(w, h) * 0.08;
                var d = Shop.PlateDims(w, h);
                d.Add(Dm.Lin(0, h, p["x"], h, k, "x"));
                d.Add(Dm.Lin(w, 0, w, p["y"], -k, "y"));
                d.Add(Dm.Note(p["x"], p["y"] + p["s"] + (p["ok"] > 0.5 ? p["l"] / 2 : 0), "l × s"));
                return d;
            });

        yield return Shop.S(
            "link.dogbone",
            "Ključ (dvije glave s vratom)",
            K,
            [
                Shop.Len("l", "Razmak središta glava", 150),
                Shop.Len("D", "Promjer glava", 60),
                Shop.Len("s", "Širina vrata", 24),
                Shop.Opt("r", "Radijus prijelaza", 8),
                Shop.Opt("d1", "Promjer rupa", 25, group: Shop.GHoles),
            ],
            p =>
            {
                double l = p["l"], rr = p["D"] / 2, w = p["s"] / 2, r = p["r"];
                var cx = Math.Sqrt(Math.Max(0, ((rr + r) * (rr + r)) - ((w + r) * (w + r))));
                var f = rr / (rr + r);
                double t1x = cx * f, t1y = (w + r) * f;               // dodir lijeve glave i prijelaza (gore)
                double t2x = l - (cx * f);                             // isto za desnu glavu
                var outline = new PathB(t2x, -t1y)
                    .Arc(l, 0, t2x, t1y)
                    .Arc(l - cx, w + r, l - cx, w, ccw: false)
                    .Line(cx, w)
                    .Arc(cx, w + r, t1x, t1y, ccw: false)
                    .Arc(0, 0, t1x, -t1y)
                    .Arc(cx, -w - r, cx, -w, ccw: false)
                    .Line(l - cx, -w)
                    .Arc(l - cx, -w - r, t2x, -t1y, ccw: false)
                    .Close("SHAPE/DOGBONE");
                var list = new List<ImportedEntity> { outline };
                Shop.HoleIf(list, 0, 0, p["d1"]);
                Shop.HoleIf(list, l, 0, p["d1"]);
                return list;
            },
            p =>
            {
                double rr = p["D"] / 2, w = p["s"] / 2, r = p["r"];
                if (w >= rr - 1)
                {
                    return "Vrat s mora biti uži od promjera glava D.";
                }

                var cx = Math.Sqrt(((rr + r) * (rr + r)) - ((w + r) * (w + r)));
                return (2 * cx) >= p["l"] - 1 ? "Glave su preblizu (povećaj l ili smanji D/r)."
                    : p["d1"] >= p["D"] - 4 ? "Rupe d1 moraju biti barem 4 mm manje od D." : null;
            },
            p =>
            {
                var rr = p["D"] / 2;
                return
                [
                    Dm.Lin(0, 0, p["l"], 0, -rr * 1.4, "l"),
                    Dm.Dia(0, 0, p["D"], "D", 135),
                    Dm.Lin(p["l"] / 2, -p["s"] / 2, p["l"] / 2, p["s"] / 2, -rr * 0.5, "s"),
                    Dm.Dia(p["l"], 0, p["d1"], "d1", 45),
                ];
            });
    }

    private static double TaperCx(Pv p) => p.N("v") == 1 ? p["b"] - p["r"] : p["b"] / 2;

    /// <summary>Lanac sužene ušice (CCW): baza, okomiti ravni dio c (ako ga ima) pa glava.</summary>
    private static (double X, double Y, double R)[] TaperChain(Pv p)
    {
        double b = p["b"], c = p["c"];
        return c > 0.01
            ? [(0, 0, 0), (b, 0, 0), (b, c, 0), (TaperCx(p), p["h"], p["r"]), (0, c, 0)]
            : [(0, 0, 0), (b, 0, 0), (TaperCx(p), p["h"], p["r"])];
    }

    private static (double X, double Y, double R)[] LeverChain(Pv p)
    {
        var a = p.Rad("a");
        return [(0, 0, p["r1"]), (p["l1"], 0, p["r2"]), (p["l2"] * Math.Cos(a), p["l2"] * Math.Sin(a), p["r2"])];
    }
}
