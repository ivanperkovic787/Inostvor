using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Kernel.Primitives;
using static Inostvor.Geometry.Shapes.Kit;

namespace Inostvor.Geometry.Shapes;

/// <summary>Zupčanici, zubni kotači (ratchet), letva, glavčine s provrtima i kotači s krakovima.</summary>
internal static class GearShapes
{
    private const ShapeCategory C = ShapeCategory.Gears;

    public static List<DataShape> All()
    {
        var list = new List<DataShape>();

        foreach (var n in new[] { 8, 10, 12, 14, 16, 18, 20, 24, 28, 32, 40, 48 })
        {
            var teeth = n;
            list.Add(S(Id("gear", "spur", n), "Zupčanik " + N(n) + " zubaca", C,
                [L("outer", "Vanjski promjer", 20.0 + (n * 4.0), 10), L("depth", "Visina zuba", 6, 0.5), L("bore", "Provrt (0 = bez)", 10, 0)],
                p =>
                {
                    var ro = p["outer"] / 2.0;
                    var l = new List<ImportedEntity> { Gear(teeth, ro, ro, ro, ro - p["depth"]) };
                    if (p["bore"] > 0.5)
                    {
                        l.Add(Circ(ro, ro, p["bore"]));
                    }

                    return l;
                },
                p => (p["outer"] / 2.0) - p["depth"] > Math.Max(p["bore"] / 2.0, 1.0) + 1.0 ? null : "Provrt ili visina zuba je prevelika za ovaj promjer."));
        }

        foreach (var n in new[] { 12, 20, 32 })
        {
            var teeth = n;
            list.Add(S(Id("gear", "key", n), "Zupčanik " + N(n) + " zubaca s utorom za klin", C,
                [L("outer", "Vanjski promjer", 20.0 + (n * 4.0), 10), L("depth", "Visina zuba", 6, 0.5), L("bore", "Provrt", 16, 2), L("kw", "Širina utora", 5, 1), L("kd", "Dubina utora", 2.5, 0.5)],
                p =>
                {
                    var ro = p["outer"] / 2.0;
                    return E(Gear(teeth, ro, ro, ro, ro - p["depth"]), KeyBore(ro, ro, p["bore"], p["kw"], p["kd"]));
                },
                p => (p["outer"] / 2.0) - p["depth"] > (p["bore"] / 2.0) + p["kd"] + 2.0 ? null : "Provrt s utorom je prevelik za ovaj zupčanik."));
        }

        foreach (var n in new[] { 24, 36 })
        {
            var teeth = n;
            list.Add(S(Id("gear", "light", n), "Zupčanik " + N(n) + " zubaca s rasteretnim otvorima", C,
                [L("outer", "Vanjski promjer", 20.0 + (n * 4.0), 20), L("depth", "Visina zuba", 6, 0.5), L("bore", "Provrt", 20, 2), Ct("holes", "Broj otvora", 6, 3, 12), L("hd", "Promjer otvora", 20, 2)],
                p =>
                {
                    var ro = p["outer"] / 2.0;
                    var rr = ro - p["depth"];
                    var l = new List<ImportedEntity> { Gear(teeth, ro, ro, ro, rr), Circ(ro, ro, p["bore"]) };
                    BoltHoles(l, p.N("holes"), ro, ro, (p["bore"] / 2.0 + rr) , p["hd"], 0.0);
                    return l;
                },
                p => (p["outer"] / 2.0) - p["depth"] > (p["bore"] / 2.0) + p["hd"] + 4.0 ? null : "Otvori ne stanu u tijelo zupčanika."));
        }

        foreach (var n in new[] { 12, 18, 24 })
        {
            var teeth = n;
            list.Add(S(Id("gear", "ratchet", n), "Zubni kotač (ratchet) " + N(n) + " zubaca", C,
                [L("outer", "Vanjski promjer", 100, 10), L("depth", "Visina zuba", 8, 0.5), L("bore", "Provrt (0 = bez)", 16, 0)],
                p =>
                {
                    var ro = p["outer"] / 2.0;
                    var rr = ro - p["depth"];
                    var pts = new List<Point2>(teeth * 2);
                    for (var i = 0; i < teeth; i++)
                    {
                        var a0 = i * Math.Tau / teeth;
                        var a1 = (i + 1) * Math.Tau / teeth;
                        pts.Add(P(ro + (rr * Math.Cos(a0)), ro + (rr * Math.Sin(a0))));
                        pts.Add(P(ro + (ro * Math.Cos(a0 + ((a1 - a0) * 0.85))), ro + (ro * Math.Sin(a0 + ((a1 - a0) * 0.85)))));
                    }

                    var l = new List<ImportedEntity> { Poly([.. pts]) };
                    if (p["bore"] > 0.5)
                    {
                        l.Add(Circ(ro, ro, p["bore"]));
                    }

                    return l;
                },
                p => (p["outer"] / 2.0) - p["depth"] > (p["bore"] / 2.0) + 2.0 ? null : "Provrt je prevelik za ovaj kotač."));
        }

        list.Add(S("lib.gear.rack", "Zupčana letva", C,
            [L("len", "Duljina", 200, 10), L("base", "Visina baze", 15, 1), L("tooth", "Visina zuba", 8, 1), L("pitch", "Korak", 12.566, 2)],
            p =>
            {
                double len = p["len"], b = p["base"], g = p["tooth"], pitch = p["pitch"];
                var n = Math.Max(1, (int)Math.Floor(len / pitch));
                var lenAct = n * pitch;
                var pts = new List<Point2> { P(0, 0), P(lenAct, 0), P(lenAct, b) };
                for (var i = n - 1; i >= 0; i--)
                {
                    var x0 = i * pitch;
                    pts.Add(P(x0 + (pitch * 0.78), b));
                    pts.Add(P(x0 + (pitch * 0.64), b + g));
                    pts.Add(P(x0 + (pitch * 0.36), b + g));
                    pts.Add(P(x0 + (pitch * 0.22), b));
                }

                return [Poly([.. pts])];
            }));

        foreach (var n in new[] { 6, 8, 10, 12 })
        {
            var splines = n;
            list.Add(S(Id("gear", "spline", n), "Glavčina s " + N(n) + " utora (spline)", C,
                [L("outer", "Vanjski promjer", 70, 10), L("bore", "Promjer provrta", 30, 2), L("sw", "Širina utora", 5, 1), L("sd", "Dubina utora", 3, 0.5)],
                p =>
                {
                    var ro = p["outer"] / 2.0;
                    var rb = p["bore"] / 2.0;
                    var half = p["sw"] / 2.0 / rb;
                    var rt = rb + p["sd"];
                    var b = new PathB(ro + (rb * Math.Cos(-half)), ro + (rb * Math.Sin(-half)));
                    for (var i = 0; i < splines; i++)
                    {
                        var a = i * Math.Tau / splines;
                        var next = ((i + 1) * Math.Tau / splines) - half;
                        b.Line(ro + (rt * Math.Cos(a - half)), ro + (rt * Math.Sin(a - half)));
                        b.Arc(ro, ro, ro + (rt * Math.Cos(a + half)), ro + (rt * Math.Sin(a + half)));
                        b.Line(ro + (rb * Math.Cos(a + half)), ro + (rb * Math.Sin(a + half)));
                        b.Arc(ro, ro, ro + (rb * Math.Cos(next)), ro + (rb * Math.Sin(next)));
                    }

                    return E(Circ(ro, ro, p["outer"]), b.Close("SHAPE/SPLINEBORE"));
                },
                p => (p["bore"] / 2.0) + p["sd"] + 3.0 < p["outer"] / 2.0 ? null : "Provrt s utorima je prevelik za glavčinu."));
        }

        list.Add(S("lib.gear.hubkey", "Glavčina s utorom za klin", C,
            [L("outer", "Vanjski promjer", 60, 6), L("bore", "Promjer provrta", 24, 2), L("kw", "Širina utora", 8, 1), L("kd", "Dubina utora", 3.3, 0.5)],
            p => E(Circ(p["outer"] / 2.0, p["outer"] / 2.0, p["outer"]), KeyBore(p["outer"] / 2.0, p["outer"] / 2.0, p["bore"], p["kw"], p["kd"])),
            p => (p["bore"] / 2.0) + p["kd"] + 2.0 < p["outer"] / 2.0 ? null : "Provrt s utorom je prevelik za glavčinu."));

        list.Add(S("lib.gear.hubd", "Glavčina s D-provrtom", C,
            [L("outer", "Vanjski promjer", 50, 6), L("bore", "Promjer provrta", 16, 2), L("flat", "Položaj ravnine od središta", 6, 0.5)],
            p => E(Circ(p["outer"] / 2.0, p["outer"] / 2.0, p["outer"]), DBore(p["outer"] / 2.0, p["outer"] / 2.0, p["bore"], p["flat"])),
            p => p["bore"] + 2.0 < p["outer"] ? null : "Provrt je prevelik."));

        list.Add(S("lib.gear.hubsquare", "Glavčina s kvadratnim provrtom", C,
            [L("outer", "Vanjski promjer", 50, 6), L("side", "Stranica provrta", 16, 2)],
            p =>
            {
                double r = p["outer"] / 2.0, h = p["side"] / 2.0;
                return E(Circ(r, r, p["outer"]), Poly(P(r - h, r - h), P(r + h, r - h), P(r + h, r + h), P(r - h, r + h)));
            },
            p => p["side"] * Math.Sqrt(2.0) + 2.0 < p["outer"] ? null : "Provrt je prevelik."));

        list.Add(S("lib.gear.hubhex", "Glavčina sa šesterokutnim provrtom", C,
            [L("outer", "Vanjski promjer", 50, 6), L("af", "Otvor ključa provrta", 17, 2)],
            p =>
            {
                double r = p["outer"] / 2.0, rh = p["af"] / Math.Sqrt(3.0);
                return E(Circ(r, r, p["outer"]), Poly(Ngon(6, r, r, rh, 0.0)));
            },
            p => (2.0 * p["af"] / Math.Sqrt(3.0)) + 2.0 < p["outer"] ? null : "Provrt je prevelik."));

        foreach (var n in new[] { 3, 4, 5, 6, 8 })
        {
            var spokes = n;
            list.Add(S(Id("gear", "wheel", n), "Kotač s " + N(n) + " kraka", C,
                [L("outer", "Vanjski promjer", 160, 20), L("rim", "Debljina vijenca", 12, 1), L("hub", "Promjer glavčine", 40, 4), L("bore", "Provrt", 16, 1), L("sw", "Širina kraka", 12, 1)],
                p =>
                {
                    double ro = p["outer"] / 2.0, rimIn = ro - p["rim"], rh = p["hub"] / 2.0;
                    var span = Math.Tau / spokes;
                    var rm = (rimIn + rh) / 2.0;
                    var gap = p["sw"] / rm;
                    var l = new List<ImportedEntity> { Circ(ro, ro, p["outer"]), Circ(ro, ro, p["bore"]) };
                    for (var i = 0; i < spokes; i++)
                    {
                        var a0 = (i * span) + (gap / 2.0);
                        var a1 = ((i + 1) * span) - (gap / 2.0);
                        l.Add(AnnSec(ro, ro, rh, rimIn, a0, a1));
                    }

                    return l;
                },
                p => p["hub"] / 2.0 < (p["outer"] / 2.0) - p["rim"] - 6.0 && p["bore"] < p["hub"] - 2.0 ? null : "Glavčina ili provrt ne stanu u kotač."));
        }

        list.Add(S("lib.gear.cam", "Ekscentar (brijeg)", C,
            [L("d", "Promjer", 80, 6), L("bore", "Promjer provrta", 16, 1), L("ecc", "Ekscentricitet provrta", 12, 0.5)],
            p => E(Circ(p["d"] / 2.0, p["d"] / 2.0, p["d"]), Circ((p["d"] / 2.0) + p["ecc"], p["d"] / 2.0, p["bore"])),
            p => p["ecc"] + (p["bore"] / 2.0) + 2.0 < p["d"] / 2.0 ? null : "Provrt izlazi izvan ekscentra."));

        list.Add(S("lib.gear.eggcam", "Brijeg jajastog oblika", C,
            [L("a", "Veći polumjer", 50, 5), L("b", "Manji polumjer", 30, 2), L("bore", "Promjer provrta", 12, 1)],
            p => E(Ellipse(p["a"], p["b"], p["a"], p["b"]), Circ(p["a"], p["b"], p["bore"])),
            p => p["bore"] < p["b"] ? null : "Provrt mora biti manji od manjeg polumjera."));

        return list;
    }
}
