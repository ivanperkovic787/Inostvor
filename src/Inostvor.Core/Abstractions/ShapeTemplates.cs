using Inostvor.Core.Model.Import;

namespace Inostvor.Core.Abstractions;

/// <summary>
/// Jedan numerički parametar oblika (dimenzija, radijus, broj rupa…) za parametarski
/// template: labela + jedinica za UI, default i raspon [Min, Max] za validaciju.
/// </summary>
public sealed class ShapeParameter
{
    public ShapeParameter(
        string key, string label, string unit,
        double defaultValue, double min, double max, bool isInteger = false)
    {
        Key = key;
        Label = label;
        Unit = unit;
        Default = defaultValue;
        Min = min;
        Max = max;
        IsInteger = isInteger;
    }

    /// <summary>Stabilan ključ parametra (npr. "outer").</summary>
    public string Key { get; }

    public string Label { get; }

    /// <summary>Mjerna jedinica za prikaz (npr. "mm").</summary>
    public string Unit { get; }

    public double Default { get; }

    public double Min { get; }

    public double Max { get; }

    /// <summary>Je li vrijednost cijeli broj (npr. broj rupa) — UI/generacija zaokružuju.</summary>
    public bool IsInteger { get; }
}

/// <summary>
/// Parametarski oblik koji generira geometriju BEZ CAD-a: iz vrijednosti parametara
/// gradi <see cref="ImportedEntity"/> (segmente) i ubacuje ih na ISTI ulaz kao DXF
/// import (<see cref="IGeometryPipeline"/>) — klasifikacija, kerf, leadovi, Review i
/// G-kod rade identično, bez posebnih slučajeva. Otvoren skup: novi oblik = nova
/// implementacija registrirana u katalog, bez izmjene jezgre (kao ILeadStrategy /
/// IPostProcessorPlugin). Svaka stranica/luk je izvedena iz parametara → mijenjanjem
/// bilo koje dimenzije mijenja se geometrija.
/// </summary>
public interface IShapeTemplate
{
    /// <summary>Stabilan id (npr. "inostvor.shape.ring").</summary>
    string Id { get; }

    string DisplayName { get; }

    /// <summary>Parametri s labelama, jedinicama, defaultima i rasponima.</summary>
    IReadOnlyList<ShapeParameter> Parameters { get; }

    /// <summary>Provjera vrijednosti (npr. unutarnji &lt; vanjski promjer). Prazno = ispravno.</summary>
    IReadOnlyList<string> Validate(IReadOnlyDictionary<string, double> values);

    /// <summary>Gradi geometriju iz parametara; vrijednosti koje fale uzimaju default parametra.</summary>
    IReadOnlyList<ImportedEntity> Generate(IReadOnlyDictionary<string, double> values);
}

/// <summary>Katalog dostupnih parametarskih oblika (otvoren skup — kao postprocesori/leadovi).</summary>
public interface IShapeTemplateCatalog
{
    IReadOnlyList<IShapeTemplate> Templates { get; }

    /// <summary>Pronalazi oblik po stabilnom id-u; null ako ne postoji.</summary>
    IShapeTemplate? Find(string id);
}
