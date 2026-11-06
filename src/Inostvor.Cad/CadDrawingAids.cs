namespace Inostvor.Cad;

/// <summary>
/// Matematika pomagala za crtanje: SNAP (rešetka s razmakom po X/Y, rotacijom i baznom točkom) i POLAR (polarni kutovi: prirast i dodatni kutovi,
/// uz opcionalni polarni snap po razmaku). Čiste funkcije bez stanja; stanje i Undo vodi preglednik.
/// </summary>
public static class CadDrawingAids
{
    /// <summary>Najveći dopušteni polarni prirast je 180°, najmanji 0.01° (ispod toga bi kutova bilo više od 36000).</summary>
    public const double MinPolarIncrement = 0.01;

    /// <summary>Najveći broj dodatnih polarnih kutova (kao POLARADDANG u AutoCAD-u: 10).</summary>
    public const int MaxAdditionalAngles = 10;

    /// <summary>Tolerancija polarnog praćenja u stupnjevima: pokazivač unutar nje od polarnog kuta skače na njega.</summary>
    public const double PolarToleranceDegrees = 5;

    /// <summary>Točka na najbližem čvoru snap rešetke (razmak <paramref name="spacingX"/>×<paramref name="spacingY"/>, rotirana za <paramref name="angleDegrees"/> oko <paramref name="baseX"/>,<paramref name="baseY"/>).</summary>
    public static CadPoint SnapToGrid(CadPoint p, double baseX, double baseY, double spacingX, double spacingY, double angleDegrees)
    {
        if (!(spacingX > 0) || !(spacingY > 0) || !double.IsFinite(p.X) || !double.IsFinite(p.Y))
        {
            return p;
        }

        var a = angleDegrees * Math.PI / 180.0;
        var cos = Math.Cos(a);
        var sin = Math.Sin(a);
        var dx = p.X - baseX;
        var dy = p.Y - baseY;
        var u = (dx * cos) + (dy * sin);
        var v = (-dx * sin) + (dy * cos);
        u = Math.Round(u / spacingX, MidpointRounding.AwayFromZero) * spacingX;
        v = Math.Round(v / spacingY, MidpointRounding.AwayFromZero) * spacingY;
        return new CadPoint(baseX + (u * cos) - (v * sin), baseY + (u * sin) + (v * cos));
    }

    /// <summary>Je li prirast ispravan polarni prirast (0.01° do 180°).</summary>
    public static bool IsValidPolarIncrement(double degrees)
        => double.IsFinite(degrees) && degrees >= MinPolarIncrement && degrees <= 180;

    /// <summary>
    /// Polarno ograničenje: ako je smjer od <paramref name="origin"/> do <paramref name="p"/> unutar <see cref="PolarToleranceDegrees"/> nekog
    /// višekratnika <paramref name="incrementDegrees"/> ili dodatnog kuta, točka se projicira na taj kut. Kad je zadan <paramref name="snapDistance"/> (> 0),
    /// udaljenost se zaokružuje na njegov višekratnik (polarni snap). Vraća <c>null</c> kad nema polarnog kuta u toleranciji.
    /// </summary>
    public static CadPoint? ConstrainPolar(
        CadPoint origin, CadPoint p, double incrementDegrees, IReadOnlyList<double> additionalAngles, double snapDistance, out double matchedAngle)
    {
        matchedAngle = double.NaN;
        var dx = p.X - origin.X;
        var dy = p.Y - origin.Y;
        var distance = Math.Sqrt((dx * dx) + (dy * dy));
        if (!(distance > 1e-12) || !double.IsFinite(distance) || !IsValidPolarIncrement(incrementDegrees))
        {
            return null;
        }

        var angle = Math.Atan2(dy, dx) * 180.0 / Math.PI;
        if (angle < 0)
        {
            angle += 360;
        }

        var best = double.PositiveInfinity;
        var bestAngle = double.NaN;

        var nearest = Math.Round(angle / incrementDegrees) * incrementDegrees;
        Consider(nearest);
        foreach (var extra in additionalAngles)
        {
            Consider(extra);
        }

        if (best > PolarToleranceDegrees)
        {
            return null;
        }

        matchedAngle = Normalize(bestAngle);
        var rad = bestAngle * Math.PI / 180.0;
        var along = (dx * Math.Cos(rad)) + (dy * Math.Sin(rad));
        if (snapDistance > 0)
        {
            along = Math.Round(along / snapDistance, MidpointRounding.AwayFromZero) * snapDistance;
        }

        return new CadPoint(origin.X + (along * Math.Cos(rad)), origin.Y + (along * Math.Sin(rad)));

        void Consider(double candidate)
        {
            var diff = Math.Abs(Normalize(angle - candidate + 180) - 180);
            if (diff < best)
            {
                best = diff;
                bestAngle = candidate;
            }
        }
    }

    /// <summary>Kut u [0, 360).</summary>
    public static double Normalize(double degrees)
    {
        var r = degrees % 360.0;
        return r < 0 ? r + 360.0 : r;
    }
}
