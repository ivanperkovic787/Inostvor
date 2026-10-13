using System.Globalization;
using Inostvor.Kernel;

namespace Inostvor.Import.Common.Acis;

/// <summary>
/// RG korak B (docs/design/RG-REGION-PLAN.md §2, §3, §5): čitač ACIS teksta (SAT 400) jednog REGION-a.
/// <list type="bullet">
/// <item>Ulaz: retci kakve adapter preda — DXF caret-escape JE već uklonjen, AutoCAD zamjena znakova (159 − c) NIJE.</item>
/// <item>Podskup (dokazan na LUBANJA_sub): 1 body / lump / shell / face / loop, <c>plane-surface</c> ±Z u z = 0,
/// <c>straight-curve</c>, <c>ellipse-curve</c> s omjerom 1, <c>intcurve-curve exactcur nubs open</c>, rubovi <c>forward</c>.</item>
/// <item>Sve ili ništa (RG-D2): bilo koje odstupanje → <see cref="AcisRegionResult.Rejected"/> s razlogom iz
/// <see cref="AcisRejectReason"/>; prihvaćeni rezultat sadrži samo zatvorene, ulančane petlje.</item>
/// <item>Nikad ne baca zbog sadržaja ulaza — jedan neispravan REGION ne smije zaustaviti obradu ostalih.</item>
/// </list>
/// </summary>
internal static class AcisRegionReader
{
    public const string SupportedVersion = "400";

    /// <summary>Vrh na krivulji, z = 0, zatvaranje petlje (izmjerena odstupanja na uzorku su reda 5e-11).</summary>
    public const double PointTolerance = Tolerance.Geometric;

    /// <summary>Normala ±Z i omjer elipse 1.</summary>
    public const double DirectionTolerance = 1e-9;

    private const string ReasonKey = "AcisRejectReason";
    private const int HeaderLines = 3;

    /// <summary>Gornja granica stupnja (zaštita od patoloških podataka; uzorak ima stupanj 3).</summary>
    private const int MaxSplineDegree = 9;

    private static readonly char[] Separators = [' ', '\t', '\r', '\n'];

    /// <summary>AutoCAD zamjena znakova ACIS teksta: svaki znak osim razmaka c → 159 − c (involucija).</summary>
    public static string Decrypt(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var chars = new char[value.Length];
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c == ' ')
            {
                chars[i] = ' ';
                continue;
            }

            if (c >= 159)
            {
                throw Reject(AcisRejectReason.SatInvalid, "znak izvan raspona ACIS zamjene (kod " + ((int)c).ToString(CultureInfo.InvariantCulture) + ")");
            }

            chars[i] = (char)(159 - c);
        }

        return new string(chars);
    }

    public static AcisRegionResult Read(IReadOnlyList<string> encodedLines)
    {
        ArgumentNullException.ThrowIfNull(encodedLines);
        try
        {
            return AcisRegionResult.Accepted([ReadLoop(Parse(encodedLines))]);
        }
        catch (InvalidDataException ex) when (ex.Data[ReasonKey] is string reason)
        {
            return AcisRegionResult.Rejected(reason, ex.Message);
        }
    }

    // ---- zaglavlje i zapisi ----

    private static List<string[]> Parse(IReadOnlyList<string> encodedLines)
    {
        if (encodedLines.Count > 0 && encodedLines[0].Contains("BinaryFile", StringComparison.Ordinal))
        {
            throw Reject(AcisRejectReason.SabBinary, "binarni ACIS (SAB)");
        }

        if (encodedLines.Count <= HeaderLines)
        {
            throw Reject(AcisRejectReason.SatInvalid, "SAT ima premalo redaka");
        }

        var lines = encodedLines.Select(Decrypt).ToList();
        if (lines[0].Contains("BinaryFile", StringComparison.Ordinal))
        {
            throw Reject(AcisRejectReason.SabBinary, "binarni ACIS (SAB)");
        }

        var header = Tokens(lines[0]);
        if (header.Length < 3)
        {
            throw Reject(AcisRejectReason.SatInvalid, "neispravno zaglavlje SAT-a");
        }

        if (!string.Equals(header[0], SupportedVersion, StringComparison.Ordinal))
        {
            throw Reject(AcisRejectReason.SatVersion, "SAT verzija " + header[0] + ", podržana je samo " + SupportedVersion);
        }

        var pieces = string.Join('\n', lines.Skip(HeaderLines)).Split('#');
        if (Tokens(pieces[^1]).Length != 0)
        {
            throw Reject(AcisRejectReason.SatInvalid, "zadnji zapis nije zaključen znakom #");
        }

        var records = pieces.Select(Tokens).Where(t => t.Length > 0).ToList();
        if (records.Count == 0)
        {
            throw Reject(AcisRejectReason.SatInvalid, "SAT bez zapisa");
        }

        if (Int(header[1]) != records.Count)
        {
            throw Reject(AcisRejectReason.SatInvalid, "zaglavlje najavljuje " + header[1] + " zapisa, nađeno " + records.Count.ToString(CultureInfo.InvariantCulture));
        }

        if (Int(header[2]) != 1)
        {
            throw Reject(AcisRejectReason.MultipleFaces, "više tijela u SAT-u (" + header[2] + ")");
        }

        return records;
    }

    // ---- topologija ----

    private static AcisLoop ReadLoop(List<string[]> records)
    {
        var body = Expect(records, 0, "body");
        if (!IsNull(Field(body, 3)) || !IsNull(Field(body, 4)))
        {
            throw Reject(AcisRejectReason.SatInvalid, "body s wire ili transformacijom nije u podržanom podskupu");
        }

        var lumpIndex = Ref(records, Field(body, 2));
        var lump = Expect(records, lumpIndex, "lump");
        RequireNull(Field(lump, 2), AcisRejectReason.MultipleFaces, "više lumpova");
        var shellIndex = Ref(records, Field(lump, 3));
        var shell = Expect(records, shellIndex, "shell");
        RequireNull(Field(shell, 2), AcisRejectReason.MultipleFaces, "više shellova");
        RequireNull(Field(shell, 3), AcisRejectReason.MultipleFaces, "subshell");
        RequireNull(Field(shell, 5), AcisRejectReason.SatInvalid, "shell s wire nije u podržanom podskupu");
        var faceIndex = Ref(records, Field(shell, 4));
        var face = Expect(records, faceIndex, "face");
        RequireNull(Field(face, 2), AcisRejectReason.MultipleFaces, "više ploha");
        RequireNull(Field(face, 5), AcisRejectReason.MultipleFaces, "subshell plohe");
        var loopIndex = Ref(records, Field(face, 3));
        var loop = Expect(records, loopIndex, "loop");
        RequireNull(Field(loop, 2), AcisRejectReason.MultipleLoops, "više petlji (rupa) — nije dokazano uzorkom (RG-D7)");
        if (Ref(records, Field(loop, 4)) != faceIndex)
        {
            throw Reject(AcisRejectReason.SatInvalid, "petlja ne pokazuje na svoju plohu");
        }

        CheckPlane(records, Ref(records, Field(face, 6)));

        var first = Ref(records, Field(loop, 3));
        var index = first;
        var visited = new HashSet<int>();
        var uses = new List<(int Start, int End, int EdgeIndex, bool Reversed)>();
        do
        {
            if (!visited.Add(index) || uses.Count >= records.Count)
            {
                throw Reject(AcisRejectReason.SatInvalid, "lanac coedge-ova se ne vraća na prvi");
            }

            var coedge = Expect(records, index, "coedge");
            if (Ref(records, Field(coedge, 7)) != loopIndex)
            {
                throw Reject(AcisRejectReason.SatInvalid, "coedge ne pripada petlji");
            }

            RequireNull(Field(coedge, 4), AcisRejectReason.MultipleFaces, "coedge s partnerom (rub dijele dvije plohe)");
            var next = Ref(records, Field(coedge, 2));
            if (Ref(records, Field(Expect(records, next, "coedge"), 3)) != index)
            {
                throw Reject(AcisRejectReason.SatInvalid, "prev/next coedge-ova nisu usklađeni");
            }

            var edgeIndex = Ref(records, Field(coedge, 5));
            var edge = Expect(records, edgeIndex, "edge");
            var edgeSense = Sense(Field(edge, 6));
            if (edgeSense)
            {
                throw Reject(AcisRejectReason.CurveUnsupported, "rub sa smjerom reversed nije u dokazanom podskupu");
            }

            var reversed = Sense(Field(coedge, 6));
            var v1 = Ref(records, Field(edge, 2));
            var v2 = Ref(records, Field(edge, 3));
            uses.Add(reversed ? (v2, v1, edgeIndex, true) : (v1, v2, edgeIndex, false));
            index = next;
        }
        while (index != first);

        for (var i = 0; i < uses.Count; i++)
        {
            if (uses[i].End != uses[(i + 1) % uses.Count].Start)
            {
                throw Reject(AcisRejectReason.LoopNotClosed, "kraj ruba " + i.ToString(CultureInfo.InvariantCulture) + " nije početak sljedećeg");
            }
        }

        var curves = uses.Select(u => Curve(records, u.EdgeIndex, u.Start, u.End, u.Reversed)).ToList();
        for (var i = 0; i < curves.Count; i++)
        {
            if (Distance(curves[i].End, curves[(i + 1) % curves.Count].Start) > PointTolerance)
            {
                throw Reject(AcisRejectReason.LoopNotClosed, "petlja nije geometrijski zatvorena");
            }
        }

        return new AcisLoop(curves);
    }

    private static void CheckPlane(List<string[]> records, int surfaceIndex)
    {
        var surface = records[surfaceIndex];
        if (!string.Equals(surface[0], "plane-surface", StringComparison.Ordinal))
        {
            throw Reject(AcisRejectReason.SurfaceUnsupported, "ploha " + surface[0]);
        }

        var root = Point(surface, 2);
        var normal = Point(surface, 5);
        if (!IsUnitZ(normal) || Math.Abs(root.Z) > PointTolerance)
        {
            throw Reject(AcisRejectReason.PlaneNotXy, "ravnina nije XY u z = 0");
        }
    }

    // ---- krivulje ----

    private static AcisCurve Curve(List<string[]> records, int edgeIndex, int startVertex, int endVertex, bool reversed)
    {
        var edge = records[edgeIndex];
        var start = VertexPoint(records, startVertex);
        var end = VertexPoint(records, endVertex);
        var curve = records[Ref(records, Field(edge, 5))];
        if (startVertex == endVertex)
        {
            throw Reject(
                string.Equals(curve[0], "ellipse-curve", StringComparison.Ordinal) ? AcisRejectReason.CircleOnEdge : AcisRejectReason.SatInvalid,
                "rub počinje i završava u istom vrhu");
        }

        return curve[0] switch
        {
            "straight-curve" => Line(curve, start, end),
            "ellipse-curve" => Arc(curve, start, end, reversed),
            "intcurve-curve" => Spline(curve, start, end, reversed),
            _ => throw Reject(AcisRejectReason.CurveUnsupported, "krivulja " + curve[0]),
        };
    }

    private static AcisLine Line(string[] curve, CadPoint3 start, CadPoint3 end)
    {
        var origin = Point(curve, 2);
        var direction = Point(curve, 5);
        var length = Math.Sqrt((direction.X * direction.X) + (direction.Y * direction.Y) + (direction.Z * direction.Z));
        if (!(length > 0.0) || Math.Abs(direction.Z) > DirectionTolerance * length)
        {
            throw Reject(AcisRejectReason.PlaneNotXy, "pravac izvan ravnine XY");
        }

        foreach (var p in new[] { start, end })
        {
            var off = Math.Abs(((p.X - origin.X) * direction.Y) - ((p.Y - origin.Y) * direction.X)) / length;
            if (off > PointTolerance)
            {
                throw Reject(AcisRejectReason.VertexNotOnCurve, "vrh nije na pravcu");
            }
        }

        if (Distance(start, end) <= PointTolerance)
        {
            throw Reject(AcisRejectReason.SatInvalid, "dužina nulte duljine");
        }

        return new AcisLine(start, end);
    }

    private static AcisArc Arc(string[] curve, CadPoint3 start, CadPoint3 end, bool reversed)
    {
        var center = Point(curve, 2);
        var normal = Point(curve, 5);
        var major = Point(curve, 8);
        var ratio = Num(Field(curve, 11));
        if (Math.Abs(ratio - 1.0) > DirectionTolerance)
        {
            throw Reject(AcisRejectReason.EllipseNotCircle, "omjer osi " + ratio.ToString("R", CultureInfo.InvariantCulture));
        }

        if (!IsUnitZ(normal) || Math.Abs(center.Z) > PointTolerance || Math.Abs(major.Z) > PointTolerance)
        {
            throw Reject(AcisRejectReason.PlaneNotXy, "kružnica izvan ravnine XY");
        }

        var radius = Math.Sqrt((major.X * major.X) + (major.Y * major.Y));
        if (!(radius > PointTolerance))
        {
            throw Reject(AcisRejectReason.SatInvalid, "polumjer nula");
        }

        if (Math.Abs(Distance(start, center) - radius) > PointTolerance || Math.Abs(Distance(end, center) - radius) > PointTolerance)
        {
            throw Reject(AcisRejectReason.VertexNotOnCurve, "vrh nije na kružnici");
        }

        if (Distance(start, end) <= PointTolerance)
        {
            throw Reject(AcisRejectReason.CircleOnEdge, "puna kružnica na jednom rubu");
        }

        // Krivulja raste suprotno kazaljci za normalu +Z, u smjeru kazaljke za −Z; coedge reversed obrće obilazak.
        var ccw = (normal.Z > 0.0) != reversed;
        var a0 = Math.Atan2(start.Y - center.Y, start.X - center.X);
        var a1 = Math.Atan2(end.Y - center.Y, end.X - center.X);
        var sweep = ccw ? Positive(a1 - a0) : -Positive(a0 - a1);
        if (Math.Abs(sweep) <= Tolerance.Angular)
        {
            throw Reject(AcisRejectReason.CircleOnEdge, "luk nultog kuta");
        }

        return new AcisArc(start, end, center, radius, a0, sweep);
    }

    private static AcisSpline Spline(string[] curve, CadPoint3 start, CadPoint3 end, bool reversed)
    {
        // intcurve-curve $attr <sense> { exactcur nubs <stupanj> open <broj čvorova> (<čvor> <višestrukost>)* (<x y z>)* ...
        if (!string.Equals(Field(curve, 2), "forward", StringComparison.Ordinal)
            || !string.Equals(Field(curve, 3), "{", StringComparison.Ordinal)
            || !string.Equals(Field(curve, 4), "exactcur", StringComparison.Ordinal)
            || !string.Equals(Field(curve, 5), "nubs", StringComparison.Ordinal)
            || !string.Equals(Field(curve, 7), "open", StringComparison.Ordinal))
        {
            throw Reject(AcisRejectReason.CurveUnsupported, "intcurve " + string.Join(' ', curve.Skip(2).Take(6)));
        }

        var degree = Int(Field(curve, 6));
        var distinct = Int(Field(curve, 8));
        if (degree < 1 || degree > MaxSplineDegree || distinct < 2 || distinct > curve.Length)
        {
            throw Reject(AcisRejectReason.SatInvalid, "neispravan stupanj ili broj čvorova");
        }

        // ACIS izostavlja po jedan krajnji čvor: puni vektor dobiva +1 višestrukost na oba kraja.
        var knots = new List<double>();
        var position = 9;
        for (var i = 0; i < distinct; i++)
        {
            var value = Num(Field(curve, position));
            var multiplicity = Int(Field(curve, position + 1));
            if (multiplicity < 1 || multiplicity > degree)
            {
                throw Reject(AcisRejectReason.SatInvalid, "višestrukost čvora izvan 1..stupanj");
            }

            var count = multiplicity + (i == 0 || i == distinct - 1 ? 1 : 0);
            knots.AddRange(Enumerable.Repeat(value, count));
            position += 2;
        }

        var controlCount = knots.Count - degree - 1;
        if (controlCount < degree + 1)
        {
            throw Reject(AcisRejectReason.SatInvalid, "premalo kontrolnih točaka");
        }

        var points = new List<CadPoint3>(controlCount);
        for (var i = 0; i < controlCount; i++)
        {
            var p = Point(curve, position);
            if (Math.Abs(p.Z) > PointTolerance)
            {
                throw Reject(AcisRejectReason.PlaneNotXy, "kontrolna točka izvan z = 0");
            }

            points.Add(p);
            position += 3;
        }

        AcisBSpline spline;
        try
        {
            spline = new AcisBSpline(degree, knots, points);
        }
        catch (ArgumentException ex)
        {
            throw Reject(AcisRejectReason.SatInvalid, ex.Message);
        }

        var curveStart = reversed ? spline.Evaluate(spline.End) : spline.Evaluate(spline.Start);
        var curveEnd = reversed ? spline.Evaluate(spline.Start) : spline.Evaluate(spline.End);
        if (Distance(curveStart, start) > PointTolerance || Distance(curveEnd, end) > PointTolerance)
        {
            throw Reject(AcisRejectReason.VertexNotOnCurve, "vrhovi nisu krajevi splinea");
        }

        return new AcisSpline(start, end, spline, reversed);
    }

    // ---- pomoćno ----

    private static CadPoint3 VertexPoint(List<string[]> records, int vertexIndex)
    {
        var vertex = Expect(records, vertexIndex, "vertex");
        var point = Expect(records, Ref(records, Field(vertex, 3)), "point");
        var p = Point(point, 2);
        if (Math.Abs(p.Z) > PointTolerance)
        {
            throw Reject(AcisRejectReason.PlaneNotXy, "vrh izvan z = 0");
        }

        return p;
    }

    private static bool IsUnitZ(CadPoint3 n)
        => Math.Abs(n.X) <= DirectionTolerance && Math.Abs(n.Y) <= DirectionTolerance && Math.Abs(Math.Abs(n.Z) - 1.0) <= DirectionTolerance;

    private static double Positive(double angle)
    {
        var a = angle % (2.0 * Math.PI);
        return a <= 0.0 ? a + (2.0 * Math.PI) : a;
    }

    private static double Distance(CadPoint3 a, CadPoint3 b)
        => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)) + ((a.Z - b.Z) * (a.Z - b.Z)));

    private static string[] Tokens(string text) => text.Split(Separators, StringSplitOptions.RemoveEmptyEntries);

    private static string Field(string[] record, int index)
        => index < record.Length ? record[index] : throw Reject(AcisRejectReason.SatInvalid, "zapis " + record[0] + " ima premalo polja");

    private static bool IsNull(string reference) => string.Equals(reference, "$-1", StringComparison.Ordinal);

    private static void RequireNull(string reference, string reason, string detail)
    {
        if (!IsNull(reference))
        {
            throw Reject(reason, detail);
        }
    }

    private static int Ref(List<string[]> records, string reference)
    {
        if (reference.Length < 2 || reference[0] != '$'
            || !int.TryParse(reference.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            || index >= records.Count)
        {
            throw Reject(AcisRejectReason.SatInvalid, "neispravna referenca " + reference);
        }

        return index;
    }

    private static string[] Expect(List<string[]> records, int index, string type)
    {
        var record = records[index];
        if (!string.Equals(record[0], type, StringComparison.Ordinal))
        {
            throw Reject(AcisRejectReason.SatInvalid, "očekivan zapis " + type + ", nađen " + record[0]);
        }

        return record;
    }

    private static bool Sense(string value) => value switch
    {
        "forward" => false,
        "reversed" => true,
        _ => throw Reject(AcisRejectReason.SatInvalid, "nepoznat smjer " + value),
    };

    private static CadPoint3 Point(string[] record, int index)
        => new(Num(Field(record, index)), Num(Field(record, index + 1)), Num(Field(record, index + 2)));

    private static double Num(string value)
        => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v)
            ? v
            : throw Reject(AcisRejectReason.SatInvalid, "nije broj: " + value);

    private static int Int(string value)
        => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
            ? v
            : throw Reject(AcisRejectReason.SatInvalid, "nije cijeli broj: " + value);

    private static InvalidDataException Reject(string reason, string detail)
    {
        var ex = new InvalidDataException(reason + ": " + detail);
        ex.Data[ReasonKey] = reason;
        return ex;
    }
}
