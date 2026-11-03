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

    private const string ByLayer = "ByLayer";
    private const string Default = "Default";

    /// <summary>Ponuđene boje: ByLayer i sve boje koje se koriste u slojevima crteža (ACI indeksi, bez ponavljanja).</summary>
    internal static IReadOnlyList<string> ColorOptionsFor(IEnumerable<CadLayer> layers, IEnumerable<CadEntity>? entities = null)
        => [ByLayer, .. layers.Select(l => l.ColorIndex).Concat((entities ?? []).Select(e => e.Color)).Where(i => i is >= 1 and <= 255).Distinct().Select(i => i.ToString(CultureInfo.InvariantCulture))];

    internal static IReadOnlyList<string> LinetypeOptions { get; } = [ByLayer, .. CadEntityStyle.Linetypes];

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
    internal static (CadEntity? Entity, string? Error) Apply(string key, CadEntity entity, string text)
    {
        var t = text.Trim();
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
