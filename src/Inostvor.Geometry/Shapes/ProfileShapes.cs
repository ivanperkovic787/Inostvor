using Inostvor.Core.Abstractions;
using Inostvor.Kernel.Primitives;
using static Inostvor.Geometry.Shapes.Kit;

namespace Inostvor.Geometry.Shapes;

/// <summary>Profili (L, T, U, Z, H, I, C), križevi, stepenice, utori, češalj i strelice.</summary>
internal static class ProfileShapes
{
    public static List<DataShape> All()
    {
        const ShapeCategory C = ShapeCategory.Profiles;
        var list = new List<DataShape>
        {
            S("lib.prof.l", "L-profil", C,
                [L("w", "Širina", 80), L("h", "Visina", 100), L("t", "Debljina kraka", 20, 1)],
                p => [Poly(P(0, 0), P(p["w"], 0), P(p["w"], p["t"]), P(p["t"], p["t"]), P(p["t"], p["h"]), P(0, p["h"]))]),

            S("lib.prof.t", "T-profil", C,
                [L("w", "Širina gornje trake", 100), L("h", "Ukupna visina", 100), L("t", "Debljina trake", 20, 1), L("s", "Širina stope", 25, 1)],
                p =>
                {
                    double w = p["w"], h = p["h"], t = p["t"], c = p["w"] / 2.0, hs = p["s"] / 2.0;
                    return [Poly(P(c - hs, 0), P(c + hs, 0), P(c + hs, h - t), P(w, h - t), P(w, h), P(0, h), P(0, h - t), P(c - hs, h - t))];
                }),

            S("lib.prof.u", "U-profil", C,
                [L("w", "Širina", 100), L("h", "Visina", 80), L("t", "Debljina stijenke", 15, 1)],
                p => [Poly(P(0, 0), P(p["w"], 0), P(p["w"], p["h"]), P(p["w"] - p["t"], p["h"]), P(p["w"] - p["t"], p["t"]), P(p["t"], p["t"]), P(p["t"], p["h"]), P(0, p["h"]))]),

            S("lib.prof.z", "Z-profil", C,
                [L("w", "Širina", 100), L("h", "Visina", 100), L("t", "Debljina", 20, 1)],
                p =>
                {
                    double w = p["w"], h = p["h"], t = p["t"];
                    return [Poly(P(0, 0), P(w * 0.6, 0), P(w * 0.6, h - t), P(w, h - t), P(w, h), P(w * 0.4, h), P(w * 0.4, t), P(0, t))];
                }),

            S("lib.prof.h", "H-profil", C,
                [L("w", "Širina", 100), L("h", "Visina", 100), L("f", "Širina nogu", 25, 1), L("s", "Debljina veze", 20, 1)],
                p =>
                {
                    double w = p["w"], h = p["h"], f = p["f"], lo = (p["h"] - p["s"]) / 2.0, hi = (p["h"] + p["s"]) / 2.0;
                    return [Poly(P(0, 0), P(f, 0), P(f, lo), P(w - f, lo), P(w - f, 0), P(w, 0), P(w, h), P(w - f, h), P(w - f, hi), P(f, hi), P(f, h), P(0, h))];
                }),

            S("lib.prof.i", "I-profil", C,
                [L("w", "Širina pojasa", 100), L("h", "Visina", 120), L("tf", "Debljina pojasa", 18, 1), L("tw", "Debljina rebra", 20, 1)],
                p =>
                {
                    double w = p["w"], h = p["h"], tf = p["tf"], c = p["w"] / 2.0, hw = p["tw"] / 2.0;
                    return [Poly(P(0, 0), P(w, 0), P(w, tf), P(c + hw, tf), P(c + hw, h - tf), P(w, h - tf), P(w, h), P(0, h), P(0, h - tf), P(c - hw, h - tf), P(c - hw, tf), P(0, tf))];
                }),

            S("lib.prof.c", "C-profil s rubovima", C,
                [L("w", "Širina", 80), L("h", "Visina", 120), L("t", "Debljina", 12, 1), L("lip", "Visina ruba", 30, 1)],
                p =>
                {
                    double w = p["w"], h = p["h"], t = p["t"], lip = Math.Min(p["lip"], (h / 2.0) - t);
                    return [Poly(P(0, 0), P(w, 0), P(w, lip), P(w - t, lip), P(w - t, t), P(t, t), P(t, h - t), P(w - t, h - t), P(w - t, h - lip), P(w, h - lip), P(w, h), P(0, h))];
                }),

            S("lib.prof.cross", "Križ (plus)", C,
                [L("w", "Ukupna veličina", 100), L("t", "Debljina kraka", 30, 1)],
                p =>
                {
                    double w = p["w"], t = Math.Min(p["t"], p["w"] - 1.0), a = (w - t) / 2.0;
                    return [Poly(P(a, 0), P(a + t, 0), P(a + t, a), P(w, a), P(w, a + t), P(a + t, a + t), P(a + t, w), P(a, w), P(a, a + t), P(0, a + t), P(0, a), P(a, a))];
                }),

            S("lib.prof.latincross", "Latinski križ", C,
                [L("w", "Raspon krakova", 70), L("h", "Visina", 110), L("t", "Debljina kraka", 22, 1), L("y", "Visina poprečnog kraka", 60, 1)],
                p =>
                {
                    double w = p["w"], h = p["h"], t = p["t"], y = Math.Min(p["y"], h - t - 1.0), c = w / 2.0, hs = t / 2.0;
                    return [Poly(P(c - hs, 0), P(c + hs, 0), P(c + hs, y), P(w, y), P(w, y + t), P(c + hs, y + t), P(c + hs, h), P(c - hs, h), P(c - hs, y + t), P(0, y + t), P(0, y), P(c - hs, y))];
                }),

            S("lib.prof.step", "Stepenica", C,
                [L("w", "Širina", 100), L("h", "Visina", 80), L("sw", "Širina gornjeg dijela", 40, 1), L("sh", "Visina donjeg dijela", 30, 1)],
                p => [Poly(P(0, 0), P(p["w"], 0), P(p["w"], p["sh"]), P(p["sw"], p["sh"]), P(p["sw"], p["h"]), P(0, p["h"]))]),

            S("lib.prof.stairs", "Stepenište (3 stupnja)", C,
                [L("w", "Širina", 90), L("h", "Visina", 90)],
                p =>
                {
                    double w = p["w"], h = p["h"];
                    return [Poly(P(0, 0), P(w, 0), P(w, h / 3.0), P(w * 2.0 / 3.0, h / 3.0), P(w * 2.0 / 3.0, h * 2.0 / 3.0), P(w / 3.0, h * 2.0 / 3.0), P(w / 3.0, h), P(0, h))];
                }),

            S("lib.prof.notch", "Pravokutnik s utorom", C,
                [L("w", "Širina", 100), L("h", "Visina", 60), L("nw", "Širina utora", 30, 1), L("nd", "Dubina utora", 25, 1)],
                p =>
                {
                    double w = p["w"], h = p["h"], c = p["w"] / 2.0, hn = p["nw"] / 2.0, nd = Math.Min(p["nd"], h - 1.0);
                    return [Poly(P(0, 0), P(w, 0), P(w, h), P(c + hn, h), P(c + hn, h - nd), P(c - hn, h - nd), P(c - hn, h), P(0, h))];
                }),

            S("lib.prof.vnotch", "Pravokutnik s V-zarezom", C,
                [L("w", "Širina", 100), L("h", "Visina", 60), L("nw", "Širina zareza", 30, 1), L("nd", "Dubina zareza", 20, 1)],
                p =>
                {
                    double w = p["w"], h = p["h"], c = p["w"] / 2.0, hn = p["nw"] / 2.0, nd = Math.Min(p["nd"], h - 1.0);
                    return [Poly(P(0, 0), P(w, 0), P(w, h), P(c + hn, h), P(c, h - nd), P(c - hn, h), P(0, h))];
                }),

            S("lib.prof.comb", "Češalj", C,
                [L("w", "Širina", 120), L("base", "Visina baze", 20, 1), L("tooth", "Visina zubaca", 35, 1), Ct("n", "Broj zubaca", 4, 2, 30)],
                p =>
                {
                    int n = p.N("n");
                    double w = p["w"], b = p["base"], g = p["tooth"], pitch = w / ((2 * n) - 1);
                    var pts = new List<Point2> { P(0, 0), P(w, 0), P(w, b + g) };
                    for (var i = n - 1; i >= 0; i--)
                    {
                        pts.Add(P(2 * i * pitch, b + g));
                        if (i > 0)
                        {
                            pts.Add(P(2 * i * pitch, b));
                            pts.Add(P(((2 * i) - 1) * pitch, b));
                            pts.Add(P(((2 * i) - 1) * pitch, b + g));
                        }
                    }

                    return [Poly([.. pts])];
                }),

            S("lib.prof.arrow", "Strelica", C,
                [L("len", "Duljina", 120), L("hw", "Širina glave", 60), L("sw", "Širina trupa", 25), L("hl", "Duljina glave", 40)],
                p =>
                {
                    double len = p["len"], hw = p["hw"], sw = Math.Min(p["sw"], p["hw"]), hl = Math.Min(p["hl"], p["len"] - 1.0);
                    double lo = (hw - sw) / 2.0, hi = (hw + sw) / 2.0;
                    return [Poly(P(0, lo), P(len - hl, lo), P(len - hl, 0), P(len, hw / 2.0), P(len - hl, hw), P(len - hl, hi), P(0, hi))];
                }),

            S("lib.prof.doublearrow", "Dvostruka strelica", C,
                [L("len", "Duljina", 140), L("hw", "Širina glave", 60), L("sw", "Širina trupa", 20), L("hl", "Duljina glave", 40)],
                p =>
                {
                    double len = p["len"], hw = p["hw"], sw = Math.Min(p["sw"], p["hw"]), hl = Math.Min(p["hl"], (p["len"] / 2.0) - 1.0);
                    double lo = (hw - sw) / 2.0, hi = (hw + sw) / 2.0;
                    return [Poly(P(hl, 0), P(0, hw / 2.0), P(hl, hw), P(hl, hi), P(len - hl, hi), P(len - hl, hw), P(len, hw / 2.0), P(len - hl, 0), P(len - hl, lo), P(hl, lo))];
                }),

            S("lib.prof.chevron", "Chevron", C,
                [L("w", "Širina", 100), L("h", "Visina", 80), L("t", "Dubina ureza", 30, 1)],
                p =>
                {
                    double w = p["w"], h = p["h"], t = Math.Min(p["t"], p["w"] - 1.0);
                    return [Poly(P(0, 0), P(w - t, 0), P(w, h / 2.0), P(w - t, h), P(0, h), P(t, h / 2.0))];
                }),

            S("lib.prof.homeplate", "Peterokutna strelica", C,
                [L("w", "Širina", 100), L("h", "Visina", 60), L("tip", "Duljina vrha", 30, 1)],
                p =>
                {
                    double w = p["w"], h = p["h"], tip = Math.Min(p["tip"], p["w"] - 1.0);
                    return [Poly(P(0, 0), P(w - tip, 0), P(w, h / 2.0), P(w - tip, h), P(0, h))];
                }),
        };

        return list;
    }
}
