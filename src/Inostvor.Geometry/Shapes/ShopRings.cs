using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;

namespace Inostvor.Geometry.Shapes;

/// <summary>Krugovi, prstenovi i segmenti; prirubnice (slobodne, kvadratne, ovalne, EN 1092-1); podloške po normi.</summary>
internal static class ShopRings
{
    private static readonly string[] HolePos = ["Između osi", "Na osi"];
    private static readonly string[] SquareHoles = ["U kutovima (x)", "Po obodu (x, ns)", "Na kružnici (k, n)"];
    private static readonly string[] FlangeTypes = ["Ravna za zavarivanje (tip 01)", "Slijepa (tip 05)"];
    private static readonly string[] WasherNorms = ["DIN 125-A / ISO 7089", "DIN 9021 / ISO 7093", "DIN 440-R"];

    public static IEnumerable<ShopShape> Create()
    {
        const ShapeCategory R = ShapeCategory.Rings;
        const ShapeCategory F = ShapeCategory.Flanges;
        const ShapeCategory W = ShapeCategory.Washers;

        yield return Shop.S(
            "ring.circle",
            "Krug",
            R,
            [Shop.Len("d1", "Promjer", 200), Shop.Opt("d2", "Središnja rupa", 0, group: Shop.GHoles)],
            p =>
            {
                var list = new List<ImportedEntity> { Kit.Circ(0, 0, p["d1"]) };
                Shop.HoleIf(list, 0, 0, p["d2"]);
                return list;
            },
            p => p["d2"] >= p["d1"] - 2 ? "Rupa d2 mora biti manja od promjera d1." : null,
            p => p["d2"] > 0 ? [Dm.Dia(0, 0, p["d1"], "d1"), Dm.Dia(0, 0, p["d2"], "d2", 225)] : [Dm.Dia(0, 0, p["d1"], "d1")]);

        yield return Shop.S(
            "ring.ring",
            "Prsten",
            R,
            [Shop.Len("d1", "Vanjski promjer", 200), Shop.Len("d2", "Unutarnji promjer", 120)],
            p => [Kit.Circ(0, 0, p["d1"]), Kit.Circ(0, 0, p["d2"])],
            p => p["d2"] >= p["d1"] - 2 ? "Unutarnji promjer d2 mora biti manji od vanjskog d1." : null,
            p => [Dm.Dia(0, 0, p["d1"], "d1"), Dm.Dia(0, 0, p["d2"], "d2", 225)]);

        yield return Shop.S(
            "ring.segment",
            "Segment prstena",
            R,
            [Shop.Len("d1", "Vanjski promjer", 400), Shop.Len("d2", "Unutarnji promjer", 300), Shop.Ang("a", "Kut segmenta", 90, 1, 359)],
            p =>
            {
                var a = p.Rad("a");
                return [Kit.AnnSec(0, 0, p["d2"] / 2, p["d1"] / 2, (Math.PI / 2) - (a / 2), (Math.PI / 2) + (a / 2))];
            },
            p => p["d2"] >= p["d1"] - 2 ? "Unutarnji promjer d2 mora biti manji od vanjskog d1." : null,
            p => [Dm.Rad(0, 0, p["d1"] / 2, "d1/2", 90), Dm.Rad(0, 0, p["d2"] / 2, "d2/2", 90 + (p["a"] / 4)), Dm.Note(0, p["d2"] / 4, "a")]);

        yield return Shop.S(
            "ring.sector",
            "Kružni isječak",
            R,
            [Shop.Len("d1", "Promjer", 300), Shop.Ang("a", "Kut isječka", 60, 1, 359)],
            p =>
            {
                double r = p["d1"] / 2, a = p.Rad("a"), a0 = (Math.PI / 2) - (a / 2), a1 = (Math.PI / 2) + (a / 2);
                return
                [
                    new PathB(0, 0).Line(r * Math.Cos(a0), r * Math.Sin(a0)).Arc(0, 0, r * Math.Cos(a1), r * Math.Sin(a1)).Close("SHAPE/SECTOR"),
                ];
            },
            null,
            p => [Dm.Rad(0, 0, p["d1"] / 2, "d1/2", 90), Dm.Note(0, p["d1"] / 8, "a")]);

        yield return Shop.S(
            "ring.horseshoe",
            "U-luk (potkova)",
            R,
            [Shop.Len("d1", "Vanjski promjer", 200), Shop.Len("d2", "Unutarnji promjer", 120), Shop.Opt("h", "Duljina ravnih krakova", 80)],
            p =>
            {
                double ro = p["d1"] / 2, ri = p["d2"] / 2, h = p["h"];
                return
                [
                    new PathB(ro, -h).Line(ro, 0).Arc(0, 0, -ro, 0).Line(-ro, -h).Line(-ri, -h).Line(-ri, 0)
                        .Arc(0, 0, ri, 0, ccw: false).Line(ri, -h).Close("SHAPE/HORSESHOE"),
                ];
            },
            p => p["d2"] >= p["d1"] - 2 ? "Unutarnji promjer d2 mora biti manji od vanjskog d1." : null,
            p =>
            {
                double ro = p["d1"] / 2, ri = p["d2"] / 2, k = ro * 0.16;
                return
                [
                    Dm.Lin(-ro, -p["h"], ro, -p["h"], -k, "d1"),
                    Dm.Lin(-ri, -p["h"], ri, -p["h"], -k * 0.4, "d2"),
                    Dm.Lin(ro, 0, ro, -p["h"], k, "h"),
                ];
            });

        yield return Shop.S(
            "ring.split",
            "Razrezani prsten",
            R,
            [Shop.Len("d1", "Vanjski promjer", 200), Shop.Len("d2", "Unutarnji promjer", 140), Shop.Len("s", "Širina razreza", 10, 0.1)],
            p =>
            {
                double ro = p["d1"] / 2, ri = p["d2"] / 2, hs = p["s"] / 2;
                double yo = Math.Sqrt((ro * ro) - (hs * hs)), yi = Math.Sqrt((ri * ri) - (hs * hs));
                return
                [
                    new PathB(hs, yi).Line(hs, yo).Arc(0, 0, -hs, yo, ccw: false).Line(-hs, yi).Arc(0, 0, hs, yi).Close("SHAPE/SPLITRING"),
                ];
            },
            p => p["d2"] >= p["d1"] - 2 ? "Unutarnji promjer d2 mora biti manji od vanjskog d1."
                : p["s"] >= p["d2"] - 2 ? "Razrez s je preširok." : null,
            p => [Dm.Dia(0, 0, p["d1"], "d1", 225), Dm.Dia(0, 0, p["d2"], "d2", 315), Dm.Lin(-p["s"] / 2, p["d1"] / 2, p["s"] / 2, p["d1"] / 2, p["d1"] * 0.08, "s")]);

        yield return Shop.S(
            "ring.part",
            "Segment prstena (1/N)",
            R,
            [
                Shop.Len("d1", "Vanjski promjer", 1000),
                Shop.Len("d2", "Unutarnji promjer", 800),
                Shop.Cnt("n", "Broj segmenata (količina)", 4, 2, 72, Shop.GGeo),
                Shop.Opt("s", "Razmak između segmenata", 0),
            ],
            p =>
            {
                var (a0, a1) = PartAngles(p);
                return [Kit.AnnSec(0, 0, p["d2"] / 2, p["d1"] / 2, a0, a1)];
            },
            p =>
            {
                if (p["d2"] >= p["d1"] - 2)
                {
                    return "Unutarnji promjer d2 mora biti manji od vanjskog d1.";
                }

                var (a0, a1) = PartAngles(p);
                return a1 - a0 < 0.001 ? "Razmak s je prevelik za broj segmenata." : null;
            },
            p =>
            [
                Dm.Rad(0, 0, p["d1"] / 2, "d1/2", 90),
                Dm.Rad(0, 0, p["d2"] / 2, "d2/2", 90 + (90.0 / p.N("n"))),
                Dm.Note(0, p["d2"] / 4, "360° / " + Kit.N(p.N("n"))),
            ]);

        // ---------------- prirubnice ----------------
        yield return Shop.S(
            "fl.free",
            "Prirubnica (slobodne mjere)",
            F,
            [
                Shop.Len("d1", "Vanjski promjer", 300),
                Shop.Opt("d2", "Otvor (0 = slijepa)", 150),
                Shop.Len("k", "Promjer kružnice rupa", 250, group: Shop.GHoles),
                Shop.Cnt("n", "Broj rupa", 8, 1, 120),
                Shop.Len("d3", "Promjer rupa", 18, group: Shop.GHoles),
                Shop.Choice("v", "Položaj rupa", HolePos, 0, Shop.GHoles),
            ],
            p =>
            {
                var list = new List<ImportedEntity> { Kit.Circ(0, 0, p["d1"]) };
                Shop.HoleIf(list, 0, 0, p["d2"]);
                var n = p.N("n");
                Kit.BoltHoles(list, n, 0, 0, p["k"], p["d3"], p.N("v") == 0 ? Math.PI / n : 0);
                return list;
            },
            p => FlangeCheck(p["d1"], p["d2"], p["k"], p.N("n"), p["d3"]),
            p => [Dm.Dia(0, 0, p["d1"], "d1", 30), Dm.Dia(0, 0, p["k"], "k", 150), Dm.Dia(0, 0, p["d2"], "d2", 270), Dm.Note(0, (p["k"] / 2) + p["d3"], "n × d3")]);

        yield return Shop.S(
            "fl.square",
            "Kvadratna prirubnica",
            F,
            [
                Shop.Len("b", "Stranica", 200),
                Shop.Opt("r", "Radijus kutova", 15),
                Shop.Opt("d1", "Središnji otvor", 100, group: Shop.GHoles),
                Shop.Choice("v", "Raspored rupa", SquareHoles, 0, Shop.GHoles),
                Shop.Len("x", "Rupe od ruba (središte)", 25, 0.5, group: Shop.GHoles),
                Shop.Cnt("ns", "Broj rupa po stranici (s kutnima)", 3, 2, 50),
                Shop.Len("k", "Promjer kružnice rupa", 150, group: Shop.GHoles),
                Shop.Cnt("n", "Broj rupa na kružnici", 4, 1, 120),
                Shop.Len("d2", "Promjer rupa", 14, group: Shop.GHoles),
            ],
            p =>
            {
                var b = p["b"];
                var list = new List<ImportedEntity> { Kit.RRect(0, 0, b, b, p["r"]) };
                Shop.HoleIf(list, b / 2, b / 2, p["d1"]);
                if (p.N("v") == 2)
                {
                    var n = p.N("n");
                    Kit.BoltHoles(list, n, b / 2, b / 2, p["k"], p["d2"], Math.PI / n);
                }
                else
                {
                    foreach (var (hx, hy) in SquareHolePositions(b, p["x"], p.N("v") == 0 ? 2 : p.N("ns")))
                    {
                        list.Add(Shop.Hole(hx, hy, p["d2"]));
                    }
                }

                return list;
            },
            p =>
            {
                double b = p["b"], d2 = p["d2"];
                if (p["r"] > b / 2)
                {
                    return "Radijus kutova je prevelik.";
                }

                if (p["d1"] >= b - 2)
                {
                    return "Središnji otvor d1 mora biti manji od stranice b.";
                }

                if (p.N("v") != 2)
                {
                    var ns = p.N("v") == 0 ? 2 : p.N("ns");
                    var inner = ns > 2 ? (b / 2) - p["x"] : (b - (2 * p["x"])) * Math.Sqrt(2) / 2;
                    return p["x"] - (d2 / 2) < 0.5 ? "Rupe izlaze preko ruba (povećaj x)."
                        : (b - (2 * p["x"])) / (ns - 1) < d2 + 1 ? "Rupe se preklapaju (smanji broj rupa ili d2)."
                        : inner < (p["d1"] / 2) + (d2 / 2) + 1 ? "Rupe zadiru u središnji otvor." : null;
                }

                return (p["k"] / 2) + (d2 / 2) > (b / 2) - 0.5 ? "Kružnica rupa k je prevelika za stranicu b."
                    : FlangeCheck(double.MaxValue, p["d1"], p["k"], p.N("n"), d2);
            },
            p =>
            {
                double b = p["b"], k = b * 0.08;
                var d = new List<ShapeDimension> { Dm.Lin(0, 0, b, 0, -k, "b"), Dm.Dia(b / 2, b / 2, p["d1"], "d1") };
                if (p.N("v") == 2)
                {
                    d.Add(Dm.Dia(b / 2, b / 2, p["k"], "k", 135));
                }
                else
                {
                    d.Add(Dm.Lin(0, b, p["x"], b, k, "x"));
                    if (p.N("v") == 1)
                    {
                        d.Add(Dm.Note(b / 2, b - p["x"] - p["d2"], "ns = " + Kit.N(p.N("ns"))));
                    }
                }

                return d;
            },
            new Dictionary<string, Func<Pv, bool>>
            {
                ["x"] = p => p.N("v") != 2,
                ["ns"] = p => p.N("v") == 1,
                ["k"] = p => p.N("v") == 2,
                ["n"] = p => p.N("v") == 2,
            });

        yield return Shop.S(
            "fl.en1092",
            "Prirubnica EN 1092-1",
            F,
            [
                new ShapeParameterDefinition
                {
                    Key = "DN", DisplayName = "Nazivni promjer", Type = ParameterType.Enum, Default = 6, Min = 0, Max = En1092.Dn.Length - 1,
                    Choices = En1092.Dn.Select(v => "DN " + Kit.N(v)).ToArray(), Group = Shop.GGeo,
                },
                new ShapeParameterDefinition
                {
                    Key = "PN", DisplayName = "Nazivni tlak", Type = ParameterType.Enum, Default = 2, Min = 0, Max = En1092.Pn.Length - 1,
                    Choices = En1092.Pn.Select(v => "PN " + Kit.N(v)).ToArray(), Group = Shop.GGeo,
                },
                Shop.Choice("tip", "Tip", FlangeTypes),
                Shop.Opt("d", "Otvor (0 = po normi)", 0),
            ],
            p =>
            {
                var row = En1092.Row(p.N("DN"), p.N("PN"));
                var list = new List<ImportedEntity> { Kit.Circ(0, 0, row.D) };
                if (p.N("tip") == 0)
                {
                    list.Add(Kit.Circ(0, 0, p["d"] > 0 ? p["d"] : row.B));
                }

                Kit.BoltHoles(list, row.N, 0, 0, row.K, row.L, Math.PI / row.N);
                return list;
            },
            p =>
            {
                var row = En1092.Row(p.N("DN"), p.N("PN"));
                return p.N("tip") == 0 && p["d"] > 0 && (p["d"] / 2) >= ((row.K - row.L) / 2) - 1 ? "Otvor d zadire u rupe." : null;
            },
            p =>
            {
                var row = En1092.Row(p.N("DN"), p.N("PN"));
                var d = new List<ShapeDimension>
                {
                    Dm.Dia(0, 0, row.D, "D = " + Shop.F(row.D), 30),
                    Dm.Dia(0, 0, row.K, "K = " + Shop.F(row.K), 150),
                    Dm.Note(0, (row.K / 2) + row.L, Kit.N(row.N) + " × Ø" + Shop.F(row.L)),
                };
                if (p.N("tip") == 0)
                {
                    var b = p["d"] > 0 ? p["d"] : row.B;
                    d.Add(Dm.Dia(0, 0, b, "B = " + Shop.F(b), 270));
                }

                return d;
            },
            new Dictionary<string, Func<Pv, bool>>
            {
                ["d"] = p => p.N("tip") == 0,
            });

        yield return Shop.S(
            "fl.oval",
            "Ovalna prirubnica (2 rupe)",
            F,
            [
                Shop.Len("l", "Razmak rupa", 100),
                Shop.Len("D", "Promjer tijela", 70),
                Shop.Len("r", "Radijus krajeva", 18),
                Shop.Opt("d1", "Središnji otvor", 30, group: Shop.GHoles),
                Shop.Len("d2", "Promjer rupa", 13, group: Shop.GHoles),
            ],
            p =>
            {
                var list = new List<ImportedEntity> { Shop.Chain(OvalChain(p)) };
                Shop.HoleIf(list, 0, 0, p["d1"]);
                list.Add(Shop.Hole(p["l"] / 2, 0, p["d2"]));
                list.Add(Shop.Hole(-p["l"] / 2, 0, p["d2"]));
                return list;
            },
            p => !Shop.ChainValid(OvalChain(p)) ? "Promjer tijela D mora biti veći od 2·r, a razmak l dovoljno velik."
                : p["d2"] >= (2 * p["r"]) - 4 ? "Rupe d2 moraju biti barem 4 mm manje od 2·r."
                : p["d1"] >= p["D"] - 4 ? "Otvor d1 mora biti barem 4 mm manji od D."
                : (p["l"] / 2) - (p["d2"] / 2) < (p["d1"] / 2) + 2 ? "Rupe zadiru u središnji otvor." : null,
            p =>
            [
                Dm.Lin(-p["l"] / 2, 0, p["l"] / 2, 0, -p["D"] * 0.75, "l"),
                Dm.Dia(0, 0, p["D"], "D", 90),
                Dm.Rad(p["l"] / 2, 0, p["r"], "r", 30),
                Dm.Dia(-p["l"] / 2, 0, p["d2"], "d2", 150),
            ]);

        // ---------------- podloške ----------------
        yield return Shop.S(
            "wash.norm",
            "Podloška po normi",
            W,
            [
                Shop.Choice("nr", "Norma", WasherNorms),
                new ShapeParameterDefinition
                {
                    Key = "M", DisplayName = "Vijak", Type = ParameterType.Enum, Default = 5, Min = 0, Max = Washers.M.Length - 1,
                    Choices = Washers.M.Select(v => "M" + Shop.F(v)).ToArray(), Group = Shop.GGeo,
                },
            ],
            p =>
            {
                var (d1, d2) = Washers.Round(p.N("nr"), p.N("M"));
                return [Kit.Circ(0, 0, d2), Kit.Circ(0, 0, d1)];
            },
            null,
            p =>
            {
                var (d1, d2) = Washers.Round(p.N("nr"), p.N("M"));
                return [Dm.Dia(0, 0, d2, "d2 = " + Shop.F(d2)), Dm.Dia(0, 0, d1, "d1 = " + Shop.F(d1), 225)];
            });

        yield return Shop.S(
            "wash.square",
            "Kvadratna podloška DIN 436",
            W,
            [
                new ShapeParameterDefinition
                {
                    Key = "M", DisplayName = "Vijak", Type = ParameterType.Enum, Default = 1, Min = 0, Max = Washers.SquareM.Length - 1,
                    Choices = Washers.SquareM.Select(v => "M" + Shop.F(v)).ToArray(), Group = Shop.GGeo,
                },
            ],
            p =>
            {
                var (d1, b) = Washers.Square(p.N("M"));
                return [Kit.Poly(Kit.P(0, 0), Kit.P(b, 0), Kit.P(b, b), Kit.P(0, b)), Kit.Circ(b / 2, b / 2, d1)];
            },
            null,
            p =>
            {
                var (d1, b) = Washers.Square(p.N("M"));
                return [Dm.Lin(0, 0, b, 0, -b * 0.1, "b = " + Shop.F(b)), Dm.Dia(b / 2, b / 2, d1, "d1 = " + Shop.F(d1))];
            });
    }

    /// <summary>Rupe po obodu kvadrata: ns rupa po stranici (kutne se broje jednom), odmak x od ruba.</summary>
    private static List<(double X, double Y)> SquareHolePositions(double b, double x, int ns)
    {
        var pos = ShopRectPlates.Row(ns, x, b - x).ToList();
        var list = new List<(double X, double Y)>();
        foreach (var t in pos)
        {
            list.Add((t, x));
            list.Add((t, b - x));
        }

        foreach (var t in pos.Skip(1).Take(pos.Count - 2))
        {
            list.Add((x, t));
            list.Add((b - x, t));
        }

        return list;
    }

    private static (double A0, double A1) PartAngles(Pv p)
    {
        var theta = Math.Tau / p.N("n");
        var rm = (p["d1"] + p["d2"]) / 4;
        var gap = p["s"] / Math.Max(rm, 1e-9);
        var half = (theta - gap) / 2;
        return ((Math.PI / 2) - half, (Math.PI / 2) + half);
    }

    private static (double X, double Y, double R)[] OvalChain(Pv p)
    {
        double l = p["l"] / 2, r = p["r"], rb = p["D"] / 2;
        return [(l, 0, r), (0, 0, rb), (-l, 0, r), (0, 0, rb)];
    }

    private static string? FlangeCheck(double d1, double d2, double k, int n, double d3)
    {
        if (d2 > 0 && d2 >= d1 - 2)
        {
            return "Otvor d2 mora biti manji od vanjskog promjera.";
        }

        if ((k / 2) + (d3 / 2) > (d1 / 2) - 1)
        {
            return "Rupe izlaze preko vanjskog ruba (smanji k ili d3).";
        }

        if (d2 > 0 && (k / 2) - (d3 / 2) < (d2 / 2) + 1)
        {
            return "Rupe zadiru u otvor (povećaj k ili smanji otvor).";
        }

        return n > 1 && k * Math.Sin(Math.PI / n) < d3 + 1 ? "Rupe se međusobno preklapaju." : null;
    }
}

/// <summary>Mjere prirubnica EN 1092-1:2007 (D vanjski, K kružnica rupa, L rupe, n broj rupa, B1 otvor tipa 01) — prepisano i provjereno iz Tablica 11–15 norme (PN 6/10/16/25/40).</summary>
internal static class En1092
{
    public static readonly int[] Dn = [10, 15, 20, 25, 32, 40, 50, 65, 80, 100, 125, 150, 200, 250, 300, 350, 400, 450, 500, 600];

    public static readonly int[] Pn = [6, 10, 16, 25, 40];

    // Otvor B1 (tip 01) po DN.
    private static readonly double[] B1 = [18, 22, 27.5, 34.5, 43.5, 49.5, 61.5, 77.5, 90.5, 116, 141.5, 170.5, 221.5, 276.5, 327.5, 359.5, 411, 462, 513.5, 616.5];

    // [PN][DN] = (D, K, L, n)
    private static readonly (double D, double K, double L, int N)[][] Table =
    [
        // PN 6
        [
            (75, 50, 11, 4), (80, 55, 11, 4), (90, 65, 11, 4), (100, 75, 11, 4), (120, 90, 14, 4), (130, 100, 14, 4), (140, 110, 14, 4),
            (160, 130, 14, 4), (190, 150, 18, 4), (210, 170, 18, 4), (240, 200, 18, 8), (265, 225, 18, 8), (320, 280, 18, 8),
            (375, 335, 18, 12), (440, 395, 22, 12), (490, 445, 22, 12), (540, 495, 22, 16), (595, 550, 22, 16), (645, 600, 22, 20), (755, 705, 26, 20),
        ],

        // PN 10
        [
            (90, 60, 14, 4), (95, 65, 14, 4), (105, 75, 14, 4), (115, 85, 14, 4), (140, 100, 18, 4), (150, 110, 18, 4), (165, 125, 18, 4),
            (185, 145, 18, 8), (200, 160, 18, 8), (220, 180, 18, 8), (250, 210, 18, 8), (285, 240, 22, 8), (340, 295, 22, 8),
            (395, 350, 22, 12), (445, 400, 22, 12), (505, 460, 22, 16), (565, 515, 26, 16), (615, 565, 26, 20), (670, 620, 26, 20), (780, 725, 30, 20),
        ],

        // PN 16
        [
            (90, 60, 14, 4), (95, 65, 14, 4), (105, 75, 14, 4), (115, 85, 14, 4), (140, 100, 18, 4), (150, 110, 18, 4), (165, 125, 18, 4),
            (185, 145, 18, 8), (200, 160, 18, 8), (220, 180, 18, 8), (250, 210, 18, 8), (285, 240, 22, 8), (340, 295, 22, 12),
            (405, 355, 26, 12), (460, 410, 26, 12), (520, 470, 26, 16), (580, 525, 30, 16), (640, 585, 30, 20), (715, 650, 33, 20), (840, 770, 36, 20),
        ],

        // PN 25
        [
            (90, 60, 14, 4), (95, 65, 14, 4), (105, 75, 14, 4), (115, 85, 14, 4), (140, 100, 18, 4), (150, 110, 18, 4), (165, 125, 18, 4),
            (185, 145, 18, 8), (200, 160, 18, 8), (235, 190, 22, 8), (270, 220, 26, 8), (300, 250, 26, 8), (360, 310, 26, 12),
            (425, 370, 30, 12), (485, 430, 30, 16), (555, 490, 33, 16), (620, 550, 36, 16), (670, 600, 36, 20), (730, 660, 36, 20), (845, 770, 39, 20),
        ],

        // PN 40
        [
            (90, 60, 14, 4), (95, 65, 14, 4), (105, 75, 14, 4), (115, 85, 14, 4), (140, 100, 18, 4), (150, 110, 18, 4), (165, 125, 18, 4),
            (185, 145, 18, 8), (200, 160, 18, 8), (235, 190, 22, 8), (270, 220, 26, 8), (300, 250, 26, 8), (375, 320, 30, 12),
            (450, 385, 33, 12), (515, 450, 33, 16), (580, 510, 36, 16), (660, 585, 39, 16), (685, 610, 39, 20), (755, 670, 42, 20), (890, 795, 48, 20),
        ],
    ];

    public static (double D, double K, double L, int N, double B) Row(int dnIndex, int pnIndex)
    {
        var dn = Math.Clamp(dnIndex, 0, Dn.Length - 1);
        var pn = Math.Clamp(pnIndex, 0, Pn.Length - 1);
        var r = Table[pn][dn];
        var b = Pn[pn] == 16 && Dn[dn] == 350 ? 359.0 : B1[dn]; // Tablica 13 (PN 16) navodi 359,0; ostali PN 359,5
        return (r.D, r.K, r.L, r.N, b);
    }
}

/// <summary>Mjere podložaka (d1 unutarnji, d2 vanjski) po normi i vijku.</summary>
internal static class Washers
{
    public static readonly double[] M = [3, 4, 5, 6, 8, 10, 12, 14, 16, 18, 20, 22, 24, 27, 30, 33, 36];

    public static readonly double[] SquareM = [10, 12, 16, 20, 24, 27, 30];

    private static readonly (double D1, double D2)[][] RoundTable =
    [
        // DIN 125-A / ISO 7089
        [(3.2, 7), (4.3, 9), (5.3, 10), (6.4, 12), (8.4, 16), (10.5, 20), (13, 24), (15, 28), (17, 30), (19, 34), (21, 37), (23, 39), (25, 44), (28, 50), (31, 56), (34, 60), (37, 66)],

        // DIN 9021 / ISO 7093
        [(3.2, 9), (4.3, 12), (5.3, 15), (6.4, 18), (8.4, 24), (10.5, 30), (13, 37), (15, 44), (17, 50), (20, 56), (22, 60), (23, 66), (26, 72), (30, 85), (33, 92), (36, 105), (39, 110)],

        // DIN 440-R
        [(3.5, 10), (4.5, 14), (5.5, 18), (6.6, 22), (9, 28), (11, 34), (13.5, 44), (15.5, 50), (17.5, 56), (20, 60), (22, 72), (24, 80), (26, 85), (30, 98), (33, 105), (36, 115), (39, 125)],
    ];

    private static readonly (double D1, double B)[] SquareTable = [(11, 30), (13.5, 40), (17.5, 50), (22, 60), (26, 70), (30, 80), (33, 90)];

    public static (double D1, double D2) Round(int norm, int mIndex)
        => RoundTable[Math.Clamp(norm, 0, RoundTable.Length - 1)][Math.Clamp(mIndex, 0, M.Length - 1)];

    public static (double D1, double B) Square(int mIndex) => SquareTable[Math.Clamp(mIndex, 0, SquareTable.Length - 1)];
}
