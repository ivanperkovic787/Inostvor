using System.Globalization;
using System.Text;

namespace Inostvor.Cad;

/// <summary>
/// Zapis Vector Texta kao popis tekstualnih zapisa "KLJUC=vrijednost" (neovisno o formatu datoteke; koriste ga DXF i DWG). Svaka kontura nosi
/// oznaku skupa (ID, IDX, CNT), a prva i sve parametre iz kojih se tekst ponovno gradi. Dugi zapisi su razbijeni u dijelove do 200 znakova.
/// </summary>
internal static class CadVectorTextCodec
{
    private const int ChunkLength = 200;

    internal static List<string> Records(CadVectorTextObject text, string id, int index, int count)
    {
        ArgumentNullException.ThrowIfNull(text);
        var records = new List<string> { "ID=" + id, "IDX=" + I(index), "CNT=" + I(count) };
        if (index != 0)
        {
            return records;
        }

        var s = text.Spec;
        AddChunked(records, "T", Convert.ToBase64String(Encoding.UTF8.GetBytes(s.Text)));
        AddChunked(records, "F", Convert.ToBase64String(Encoding.UTF8.GetBytes(s.Family)));
        records.Add("H=" + D(s.Height));
        records.Add("SP=" + D(s.SpacingFactor));
        records.Add("MD=" + I((int)s.Mode));
        records.Add("AL=" + I((int)s.Alignment));
        records.Add("BW=" + D(s.BoxWidth));
        records.Add("BH=" + D(s.BoxHeight));
        records.Add("ST=" + (s.Stretch ? "1" : "0"));
        records.Add("PL=" + I((int)s.Placement));
        records.Add("OFF=" + D(s.Offset));
        records.Add("OS=" + (s.OtherSide ? "1" : "0"));
        records.Add("AC=" + (s.AlignToCurve ? "1" : "0"));
        records.Add("MG=" + I((int)s.Margin));
        records.Add("VS=" + I((int)s.VerticalStretch));
        records.Add("HS=" + I((int)s.HorizontalStretch));
        records.Add("O=" + Pt(text.Origin));
        records.Add("AX=" + Pt(text.AxisX));
        records.Add("AY=" + Pt(text.AxisY));
        if (text.OpenStrokes)
        {
            records.Add("OP=1"); // jednolinijski font: konture su otvoreni potezi
        }

        if (s.Curve is not null)
        {
            AddChunked(records, "CV", EncodeCurve(s.Curve));
        }

        return records;
    }

    private static void AddChunked(List<string> records, string key, string value)
    {
        for (var i = 0; i < value.Length; i += ChunkLength)
        {
            records.Add(string.Concat(key, "=", value.AsSpan(i, Math.Min(ChunkLength, value.Length - i))));
        }
    }

    private static string EncodeCurve(CadEntity curve) => curve switch
    {
        CadLine l => "L;" + Pt(l.Start) + ";" + Pt(l.End),
        CadCircle c => "C;" + Pt(c.Center) + ";" + D(c.Radius),
        CadArc a => "A;" + Pt(a.Center) + ";" + D(a.Radius) + ";" + D(a.StartAngle) + ";" + D(a.EndAngle),
        CadPolyline p => "P;" + (p.Closed ? "1" : "0") + string.Concat(p.Vertices.Select(v => ";" + D(v.X) + "," + D(v.Y) + "," + D(v.Bulge))),
        CadSpline s => "S;" + I(s.Degree) + ";" + (s.Closed ? "1" : "0") + ";" + (s.Periodic ? "1" : "0")
            + ";" + string.Join(',', s.Knots.Select(D))
            + ";" + string.Join(',', s.ControlPoints.Select(p => D(p.X) + "," + D(p.Y)))
            + ";" + (s.Weights is null ? string.Empty : string.Join(',', s.Weights.Select(D))),
        _ => throw new NotSupportedException("Krivulja Vector Texta nije zapisiva: " + curve.TypeName),
    };

    private static string I(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string D(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string Pt(CadPoint p) => D(p.X) + "," + D(p.Y);

    // ---- Čitanje ----

    internal static Dictionary<string, string> ReadFields(IEnumerable<string> records)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var text in records)
        {
            var eq = text.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0)
            {
                continue;
            }

            var key = text[..eq];
            var value = text[(eq + 1)..];
            fields[key] = fields.TryGetValue(key, out var old) ? old + value : value;
        }

        return fields;
    }

    internal static CadVectorTextSpec? ParseSpec(Dictionary<string, string> f, out CadPoint origin, out CadPoint axisX, out CadPoint axisY)
    {
        ArgumentNullException.ThrowIfNull(f);
        origin = axisX = axisY = default;
        if (!TryText(f, "T", out var text) || !TryText(f, "F", out var family)
            || !TryDouble(f, "H", out var height) || !TryDouble(f, "SP", out var spacing)
            || !TryInt(f, "MD", out var mode) || !TryInt(f, "AL", out var alignment)
            || !TryDouble(f, "BW", out var boxWidth) || !TryDouble(f, "BH", out var boxHeight)
            || !TryInt(f, "PL", out var placement) || !TryDouble(f, "OFF", out var offset)
            || !TryInt(f, "MG", out var margin) || !TryInt(f, "VS", out var vertical) || !TryInt(f, "HS", out var horizontal)
            || !TryPoint(f, "O", out origin) || !TryPoint(f, "AX", out axisX) || !TryPoint(f, "AY", out axisY))
        {
            return null;
        }

        if (!(height > 0) || !(spacing > 0) || text.Length == 0
            || !Enum.IsDefined((CadVectorTextMode)mode) || !Enum.IsDefined((CadTextAlignment)alignment) || !Enum.IsDefined((CadTextPlacement)placement)
            || !Enum.IsDefined((CadBoxMargin)margin) || !Enum.IsDefined((CadBoxVerticalStretch)vertical) || !Enum.IsDefined((CadBoxHorizontalStretch)horizontal))
        {
            return null;
        }

        CadEntity? curve = null;
        if (f.TryGetValue("CV", out var encoded))
        {
            curve = DecodeCurve(encoded);
            if (curve is null)
            {
                return null;
            }
        }

        if ((CadVectorTextMode)mode == CadVectorTextMode.Curve && curve is null)
        {
            return null;
        }

        return new CadVectorTextSpec(
            text,
            family,
            height,
            spacing,
            (CadVectorTextMode)mode,
            (CadTextAlignment)alignment,
            boxWidth,
            boxHeight,
            Flag(f, "ST"),
            curve,
            (CadTextPlacement)placement,
            offset,
            Flag(f, "OS"),
            !f.TryGetValue("AC", out var ac) || ac != "0",
            (CadBoxMargin)margin,
            (CadBoxVerticalStretch)vertical,
            (CadBoxHorizontalStretch)horizontal);
    }

    private static CadEntity? DecodeCurve(string encoded)
    {
        var parts = encoded.Split(';');
        try
        {
            switch (parts[0])
            {
                case "L" when parts.Length == 3 && TryPointText(parts[1], out var a) && TryPointText(parts[2], out var b):
                    return new CadLine(0, CadDocument.DefaultLayerName, a, b);
                case "C" when parts.Length == 3 && TryPointText(parts[1], out var c) && TryDoubleText(parts[2], out var radius):
                    return new CadCircle(0, CadDocument.DefaultLayerName, c, radius);
                case "A" when parts.Length == 5 && TryPointText(parts[1], out var center) && TryDoubleText(parts[2], out var r)
                    && TryDoubleText(parts[3], out var start) && TryDoubleText(parts[4], out var end):
                    return new CadArc(0, CadDocument.DefaultLayerName, center, r, start, end);
                case "P" when parts.Length >= 4:
                {
                    var vertices = new List<CadVertex>();
                    foreach (var part in parts.Skip(2))
                    {
                        var v = part.Split(',');
                        if (v.Length != 3 || !TryDoubleText(v[0], out var x) || !TryDoubleText(v[1], out var y) || !TryDoubleText(v[2], out var bulge))
                        {
                            return null;
                        }

                        vertices.Add(new CadVertex(x, y, bulge));
                    }

                    return new CadPolyline(0, CadDocument.DefaultLayerName, vertices, parts[1] == "1");
                }

                case "S" when parts.Length == 7:
                    return DecodeSpline(parts);
                default:
                    return null;
            }
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Spline iz zapisa: stupanj, zatvorenost, periodičnost, čvorovi, kontrolne točke i težine; aproksimacija se računa iznova.</summary>
    private static CadSpline? DecodeSpline(string[] parts)
    {
        if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var degree) || degree < 1)
        {
            return null;
        }

        var knots = new List<double>();
        foreach (var k in parts[4].Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!TryDoubleText(k, out var kv))
            {
                return null;
            }

            knots.Add(kv);
        }

        var numbers = new List<double>();
        foreach (var n in parts[5].Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!TryDoubleText(n, out var nv))
            {
                return null;
            }

            numbers.Add(nv);
        }

        if (numbers.Count < 4 || numbers.Count % 2 != 0)
        {
            return null;
        }

        var control = new List<CadPoint>();
        for (var i = 0; i < numbers.Count; i += 2)
        {
            control.Add(new CadPoint(numbers[i], numbers[i + 1]));
        }

        List<double>? weights = null;
        if (parts[6].Length > 0)
        {
            weights = [];
            foreach (var w in parts[6].Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!TryDoubleText(w, out var wv))
                {
                    return null;
                }

                weights.Add(wv);
            }

            if (weights.Count != control.Count)
            {
                return null;
            }
        }

        if (knots.Count != control.Count + degree + 1)
        {
            return null;
        }

        var probe = new CadSpline(0, CadDocument.DefaultLayerName, degree, knots, control, weights, parts[2] == "1", [], 1e-6, parts[3] == "1");
        return CadNurbs.WithControl(probe, control);
    }

    private static bool Flag(Dictionary<string, string> f, string key) => f.TryGetValue(key, out var v) && v == "1";

    private static bool TryText(Dictionary<string, string> f, string key, out string value)
    {
        value = string.Empty;
        if (!f.TryGetValue(key, out var raw))
        {
            return false;
        }

        try
        {
            value = Encoding.UTF8.GetString(Convert.FromBase64String(raw));
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    internal static bool TryInt(Dictionary<string, string> f, string key, out int value)
    {
        value = 0;
        return f.TryGetValue(key, out var raw) && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryDouble(Dictionary<string, string> f, string key, out double value)
    {
        value = 0;
        return f.TryGetValue(key, out var raw) && TryDoubleText(raw, out value);
    }

    private static bool TryDoubleText(string raw, out double value)
        => double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    private static bool TryPoint(Dictionary<string, string> f, string key, out CadPoint value)
    {
        value = default;
        return f.TryGetValue(key, out var raw) && TryPointText(raw, out value);
    }

    private static bool TryPointText(string raw, out CadPoint value)
    {
        value = default;
        var parts = raw.Split(',');
        if (parts.Length != 2 || !TryDoubleText(parts[0], out var x) || !TryDoubleText(parts[1], out var y))
        {
            return false;
        }

        value = new CadPoint(x, y);
        return true;
    }
}
