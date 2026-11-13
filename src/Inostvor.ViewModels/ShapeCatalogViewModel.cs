using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Rendering.Scene;

namespace Inostvor.ViewModels;

/// <summary>
/// Jedan unos u vizualnom katalogu oblika (ADR-017 Faza B): stabilni Id, naziv, kategorija (labela)
/// i PREVIEW scena — geometrija iz <c>Generate(Default)</c> (piktogram = default oblik, uvijek u
/// sinku, bez ručnog crtanja ikona).
/// </summary>
public sealed class ShapeCatalogEntry
{
    public ShapeCatalogEntry(string id, string displayName, string category, RenderScene preview)
    {
        Id = id;
        DisplayName = displayName;
        Category = category;
        Preview = preview;
    }

    public string Id { get; }

    public string DisplayName { get; }

    public string Category { get; }

    public RenderScene Preview { get; }
}

/// <summary>
/// Katalog parametarskih oblika za vizualni izbornik (ADR-017 Faza B). Za svaki template gradi
/// preview scenu iz DEFAULT parametara (isti geometrijski cjevovod kao stvarni dio). UI (dijalog)
/// samo renderira scene u sličice i vraća odabrani Id — bez logike u XAML-u.
/// </summary>
public sealed class ShapeCatalogViewModel
{
    public ShapeCatalogViewModel(IShapeTemplateCatalog catalog, IGeometryPipeline pipeline)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(pipeline);

        var entries = new List<ShapeCatalogEntry>();
        foreach (var template in catalog.Templates
                     .OrderBy(t => t.Category)
                     .ThenBy(t => t.DisplayName, StringComparer.Ordinal))
        {
            var entities = template.Generate(ShapeParameterSet.FromDefaults(template.Parameters));
            var contours = pipeline.Process(entities, ContourBuildSettings.Default).Contours;
            entries.Add(new ShapeCatalogEntry(
                template.Id, template.DisplayName, CategoryLabel(template.Category), new RenderScene(contours, [])));
        }

        Entries = entries;
    }

    /// <summary>Svi oblici, poredani po kategoriji pa nazivu.</summary>
    public IReadOnlyList<ShapeCatalogEntry> Entries { get; }

    /// <summary>Prikazna labela kategorije (ADR-017).</summary>
    public static string CategoryLabel(ShapeCategory category) => category switch
    {
        ShapeCategory.Standard => "Standardni",
        ShapeCategory.Mechanical => "Mehanički",
        ShapeCategory.Decorative => "Dekorativni",
        ShapeCategory.Utilities => "Alati",
        ShapeCategory.Polygons => "Poligoni i zvijezde",
        ShapeCategory.Curves => "Krivulje i lukovi",
        ShapeCategory.Profiles => "Profili i strelice",
        ShapeCategory.Plates => "Ploče i prirubnice",
        ShapeCategory.Gears => "Zupčanici i glavčine",
        ShapeCategory.Brackets => "Nosači i poluge",
        _ => "Ostalo",
    };
}
