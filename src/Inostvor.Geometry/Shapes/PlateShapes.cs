using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Kernel.Primitives;
using static Inostvor.Geometry.Shapes.Kit;

namespace Inostvor.Geometry.Shapes;

/// <summary>Okviri, ploče s rupama, prirubnice i podloške.</summary>
internal static class PlateShapes
{
    private const ShapeCategory C = ShapeCategory.Plates;

    public static List<DataShape> All()
    {
        var list = new List<DataShape>();
        AddFrames(list);
        AddPlates(list);
        AddFlanges(list);
        AddOuterWithHole(list);
        return list;
    }

    private static void AddFrames(List<DataShape> list)
    {
        list.Add(S("lib.plate.frame.rect", "Okvir pravokutni", C,
            [L("w", "Širina", 120), L("h", "Visina", 80), L("t", "Debljina okvira", 12, 1)],
            p =>
            {
                double w = p["w"], h = p["h"], t = p["t"];
                return E(Poly(P(0, 0), P(w, 0), P(w, h), P(0, h)), Poly(P(t, t), P(w - t, t), P(w - t, h - t), P(t, h - t)));
            },
            p => (2.0 * p["t"]) < Math.Min(p["w"], p["h"]) ? null : "Okvir je predebeo za ove dimenzije."));

        list.Add(S("lib.plate.frame.square", "Okvir kvadratni", C,
            [L("side", "Stranica", 100), L("t", "Debljina okvira", 12, 1)],
            p =>
            {
                double s = p["side"], t = p["t"];
                return E(Poly(P(0, 0), P(s, 0), P(s, s), P(0, s)), Poly(P(t, t), P(s - t, t), P(s - t, s - t), P(t, s - t)));
            },
            p => (2.0 * p["t"]) < p["side"] ? null : "Okvir je predebeo za ovu stranicu."));

        list.Add(S("lib.plate.frame.round", "Okvir sa zaobljenim kutovima", C,
            [L("w", "Širina", 120), L("h", "Visina", 80), L("t", "Debljina okvira", 12, 1), L("r", "Radijus kuta", 15, 0, 2500)],
            p =>
            {
                double w = p["w"], h = p["h"], t = p["t"], r = p["r"];
                return E(RRect(0, 0, w, h, r), RRect(t, t, w - (2 * t), h - (2 * t), Math.Max(0.0, r - t)));
            },
            p => (2.0 * p["t"]) < Math.Min(p["w"], p["h"]) ? null : "Okvir je predebeo za ove dimenzije."));

        list.Add(S("lib.plate.frame.hex", "Okvir šesterokutni", C,
            [L("af", "Otvor ključa (S)", 100, 4), L("t", "Debljina okvira", 12, 1)],
            p =>
            {
                var ro = p["af"] / Math.Sqrt(3.0);
                var ri = (p["af"] - (2.0 * p["t"])) / Math.Sqrt(3.0);
                return E(Poly(Ngon(6, ro, ro, ro, 0.0)), Poly(Ngon(6, ro, ro, ri, 0.0)));
            },
            p => (2.0 * p["t"]) < p["af"] ? null : "Okvir je predebeo."));

        list.Add(S("lib.plate.frame.oct", "Okvir osmerokutni", C,
            [L("af", "Otvor ključa (S)", 100, 4), L("t", "Debljina okvira", 12, 1)],
            p =>
            {
                var k = 2.0 * Math.Cos(Math.PI / 8.0);
                var ro = p["af"] / k;
                var ri = (p["af"] - (2.0 * p["t"])) / k;
                return E(Poly(Ngon(8, ro, ro, ro, Math.PI / 8.0)), Poly(Ngon(8, ro, ro, ri, Math.PI / 8.0)));
            },
            p => (2.0 * p["t"]) < p["af"] ? null : "Okvir je predebeo."));

        list.Add(S("lib.plate.frame.stadium", "Okvir ovalni (stadion)", C,
            [L("len", "Duljina", 140), L("wid", "Širina", 70), L("t", "Debljina okvira", 10, 1)],
            p =>
            {
                double len = p["len"], wid = p["wid"], t = p["t"];
                return E(Slot(len / 2.0, wid / 2.0, len, wid, 0.0), Slot(len / 2.0, wid / 2.0, len - (2 * t), wid - (2 * t), 0.0));
            },
            p => (2.0 * p["t"]) < p["wid"] && p["len"] > p["wid"] ? null : "Okvir je predebeo ili duljina nije veća od širine."));

        list.Add(S("lib.plate.frame.tri", "Okvir trokutni", C,
            [L("side", "Stranica", 120), L("t", "Debljina okvira", 12, 1)],
            p =>
            {
                double s = p["side"], t = p["t"];
                var h = s * Math.Sqrt(3.0) / 2.0;
                var cx = s / 2.0;
                var cy = s * Math.Sqrt(3.0) / 6.0;
                var inr = s / (2.0 * Math.Sqrt(3.0));
                var k = Math.Max(0.05, (inr - t) / inr);
                Point2 V(double x, double y) => P(cx + (k * (x - cx)), cy + (k * (y - cy)));
                return E(Poly(P(0, 0), P(s, 0), P(cx, h)), Poly(V(0, 0), V(s, 0), V(cx, h)));
            },
            p => p["t"] < (p["side"] / (2.0 * Math.Sqrt(3.0))) ? null : "Okvir je predebeo za ovu stranicu."));
    }

    private static void AddPlates(List<DataShape> list)
    {
        list.Add(S("lib.plate.centerhole", "Ploča s središnjom rupom", C,
            [L("w", "Širina", 120), L("h", "Visina", 80), L("d", "Promjer rupe", 30), L("r", "Radijus kuta", 0, 0, 2500)],
            p => E(RRect(0, 0, p["w"], p["h"], p["r"]), Circ(p["w"] / 2.0, p["h"] / 2.0, p["d"])),
            p => p["d"] < Math.Min(p["w"], p["h"]) ? null : "Rupa mora biti manja od ploče."));

        list.Add(S("lib.plate.squarehole", "Kvadratna ploča s rupom", C,
            [L("side", "Stranica", 100), L("d", "Promjer rupe", 40), L("r", "Radijus kuta", 0, 0, 2500)],
            p => E(RRect(0, 0, p["side"], p["side"], p["r"]), Circ(p["side"] / 2.0, p["side"] / 2.0, p["d"])),
            p => p["d"] < p["side"] ? null : "Rupa mora biti manja od ploče."));

        list.Add(S("lib.plate.2holes", "Ploča s 2 rupe", C,
            [L("w", "Širina", 100), L("h", "Visina", 40), L("d", "Promjer rupe", 10), L("e", "Odmak rupe od kraja", 15), L("r", "Radijus kuta", 5, 0, 2500)],
            p => E(RRect(0, 0, p["w"], p["h"], p["r"]), Circ(p["e"], p["h"] / 2.0, p["d"]), Circ(p["w"] - p["e"], p["h"] / 2.0, p["d"])),
            p => (2.0 * p["e"]) + p["d"] < p["w"] && p["d"] < p["h"] ? null : "Rupe se preklapaju ili su prevelike."));

        list.Add(S("lib.plate.3holes", "Ploča s 3 rupe u nizu", C,
            [L("w", "Širina", 140), L("h", "Visina", 40), L("d", "Promjer rupe", 10), L("e", "Odmak krajnjih rupa", 15), L("r", "Radijus kuta", 5, 0, 2500)],
            p => E(RRect(0, 0, p["w"], p["h"], p["r"]), Circ(p["e"], p["h"] / 2.0, p["d"]), Circ(p["w"] / 2.0, p["h"] / 2.0, p["d"]), Circ(p["w"] - p["e"], p["h"] / 2.0, p["d"])),
            p => (2.0 * p["e"]) + (2.0 * p["d"]) < p["w"] && p["d"] < p["h"] ? null : "Rupe se preklapaju ili su prevelike."));

        list.Add(S("lib.plate.5holes", "Ploča s 5 rupa (kutovi + središte)", C,
            [L("w", "Širina", 120), L("h", "Visina", 120), L("d", "Promjer rupe", 10), L("e", "Odmak od ruba", 15), L("r", "Radijus kuta", 8, 0, 2500)],
            p =>
            {
                double w = p["w"], h = p["h"], e = p["e"], d = p["d"];
                return E(RRect(0, 0, w, h, p["r"]), Circ(e, e, d), Circ(w - e, e, d), Circ(e, h - e, d), Circ(w - e, h - e, d), Circ(w / 2.0, h / 2.0, d));
            },
            p => (2.0 * p["e"]) + p["d"] < Math.Min(p["w"], p["h"]) ? null : "Rupe se preklapaju."));

        list.Add(S("lib.plate.6holes", "Ploča sa 6 rupa (2×3)", C,
            [L("w", "Širina", 140), L("h", "Visina", 80), L("d", "Promjer rupe", 10), L("e", "Odmak od ruba", 15), L("r", "Radijus kuta", 8, 0, 2500)],
            p =>
            {
                double w = p["w"], h = p["h"], e = p["e"], d = p["d"];
                var l = new List<ImportedEntity> { RRect(0, 0, w, h, p["r"]) };
                foreach (var x in new[] { e, w / 2.0, w - e })
                {
                    l.Add(Circ(x, e, d));
                    l.Add(Circ(x, h - e, d));
                }

                return l;
            },
            p => (2.0 * p["e"]) + p["d"] < Math.Min(p["w"], p["h"]) ? null : "Rupe se preklapaju."));

        list.Add(S("lib.plate.9holes", "Ploča s 9 rupa (3×3)", C,
            [L("w", "Širina", 120), L("h", "Visina", 120), L("d", "Promjer rupe", 10), L("e", "Odmak od ruba", 15), L("r", "Radijus kuta", 8, 0, 2500)],
            p =>
            {
                double w = p["w"], h = p["h"], e = p["e"], d = p["d"];
                var l = new List<ImportedEntity> { RRect(0, 0, w, h, p["r"]) };
                foreach (var x in new[] { e, w / 2.0, w - e })
                {
                    foreach (var y in new[] { e, h / 2.0, h - e })
                    {
                        l.Add(Circ(x, y, d));
                    }
                }

                return l;
            },
            p => (2.0 * p["e"]) + p["d"] < Math.Min(p["w"], p["h"]) ? null : "Rupe se preklapaju."));

        list.Add(S("lib.plate.grid", "Ploča s mrežom rupa", C,
            [Ct("cols", "Stupaca", 4, 1, 40), Ct("rows", "Redova", 3, 1, 40), L("px", "Razmak X", 30), L("py", "Razmak Y", 30), L("d", "Promjer rupe", 8), L("m", "Rub", 15), L("r", "Radijus kuta", 5, 0, 2500)],
            p =>
            {
                int cols = p.N("cols"), rows = p.N("rows");
                double px = p["px"], py = p["py"], m = p["m"], d = p["d"];
                var w = ((cols - 1) * px) + (2.0 * m);
                var h = ((rows - 1) * py) + (2.0 * m);
                var l = new List<ImportedEntity> { RRect(0, 0, w, h, p["r"]) };
                for (var i = 0; i < cols; i++)
                {
                    for (var j = 0; j < rows; j++)
                    {
                        l.Add(Circ(m + (i * px), m + (j * py), d));
                    }
                }

                return l;
            },
            p => (p["px"] > p["d"] && p["py"] > p["d"] && p["m"] > p["d"] / 2.0) ? null : "Razmak ili rub premali za promjer rupe."));

        list.Add(S("lib.plate.2slots", "Ploča s 2 proreza", C,
            [L("w", "Širina", 120), L("h", "Visina", 80), L("slen", "Duljina proreza", 70), L("swid", "Širina proreza", 12), L("r", "Radijus kuta", 6, 0, 2500)],
            p =>
            {
                double w = p["w"], h = p["h"];
                return E(RRect(0, 0, w, h, p["r"]), Slot(w / 2.0, h / 3.0, p["slen"], p["swid"], 0.0), Slot(w / 2.0, 2.0 * h / 3.0, p["slen"], p["swid"], 0.0));
            },
            p => p["slen"] + 10.0 < p["w"] && (2.0 * p["swid"]) < p["h"] / 2.0 ? null : "Prorezi ne stanu na ploču."));

        list.Add(S("lib.plate.chamfer4", "Ploča sa skošenim kutovima i 4 rupe", C,
            [L("w", "Širina", 120), L("h", "Visina", 80), L("c", "Skošenje", 15, 1), L("d", "Promjer rupe", 8), L("e", "Odmak rupe", 20)],
            p =>
            {
                double w = p["w"], h = p["h"], c = Math.Min(p["c"], Math.Min(w, h) / 2.0), e = p["e"], d = p["d"];
                return E(
                    Poly(P(c, 0), P(w - c, 0), P(w, c), P(w, h - c), P(w - c, h), P(c, h), P(0, h - c), P(0, c)),
                    Circ(e, e, d),
                    Circ(w - e, e, d),
                    Circ(e, h - e, d),
                    Circ(w - e, h - e, d));
            },
            p => (2.0 * p["e"]) + p["d"] < Math.Min(p["w"], p["h"]) ? null : "Rupe se preklapaju."));
    }

    private static void AddFlanges(List<DataShape> list)
    {
        foreach (var n in new[] { 3, 4, 5, 6, 8, 10, 12 })
        {
            var holes = n;
            list.Add(S(Id("plate", "flange", n), "Prirubnica s " + N(n) + " rupa", C,
                [L("D", "Vanjski promjer", 120, 10), L("pcd", "Promjer kružnice rupa", 90, 4), L("d", "Promjer rupe", 10, 1)],
                p =>
                {
                    var r = p["D"] / 2.0;
                    var l = new List<ImportedEntity> { Circ(r, r, p["D"]) };
                    BoltHoles(l, holes, r, r, p["pcd"], p["d"], Math.PI / 2.0);
                    return l;
                },
                p => p["pcd"] + p["d"] < p["D"] ? null : "Rupe izlaze izvan prirubnice."));
        }

        foreach (var n in new[] { 3, 4, 5, 6, 8, 10, 12 })
        {
            var holes = n;
            list.Add(S(Id("plate", "flangebore", n), "Prirubnica s otvorom i " + N(n) + " rupa", C,
                [L("D", "Vanjski promjer", 140, 10), L("bore", "Središnji otvor", 40, 1), L("pcd", "Promjer kružnice rupa", 105, 4), L("d", "Promjer rupe", 12, 1)],
                p =>
                {
                    var r = p["D"] / 2.0;
                    var l = new List<ImportedEntity> { Circ(r, r, p["D"]), Circ(r, r, p["bore"]) };
                    BoltHoles(l, holes, r, r, p["pcd"], p["d"], Math.PI / 2.0);
                    return l;
                },
                p => p["pcd"] + p["d"] < p["D"] && p["bore"] + p["d"] < p["pcd"] ? null : "Rupe se preklapaju s otvorom ili izlaze van."));
        }

        list.Add(S("lib.plate.flange.square", "Kvadratna prirubnica s 4 rupe i otvorom", C,
            [L("side", "Stranica", 120), L("bore", "Središnji otvor", 40), L("d", "Promjer rupe", 10), L("e", "Odmak rupe od ruba", 15), L("r", "Radijus kuta", 8, 0, 2500)],
            p =>
            {
                double s = p["side"], e = p["e"], d = p["d"];
                return E(RRect(0, 0, s, s, p["r"]), Circ(s / 2.0, s / 2.0, p["bore"]), Circ(e, e, d), Circ(s - e, e, d), Circ(e, s - e, d), Circ(s - e, s - e, d));
            },
            p => p["bore"] < p["side"] - (2.0 * p["e"]) - p["d"] ? null : "Otvor se preklapa s rupama."));

        list.Add(S("lib.plate.flange.hex", "Šesterokutna prirubnica s 3 rupe", C,
            [L("af", "Otvor ključa (S)", 120, 4), L("bore", "Središnji otvor", 36), L("pcd", "Promjer kružnice rupa", 80), L("d", "Promjer rupe", 10)],
            p =>
            {
                var ro = p["af"] / Math.Sqrt(3.0);
                var l = new List<ImportedEntity> { Poly(Ngon(6, ro, ro, ro, 0.0)), Circ(ro, ro, p["bore"]) };
                BoltHoles(l, 3, ro, ro, p["pcd"], p["d"], Math.PI / 2.0);
                return l;
            },
            p => p["pcd"] + p["d"] < p["af"] && p["bore"] + p["d"] < p["pcd"] ? null : "Rupe izlaze van ili se preklapaju s otvorom."));

        list.Add(S("lib.plate.flange.tri", "Trokutna prirubnica s 3 rupe", C,
            [L("side", "Stranica", 120), L("d", "Promjer rupe", 10), L("inset", "Odmak rupe od vrha", 20)],
            p =>
            {
                double s = p["side"], d = p["d"], inset = p["inset"];
                var h = s * Math.Sqrt(3.0) / 2.0;
                var cx = s / 2.0;
                var cy = s * Math.Sqrt(3.0) / 6.0;
                var l = new List<ImportedEntity> { Poly(P(0, 0), P(s, 0), P(cx, h)) };
                foreach (var (vx, vy) in new[] { (0.0, 0.0), (s, 0.0), (cx, h) })
                {
                    var dist = Math.Sqrt(((cx - vx) * (cx - vx)) + ((cy - vy) * (cy - vy)));
                    var f = inset / dist;
                    l.Add(Circ(vx + ((cx - vx) * f), vy + ((cy - vy) * f), d));
                }

                return l;
            },
            p => p["inset"] > p["d"] ? null : "Odmak mora biti veći od promjera rupe."));

        list.Add(S("lib.plate.flange.oval", "Ovalna prirubnica s 2 rupe", C,
            [L("len", "Duljina", 120), L("wid", "Širina", 50), L("d", "Promjer rupe", 12), L("bore", "Središnji otvor (0 = bez)", 0, 0)],
            p =>
            {
                double len = p["len"], wid = p["wid"];
                var l = new List<ImportedEntity>
                {
                    Slot(len / 2.0, wid / 2.0, len, wid, 0.0),
                    Circ(wid / 2.0, wid / 2.0, p["d"]),
                    Circ(len - (wid / 2.0), wid / 2.0, p["d"]),
                };
                if (p["bore"] > 0.5)
                {
                    l.Add(Circ(len / 2.0, wid / 2.0, p["bore"]));
                }

                return l;
            },
            p => p["len"] > p["wid"] && p["d"] < p["wid"] ? null : "Duljina mora biti veća od širine, a rupa manja od širine."));

        list.Add(S("lib.plate.flange.diamond", "Rombasta prirubnica s 4 rupe", C,
            [L("d1", "Dijagonala 1", 140), L("d2", "Dijagonala 2", 100), L("d", "Promjer rupe", 10), L("e", "Odmak rupe od vrha", 22)],
            p =>
            {
                double a = p["d1"], b = p["d2"], e = p["e"], d = p["d"];
                return E(
                    Poly(P(a / 2.0, 0), P(a, b / 2.0), P(a / 2.0, b), P(0, b / 2.0)),
                    Circ(a / 2.0, e, d),
                    Circ(a - e, b / 2.0, d),
                    Circ(a / 2.0, b - e, d),
                    Circ(e, b / 2.0, d));
            },
            p => p["e"] > p["d"] ? null : "Odmak mora biti veći od promjera rupe."));
    }

    private static void AddOuterWithHole(List<DataShape> list)
    {
        list.Add(S("lib.plate.hexhole", "Šesterokut s rupom", C,
            [L("af", "Otvor ključa (S)", 60, 4), L("d", "Promjer rupe", 25)],
            p =>
            {
                var ro = p["af"] / Math.Sqrt(3.0);
                return E(Poly(Ngon(6, ro, ro, ro, 0.0)), Circ(ro, ro, p["d"]));
            },
            p => p["d"] < p["af"] ? null : "Rupa mora biti manja od oblika."));

        list.Add(S("lib.plate.octhole", "Osmerokut s rupom", C,
            [L("af", "Otvor ključa (S)", 60, 4), L("d", "Promjer rupe", 25)],
            p =>
            {
                var ro = p["af"] / (2.0 * Math.Cos(Math.PI / 8.0));
                return E(Poly(Ngon(8, ro, ro, ro, Math.PI / 8.0)), Circ(ro, ro, p["d"]));
            },
            p => p["d"] < p["af"] ? null : "Rupa mora biti manja od oblika."));

        list.Add(S("lib.plate.penthole", "Peterokut s rupom", C,
            [L("diameter", "Opisana kružnica (promjer)", 80, 4), L("d", "Promjer rupe", 25)],
            p =>
            {
                var r = p["diameter"] / 2.0;
                return E(Poly(Ngon(5, r, r, r, (-Math.PI / 2.0) + (Math.PI / 5.0))), Circ(r, r, p["d"]));
            },
            p => p["d"] < p["diameter"] * 0.6 ? null : "Rupa je prevelika za peterokut."));

        list.Add(S("lib.plate.trihole", "Trokut s rupom", C,
            [L("side", "Stranica", 100), L("d", "Promjer rupe", 25)],
            p =>
            {
                double s = p["side"];
                return E(Poly(P(0, 0), P(s, 0), P(s / 2.0, s * Math.Sqrt(3.0) / 2.0)), Circ(s / 2.0, s * Math.Sqrt(3.0) / 6.0, p["d"]));
            },
            p => p["d"] < p["side"] / Math.Sqrt(3.0) ? null : "Rupa je prevelika za trokut."));

        list.Add(S("lib.plate.starhole", "Zvijezda s rupom", C,
            [L("outer", "Vanjski promjer", 100, 4), L("d", "Promjer rupe", 20)],
            p =>
            {
                var ro = p["outer"] / 2.0;
                return E(Poly(StarPts(5, ro, ro, ro, ro * 0.4, Math.PI / 2.0)), Circ(ro, ro, p["d"]));
            },
            p => p["d"] < p["outer"] * 0.3 ? null : "Rupa je prevelika za zvijezdu."));

        list.Add(S("lib.plate.ellipsehole", "Elipsa s rupom", C,
            [L("w", "Širina", 120), L("h", "Visina", 70), L("d", "Promjer rupe", 25)],
            p => E(Ellipse(p["w"] / 2.0, p["h"] / 2.0, p["w"] / 2.0, p["h"] / 2.0), Circ(p["w"] / 2.0, p["h"] / 2.0, p["d"])),
            p => p["d"] < Math.Min(p["w"], p["h"]) ? null : "Rupa mora biti manja od oblika."));

        list.Add(S("lib.plate.stadiumhole", "Stadion s rupom", C,
            [L("len", "Duljina", 100), L("wid", "Širina", 50), L("d", "Promjer rupe", 20)],
            p => E(Slot(p["len"] / 2.0, p["wid"] / 2.0, p["len"], p["wid"], 0.0), Circ(p["len"] / 2.0, p["wid"] / 2.0, p["d"])),
            p => p["len"] > p["wid"] && p["d"] < p["wid"] ? null : "Duljina mora biti veća od širine, a rupa manja od širine."));

        list.Add(S("lib.plate.dwasher", "Podloška D (s jednom ravninom)", C,
            [L("d", "Vanjski promjer", 40, 4), L("hole", "Promjer rupe", 16), Ct("cutPct", "Udaljenost ravnine od središta (% polumjera)", 80, 10, 95)],
            p =>
            {
                var r = p["d"] / 2.0;
                var k = r * p["cutPct"] / 100.0;
                var hy = Math.Sqrt((r * r) - (k * k));
                var outer = new PathB(r + k, r + hy).Arc(r, r, r + k, r - hy).Close("SHAPE/DWASHER");
                return E(outer, Circ(r, r, p["hole"]));
            },
            p => p["hole"] < p["d"] * 0.6 ? null : "Rupa je prevelika za podlošku."));

        list.Add(S("lib.plate.doubledwasher", "Podloška s dvije ravnine", C,
            [L("d", "Vanjski promjer", 40, 4), L("hole", "Promjer rupe", 16), L("across", "Razmak ravnina", 32)],
            p =>
            {
                var r = p["d"] / 2.0;
                var f = p["across"] / 2.0;
                var hx = Math.Sqrt(Math.Max(0.0, (r * r) - (f * f)));
                var outer = new PathB(r + f, r + hx).Arc(r, r, r - f, r + hx).Line(r - f, r - hx).Arc(r, r, r + f, r - hx).Close("SHAPE/DOUBLED");
                return E(outer, Circ(r, r, p["hole"]));
            },
            p => p["across"] < p["d"] && p["hole"] < p["across"] ? null : "Razmak ravnina mora biti manji od promjera, a rupa manja od razmaka."));
    }
}
