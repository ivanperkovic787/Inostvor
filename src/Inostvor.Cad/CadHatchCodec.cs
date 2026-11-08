using System.Globalization;
using System.Text;

namespace Inostvor.Cad;

/// <summary>
/// Zapis šrafure kao popis tekstualnih zapisa "KLJUC=vrijednost" (neovisno o formatu datoteke; koriste ga DXF i DWG). Svaka linija šrafure nosi
/// oznaku skupa (ID, IDX, CNT), a prva i postavke (PT, AN, SP, IS) te, ako nisu preveliki, područja iz kojih se linije ponovno računaju (RG).
/// Bez područja šrafura se i dalje sastavlja u jedan objekt, ali se ne može uređivati.
/// </summary>
internal static class CadHatchCodec
{
    private const int ChunkLength = 200;

    /// <summary>Najveća duljina zapisa područja; veća područja (npr. slova s tisućama točaka) ne ulaze u crtež.</summary>
    private const int MaxRegionChars = 9000;

    internal static List<string> Records(CadBlock block, string id, int index, int count)
    {
        ArgumentNullException.ThrowIfNull(block);
        var records = new List<string> { "ID=" + id, "IDX=" + I(index), "CNT=" + I(count) };
        if (block.Hatch is not { } hatch)
        {
            return records;
        }

        if (index == 0)
        {
            var s = hatch.Settings;
            records.Add("PT=" + I(s.Pattern));
            records.Add("AN=" + D(s.AngleDegrees));
            records.Add("SP=" + D(s.Spacing));
            records.Add("IS=" + I((int)s.Islands));
        }

        // Zapis područja se dijeli na dijelove i raspoređuje po svim linijama šrafure (DXF ograničava prošireni zapis po objektu),
        // pa i šrafura u slovima ostaje uređiva. Dio k ide u liniju k mod broj linija; ključ RGnnnnn čuva redoslijed.
        var encoded = EncodeRegions(hatch.Regions);
        if (encoded.Length <= (long)MaxRegionChars * Math.Max(1, count))
        {
            var chunk = 0;
            for (var i = 0; i < encoded.Length; i += ChunkLength, chunk++)
            {
                if (chunk % Math.Max(1, count) == index)
                {
                    records.Add(string.Concat("RG", chunk.ToString("D6", CultureInfo.InvariantCulture), "=", encoded.AsSpan(i, Math.Min(ChunkLength, encoded.Length - i))));
                }
            }
        }

        return records;
    }

    internal static CadHatchDefinition? Parse(Dictionary<string, string> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        if (!fields.TryGetValue("PT", out var pt) || !int.TryParse(pt, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pattern)
            || !TryDouble(fields, "AN", out var angle) || !TryDouble(fields, "SP", out var spacing) || !(spacing > 0)
            || !fields.TryGetValue("IS", out var isl) || !int.TryParse(isl, NumberStyles.Integer, CultureInfo.InvariantCulture, out var islands)
            || !Enum.IsDefined((CadHatchIslands)islands)
            || !fields.Keys.Any(k => k.StartsWith("RG", StringComparison.Ordinal)))
        {
            return null;
        }

        // Dijelovi područja iz svih linija, po redoslijedu ključa (RG000000, RG000001, ...), spajaju se u jedan zapis.
        var encoded = string.Concat(fields.Where(kv => kv.Key.StartsWith("RG", StringComparison.Ordinal))
            .OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Value));
        var regions = DecodeRegions(encoded);
        return regions is null
            ? null
            : new CadHatchDefinition(regions, new CadHatchSettings(pattern, angle, spacing, (CadHatchIslands)islands, PickPoint: true));
    }

    internal static Dictionary<string, string> ReadFields(IEnumerable<string> records) => CadVectorTextCodec.ReadFields(records);

    internal static bool TryInt(Dictionary<string, string> fields, string key, out int value)
        => CadVectorTextCodec.TryInt(fields, key, out value);

    // Područja odvojena s '|', prstenovi s '/', točke s ';', koordinate s ','.
    private static string EncodeRegions(IReadOnlyList<IReadOnlyList<IReadOnlyList<CadPoint>>> regions)
    {
        var sb = new StringBuilder();
        for (var r = 0; r < regions.Count; r++)
        {
            if (r > 0)
            {
                sb.Append('|');
            }

            for (var g = 0; g < regions[r].Count; g++)
            {
                if (g > 0)
                {
                    sb.Append('/');
                }

                var ring = regions[r][g];
                for (var p = 0; p < ring.Count; p++)
                {
                    if (p > 0)
                    {
                        sb.Append(';');
                    }

                    sb.Append(Short(ring[p].X)).Append(',').Append(Short(ring[p].Y));
                }
            }
        }

        return sb.ToString();
    }

    private static List<IReadOnlyList<IReadOnlyList<CadPoint>>>? DecodeRegions(string encoded)
    {
        var regions = new List<IReadOnlyList<IReadOnlyList<CadPoint>>>();
        foreach (var regionText in encoded.Split('|'))
        {
            var rings = new List<IReadOnlyList<CadPoint>>();
            foreach (var ringText in regionText.Split('/'))
            {
                var points = new List<CadPoint>();
                foreach (var pointText in ringText.Split(';'))
                {
                    var xy = pointText.Split(',');
                    if (xy.Length != 2
                        || !double.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                        || !double.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
                    {
                        return null;
                    }

                    points.Add(new CadPoint(x, y));
                }

                if (points.Count < 3)
                {
                    return null;
                }

                rings.Add(points);
            }

            regions.Add(rings);
        }

        return regions.Count == 0 ? null : regions;
    }

    private static bool TryDouble(Dictionary<string, string> fields, string key, out double value)
    {
        value = 0;
        return fields.TryGetValue(key, out var text)
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
    }

    private static string I(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string D(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string Short(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);
}
