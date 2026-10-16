using System.Globalization;
using System.Text;
using Inostvor.Import.Common;

namespace Inostvor.Import.NetDxf;

/// <summary>
/// R3 P-C (docs/design/R3-DWG-PLAN.md §12.16, §12.16a, §12.16b): usko izravno čitanje SPLINE zapisa iz DXF teksta, ZASEBNO
/// od <see cref="DxfSolidScanner"/> (REGION). Indeksira SVE zapise <c>0/SPLINE</c> u ENTITIES i BLOCKS po kodu 5
/// (kod 70, sloj, stupanj, broj pojava); podatke krivulje (40/41/10–30) parsira SAMO za periodične (kod 70 bit 2).
/// Ne tumači ništa drugo i nikad ne baca — kvar daje <see cref="DxfPeriodicSplineIndex.Unavailable"/>.
/// <para>Izvedba (P-C, §12.17): datoteka se čita jednom, retci se prolaze kao odsječci bajtova bez niza svih redaka; nizovi
/// znakova i brojevi nastaju samo unutar SPLINE zapisa, a podaci krivulje tek kad je zapis periodičan.</para>
/// </summary>
internal static class DxfPeriodicSplineReader
{
    private static readonly byte[] BinarySentinel = "AutoCAD Binary DXF"u8.ToArray();

    public static DxfPeriodicSplineIndex Read(string filePath)
    {
        try
        {
            var bytes = File.ReadAllBytes(filePath);
            if (bytes.AsSpan().StartsWith(BinarySentinel))
            {
                return DxfPeriodicSplineIndex.Unavailable("binarni DXF — izravno čitanje nije moguće");
            }

            return ReadBytes(bytes, EncodingOf(bytes));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return DxfPeriodicSplineIndex.Unavailable("izravno čitanje nije uspjelo: " + ex.Message);
        }
    }

    /// <summary>Čitanje nad recima (testovi). Isti parser kao <see cref="Read"/> (reci spojeni s \n, UTF-8).</summary>
    internal static DxfPeriodicSplineIndex ReadLines(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return ReadBytes(Encoding.UTF8.GetBytes(string.Join("\n", lines)), Encoding.UTF8);
    }

    private static DxfPeriodicSplineIndex ReadBytes(byte[] data, Encoding encoding)
    {
        var records = new List<RawSplineRecord>();
        var section = Section.Other;
        var expectSection = false;
        Builder? current = null;
        var pos = 0;

        void Flush()
        {
            if (current is not null)
            {
                records.Add(current.Build(records.Count));
                current = null;
            }
        }

        while (NextLine(data, ref pos, out var codeStart, out var codeLength)
            && NextLine(data, ref pos, out var valueStart, out var valueLength))
        {
            var code = data.AsSpan(codeStart, codeLength);
            var value = data.AsSpan(valueStart, valueLength);
            if (code.SequenceEqual("0"u8))
            {
                Flush();
                if (value.SequenceEqual("SECTION"u8))
                {
                    expectSection = true;
                }
                else if (value.SequenceEqual("ENDSEC"u8))
                {
                    section = Section.Other;
                }
                else if (value.SequenceEqual("SPLINE"u8) && section is Section.Entities or Section.Blocks)
                {
                    current = new Builder(data, encoding);
                }

                continue;
            }

            if (expectSection && code.SequenceEqual("2"u8))
            {
                section = value.SequenceEqual("ENTITIES"u8) ? Section.Entities
                    : value.SequenceEqual("BLOCKS"u8) ? Section.Blocks
                    : Section.Other;
                expectSection = false;
                continue;
            }

            current?.Add(code, valueStart, valueLength);
        }

        Flush();
        return DxfPeriodicSplineIndex.From(records);
    }

    /// <summary>Sljedeći redak kao odsječak bez vodećih/završnih razmaka, tabova i \r. <c>false</c> na kraju podataka.</summary>
    private static bool NextLine(byte[] data, ref int pos, out int start, out int length)
    {
        if (pos >= data.Length)
        {
            start = length = 0;
            return false;
        }

        var rest = data.AsSpan(pos);
        var nl = rest.IndexOf((byte)'\n');
        var end = nl < 0 ? data.Length : pos + nl;
        start = pos;
        pos = nl < 0 ? data.Length : end + 1;
        while (start < end && IsBlank(data[start]))
        {
            start++;
        }

        while (end > start && IsBlank(data[end - 1]))
        {
            end--;
        }

        length = end - start;
        return true;
    }

    private static bool IsBlank(byte b) => b is (byte)' ' or (byte)'\t' or (byte)'\r';

    private static Encoding EncodingOf(byte[] bytes)
    {
        // Isto pravilo kao DxfSolidScanner (AC1021+ = UTF-8, inače Latin-1) — utječe samo na imena (handle, sloj).
        var span = bytes.AsSpan();
        var marker = span.IndexOf("$ACADVER"u8);
        if (marker >= 0)
        {
            var window = span.Slice(marker, Math.Min(64, span.Length - marker));
            var at = window[2..].IndexOf("AC"u8);
            if (at >= 0)
            {
                at += 2;
                if (at + 6 <= window.Length
                    && int.TryParse(window.Slice(at + 2, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                    && number >= 1021)
                {
                    return Encoding.UTF8;
                }
            }
        }

        return Encoding.Latin1;
    }

    private enum Section
    {
        Other,
        Entities,
        Blocks,
    }

    /// <summary>
    /// Skuplja kodove jednog SPLINE zapisa. Imena i cijeli brojevi odmah; vrijednosti 40/41/10–30 samo kao položaji u
    /// podacima, parsiraju se tek u <see cref="Build"/> i samo za periodični zapis.
    /// </summary>
    private sealed class Builder(byte[] data, Encoding encoding)
    {
        private readonly List<(int Start, int Length)> _knots = [];
        private readonly List<(int Start, int Length)> _weights = [];
        private readonly List<(int Code, int Start, int Length)> _coords = [];
        private string? _problem;

        private string? Handle { get; set; }

        private string? Layer { get; set; }

        private int? Flags { get; set; }

        private int? Degree { get; set; }

        private int? KnotCount { get; set; }

        private int? PointCount { get; set; }

        public void Add(ReadOnlySpan<byte> code, int start, int length)
        {
            var value = data.AsSpan(start, length);
            if (code.SequenceEqual("5"u8))
            {
                Handle ??= encoding.GetString(value);
            }
            else if (code.SequenceEqual("8"u8))
            {
                Layer ??= encoding.GetString(value);
            }
            else if (code.SequenceEqual("70"u8))
            {
                Flags = Int(value);
            }
            else if (code.SequenceEqual("71"u8))
            {
                Degree = Int(value);
            }
            else if (code.SequenceEqual("72"u8))
            {
                KnotCount = Int(value);
            }
            else if (code.SequenceEqual("73"u8))
            {
                PointCount = Int(value);
            }
            else if (code.SequenceEqual("40"u8))
            {
                _knots.Add((start, length));
            }
            else if (code.SequenceEqual("41"u8))
            {
                _weights.Add((start, length));
            }
            else if (code.SequenceEqual("10"u8))
            {
                _coords.Add((10, start, length));
            }
            else if (code.SequenceEqual("20"u8))
            {
                _coords.Add((20, start, length));
            }
            else if (code.SequenceEqual("30"u8))
            {
                _coords.Add((30, start, length));
            }
        }

        public RawSplineRecord Build(int order)
        {
            var periodic = Flags is { } f && (f & 2) != 0;
            if (!periodic)
            {
                return new RawSplineRecord(order, Handle, Layer, Flags, Degree, false, null, [], [], []);
            }

            // Vrijednosti se parsiraju tek ovdje, ISTIM redoslijedom provjera kao prije optimizacije: nečitljivi 70–73/40/41
            // odbijaju se prije V-DXF 2–7; nečitljive koordinate na kraju (posljednja provjera u Validate).
            var knots = _knots.Select(k => Real(k.Start, k.Length)).ToArray();
            var weights = _weights.Select(w => Real(w.Start, w.Length)).ToArray();
            if (_problem is not null)
            {
                return new RawSplineRecord(order, Handle, Layer, Flags, Degree, true, _problem, [], [], []);
            }

            var coords = _coords.Select(c => (c.Code, Value: Real(c.Start, c.Length))).ToArray();
            var problem = Validate(knots, weights, coords);
            if (problem is not null)
            {
                return new RawSplineRecord(order, Handle, Layer, Flags, Degree, true, problem, [], [], []);
            }

            var points = new CadPoint3[coords.Length / 3];
            for (var k = 0; k < points.Length; k++)
            {
                points[k] = new CadPoint3(coords[3 * k].Value, coords[(3 * k) + 1].Value, coords[(3 * k) + 2].Value);
            }

            return new RawSplineRecord(order, Handle, Layer, Flags, Degree, true, null, knots, weights, points);
        }

        // V-DXF 2–7 (§12.16): redom; prva koja padne daje razlog. V-DXF 1 (dvostruki handle) i P3/P4 su u povezivanju.
        private string? Validate(double[] knots, double[] weights, (int Code, double Value)[] coords)
        {
            if ((Flags!.Value & 1) == 0)
            {
                return "periodičan bez oznake zatvoren (neprovjereno)";
            }

            if (Degree is not { } d || d < 1 || d > 10)
            {
                return "stupanj (71) izvan 1 … 10";
            }

            if (KnotCount != knots.Length)
            {
                return "broj čvorova (72) ne odgovara kodovima 40";
            }

            if (PointCount is not { } n || coords.Length != 3 * n)
            {
                return "broj kontrolnih točaka (73) ne odgovara kodovima 10/20/30";
            }

            for (var k = 0; k < n; k++)
            {
                if (coords[3 * k].Code != 10 || coords[(3 * k) + 1].Code != 20 || coords[(3 * k) + 2].Code != 30)
                {
                    return "nepotpuna ili neuređena trojka 10/20/30";
                }
            }

            if (weights.Length != 0 && weights.Length != n)
            {
                return "broj težina (41) nije 0 ni broj kontrolnih točaka";
            }

            return _problem is not null ? "nečitljiva ili nekonačna vrijednost" : null;
        }

        private int? Int(ReadOnlySpan<byte> value)
        {
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
            {
                return v;
            }

            _problem ??= "nečitljiva ili nekonačna vrijednost";
            return null;
        }

        private double Real(int start, int length)
        {
            if (double.TryParse(data.AsSpan(start, length), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v))
            {
                return v;
            }

            _problem ??= "nečitljiva ili nekonačna vrijednost";
            return double.NaN;
        }
    }
}

/// <summary>Jedan sirovi SPLINE zapis. Podaci krivulje samo za periodične bez problema.</summary>
internal sealed record RawSplineRecord(
    int Order, string? Handle, string? Layer, int? Flags, int? Degree, bool Periodic, string? Problem,
    double[] Knots, double[] Weights, CadPoint3[] Points);

/// <summary>Indeks sirovih SPLINE zapisa po handleu (OrdinalIgnoreCase) ili stanje „nedostupno".</summary>
internal sealed class DxfPeriodicSplineIndex
{
    private DxfPeriodicSplineIndex(bool available, string? failure, IReadOnlyList<RawSplineRecord> records)
    {
        IsAvailable = available;
        FailureReason = failure;
        Records = records;
        ByHandle = records.Where(r => r.Handle is not null)
            .GroupBy(r => r.Handle!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<RawSplineRecord>)g.ToList(), StringComparer.OrdinalIgnoreCase);
    }

    public bool IsAvailable { get; }

    public string? FailureReason { get; }

    public IReadOnlyList<RawSplineRecord> Records { get; }

    public IReadOnlyDictionary<string, IReadOnlyList<RawSplineRecord>> ByHandle { get; }

    public static DxfPeriodicSplineIndex From(IReadOnlyList<RawSplineRecord> records) => new(true, null, records);

    public static DxfPeriodicSplineIndex Unavailable(string reason) => new(false, reason, []);
}
