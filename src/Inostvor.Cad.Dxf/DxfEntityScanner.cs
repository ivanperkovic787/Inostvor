using System.Globalization;
using System.Text;

namespace Inostvor.Cad.Dxf;

/// <summary>
/// Entitet iz sekcije ENTITIES kako ga vidi sirovo skeniranje (tip, handle, sloj, paper space). <c>Flags</c> je DXF kod 70
/// za POLYLINE i SPLINE (SPLINE: bit 1 = zatvoren, bit 2 = periodican).
/// </summary>
internal sealed record RawDxfEntity(string Type, string? Handle, string Layer, bool PaperSpace, int Flags = 0, RawSplineData? Spline = null);

/// <summary>
/// Izrez 6b: SIROVI podaci PERIODICNOG SPLINE zapisa (kod 70 bit 2) tocno kako su zapisani u datoteci: stupanj (71), cvorovi (40),
/// tezine (41), kontrolne tocke (10/20/30). <c>Problem</c> != null = zapis nije valjan (podaci tada nisu popunjeni).
/// Pravila V-DXF 2-7 ista su kao u uvozu POSLA (DxfPeriodicSplineReader); matematicku valjanost provjerava NurbsCurve.
/// </summary>
internal sealed record RawSplineData(int? Degree, string? Problem, double[] Knots, double[] Weights, double[] PointsXyz);

/// <summary>
/// Sirovo skeniranje tekstualnog DXF-a: popis SVIH entiteta u sekciji ENTITIES, neovisno o tome što netDxf čita
/// (netDxf npr. ne čita REGION — spike R-4). Služi za dva cilja: evidenciju nepodržanih entiteta i kontrolu
/// da nijedan modelirani entitet nije tiho izgubljen pri čitanju.
/// Podentiteti (VERTEX, SEQEND, ATTRIB) se ne broje zasebno — pripadaju roditelju.
/// </summary>
internal static class DxfEntityScanner
{
    private const string BinarySentinel = "AutoCAD Binary DXF";

    public static bool IsBinary(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var n = Math.Min(bytes.Length, BinarySentinel.Length);
        return Encoding.ASCII.GetString(bytes, 0, n) == BinarySentinel;
    }

    /// <summary>Skenira bajtove (dekodiranje Latin1 čuva retke; strukturni kodovi su ASCII).</summary>
    public static IReadOnlyList<RawDxfEntity> Scan(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return ScanLines(DxfText.Lines(bytes));
    }

    internal static IReadOnlyList<RawDxfEntity> ScanLines(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var result = new List<RawDxfEntity>();
        string? section = null;
        var expectSectionName = false;
        string? type = null;
        string? handle = null;
        string layer = "0";
        var paper = false;
        var flags = 0;
        SplineAccumulator? spline = null;

        void Flush()
        {
            if (type is not null && !IsSubEntity(type))
            {
                var data = type == "SPLINE" && (flags & 2) != 0 ? spline?.Build(flags) : null;
                result.Add(new RawDxfEntity(type, handle, layer, paper, flags, data));
            }

            type = null;
            handle = null;
            layer = "0";
            paper = false;
            flags = 0;
            spline = null;
        }

        for (var i = 0; i + 1 < lines.Count; i += 2)
        {
            // Razmaci se režu kao Span (isti znakovi kao string.Trim), pa se string za vrijednost stvara samo kad se zaista pohranjuje.
            if (!int.TryParse(lines[i].AsSpan().Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var code))
            {
                continue;
            }

            var value = lines[i + 1].AsSpan().Trim();
            if (code == 0)
            {
                if (section == "ENTITIES")
                {
                    Flush();
                }

                if (value.SequenceEqual("SECTION"))
                {
                    expectSectionName = true;
                }
                else if (value.SequenceEqual("ENDSEC"))
                {
                    section = null;
                }
                else if (section == "ENTITIES")
                {
                    type = value.ToString();
                    spline = value.SequenceEqual("SPLINE") ? new SplineAccumulator() : null;
                }

                continue;
            }

            if (code == 2 && expectSectionName)
            {
                section = value.ToString();
                expectSectionName = false;
                continue;
            }

            if (section != "ENTITIES" || type is null)
            {
                continue;
            }

            switch (code)
            {
                case 5:
                    handle ??= value.ToString();
                    break;
                case 8:
                    if (!value.SequenceEqual(layer))
                    {
                        layer = value.ToString();
                    }

                    break;
                case 67:
                    paper = value.SequenceEqual("1");
                    break;
                case 70 when type is "POLYLINE" or "SPLINE":
                    _ = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out flags);
                    break;
                case 71 or 72 or 73 or 40 or 41 or 10 or 20 or 30 when spline is not null:
                    spline.Add(code, value.ToString());
                    break;
            }
        }

        return result;
    }

    /// <summary>Skuplja kodove 71-73, 40, 41, 10/20/30 jednog SPLINE zapisa; parsira ih samo za periodican (vidi Build).</summary>
    private sealed class SplineAccumulator
    {
        private readonly List<string> _knots = [];
        private readonly List<string> _weights = [];
        private readonly List<(int Code, string Value)> _coords = [];
        private int? _degree;
        private int? _knotCount;
        private int? _pointCount;
        private bool _unreadable;

        public void Add(int code, string value)
        {
            switch (code)
            {
                case 71:
                    _degree = Int(value);
                    break;
                case 72:
                    _knotCount = Int(value);
                    break;
                case 73:
                    _pointCount = Int(value);
                    break;
                case 40:
                    _knots.Add(value);
                    break;
                case 41:
                    _weights.Add(value);
                    break;
                default:
                    _coords.Add((code, value));
                    break;
            }
        }

        public RawSplineData Build(int flags)
        {
            const string Unreadable = "nečitljiva ili nekonačna vrijednost";
            var knots = _knots.Select(Real).ToArray();
            var weights = _weights.Select(Real).ToArray();
            if (_unreadable)
            {
                return Invalid(Unreadable);
            }

            if ((flags & 1) == 0)
            {
                return Invalid("periodičan bez oznake zatvoren (neprovjereno)");
            }

            if (_degree is not { } d || d < 1 || d > 10)
            {
                return Invalid("stupanj (71) izvan 1 … 10");
            }

            if (_knotCount != knots.Length)
            {
                return Invalid("broj čvorova (72) ne odgovara kodovima 40");
            }

            if (_pointCount is not { } n || _coords.Count != 3 * n)
            {
                return Invalid("broj kontrolnih točaka (73) ne odgovara kodovima 10/20/30");
            }

            var xyz = new double[3 * n];
            for (var k = 0; k < n; k++)
            {
                if (_coords[3 * k].Code != 10 || _coords[(3 * k) + 1].Code != 20 || _coords[(3 * k) + 2].Code != 30)
                {
                    return Invalid("nepotpuna ili neuređena trojka 10/20/30");
                }

                xyz[3 * k] = Real(_coords[3 * k].Value);
                xyz[(3 * k) + 1] = Real(_coords[(3 * k) + 1].Value);
                xyz[(3 * k) + 2] = Real(_coords[(3 * k) + 2].Value);
            }

            if (weights.Length != 0 && weights.Length != n)
            {
                return Invalid("broj težina (41) nije 0 ni broj kontrolnih točaka");
            }

            return _unreadable ? Invalid(Unreadable) : new RawSplineData(d, null, knots, weights, xyz);
        }

        private RawSplineData Invalid(string problem) => new(_degree, problem, [], [], []);

        private int? Int(string value)
        {
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
            {
                return v;
            }

            _unreadable = true;
            return null;
        }

        private double Real(string value)
        {
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v))
            {
                return v;
            }

            _unreadable = true;
            return double.NaN;
        }
    }

    private static bool IsSubEntity(string type) => type is "VERTEX" or "SEQEND" or "ATTRIB";
}
