using System.Globalization;
using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>Jedan redak odjeljka „Općenito” u Properties (boja, tip i mjerilo linije, debljina): ključ, naziv, zajednička vrijednost (prazno = različito) i ponuđene vrijednosti.</summary>
public sealed class CadGeneralPropertyRow(string key, string label, string value, IReadOnlyList<string> options, bool editable)
{
    public string Key { get; } = key;

    public string Label { get; } = label;

    /// <summary>Zajednička vrijednost odabranih objekata; prazno = objekti se razlikuju.</summary>
    public string Value { get; } = value;

    /// <summary>Ponuđene vrijednosti (prazno = slobodan unos, npr. mjerilo).</summary>
    public IReadOnlyList<string> Options { get; } = options;

    /// <summary>Dopušten je i ručni unos (boja ACI, mjerilo); inače se bira samo iz popisa.</summary>
    public bool Editable { get; } = editable;
}

/// <summary>Pretvorba svojstava „Općenito” (ByLayer-aware) između teksta u Properties i modela.</summary>
internal static class CadGeneralProperties
{
    internal const string ColorKey = "COLOR";
    internal const string LinetypeKey = "LINETYPE";
    internal const string LtScaleKey = "LTSCALE";
    internal const string LineweightKey = "LINEWEIGHT";

    // Širine polilinije (PLINE W/H): geometrija crteža, ne stil ispisa. Ključevi vrijede samo kad su odabrane isključivo polilinije.
    internal const string WidthKey = "PLW";
    internal const string WidthStartKey = "PLW_START";
    internal const string WidthEndKey = "PLW_END";
    internal const string SegmentKey = "PLW_SEG";
    internal const string SegmentStartKey = "PLW_SEGSTART";
    internal const string SegmentEndKey = "PLW_SEGEND";

    private const int MaxSegmentOptions = 200;
    private const string ByLayer = "ByLayer";
    private const string Default = "Default";

    private static string Num(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private static bool IsWidthKey(string key) => key is WidthKey or WidthStartKey or WidthEndKey or SegmentStartKey or SegmentEndKey;

    /// <summary>
    /// Retci širine za odabir koji se sastoji samo od polilinija. „Širina” postavlja SVE segmente na istu konstantnu širinu (prazno =
    /// širina je promjenjiva); „Početna” i „Završna” mijenjaju samo prvi, odnosno zadnji kraj polilinije; uz točno jednu polilineju
    /// dodaje se izbor segmenta s njegovom početnom i završnom širinom (promjenjiva širina po segmentu).
    /// </summary>
    internal static IReadOnlyList<CadGeneralPropertyRow> WidthRows(IReadOnlyList<CadEntity> entities, int segment)
    {
        var polylines = entities.OfType<CadPolyline>().ToArray();
        if (polylines.Length == 0 || polylines.Length != entities.Count || polylines.Any(p => CadPolylineEdit.SegmentCount(p) == 0))
        {
            return [];
        }

        string Common(Func<CadPolyline, string> get)
        {
            var values = polylines.Select(get).Distinct(StringComparer.Ordinal).Take(2).ToList();
            return values.Count == 1 ? values[0] : string.Empty;
        }

        var rows = new List<CadGeneralPropertyRow>
        {
            new(WidthKey, "Širina", Common(ConstantWidthText), [], true),
            new(WidthStartKey, "Početna širina", Common(p => Num(p.Vertices[0].StartWidth)), [], true),
            new(WidthEndKey, "Završna širina", Common(p => Num(p.Vertices[CadPolylineEdit.SegmentCount(p) - 1].EndWidth)), [], true),
        };
        if (polylines.Length == 1)
        {
            var p = polylines[0];
            var count = CadPolylineEdit.SegmentCount(p);
            var index = Math.Clamp(segment, 1, count);
            var options = count <= MaxSegmentOptions
                ? Enumerable.Range(1, count).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray()
                : [];
            rows.Add(new(SegmentKey, "Segment (1–" + count.ToString(CultureInfo.InvariantCulture) + ")", index.ToString(CultureInfo.InvariantCulture), options, true));
            rows.Add(new(SegmentStartKey, "Početna segmenta", Num(p.Vertices[index - 1].StartWidth), [], true));
            rows.Add(new(SegmentEndKey, "Završna segmenta", Num(p.Vertices[index - 1].EndWidth), [], true));
        }

        return rows;
    }

    private static string ConstantWidthText(CadPolyline p)
    {
        var count = CadPolylineEdit.SegmentCount(p);
        var first = p.Vertices[0].StartWidth;
        for (var i = 0; i < count; i++)
        {
            if (Math.Abs(p.Vertices[i].StartWidth - first) > 1e-9 || Math.Abs(p.Vertices[i].EndWidth - first) > 1e-9)
            {
                return string.Empty;
            }
        }

        return Num(first);
    }

    private static (CadEntity? Entity, string? Error) ApplyWidth(string key, CadEntity entity, string text, int segment)
    {
        if (entity is not CadPolyline polyline)
        {
            return (entity, null);
        }

        if (!double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var width) || !double.IsFinite(width) || width < 0)
        {
            return (null, "Širina mora biti broj veći ili jednak 0.");
        }

        var count = CadPolylineEdit.SegmentCount(polyline);
        if (count == 0)
        {
            return (entity, null);
        }

        var seg = key switch
        {
            WidthStartKey => 0,
            WidthEndKey => count - 1,
            _ => Math.Clamp(segment, 1, count) - 1,
        };
        var v = polyline.Vertices[seg];
        string? reason;
        var updated = key switch
        {
            WidthKey => CadPolylineEdit.TrySetWidth(polyline, width, width, out reason),
            WidthStartKey or SegmentStartKey => CadPolylineEdit.TrySetSegmentWidth(polyline, seg, width, v.EndWidth, out reason),
            _ => CadPolylineEdit.TrySetSegmentWidth(polyline, seg, v.StartWidth, width, out reason),
        };
        if (updated is null)
        {
            return (null, reason);
        }

        // Bez stvarne promjene vraća se isti entitet (zapis polilinije nema vrijednosnu jednakost), pa nema praznog koraka Undo.
        return (updated.Vertices.SequenceEqual(polyline.Vertices) ? entity : updated, null);
    }

    /// <summary>Ponuđene boje: ByLayer i sve boje koje se koriste u slojevima crteža (ACI indeksi, bez ponavljanja).</summary>
    internal static IReadOnlyList<string> ColorOptionsFor(IEnumerable<CadLayer> layers, IEnumerable<CadEntity>? entities = null)
        => [ByLayer, .. layers.Select(l => l.ColorIndex).Concat((entities ?? []).Select(e => e.Color)).Where(i => i is >= 1 and <= 255).Distinct().Select(i => i.ToString(CultureInfo.InvariantCulture))];

    internal static IReadOnlyList<string> LinetypeOptions => [ByLayer, .. CadEntityStyle.AvailableLinetypes];

    internal static IReadOnlyList<string> LineweightOptions { get; } =
        [ByLayer, Default, .. CadEntityStyle.Lineweights.Select(LineweightText)];

    internal static string ColorText(CadEntity e) => e.Color is >= 1 and <= 255 ? e.Color.ToString(CultureInfo.InvariantCulture) : ByLayer;

    internal static string LinetypeText(CadEntity e) => CadEntityStyle.CanonicalLinetype(e.Linetype) ?? ByLayer;

    internal static string LtScaleText(CadEntity e) => e.LinetypeScale.ToString("0.####", CultureInfo.InvariantCulture);

    internal static string LineweightText(CadEntity e) => e.Lineweight switch
    {
        CadEntity.ByLayerLineweight => ByLayer,
        CadLayer.DefaultLineweight => Default,
        _ => LineweightText(e.Lineweight),
    };

    internal static string LineweightText(int hundredths) => (hundredths / 100.0).ToString("0.00", CultureInfo.InvariantCulture) + " mm";

    /// <summary>Vrijednost svojstva primijenjena na entitet; <c>Entity</c> je <c>null</c> uz razlog neispravnog unosa.</summary>
    internal static (CadEntity? Entity, string? Error) Apply(string key, CadEntity entity, string text, int segment = 1)
    {
        var t = text.Trim();
        if (IsWidthKey(key))
        {
            return ApplyWidth(key, entity, t, segment);
        }

        switch (key)
        {
            case ColorKey:
                if (t.Equals(ByLayer, StringComparison.OrdinalIgnoreCase))
                {
                    return (entity with { Color = CadEntity.ByLayerColor }, null);
                }

                return int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var aci) && aci is >= 1 and <= 255
                    ? (entity with { Color = aci }, null)
                    : (null, "Boja mora biti ByLayer ili ACI indeks 1–255.");

            case LinetypeKey:
                if (t.Equals(ByLayer, StringComparison.OrdinalIgnoreCase))
                {
                    return (entity with { Linetype = CadEntity.ByLayerLinetype }, null);
                }

                return CadEntityStyle.CanonicalLinetype(t) is { } name
                    ? (entity with { Linetype = name }, null)
                    : (null, "Tip linije mora biti ByLayer ili jedan iz biblioteke (npr. Continuous, Dashed, Hidden, Center, DashDot, Phantom).");

            case LtScaleKey:
                return double.TryParse(t.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var scale) && double.IsFinite(scale) && scale > 0
                    ? (entity with { LinetypeScale = scale }, null)
                    : (null, "Mjerilo tipa linije mora biti broj veći od nule.");

            case LineweightKey:
                if (t.Equals(ByLayer, StringComparison.OrdinalIgnoreCase))
                {
                    return (entity with { Lineweight = CadEntity.ByLayerLineweight }, null);
                }

                if (t.Equals(Default, StringComparison.OrdinalIgnoreCase))
                {
                    return (entity with { Lineweight = CadLayer.DefaultLineweight }, null);
                }

                var number = t.EndsWith("mm", StringComparison.OrdinalIgnoreCase) ? t[..^2].Trim() : t;
                if (double.TryParse(number.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var mm) && double.IsFinite(mm)
                    && mm is >= 0 and <= 2.11)
                {
                    // DXF poznaje samo standardne debljine: upisana vrijednost se zaokružuje na najbližu standardnu.
                    var requested = (int)Math.Round(mm * 100.0);
                    var nearest = CadEntityStyle.Lineweights.OrderBy(w => Math.Abs(w - requested)).First();
                    return (entity with { Lineweight = nearest }, null);
                }

                return (null, "Debljina mora biti ByLayer, Default ili broj od 0 do 2.11 mm (zaokružuje se na standardnu vrijednost).");

            default:
                return (null, "Nepoznato svojstvo: " + key + ".");
        }
    }
}
