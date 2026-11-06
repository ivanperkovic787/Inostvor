using System.Globalization;
using System.Text;
using netDxf;
using netDxf.Entities;
using netDxf.Tables;

namespace Inostvor.Cad.Dxf;

/// <summary>
/// Vector Text u DXF-u: svaka kontura je zatvorena polilinija (točna geometrija za svaki CAD program), a prošireni podaci (XDATA, aplikacija
/// <c>INOSTVOR_VTEXT</c>) nose oznaku skupa (ID, IDX, CNT), a prva kontura i sve parametre iz kojih se tekst ponovno gradi (tekst, font, visina,
/// raspored, okvir). Pri čitanju se potpun skup kontura ponovno sastavlja u JEDAN Vector Text; nepotpun ili neispravan skup ostaje kao obične
/// polilinije uz upozorenje. Tekst na krivulji čija krivulja nije dužina, kružnica, luk ili polilinija ne može se zapisati bez gubitka pa se prijavljuje
/// prije izvoza (<see cref="CanStore"/>).
/// </summary>
internal static class CadVectorTextDxf
{
    internal const string AppName = "INOSTVOR_VTEXT";
    private const int ChunkLength = 200; // grupa 1000 u DXF-u dopušta najviše 255 znakova

    /// <summary>Ponovno sastavljen Vector Text i polilinija koja ga predstavlja (prva kontura).</summary>
    internal sealed record Group(CadVectorTextObject Text, Polyline2D First, IReadOnlyList<Polyline2D> Members);

    /// <summary>Parametri se mogu zapisati bez gubitka (krivulja je nepostojeća ili jednostavnog tipa).</summary>
    internal static bool CanStore(CadVectorTextObject text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.HasStorableCurve;
    }

    // ---- Pisanje ----

    internal static XData Encode(CadVectorTextObject text, string id, int index, int count)
    {
        var records = new List<string> { "ID=" + id, "IDX=" + I(index), "CNT=" + I(count) };
        if (index == 0)
        {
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
            if (s.Curve is not null)
            {
                AddChunked(records, "CV", EncodeCurve(s.Curve));
            }
        }

        var xdata = new XData(new ApplicationRegistry(AppName));
        foreach (var record in records)
        {
            xdata.XDataRecord.Add(new XDataRecord(XDataCode.String, record));
        }

        return xdata;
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
        _ => throw new NotSupportedException("Krivulja Vector Texta nije zapisiva: " + curve.TypeName),
    };

    private static string I(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string D(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string Pt(CadPoint p) => D(p.X) + "," + D(p.Y);

    // ---- Čitanje ----

    /// <summary>
    /// Potpuni skupovi kontura s oznakama Vector Texta kao jedan objekt po skupu. Nepotpuni ili neispravni skupovi se NE sastavljaju (ostaju
    /// obične polilinije), a razlog je u <paramref name="problems"/>.
    /// </summary>
    internal static List<Group> Scan(IEnumerable<Polyline2D> polylines, out List<(IReadOnlyList<Polyline2D> Members, string Reason)> problems)
    {
        ArgumentNullException.ThrowIfNull(polylines);
        problems = [];
        var byId = new Dictionary<string, List<(Polyline2D Poly, int Index, int Count, Dictionary<string, string> Fields)>>(StringComparer.Ordinal);
        foreach (var poly in polylines)
        {
            if (!poly.XData.TryGetValue(AppName, out var xdata))
            {
                continue;
            }

            var fields = ReadFields(xdata);
            if (!fields.TryGetValue("ID", out var id) || !TryInt(fields, "IDX", out var index) || !TryInt(fields, "CNT", out var count) || count <= 0)
            {
                problems.Add(([poly], "oznaka Vector Texta je oštećena"));
                continue;
            }

            if (!byId.TryGetValue(id, out var list))
            {
                byId[id] = list = [];
            }

            list.Add((poly, index, count, fields));
        }

        var groups = new List<Group>();
        foreach (var (id, members) in byId)
        {
            var polys = members.Select(m => m.Poly).ToList();
            var count = members[0].Count;
            var indexes = members.Select(m => m.Index).Order().ToList();
            if (members.Any(m => m.Count != count) || members.Count != count || !indexes.SequenceEqual(Enumerable.Range(0, count)))
            {
                problems.Add((polys, $"Vector Text {id}: nepotpun skup kontura ({members.Count} od {count})"));
                continue;
            }

            if (members.Any(m => !m.Poly.IsClosed))
            {
                problems.Add((polys, $"Vector Text {id}: kontura više nije zatvorena"));
                continue;
            }

            var ordered = members.OrderBy(m => m.Index).ToList();
            var first = ordered[0];
            var spec = ParseSpec(first.Fields, out var origin, out var axisX, out var axisY);
            if (spec is null)
            {
                problems.Add((polys, $"Vector Text {id}: parametri nisu valjani"));
                continue;
            }

            IReadOnlyList<IReadOnlyList<CadPoint>> contours = [.. ordered.Select(m => (IReadOnlyList<CadPoint>)[.. m.Poly.Vertexes.Select(v => new CadPoint(v.Position.X, v.Position.Y))])];
            var layer = first.Poly.Layer?.Name ?? CadDocument.DefaultLayerName;
            groups.Add(new Group(new CadVectorTextObject(0, layer, spec, origin, axisX, axisY, contours), first.Poly, [.. ordered.Select(m => m.Poly)]));
        }

        return groups;
    }

    private static Dictionary<string, string> ReadFields(XData xdata)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var record in xdata.XDataRecord)
        {
            if (record.Value is not string text)
            {
                continue;
            }

            var eq = text.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0)
            {
                continue;
            }

            var key = text[..eq];
            var value = text[(eq + 1)..];
            fields[key] = fields.TryGetValue(key, out var old) ? old + value : value; // dugi zapisi su razbijeni u dijelove istog ključa
        }

        return fields;
    }

    private static CadVectorTextSpec? ParseSpec(Dictionary<string, string> f, out CadPoint origin, out CadPoint axisX, out CadPoint axisY)
    {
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

                default:
                    return null;
            }
        }
        catch (ArgumentException)
        {
            return null; // model odbija neispravnu geometriju
        }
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

    private static bool TryInt(Dictionary<string, string> f, string key, out int value)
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
