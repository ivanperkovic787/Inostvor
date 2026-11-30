using Inostvor.Core.Abstractions;

namespace Inostvor.Geometry.Shapes;

/// <summary>Profili za rezanje iz lima: L, T, U, križ, Z, I, H (unutarnji radijus gdje ima smisla).</summary>
internal static class ShopProfiles
{
    private const ShapeCategory C = ShapeCategory.ShopProfiles;

    public static IEnumerable<ShopShape> Create()
    {
        yield return Shop.S(
            "prof.l",
            "L profil",
            C,
            [
                Shop.Len("b", "Duljina vodoravnog kraka", 100),
                Shop.Len("h", "Duljina okomitog kraka", 100),
                Shop.Len("t1", "Debljina vodoravnog kraka", 10),
                Shop.Len("t2", "Debljina okomitog kraka", 10),
                Shop.Opt("r", "Unutarnji radijus", 0),
            ],
            p =>
            {
                double b = p["b"], h = p["h"], t1 = p["t1"], t2 = p["t2"], r = p["r"];
                return
                [
                    new PathB(0, 0).Line(b, 0).Line(b, t1).Line(t2 + r, t1)
                        .Arc(t2 + r, t1 + r, t2, t1 + r, ccw: false)
                        .Line(t2, h).Line(0, h).Close("SHAPE/LPROF"),
                ];
            },
            p => p["t1"] >= p["h"] || p["t2"] >= p["b"] ? "Debljine krakova moraju biti manje od njihovih duljina."
                : p["r"] > Math.Min(p["b"] - p["t2"], p["h"] - p["t1"]) - 0.5 ? "Radijus r je prevelik." : null,
            p =>
            {
                double b = p["b"], h = p["h"], k = Math.Max(b, h) * 0.08;
                var d = Shop.PlateDims(b, h);
                d.Add(Dm.Lin(b, 0, b, p["t1"], -k, "t1"));
                d.Add(Dm.Lin(0, h, p["t2"], h, k, "t2"));
                if (p["r"] > 0)
                {
                    d.Add(Dm.Rad(p["t2"] + p["r"], p["t1"] + p["r"], p["r"], "r", 225));
                }

                return d;
            });

        yield return Shop.S(
            "prof.t",
            "T profil",
            C,
            [
                Shop.Len("b", "Širina pojasnice", 120),
                Shop.Len("h", "Ukupna visina", 100),
                Shop.Len("t1", "Debljina pojasnice", 12),
                Shop.Len("t2", "Debljina hrpta", 10),
                Shop.Opt("r", "Unutarnji radijus", 0),
            ],
            p =>
            {
                double b = p["b"], h = p["h"], t1 = p["t1"], t2 = p["t2"], r = p["r"];
                double xl = (b - t2) / 2, xr = (b + t2) / 2, yf = h - t1;
                return
                [
                    new PathB(xl, 0).Line(xr, 0).Line(xr, yf - r)
                        .Arc(xr + r, yf - r, xr + r, yf, ccw: false)
                        .Line(b, yf).Line(b, h).Line(0, h).Line(0, yf).Line(xl - r, yf)
                        .Arc(xl - r, yf - r, xl, yf - r, ccw: false)
                        .Close("SHAPE/TPROF"),
                ];
            },
            p => p["t1"] >= p["h"] || p["t2"] >= p["b"] ? "Debljine moraju biti manje od b i h."
                : p["r"] > Math.Min((p["b"] - p["t2"]) / 2, p["h"] - p["t1"]) - 0.5 ? "Radijus r je prevelik." : null,
            p =>
            {
                double b = p["b"], h = p["h"], k = Math.Max(b, h) * 0.08;
                return
                [
                    Dm.Lin(0, h, b, h, k, "b"),
                    Dm.Lin(0, h, 0, 0, -k, "h"),
                    Dm.Lin(b, h - p["t1"], b, h, -k, "t1"),
                    Dm.Lin((b - p["t2"]) / 2, 0, (b + p["t2"]) / 2, 0, -k, "t2"),
                ];
            });

        yield return Shop.S(
            "prof.u",
            "U profil",
            C,
            [
                Shop.Len("b", "Širina", 150),
                Shop.Len("h", "Visina", 80),
                Shop.Len("t1", "Debljina dna", 10),
                Shop.Len("t2", "Debljina krakova", 8),
                Shop.Opt("r", "Unutarnji radijus", 0),
            ],
            p =>
            {
                double b = p["b"], h = p["h"], t1 = p["t1"], t2 = p["t2"], r = p["r"];
                return
                [
                    new PathB(0, 0).Line(b, 0).Line(b, h).Line(b - t2, h).Line(b - t2, t1 + r)
                        .Arc(b - t2 - r, t1 + r, b - t2 - r, t1, ccw: false)
                        .Line(t2 + r, t1)
                        .Arc(t2 + r, t1 + r, t2, t1 + r, ccw: false)
                        .Line(t2, h).Line(0, h).Close("SHAPE/UPROF"),
                ];
            },
            p => p["t1"] >= p["h"] || (2 * p["t2"]) >= p["b"] ? "Debljine su prevelike za b i h."
                : p["r"] > Math.Min((p["b"] - (2 * p["t2"])) / 2, p["h"] - p["t1"]) - 0.5 ? "Radijus r je prevelik." : null,
            p =>
            {
                double b = p["b"], h = p["h"], k = Math.Max(b, h) * 0.08;
                var d = Shop.PlateDims(b, h);
                d.Add(Dm.Lin(b, 0, b, p["t1"], -k, "t1"));
                d.Add(Dm.Lin(b - p["t2"], h, b, h, k, "t2"));
                return d;
            });

        yield return Shop.S(
            "prof.cross",
            "Križ",
            C,
            [
                Shop.Len("b", "Ukupna širina", 200),
                Shop.Len("h", "Ukupna visina", 200),
                Shop.Len("t1", "Debljina vodoravne grede", 40),
                Shop.Len("t2", "Debljina okomite grede", 40),
            ],
            p =>
            {
                double b = p["b"], h = p["h"], t1 = p["t1"], t2 = p["t2"];
                double x1 = (b - t2) / 2, x2 = (b + t2) / 2, y1 = (h - t1) / 2, y2 = (h + t1) / 2;
                return
                [
                    Kit.Poly(
                        Kit.P(x1, 0), Kit.P(x2, 0), Kit.P(x2, y1), Kit.P(b, y1), Kit.P(b, y2), Kit.P(x2, y2),
                        Kit.P(x2, h), Kit.P(x1, h), Kit.P(x1, y2), Kit.P(0, y2), Kit.P(0, y1), Kit.P(x1, y1)),
                ];
            },
            p => p["t1"] >= p["h"] || p["t2"] >= p["b"] ? "Debljine greda moraju biti manje od b i h." : null,
            p =>
            {
                double b = p["b"], h = p["h"], k = Math.Max(b, h) * 0.08;
                var d = Shop.PlateDims(b, h);
                d.Add(Dm.Lin(b, (h - p["t1"]) / 2, b, (h + p["t1"]) / 2, -k, "t1"));
                d.Add(Dm.Lin((b - p["t2"]) / 2, h, (b + p["t2"]) / 2, h, k, "t2"));
                return d;
            });

        yield return Shop.S(
            "prof.z",
            "Z profil",
            C,
            [
                Shop.Len("b1", "Gornja pojasnica", 60),
                Shop.Len("b2", "Donja pojasnica", 60),
                Shop.Len("h", "Visina", 100),
                Shop.Len("t", "Debljina", 8),
            ],
            p =>
            {
                double b1 = p["b1"], b2 = p["b2"], h = p["h"], t = p["t"];
                return
                [
                    Kit.Poly(Kit.P(0, 0), Kit.P(b2, 0), Kit.P(b2, t), Kit.P(t, t), Kit.P(t, h), Kit.P(t - b1, h), Kit.P(t - b1, h - t), Kit.P(0, h - t)),
                ];
            },
            p => p["b1"] <= p["t"] || p["b2"] <= p["t"] ? "Pojasnice moraju biti dulje od debljine t."
                : (2 * p["t"]) >= p["h"] ? "Visina h mora biti veća od 2·t." : null,
            p =>
            {
                double b1 = p["b1"], b2 = p["b2"], h = p["h"], t = p["t"], k = Math.Max(b1 + b2, h) * 0.08;
                return
                [
                    Dm.Lin(0, 0, b2, 0, -k, "b2"),
                    Dm.Lin(t - b1, h, t, h, k, "b1"),
                    Dm.Lin(b2, 0, b2, h, -k, "h"),
                    Dm.Lin(b2, 0, b2, t, -k * 0.4, "t"),
                ];
            });

        yield return Shop.S(
            "prof.i",
            "I profil",
            C,
            [
                Shop.Len("b", "Širina pojasnica", 100),
                Shop.Len("h", "Ukupna visina", 160),
                Shop.Len("t1", "Debljina pojasnica", 12),
                Shop.Len("t2", "Debljina hrpta", 8),
                Shop.Opt("r", "Unutarnji radijus", 0),
            ],
            p => [IBeam(p["b"], p["h"], p["t1"], p["t2"], p["r"], false)],
            p => BeamCheck(p["b"], p["h"], p["t1"], p["t2"], p["r"]),
            p =>
            {
                double b = p["b"], h = p["h"], k = Math.Max(b, h) * 0.08;
                return
                [
                    Dm.Lin(0, 0, b, 0, -k, "b"),
                    Dm.Lin(0, h, 0, 0, -k, "h"),
                    Dm.Lin(b, h - p["t1"], b, h, -k, "t1"),
                    Dm.Lin((b - p["t2"]) / 2, h / 2, (b + p["t2"]) / 2, h / 2, k * 0.4, "t2"),
                ];
            });

        yield return Shop.S(
            "prof.h",
            "H profil",
            C,
            [
                Shop.Len("b", "Ukupna širina", 160),
                Shop.Len("h", "Visina krakova", 160),
                Shop.Len("t1", "Debljina krakova", 12),
                Shop.Len("t2", "Debljina prečke", 10),
                Shop.Opt("r", "Unutarnji radijus", 0),
            ],

            // H = I profil zakrenut za 90° (pojasnice postaju okomiti krakovi).
            p => [IBeam(p["h"], p["b"], p["t1"], p["t2"], p["r"], true)],
            p => BeamCheck(p["h"], p["b"], p["t1"], p["t2"], p["r"]),
            p =>
            {
                double b = p["b"], h = p["h"], k = Math.Max(b, h) * 0.08;
                return
                [
                    Dm.Lin(-b, 0, 0, 0, -k, "b"),
                    Dm.Lin(-b, h, -b, 0, -k, "h"),
                    Dm.Lin(-b, h, -b + p["t1"], h, k, "t1"),
                    Dm.Lin(-b / 2, (h - p["t2"]) / 2, -b / 2, (h + p["t2"]) / 2, -k * 0.4, "t2"),
                ];
            });
    }

    private static string? BeamCheck(double b, double h, double t1, double t2, double r)
        => (2 * t1) >= h - 1 ? "Pojasnice/krakovi t1 su predebeli za zadanu visinu."
            : t2 >= b - 1 ? "Hrbat/prečka t2 mora biti tanji od širine."
            : r > Math.Min((b - t2) / 2, (h / 2) - t1) - 0.5 ? "Radijus r je prevelik." : null;

    /// <summary>
    /// I profil (b širina pojasnica, h visina, t1 pojasnice, t2 hrbat, r unutarnji radijus), CCW. <paramref name="rotate"/>:
    /// zakrenut za 90° (x, y) → (−y, x), što daje H profil širine h i visine b.
    /// </summary>
    private static Inostvor.Core.Model.Import.ImportedEntity IBeam(double b, double h, double t1, double t2, double r, bool rotate)
    {
        double xl = (b - t2) / 2, xr = (b + t2) / 2;
        (double X, double Y) T(double x, double y) => rotate ? (-y, x) : (x, y);
        var s = T(0, 0);
        var path = new PathB(s.X, s.Y);
        void L(double x, double y)
        {
            var q = T(x, y);
            path.Line(q.X, q.Y);
        }

        void A(double cx, double cy, double x, double y)
        {
            var c = T(cx, cy);
            var q = T(x, y);
            path.Arc(c.X, c.Y, q.X, q.Y, ccw: false);
        }

        L(b, 0);
        L(b, t1);
        L(xr + r, t1);
        A(xr + r, t1 + r, xr, t1 + r);
        L(xr, h - t1 - r);
        A(xr + r, h - t1 - r, xr + r, h - t1);
        L(b, h - t1);
        L(b, h);
        L(0, h);
        L(0, h - t1);
        L(xl - r, h - t1);
        A(xl - r, h - t1 - r, xl, h - t1 - r);
        L(xl, t1 + r);
        A(xl - r, t1 + r, xl - r, t1);
        L(0, t1);
        return path.Close("SHAPE/IBEAM");
    }
}
