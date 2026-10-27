using System.Globalization;
using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// Gornja traka CAD-a, alati DIST i AREA: čiste funkcije nad modelom. Sve je u JEDINICAMA CRTEŽA (bez pretvorbe, bez skaliranja);
/// zaokružuje se samo pri prikazu (tri decimale, kao E2), izračun radi s punom točnošću. Ne mijenja dokument.
/// </summary>
internal static class CadInquiry
{
    /// <summary>Udaljenost dviju točaka i priraštaji.</summary>
    internal static double Distance(double x1, double y1, double x2, double y2)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    internal static string DistanceText(double x1, double y1, double x2, double y2, string unit)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"DIST: {CadEntityDescription.Num(Distance(x1, y1, x2, y2))} {unit} (ΔX {CadEntityDescription.Num(x2 - x1)}, ΔY {CadEntityDescription.Num(y2 - y1)})");

    /// <summary>
    /// Površina zatvorenog obrisa: kružnica, puna elipsa i zatvorena polilinija s najmanje 3 vrha (uključujući zaobljenja/bulge).
    /// Otvoreni obrisi (dužina, luk, otvorena polilinija) i ostali tipovi nemaju izračun površine → <c>false</c> uz razlog.
    /// Samopresijecanje polilinije se ne provjerava (rezultat je tada neto površina po pravilu nultog smota).
    /// </summary>
    internal static bool TryArea(CadEntity entity, out double area, out string reason)
    {
        ArgumentNullException.ThrowIfNull(entity);
        area = 0;
        reason = string.Empty;
        switch (entity)
        {
            case CadCircle c:
                area = Math.PI * c.Radius * c.Radius;
                return double.IsFinite(area);
            case CadEllipse e when e.IsFull:
                area = Math.PI * e.MajorRadius * e.MinorRadius;
                return double.IsFinite(area);
            case CadEllipse:
                reason = "eliptični luk je otvoren obris";
                return false;
            case CadPolyline p when p.Closed && p.Vertices.Count >= 3:
                area = PolylineArea(p);
                if (double.IsFinite(area))
                {
                    return true;
                }

                reason = "polilinija ima nevaljane vrhove";
                return false;
            case CadPolyline p:
                reason = p.Closed ? "polilinija ima manje od 3 vrha" : "polilinija je otvorena";
                return false;
            case CadLine:
            case CadArc:
                reason = "otvoreni obris nema površinu";
                return false;
            default:
                reason = "tip entiteta nije podržan za površinu";
                return false;
        }
    }

    /// <summary>Shoelace (neto) + segmenti kružnih zaobljenja: pozitivan bulge = luk suprotno od kazaljke, izbočen udesno od smjera.</summary>
    private static double PolylineArea(CadPolyline p)
    {
        var v = p.Vertices;
        var twice = 0.0;
        var segments = 0.0;
        for (var i = 0; i < v.Count; i++)
        {
            var a = v[i];
            var b = v[(i + 1) % v.Count];
            twice += (a.X * b.Y) - (b.X * a.Y);
            if (a.Bulge != 0.0)
            {
                var theta = 4.0 * Math.Atan(a.Bulge);                 // predznačeni središnji kut
                var chord = Distance(a.X, a.Y, b.X, b.Y);
                var half = Math.Abs(theta) / 2.0;
                if (chord > 0.0 && Math.Sin(half) > 0.0)
                {
                    var r = chord / (2.0 * Math.Sin(half));
                    segments += Math.Sign(theta) * 0.5 * r * r * (Math.Abs(theta) - Math.Sin(Math.Abs(theta)));
                }
            }
        }

        // Zaobljenja su relativna prema smjeru obilaska, pa je za CCW i CW obris površina |shoelace + segmenti|.
        return Math.Abs((twice / 2.0) + segments);
    }

    internal static string AreaText(CadEntity entity, string unit)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return TryArea(entity, out var area, out var reason)
            ? string.Create(CultureInfo.InvariantCulture, $"AREA: {CadEntityDescription.Num(area)} {unit}² ({entity.TypeName} #{entity.Id})")
            : string.Create(CultureInfo.InvariantCulture, $"AREA: nije moguće — {reason} ({entity.TypeName} #{entity.Id}).");
    }
}
