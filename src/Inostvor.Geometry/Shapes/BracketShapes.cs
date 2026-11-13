using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Kernel.Primitives;
using static Inostvor.Geometry.Shapes.Kit;

namespace Inostvor.Geometry.Shapes;

/// <summary>Nosači, spojnice, trake, poluge, ušice i ploče s prorezima/ključanicama.</summary>
internal static class BracketShapes
{
    private const ShapeCategory C = ShapeCategory.Brackets;

    public static List<DataShape> All()
    {
        var list = new List<DataShape>();
        AddJoiners(list);
        AddStraps(list);
        AddLevers(list);
        AddPlates(list);
        return list;
    }

    private static ImportedEntity Keyhole(double cx, double cy, double bigD, double slotW, double slotLen)
    {
        var r = bigD / 2.0;
        var hw = Math.Min(slotW / 2.0, r * 0.9);
        var sx = Math.Sqrt((r * r) - (hw * hw));
        var end = Math.Max(slotLen, sx + hw + 0.5);
        return new PathB(cx + sx, cy - hw)
            .Line(cx + end - hw, cy - hw)
            .Arc(cx + end - hw, cy, cx + end - hw, cy + hw)
            .Line(cx + sx, cy + hw)
            .Arc(cx, cy, cx + sx, cy - hw)
            .Close("SHAPE/KEYHOLE");
    }

    private static void AddJoiners(List<DataShape> list)
    {
        list.Add(S("lib.br.l", "L-spojnica s rupama", C,
            [L("w", "Širina", 100), L("h", "Visina", 100), L("t", "Debljina kraka", 30, 2), L("d", "Promjer rupe", 10), L("e", "Odmak rupe od kraja", 20)],
            p =>
            {
                double w = p["w"], h = p["h"], t = p["t"], d = p["d"], e = p["e"];
                return E(
                    Poly(P(0, 0), P(w, 0), P(w, t), P(t, t), P(t, h), P(0, h)),
                    Circ(w - e, t / 2.0, d),
                    Circ(t / 2.0, h - e, d));
            },
            p => p["d"] < p["t"] && p["e"] > p["d"] ? null : "Rupa mora stati u krak (manja od debljine kraka)."));

        list.Add(S("lib.br.t", "T-spojnica s 3 rupe", C,
            [L("w", "Širina trake", 120), L("h", "Ukupna visina", 100), L("t", "Debljina trake", 30, 2), L("s", "Širina stope", 30, 2), L("d", "Promjer rupe", 10), L("e", "Odmak rupe od kraja", 18)],
            p =>
            {
                double w = p["w"], h = p["h"], t = p["t"], c = w / 2.0, hs = p["s"] / 2.0, d = p["d"], e = p["e"];
                return E(
                    Poly(P(c - hs, 0), P(c + hs, 0), P(c + hs, h - t), P(w, h - t), P(w, h), P(0, h), P(0, h - t), P(c - hs, h - t)),
                    Circ(e, h - (t / 2.0), d),
                    Circ(w - e, h - (t / 2.0), d),
                    Circ(c, e, d));
            },
            p => p["d"] < Math.Min(p["t"], p["s"]) ? null : "Rupa mora stati u krak i stopu."));

        list.Add(S("lib.br.u", "U-nosač s 3 rupe", C,
            [L("w", "Širina", 100), L("h", "Visina", 80), L("t", "Debljina stijenke", 25, 2), L("d", "Promjer rupe", 10), L("e", "Odmak rupe od kraja", 18)],
            p =>
            {
                double w = p["w"], h = p["h"], t = p["t"], d = p["d"], e = p["e"];
                return E(
                    Poly(P(0, 0), P(w, 0), P(w, h), P(w - t, h), P(w - t, t), P(t, t), P(t, h), P(0, h)),
                    Circ(t / 2.0, h - e, d),
                    Circ(w - (t / 2.0), h - e, d),
                    Circ(w / 2.0, t / 2.0, d));
            },
            p => p["d"] < p["t"] && (2.0 * p["t"]) < p["w"] ? null : "Rupa mora stati u stijenku."));

        list.Add(S("lib.br.z", "Z-nosač s 2 rupe", C,
            [L("w", "Širina", 120), L("h", "Visina", 100), L("t", "Debljina", 28, 2), L("d", "Promjer rupe", 10)],
            p =>
            {
                double w = p["w"], h = p["h"], t = p["t"];
                return E(
                    Poly(P(0, 0), P(w * 0.6, 0), P(w * 0.6, h - t), P(w, h - t), P(w, h), P(w * 0.4, h), P(w * 0.4, t), P(0, t)),
                    Circ(w * 0.2, t / 2.0, p["d"]),
                    Circ(w * 0.8, h - (t / 2.0), p["d"]));
            },
            p => p["d"] < p["t"] ? null : "Rupa mora stati u krak."));

        list.Add(S("lib.br.cross", "Križna spojnica s 4 rupe", C,
            [L("w", "Ukupna veličina", 120), L("t", "Debljina kraka", 30, 2), L("d", "Promjer rupe", 10)],
            p =>
            {
                double w = p["w"], t = Math.Min(p["t"], p["w"] - 1.0), a = (w - t) / 2.0, d = p["d"], q = a / 2.0;
                return E(
                    Poly(P(a, 0), P(a + t, 0), P(a + t, a), P(w, a), P(w, a + t), P(a + t, a + t), P(a + t, w), P(a, w), P(a, a + t), P(0, a + t), P(0, a), P(a, a)),
                    Circ(w / 2.0, q, d),
                    Circ(w / 2.0, w - q, d),
                    Circ(q, w / 2.0, d),
                    Circ(w - q, w / 2.0, d));
            },
            p => p["d"] < p["t"] && p["d"] < (p["w"] - p["t"]) / 2.0 ? null : "Rupa mora stati u krak."));

        list.Add(S("lib.br.gusset2", "Trokutno ojačanje s 2 rupe", C,
            [L("a", "Kateta a", 100), L("b", "Kateta b", 100), L("d", "Promjer rupe", 10), L("e", "Odmak rupe", 14)],
            p =>
            {
                double a = p["a"], b = p["b"], e = p["e"];
                return E(
                    Poly(P(0, 0), P(a, 0), P(0, b)),
                    Circ(a - (2 * e), e, p["d"]),
                    Circ(e, b - (2 * e), p["d"]));
            },
            p => p["e"] > p["d"] && (p["a"] / 2.0) > p["e"] * 2.0 ? null : "Rupe ne stanu u trokut."));

        list.Add(S("lib.br.gusset3", "Trokutno ojačanje s 3 rupe", C,
            [L("a", "Kateta a", 100), L("b", "Kateta b", 100), L("d", "Promjer rupe", 10), L("e", "Odmak rupe", 14)],
            p =>
            {
                double a = p["a"], b = p["b"], e = p["e"];
                return E(
                    Poly(P(0, 0), P(a, 0), P(0, b)),
                    Circ(a - (2 * e), e, p["d"]),
                    Circ(e, b - (2 * e), p["d"]),
                    Circ(e, e, p["d"]));
            },
            p => p["e"] > p["d"] && (p["a"] / 2.0) > p["e"] * 2.0 ? null : "Rupe ne stanu u trokut."));
    }

    private static void AddStraps(List<DataShape> list)
    {
        foreach (var n in new[] { 2, 3, 4, 5, 6 })
        {
            var holes = n;
            list.Add(S(Id("br", "strap", n), "Traka s " + N(n) + " rupa", C,
                [L("len", "Duljina", 40.0 + (n * 25.0), 10), L("w", "Širina", 30, 2), L("d", "Promjer rupe", 10, 1)],
                p =>
                {
                    double len = p["len"], w = p["w"];
                    var l = new List<ImportedEntity> { Slot(len / 2.0, w / 2.0, len, w, 0.0) };
                    var span = len - w;
                    for (var i = 0; i < holes; i++)
                    {
                        l.Add(Circ((w / 2.0) + (span * i / (holes - 1)), w / 2.0, p["d"]));
                    }

                    return l;
                },
                p => p["len"] > p["w"] && p["d"] < p["w"] && (p["len"] - p["w"]) / (holes - 1) > p["d"] ? null : "Rupe se preklapaju ili su prevelike."));
        }

        list.Add(S("lib.br.strapslot", "Traka s utorom", C,
            [L("len", "Duljina", 160, 10), L("w", "Širina", 30, 2), L("slen", "Duljina utora", 100), L("swid", "Širina utora", 10)],
            p => E(Slot(p["len"] / 2.0, p["w"] / 2.0, p["len"], p["w"], 0.0), Slot(p["len"] / 2.0, p["w"] / 2.0, p["slen"], p["swid"], 0.0)),
            p => p["slen"] + p["w"] < p["len"] && p["swid"] < p["w"] ? null : "Utor ne stane u traku."));

        list.Add(S("lib.br.strapholeslot", "Traka s rupom i utorom", C,
            [L("len", "Duljina", 160, 10), L("w", "Širina", 30, 2), L("d", "Promjer rupe", 10), L("slen", "Duljina utora", 70), L("swid", "Širina utora", 10)],
            p =>
            {
                double len = p["len"], w = p["w"];
                return E(
                    Slot(len / 2.0, w / 2.0, len, w, 0.0),
                    Circ(w / 2.0, w / 2.0, p["d"]),
                    Slot(len - (w / 2.0) - (p["slen"] / 2.0), w / 2.0, p["slen"], p["swid"], 0.0));
            },
            p => p["slen"] + (1.5 * p["w"]) + p["d"] < p["len"] && p["swid"] < p["w"] && p["d"] < p["w"] ? null : "Rupa i utor se preklapaju."));
    }

    private static void AddLevers(List<DataShape> list)
    {
        list.Add(S("lib.br.lever2", "Poluga (konična) s 2 rupe", C,
            [L("dist", "Razmak središta", 120, 5), L("d1", "Promjer glave 1", 40, 2), L("d2", "Promjer glave 2", 24, 2), L("h1", "Promjer rupe 1", 16, 1), L("h2", "Promjer rupe 2", 8, 1)],
            p => E(Lever(p["dist"], p["d1"] / 2.0, p["d2"] / 2.0), Circ(0, 0, p["h1"]), Circ(p["dist"], 0, p["h2"])),
            p => p["dist"] > Math.Abs((p["d1"] / 2.0) - (p["d2"] / 2.0)) + 1.0 && p["h1"] < p["d1"] && p["h2"] < p["d2"] ? null : "Neispravne mjere poluge."));

        list.Add(S("lib.br.lever3", "Poluga (konična) s 3 rupe", C,
            [L("dist", "Razmak središta", 140, 5), L("d1", "Promjer glave 1", 40, 2), L("d2", "Promjer glave 2", 24, 2), L("h1", "Promjer rupe 1", 16, 1), L("h2", "Promjer rupe 2", 8, 1), L("hm", "Promjer srednje rupe", 8, 1)],
            p => E(Lever(p["dist"], p["d1"] / 2.0, p["d2"] / 2.0), Circ(0, 0, p["h1"]), Circ(p["dist"], 0, p["h2"]), Circ(p["dist"] / 2.0, 0, p["hm"])),
            p => p["dist"] > Math.Abs((p["d1"] / 2.0) - (p["d2"] / 2.0)) + 1.0 && p["h1"] < p["d1"] && p["h2"] < p["d2"] ? null : "Neispravne mjere poluge."));
    }

    /// <summary>Kontura poluge: dvije kružnice (r1 u ishodištu, r2 na (dist, 0)) spojene vanjskim tangentama.</summary>
    private static ImportedEntity Lever(double dist, double r1, double r2)
    {
        var th = Math.Acos(Math.Clamp((r1 - r2) / dist, -0.999999, 0.999999));
        double c = Math.Cos(th), s = Math.Sin(th);
        return new PathB(r1 * c, -r1 * s)
            .Line(dist + (r2 * c), -r2 * s)
            .Arc(dist, 0, dist + (r2 * c), r2 * s)
            .Line(r1 * c, r1 * s)
            .Arc(0, 0, r1 * c, -r1 * s)
            .Close("SHAPE/LEVER");
    }

    private static void AddPlates(List<DataShape> list)
    {
        list.Add(S("lib.br.ears", "Ploča s bočnim ušicama", C,
            [L("w", "Širina tijela", 100), L("h", "Visina tijela", 60), L("ew", "Duljina ušice", 25), L("eh", "Visina ušice", 30), L("d", "Promjer rupe", 10)],
            p =>
            {
                double w = p["w"], h = p["h"], ew = p["ew"], eh = Math.Min(p["eh"], h), y0 = (h - eh) / 2.0, d = p["d"];
                return E(
                    Poly(P(ew, 0), P(ew + w, 0), P(ew + w, y0), P(ew + w + ew, y0), P(ew + w + ew, y0 + eh), P(ew + w, y0 + eh), P(ew + w, h), P(ew, h), P(ew, y0 + eh), P(0, y0 + eh), P(0, y0), P(ew, y0)),
                    Circ(ew / 2.0, h / 2.0, d),
                    Circ(ew + w + (ew / 2.0), h / 2.0, d));
            },
            p => p["d"] < Math.Min(p["ew"], p["eh"]) ? null : "Rupa mora stati u ušicu."));

        list.Add(S("lib.br.motorplate", "Ploča motora (kvadratna, rupe na kružnici)", C,
            [L("side", "Stranica", 140, 20), L("bore", "Središnji otvor", 60), L("pcd", "Promjer kružnice rupa", 100), L("d", "Promjer rupe", 10), L("r", "Radijus kuta", 10, 0, 2500)],
            p =>
            {
                var s = p["side"];
                var l = new List<ImportedEntity> { RRect(0, 0, s, s, p["r"]), Circ(s / 2.0, s / 2.0, p["bore"]) };
                BoltHoles(l, 4, s / 2.0, s / 2.0, p["pcd"], p["d"], Math.PI / 4.0);
                return l;
            },
            p => p["pcd"] + p["d"] < p["side"] * 1.4 && p["bore"] + p["d"] < p["pcd"] ? null : "Rupe se preklapaju s otvorom ili izlaze van."));

        list.Add(S("lib.br.base4slots", "Podložna ploča s 4 proreza", C,
            [L("w", "Širina", 160), L("h", "Visina", 110), L("slen", "Duljina proreza", 40), L("swid", "Širina proreza", 10), L("ex", "Odmak od ruba X", 12), L("ey", "Odmak od ruba Y", 15), L("r", "Radijus kuta", 8, 0, 2500)],
            p =>
            {
                double w = p["w"], h = p["h"], sl = p["slen"], sw = p["swid"], ex = p["ex"], ey = p["ey"];
                return E(
                    RRect(0, 0, w, h, p["r"]),
                    Slot(ex + (sl / 2.0), ey, sl, sw, 0.0),
                    Slot(w - ex - (sl / 2.0), ey, sl, sw, 0.0),
                    Slot(ex + (sl / 2.0), h - ey, sl, sw, 0.0),
                    Slot(w - ex - (sl / 2.0), h - ey, sl, sw, 0.0));
            },
            p => (2.0 * (p["ex"] + p["slen"])) < p["w"] && (2.0 * p["ey"]) + p["swid"] < p["h"] ? null : "Prorezi se preklapaju ili izlaze van."));

        list.Add(S("lib.br.angledslots", "Ploča s dva kosa proreza", C,
            [L("w", "Širina", 140), L("h", "Visina", 100), L("slen", "Duljina proreza", 60), L("swid", "Širina proreza", 10), An("angle", "Kut proreza", 45, 1, 89), L("r", "Radijus kuta", 8, 0, 2500)],
            p =>
            {
                double w = p["w"], h = p["h"], a = p.Rad("angle");
                return E(
                    RRect(0, 0, w, h, p["r"]),
                    Slot(w / 3.0, h / 2.0, p["slen"], p["swid"], a),
                    Slot(2.0 * w / 3.0, h / 2.0, p["slen"], p["swid"], -a));
            },
            p => p["slen"] < Math.Min(p["w"] / 2.0, p["h"]) ? null : "Prorezi su predugi za ploču."));

        list.Add(S("lib.br.eyelet", "Ušica (luk) s rupom", C,
            [L("w", "Širina", 60, 6), L("h", "Ukupna visina", 90, 6), L("d", "Promjer rupe", 20)],
            p =>
            {
                double w = p["w"], h = p["h"], r = w / 2.0;
                return E(
                    new PathB(0, 0).Line(w, 0).Line(w, h - r).Arc(r, h - r, 0, h - r).Close("SHAPE/EYELET"),
                    Circ(r, h - r, p["d"]));
            },
            p => p["h"] > p["w"] / 2.0 && p["d"] < p["w"] ? null : "Neispravne mjere ušice."));

        list.Add(S("lib.br.dropeyelet", "Kapljasta ušica s rupom", C,
            [L("d", "Promjer glave", 60, 4), L("tip", "Udaljenost vrha od središta", 90, 4), L("hole", "Promjer rupe", 24)],
            p =>
            {
                double r = p["d"] / 2.0, l = p["tip"];
                var phi = Math.Acos(Math.Clamp(r / l, 0.0, 0.999999));
                double q1x = r * Math.Cos((Math.PI / 2.0) - phi), q1y = r * Math.Sin((Math.PI / 2.0) - phi);
                double q2x = r * Math.Cos((Math.PI / 2.0) + phi), q2y = r * Math.Sin((Math.PI / 2.0) + phi);
                return E(
                    new PathB(q1x, q1y).Line(0, l).Line(q2x, q2y).Arc(0, 0, q1x, q1y).Close("SHAPE/DROPEYELET"),
                    Circ(0, 0, p["hole"]));
            },
            p => p["tip"] > (p["d"] / 2.0) + 1.0 && p["hole"] < p["d"] ? null : "Neispravne mjere ušice."));

        list.Add(S("lib.br.tag1", "Pločica s 1 rupom", C,
            [L("w", "Širina", 80), L("h", "Visina", 40), L("d", "Promjer rupe", 6), L("e", "Odmak rupe", 10), L("r", "Radijus kuta", 6, 0, 2500)],
            p => E(RRect(0, 0, p["w"], p["h"], p["r"]), Circ(p["e"], p["h"] / 2.0, p["d"])),
            p => p["d"] < p["h"] && p["e"] > p["d"] / 2.0 ? null : "Rupa ne stane."));

        list.Add(S("lib.br.tag2", "Pločica s 2 rupe", C,
            [L("w", "Širina", 80), L("h", "Visina", 40), L("d", "Promjer rupe", 6), L("e", "Odmak rupe", 10), L("r", "Radijus kuta", 6, 0, 2500)],
            p => E(RRect(0, 0, p["w"], p["h"], p["r"]), Circ(p["e"], p["h"] / 2.0, p["d"]), Circ(p["w"] - p["e"], p["h"] / 2.0, p["d"])),
            p => p["d"] < p["h"] && p["e"] > p["d"] / 2.0 ? null : "Rupa ne stane."));

        list.Add(S("lib.br.keyhole1", "Ploča s ključanicom", C,
            [L("w", "Širina", 140), L("h", "Visina", 60), L("big", "Promjer velike rupe", 20), L("sw", "Širina utora", 10), L("sl", "Duljina utora", 35), L("r", "Radijus kuta", 6, 0, 2500)],
            p => E(RRect(0, 0, p["w"], p["h"], p["r"]), Keyhole((p["w"] / 2.0) - (p["sl"] / 2.0), p["h"] / 2.0, p["big"], p["sw"], p["sl"])),
            p => p["sw"] < p["big"] && p["big"] < p["h"] && p["sl"] + p["big"] < p["w"] ? null : "Ključanica ne stane na ploču."));

        list.Add(S("lib.br.keyhole2", "Ploča s dvije ključanice", C,
            [L("w", "Širina", 180), L("h", "Visina", 60), L("big", "Promjer velike rupe", 20), L("sw", "Širina utora", 10), L("sl", "Duljina utora", 35), L("r", "Radijus kuta", 6, 0, 2500)],
            p => E(
                RRect(0, 0, p["w"], p["h"], p["r"]),
                Keyhole((p["w"] * 0.25) - (p["sl"] / 2.0), p["h"] / 2.0, p["big"], p["sw"], p["sl"]),
                Keyhole((p["w"] * 0.75) - (p["sl"] / 2.0), p["h"] / 2.0, p["big"], p["sw"], p["sl"])),
            p => p["sw"] < p["big"] && p["big"] < p["h"] && p["sl"] + p["big"] < p["w"] / 2.0 ? null : "Ključanice ne stanu na ploču."));
    }
}
