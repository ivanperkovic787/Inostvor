using System.Globalization;

namespace Inostvor.Cad;

/// <summary>Vrsta zapisa duljina (UNITS: Length Type). Engineering i Architectural pretpostavljaju da je jedinica crteža inč, kao u AutoCAD-u.</summary>
public enum CadLengthFormat
{
    Linear,
    Scientific,
    Engineering,
    Architectural,
    Fractional,
}

/// <summary>Vrsta zapisa kutova (UNITS: Angle Type).</summary>
public enum CadAngleFormat
{
    DecimalDegrees,
    DegreesMinutesSeconds,
    Grads,
    Radians,
    SurveyorsUnits,
}

/// <summary>
/// Postavke prikaza mjera (naredba UNITS): vrsta i točnost duljina i kutova. Utječu samo na ISPIS brojeva (koordinate pokazivača,
/// DIST, AREA, LIST); geometrija crteža i njezina točnost se ne mijenjaju. Točnost duljina: decimale 0–8; za Architectural/Fractional
/// nazivnik 1/2^n (n = 0–8). Točnost kutova: 0–8 decimala (za DMS: 0 = stupnjevi, 1 = minute, 2 = sekunde, 3+ = decimale sekundi).
/// </summary>
public sealed record CadUnitSettings
{
    public const int MaxPrecision = 8;

    public CadLengthFormat LengthFormat { get; init; } = CadLengthFormat.Linear;

    public int LengthPrecision { get; init; } = 3;

    public CadAngleFormat AngleFormat { get; init; } = CadAngleFormat.DecimalDegrees;

    public int AnglePrecision { get; init; } = 2;

    /// <summary>Zadane postavke (decimalno, 3 decimale, kutovi u stupnjevima s 2 decimale).</summary>
    public static CadUnitSettings Default { get; } = new();

    /// <summary>Postavke s točnošću svedenom u dopušteni raspon 0–8.</summary>
    public CadUnitSettings Normalized() => this with
    {
        LengthPrecision = Math.Clamp(LengthPrecision, 0, MaxPrecision),
        AnglePrecision = Math.Clamp(AnglePrecision, 0, MaxPrecision),
    };

    /// <summary>Duljina u zadanoj vrsti i točnosti. Decimalni zapis ne ispisuje nepotrebne nule; negativna nula je 0.</summary>
    public string FormatLength(double value)
    {
        if (!double.IsFinite(value))
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        var p = Math.Clamp(LengthPrecision, 0, MaxPrecision);
        switch (LengthFormat)
        {
            case CadLengthFormat.Scientific:
                return Clean(value.ToString("0." + new string('0', p) + "E+00", CultureInfo.InvariantCulture));
            case CadLengthFormat.Engineering:
                return Engineering(value, p);
            case CadLengthFormat.Architectural:
                return Architectural(value, p, feet: true);
            case CadLengthFormat.Fractional:
                return Architectural(value, p, feet: false);
            default:
                return Clean(value.ToString(p == 0 ? "0" : "0." + new string('#', p), CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Kut (u stupnjevima, kao u modelu crteža) u zadanoj vrsti i točnosti.</summary>
    public string FormatAngle(double degrees)
    {
        if (!double.IsFinite(degrees))
        {
            return degrees.ToString(CultureInfo.InvariantCulture);
        }

        var p = Math.Clamp(AnglePrecision, 0, MaxPrecision);
        var d = ((degrees % 360.0) + 360.0) % 360.0;
        switch (AngleFormat)
        {
            case CadAngleFormat.Grads:
                return Clean((d * 400.0 / 360.0).ToString(Decimals(p), CultureInfo.InvariantCulture)) + "g";
            case CadAngleFormat.Radians:
                return Clean((d * Math.PI / 180.0).ToString(Decimals(p), CultureInfo.InvariantCulture)) + "r";
            case CadAngleFormat.DegreesMinutesSeconds:
                return Dms(d, p);
            case CadAngleFormat.SurveyorsUnits:
                return Surveyor(d, p);
            default:
                return Clean(d.ToString(Decimals(p), CultureInfo.InvariantCulture)) + "°";
        }
    }

    private static string Decimals(int p) => p == 0 ? "0" : "0." + new string('#', p);

    private static string Clean(string s) => s is "-0" ? "0" : s;

    private static string Dms(double degrees, int precision)
    {
        // Sve se računa u najmanjoj prikazanoj jedinici i zaokružuje jednom, pa 59'59.9" ne preko-teče u 60'.
        var secondsDecimals = Math.Max(0, precision - 2);
        var scale = Math.Pow(10, secondsDecimals);
        var totalUnits = precision switch
        {
            0 => Math.Round(degrees, MidpointRounding.AwayFromZero),
            1 => Math.Round(degrees * 60.0, MidpointRounding.AwayFromZero),
            _ => Math.Round(degrees * 3600.0 * scale, MidpointRounding.AwayFromZero),
        };

        if (precision == 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{totalUnits % 360.0:0}°");
        }

        if (precision == 1)
        {
            var minutes = totalUnits % (360.0 * 60.0);
            return string.Create(CultureInfo.InvariantCulture, $"{Math.Floor(minutes / 60.0):0}°{minutes % 60.0:0}'");
        }

        var all = totalUnits % (360.0 * 3600.0 * scale);
        var secondsWhole = all / scale;
        var deg = Math.Floor(secondsWhole / 3600.0);
        var min = Math.Floor((secondsWhole - (deg * 3600.0)) / 60.0);
        var sec = secondsWhole - (deg * 3600.0) - (min * 60.0);
        var secText = sec.ToString(secondsDecimals == 0 ? "0" : "0." + new string('0', secondsDecimals), CultureInfo.InvariantCulture);
        return string.Create(CultureInfo.InvariantCulture, $"{deg:0}°{min:0}'{secText}\"");
    }

    private static string Surveyor(double degrees, int precision)
    {
        // N/S + kut do najbližeg meridijana + E/W; točno 0/90/180/270 su „N", „E", „S", „W".
        var rounded = Math.Round(degrees, 10);
        if (rounded == 0.0 || rounded == 360.0)
        {
            return "E";
        }

        if (rounded == 90.0)
        {
            return "N";
        }

        if (rounded == 180.0)
        {
            return "W";
        }

        if (rounded == 270.0)
        {
            return "S";
        }

        string ns;
        string ew;
        double angle;
        if (degrees < 90.0)
        {
            ns = "N";
            ew = "E";
            angle = 90.0 - degrees;
        }
        else if (degrees < 180.0)
        {
            ns = "N";
            ew = "W";
            angle = degrees - 90.0;
        }
        else if (degrees < 270.0)
        {
            ns = "S";
            ew = "W";
            angle = 270.0 - degrees;
        }
        else
        {
            ns = "S";
            ew = "E";
            angle = degrees - 270.0;
        }

        return ns + Dms(angle, precision) + ew;
    }

    private static string Engineering(double value, int precision)
    {
        var sign = value < 0 ? "-" : string.Empty;
        var abs = Math.Abs(value);
        var feet = Math.Floor(abs / 12.0);
        var inches = abs - (feet * 12.0);
        var text = inches.ToString(Decimals(precision), CultureInfo.InvariantCulture);
        if (text == "12")
        {
            feet += 1;
            text = "0";
        }

        return string.Create(CultureInfo.InvariantCulture, $"{sign}{feet:0}'-{text}\"");
    }

    private static string Architectural(double value, int precision, bool feet)
    {
        var sign = value < 0 ? "-" : string.Empty;
        var abs = Math.Abs(value);
        var denominator = 1 << Math.Clamp(precision, 0, MaxPrecision);

        // Zaokruživanje na najbliži 1/denominator inča; razlomak se skraćuje na najmanji nazivnik.
        var totalParts = (long)Math.Round(abs * denominator, MidpointRounding.AwayFromZero);
        var wholeInches = totalParts / denominator;
        var numerator = (int)(totalParts % denominator);
        var den = denominator;
        while (numerator != 0 && numerator % 2 == 0)
        {
            numerator /= 2;
            den /= 2;
        }

        var ft = feet ? wholeInches / 12 : 0;
        var inchPart = feet ? wholeInches % 12 : wholeInches;
        var fraction = numerator == 0 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $"{numerator}/{den}");
        string inches;
        if (fraction.Length == 0)
        {
            inches = inchPart.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            inches = feet || inchPart > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{inchPart}-{fraction}")
                : fraction;
        }

        return feet
            ? string.Create(CultureInfo.InvariantCulture, $"{sign}{ft}'-{inches}\"")
            : string.Create(CultureInfo.InvariantCulture, $"{sign}{inches}\"");
    }
}
