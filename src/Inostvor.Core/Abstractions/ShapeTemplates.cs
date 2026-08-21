using Inostvor.Core.Model.Import;

namespace Inostvor.Core.Abstractions;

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

    /// <summary>Kategorija u katalogu (Standard/Mechanical/Decorative/Utilities) — ADR-017.</summary>
    ShapeCategory Category { get; }

    /// <summary>Bogate definicije parametara (metapodaci iz kojih UI gradi editor).</summary>
    IReadOnlyList<ShapeParameterDefinition> Parameters { get; }

    /// <summary>Provjera vrijednosti (npr. unutarnji &lt; vanjski promjer). Prazno = ispravno.</summary>
    IReadOnlyList<string> Validate(ShapeParameterSet values);

    /// <summary>Gradi geometriju iz parametara; vrijednosti koje fale uzimaju default parametra.</summary>
    IReadOnlyList<ImportedEntity> Generate(ShapeParameterSet values);
}

/// <summary>Katalog dostupnih parametarskih oblika (otvoren skup — kao postprocesori/leadovi).</summary>
public interface IShapeTemplateCatalog
{
    IReadOnlyList<IShapeTemplate> Templates { get; }

    /// <summary>Pronalazi oblik po stabilnom id-u; null ako ne postoji.</summary>
    IShapeTemplate? Find(string id);
}
