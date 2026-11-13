namespace Inostvor.Core.Abstractions;

/// <summary>
/// Semantika parametra oblika (ADR-017) — određuje kako ga UI prikaže i validira, NE koju kontrolu
/// koristi (to je UI odluka). Vrijednost je uvijek numerička: Bool = 0/1, Enum = indeks u
/// <see cref="ShapeParameterDefinition.Choices"/>.
/// </summary>
public enum ParameterType
{
    Length = 0,
    Angle = 1,

    /// <summary>Cjelobrojna vrijednost (broj rupa/strana/zubaca) — UI/generacija zaokružuju.</summary>
    Count = 2,
    Bool = 3,
    Enum = 4,
}

/// <summary>Kategorija oblika u katalogu (ADR-017). Favorites/Recent žive izvan enuma.</summary>
public enum ShapeCategory
{
    Standard = 0,
    Mechanical = 1,
    Decorative = 2,
    Utilities = 3,

    /// <summary>Pravilni poligoni i zvijezde.</summary>
    Polygons = 4,

    /// <summary>Krivulje i lukovi (elipsa, isječci, polumjeseci…).</summary>
    Curves = 5,

    /// <summary>Profili (L, T, U, H, križ, strelice…).</summary>
    Profiles = 6,

    /// <summary>Ploče, okviri i prirubnice s rupama.</summary>
    Plates = 7,

    /// <summary>Zupčanici, glavčine i kotači.</summary>
    Gears = 8,

    /// <summary>Nosači, ušice i poluge.</summary>
    Brackets = 9,
}

/// <summary>
/// Bogata DEFINICIJA parametra oblika (ADR-017): metapodaci iz kojih UI generički gradi editor, a
/// generator zna samo za vrijednost. Template opisuje GEOMETRIJU — ovdje NEMA UI pojmova (kontrola,
/// slider); UI po <see cref="Type"/> sam bira prikaz. Vrijednost je uvijek numerička (v. <see
/// cref="ShapeParameterSet"/>).
/// </summary>
public sealed class ShapeParameterDefinition
{
    /// <summary>Stabilan ključ parametra (npr. "outer", "holeCount").</summary>
    public string Key { get; init; } = "";

    /// <summary>Labela za prikaz (npr. "Vanjski promjer").</summary>
    public string DisplayName { get; init; } = "";

    public ParameterType Type { get; init; } = ParameterType.Length;

    /// <summary>Mjerna jedinica za prikaz ("mm", "°"); null za Bool/Enum.</summary>
    public string? Unit { get; init; }

    public double Default { get; init; }

    public double? Min { get; init; }

    public double? Max { get; init; }

    /// <summary>Korak spinnera (numerički hint, NIJE izbor kontrole).</summary>
    public double? Step { get; init; }

    /// <summary>Broj decimala za prikaz.</summary>
    public int? Decimals { get; init; }

    /// <summary>Grupiranje unutar editora: "Geometrija", "Rupe", "Opcije"…</summary>
    public string? Group { get; init; }

    public string? Description { get; init; }

    /// <summary>Labele izbora za <see cref="ParameterType.Enum"/> (vrijednost = indeks).</summary>
    public IReadOnlyList<string>? Choices { get; init; }
}

/// <summary>
/// Nepromjenjivi skup vrijednosti parametara oblika (ADR-017) — zamjena za goli
/// <c>Dictionary&lt;string,double&gt;</c>. Vrijednosti su NUMERIČKE (tip živi u definiciji), pa se
/// serijalizira i hasha (fingerprint, ADR-014) identično kao dosad — bez migracije. Dom je validacije,
/// defaulta i fingerprint-ulaza.
/// </summary>
public sealed class ShapeParameterSet
{
    private readonly Dictionary<string, double> _values;

    public ShapeParameterSet(IReadOnlyDictionary<string, double> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        _values = new Dictionary<string, double>(values, StringComparer.Ordinal);
    }

    public static ShapeParameterSet Empty { get; } =
        new(new Dictionary<string, double>(StringComparer.Ordinal));

    /// <summary>Sve vrijednosti (za serijalizaciju/fingerprint; hashira se sortirano po ključu).</summary>
    public IReadOnlyDictionary<string, double> Values => _values;

    public bool Contains(string key) => _values.ContainsKey(key);

    /// <summary>Vrijednost ključa ili <paramref name="fallback"/> ako je nema (npr. default parametra).</summary>
    public double Get(string key, double fallback) =>
        _values.TryGetValue(key, out var value) ? value : fallback;

    /// <summary>Vraća NOVI skup s promijenjenom jednom vrijednošću (izvorni ostaje netaknut).</summary>
    public ShapeParameterSet With(string key, double value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var copy = new Dictionary<string, double>(_values, StringComparer.Ordinal) { [key] = value };
        return new ShapeParameterSet(copy);
    }

    /// <summary>Gradi skup iz DEFAULT vrijednosti definicija (početno stanje novog oblika).</summary>
    public static ShapeParameterSet FromDefaults(IReadOnlyList<ShapeParameterDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        var values = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var def in definitions)
        {
            values[def.Key] = def.Default;
        }

        return new ShapeParameterSet(values);
    }
}
