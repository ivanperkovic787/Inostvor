using System.Globalization;
using netDxf;
using Shouldly;
using Xunit;

namespace Inostvor.Import.NetDxf.Tests;

/// <summary>
/// E1 / T-E1 (docs/design/E1-ELIPSA-PLAN.md): STVARNA semantika <c>netDxf.Entities.Ellipse.StartAngle/EndAngle</c>,
/// provjerena na samom netDxf objektu prema SIROVIM DXF kodovima 41/42 (parametar elipse), povezano preko handlea.
/// Tvrdnja: netDxf sprema POLARNI kut krajnje točke (stupnjevi, lokalni okvir) θ = atan2(b·sin t, a·cos t),
/// a ne parametar t. Ne ovisi o našoj pretvorbi.
/// </summary>
public sealed class EllipseSemanticsTests
{
    private const double AngleToleranceDeg = 1e-9;

    [Fact]
    public void NetDxf_StartEndAngle_SuPolarniKut_NeParametar()
    {
        var path = TestDataLocator.Get("ByVendor", "sub_93x51.dxf");
        var raw = RawEllipses(path);
        var doc = DxfDocument.Load(path);

        var checkedOffAxis = 0;
        foreach (var e in doc.Entities.Ellipses)
        {
            raw.TryGetValue(e.Handle, out var r).ShouldBeTrue("nema sirove ELLIPSE za handle " + e.Handle);
            var a = Math.Sqrt((r!.MajorX * r.MajorX) + (r.MajorY * r.MajorY));
            var b = a * r.Ratio;

            e.MajorAxis.ShouldBe(2 * a, 1e-9, "MajorAxis je PUNA duljina osi");

            AngleDifference(e.StartAngle, PolarDegrees(r.StartParameter, a, b)).ShouldBeLessThan(AngleToleranceDeg, "StartAngle, handle " + e.Handle);
            AngleDifference(e.EndAngle, PolarDegrees(r.EndParameter, a, b)).ShouldBeLessThan(AngleToleranceDeg, "EndAngle, handle " + e.Handle);

            if (!OnAxis(r.StartParameter) || !OnAxis(r.EndParameter))
            {
                // Izvan osi kut i parametar se razlikuju — netDxf NE sprema parametar.
                AngleDifference(e.StartAngle, ToDegrees(r.StartParameter)).ShouldBeGreaterThan(1.0, "StartAngle ne smije biti parametar, handle " + e.Handle);
                checkedOffAxis++;
            }
        }

        checkedOffAxis.ShouldBe(8, "sub_93x51.dxf ima 8 eliptičnih lukova izvan osi (inventura E1)");
    }

    private static double PolarDegrees(double parameter, double a, double b)
        => ToDegrees(Math.Atan2(b * Math.Sin(parameter), a * Math.Cos(parameter)));

    private static double ToDegrees(double radians) => radians * 180.0 / Math.PI;

    /// <summary>Razlika kutova u stupnjevima, svedena na [0, 180] (360 ≡ 0).</summary>
    private static double AngleDifference(double x, double y)
    {
        var d = Math.Abs(x - y) % 360.0;
        return d > 180.0 ? 360.0 - d : d;
    }

    private static bool OnAxis(double parameter)
    {
        var quarter = parameter / (Math.PI / 2);
        return Math.Abs(quarter - Math.Round(quarter)) < 1e-9;
    }

    private sealed record RawEllipse(double MajorX, double MajorY, double Ratio, double StartParameter, double EndParameter);

    /// <summary>Sirovi DXF: ELLIPSE zapisi po handleu (kod 5) — 11/21 vektor velike osi, 40 omjer, 41/42 parametri.</summary>
    private static Dictionary<string, RawEllipse> RawEllipses(string path)
    {
        var lines = File.ReadAllLines(path).Select(l => l.Trim()).ToArray();
        var result = new Dictionary<string, RawEllipse>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i + 1 < lines.Length; i++)
        {
            if (!string.Equals(lines[i], "0", StringComparison.Ordinal) || !string.Equals(lines[i + 1], "ELLIPSE", StringComparison.Ordinal))
            {
                continue;
            }

            var codes = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var j = i + 2; j + 1 < lines.Length && !string.Equals(lines[j], "0", StringComparison.Ordinal); j += 2)
            {
                codes.TryAdd(lines[j], lines[j + 1]);
            }

            double D(string code, double fallback) => codes.TryGetValue(code, out var v)
                ? double.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture)
                : fallback;

            result[codes["5"]] = new RawEllipse(D("11", 0), D("21", 0), D("40", 1), D("41", 0), D("42", 2 * Math.PI));
        }

        return result;
    }
}
