using System.Globalization;
using System.Text;
using Inostvor.Import.Common.Acis;

namespace Inostvor.Import.Common.Tests.Acis;

/// <summary>
/// RG korak B: sintetski SAT 400 jednog REGION-a (isti raspored zapisa kao u LUBANJA_sub). Zapisi su čisti tekst bez
/// završnog <c>#</c>; <see cref="Encode"/> dodaje zaglavlje, <c>#</c> i AutoCAD zamjenu znakova (kao u DXF-u nakon
/// uklanjanja caret-escapea). Testovi mijenjaju pojedine zapise preko <see cref="Records"/>.
/// <para>Raspored: 0 body, 1 lump, 2 shell, 3 face, 4 loop, 5 plane-surface, zatim po rubu 5 zapisa
/// (coedge, edge, vertex početka, point, krivulja).</para>
/// </summary>
internal sealed class SatBuilder
{
    public const int Body = 0;
    public const int Lump = 1;
    public const int Shell = 2;
    public const int Face = 3;
    public const int Loop = 4;
    public const int Plane = 5;

    private readonly List<int> _loops = [];
    private readonly List<int> _loopRecords = [];

    public SatBuilder(double planeNz = 1.0)
    {
        Records.Add("body $-1 $1 $-1 $-1");
        Records.Add("lump $-1 $-1 $2 $0");
        Records.Add("shell $-1 $-1 $-1 $3 $-1 $1");
        Records.Add("face $-1 $-1 $4 $2 $-1 $5 forward double out");
        Records.Add("loop $-1 $-1 $-1 $3");
        Records.Add("plane-surface $-1 0 0 0 0 0 " + N(planeNz) + " 1 0 0 forward_v I I I I");
    }

    public List<string> Records { get; } = [];

    /// <summary>Indeks coedge-a ruba <paramref name="edge"/> u petlji <paramref name="loop"/> (ostali: +1 edge, +2 vertex, +3 point, +4 krivulja).</summary>
    public int Coedge(int loop, int edge) => _loops[loop] + (5 * edge);

    /// <summary>
    /// Dodaje petlju: rub i ide od vrha i do vrha i+1. Uz <paramref name="reversedCoedges"/> svaki rub je zapisan
    /// obrnuto (v1 = kraj, v2 = početak) a coedge je <c>reversed</c> — obilazak ostaje isti.
    /// </summary>
    public SatBuilder AddLoop(IReadOnlyList<(double X, double Y, SatCurve Curve)> edges, bool reversedCoedges = false)
    {
        var loopIndex = Loop;
        if (_loopRecords.Count > 0)
        {
            loopIndex = Records.Count;
            Records.Add("");
            var previous = _loopRecords[^1];
            Records[previous] = Records[previous].Replace("loop $-1 $-1", "loop $-1 $" + I(loopIndex), StringComparison.Ordinal);
        }

        _loopRecords.Add(loopIndex);

        var first = Records.Count;
        _loops.Add(first);
        var n = edges.Count;
        int CoedgeAt(int i) => first + (5 * (((i % n) + n) % n));

        for (var i = 0; i < n; i++)
        {
            var c = CoedgeAt(i);
            var startVertex = c + 2;
            var endVertex = CoedgeAt(i + 1) + 2;
            var start = (edges[i].X, edges[i].Y);
            var end = (edges[(i + 1) % n].X, edges[(i + 1) % n].Y);
            var (v1, v2) = reversedCoedges ? (endVertex, startVertex) : (startVertex, endVertex);
            var (p1, p2) = reversedCoedges ? (end, start) : (start, end);
            Records.Add("coedge $-1 $" + I(CoedgeAt(i + 1)) + " $" + I(CoedgeAt(i - 1)) + " $-1 $" + I(c + 1) + (reversedCoedges ? " reversed" : " forward") + " $" + I(loopIndex) + " $-1");
            Records.Add("edge $-1 $" + I(v1) + " $" + I(v2) + " $" + I(c) + " $" + I(c + 4) + " forward");
            Records.Add("vertex $-1 $" + I(c + 1) + " $" + I(c + 3));
            Records.Add("point $-1 " + N(edges[i].X) + " " + N(edges[i].Y) + " 0");
            Records.Add(edges[i].Curve.Record(p1, p2));
        }

        Records[loopIndex] = "loop $-1 $-1 $" + I(first) + " $" + I(Face);
        return this;
    }

    /// <summary>Kodirani retci kakve adapter predaje čitaču (zaglavlje + zapisi s <c>#</c>, zamjena 159 − c).</summary>
    public List<string> Encode(string version = "400", int? declaredRecords = null, int bodies = 1)
        => EncodeLines(PlainLines(version, declaredRecords, bodies));

    public List<string> PlainLines(string version = "400", int? declaredRecords = null, int bodies = 1)
    {
        var lines = new List<string>
        {
            version + " " + I(declaredRecords ?? Records.Count) + " " + I(bodies) + " 0",
            "7 Unknown 13 ACIS 4.0.2 NT 24 Mon Jul 27 21:54:17 2026",
            "-1 9.9999999999999995e-007 1e-010",
        };
        lines.AddRange(Records.Select(r => r + " #"));
        return lines;
    }

    public static List<string> EncodeLines(IEnumerable<string> plain) => plain.Select(AcisRegionReader.Decrypt).ToList();

    public static string N(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    public static string I(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Zapis krivulje ruba; dobiva početnu i krajnju točku ruba (u smjeru zapisa ruba, ne obilaska).</summary>
internal sealed class SatCurve
{
    private readonly Func<(double X, double Y), (double X, double Y), string> _record;

    private SatCurve(Func<(double X, double Y), (double X, double Y), string> record) => _record = record;

    public string Record((double X, double Y) start, (double X, double Y) end) => _record(start, end);

    public static SatCurve Line { get; } = new((a, b) =>
        "straight-curve $-1 " + SatBuilder.N(a.X) + " " + SatBuilder.N(a.Y) + " 0 " + SatBuilder.N(b.X - a.X) + " " + SatBuilder.N(b.Y - a.Y) + " 0 I I");

    /// <summary>Kružnica (omjer <paramref name="ratio"/>) sa središtem i normalom ±Z; velika os = vektor od središta do početka ruba.</summary>
    public static SatCurve Arc(double cx, double cy, double nz, double ratio = 1.0) => new((a, _) =>
        "ellipse-curve $-1 " + SatBuilder.N(cx) + " " + SatBuilder.N(cy) + " 0 0 0 " + SatBuilder.N(nz) + " "
        + SatBuilder.N(a.X - cx) + " " + SatBuilder.N(a.Y - cy) + " 0 " + SatBuilder.N(ratio) + " I I");

    /// <summary><c>exactcur nubs</c> stupnja <paramref name="degree"/>; čvorovi kao u ACIS-u (krajnja višestrukost = stupanj).</summary>
    public static SatCurve Spline(int degree, string knots, IReadOnlyList<(double X, double Y)> control, string kind = "exactcur nubs", string sense = "forward")
        => new((_, _) =>
        {
            var parts = kind.Split(' ');
            var sb = new StringBuilder();
            sb.Append("intcurve-curve $-1 ").Append(sense).Append(" { ").Append(parts[0]).Append(' ').Append(parts[1]).Append(' ')
                .Append(SatBuilder.I(degree)).Append(" open ").Append(knots);
            foreach (var (x, y) in control)
            {
                sb.Append(' ').Append(SatBuilder.N(x)).Append(' ').Append(SatBuilder.N(y)).Append(" 0");
            }

            sb.Append(" 0 null_surface null_surface nullbs nullbs I I 0 0 0 F 1 F 0 } I I");
            return sb.ToString();
        });

    public static SatCurve Raw(string record) => new((_, _) => record);
}
