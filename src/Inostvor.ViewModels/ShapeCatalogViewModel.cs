using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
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

    /// <summary>Grupa u novom katalogu (npr. „Pravokutne ploče"; stari oblici → „Ostalo (stari katalog)").</summary>
    public string Group { get; init; } = "";

    /// <summary>Redoslijed grupe u popisu (manje = više).</summary>
    public int GroupOrder { get; init; }

    /// <summary>Oblik iz starog kataloga (prikazuje se samo pod „Ostalo").</summary>
    public bool IsLegacy { get; init; }

    /// <summary>Oblik zna nacrtati shemu s kotama (dijalog mjera).</summary>
    public bool HasSchematic { get; init; }

    /// <summary>Stari oblik koji pokriva novi katalog — ne prikazuje se u katalogu (ostaje za stare pozicije).</summary>
    public bool IsSuperseded { get; init; }
}

/// <summary>
/// Katalog parametarskih oblika za vizualni izbornik (ADR-017 Faza B). Za svaki template gradi
/// preview scenu iz DEFAULT parametara (isti geometrijski cjevovod kao stvarni dio). UI (dijalog)
/// samo renderira scene u sličice i vraća odabrani Id — bez logike u XAML-u.
/// </summary>
public sealed class ShapeCatalogViewModel
{
    /// <summary>Naziv grupe starih oblika.</summary>
    public const string LegacyGroup = "Ostalo";

    /// <summary>Naziv grupe korisničkih predložaka.</summary>
    public const string UserGroup = "Moji predlošci";

    private readonly IGeometryPipeline _pipeline;

    public ShapeCatalogViewModel(IShapeTemplateCatalog catalog, IGeometryPipeline pipeline)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(pipeline);
        Catalog = catalog;
        _pipeline = pipeline;

        var entries = new List<ShapeCatalogEntry>();
        foreach (var template in catalog.Templates
                     .OrderBy(t => t.Category)
                     .ThenBy(t => t.DisplayName, StringComparer.Ordinal))
        {
            entries.Add(new ShapeCatalogEntry(
                template.Id, template.DisplayName, CategoryLabel(template.Category), Preview(template, ShapeParameterSet.FromDefaults(template.Parameters)))
            {
                Group = GroupFor(template),
                GroupOrder = GroupOrderFor(template),
                IsLegacy = IsLegacyCategory(template.Category),
                IsSuperseded = IsSupersededId(template.Id),
                HasSchematic = template is IShapeDimensioned,
            });
        }

        Entries = entries;
    }

    /// <summary>Svi oblici, poredani po kategoriji pa nazivu.</summary>
    public IReadOnlyList<ShapeCatalogEntry> Entries { get; }

    public IShapeTemplateCatalog Catalog { get; }

    /// <summary>Grupe novog kataloga redom (bez „Moji predlošci" i „Ostalo").</summary>
    public static IReadOnlyList<string> ShopGroups { get; } =
    [
        GroupLabel(ShapeCategory.RectPlates),
        GroupLabel(ShapeCategory.ShopProfiles),
        GroupLabel(ShapeCategory.Triangles),
        GroupLabel(ShapeCategory.Lugs),
        GroupLabel(ShapeCategory.Links),
        GroupLabel(ShapeCategory.Rings),
        GroupLabel(ShapeCategory.Flanges),
        GroupLabel(ShapeCategory.Washers),
        GroupLabel(ShapeCategory.Developments),
    ];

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
        ShapeCategory.RectPlates => "Pravokutne ploče",
        ShapeCategory.ShopProfiles => "Profili",
        ShapeCategory.Triangles => "Trokuti, trapezi i rebra",
        ShapeCategory.Lugs => "Ušice",
        ShapeCategory.Links => "Spojnice i poluge",
        ShapeCategory.Rings => "Krugovi i prstenovi",
        ShapeCategory.Flanges => "Prirubnice",
        ShapeCategory.Washers => "Podloške",
        ShapeCategory.Developments => "Razvoji",
        _ => "Ostalo",
    };

    /// <summary>Je li kategorija iz starog kataloga (prikazuje se samo pod „Ostalo").</summary>
    public static bool IsLegacyCategory(ShapeCategory category) => category < ShapeCategory.RectPlates;

    /// <summary>Grupa u novom katalogu: nove kategorije imaju svoju grupu, stare idu pod <see cref="LegacyGroup"/>.</summary>
    public static string GroupLabel(ShapeCategory category)
        => IsLegacyCategory(category) ? LegacyGroup : CategoryLabel(category);

    /// <summary>Stari oblici koji su stvarni profili pa se prikazuju u grupi „Profili" (samo C; L/T/U/Z/H/I ima novi katalog).</summary>
    private static readonly HashSet<string> LegacyProfileIds = new(StringComparer.Ordinal)
    {
        "lib.prof.c",
    };

    /// <summary>Radionički oblici koji nisu profili (križ) — prikazuju se pod „Ostalo".</summary>
    private static readonly HashSet<string> ShopOtherIds = new(StringComparer.Ordinal)
    {
        "shop.prof.cross",
    };

    /// <summary>
    /// Stari oblici koje novi katalog pokriva (duplikati): ne prikazuju se u katalogu, ali ostaju registrirani pa stare pozicije
    /// i dalje rade.
    /// </summary>
    private static readonly HashSet<string> SupersededIds = new(StringComparer.Ordinal)
    {
        "std.circle", "std.rectangle", "std.slot", "inostvor.shape.ring", "inostvor.shape.plate4holes",
        "lib.std.square", "lib.std.chamfered", "lib.std.cornercut", "lib.std.round1",
        "lib.prof.l", "lib.prof.t", "lib.prof.u", "lib.prof.z", "lib.prof.h", "lib.prof.i", "lib.prof.cross",
        "lib.br.l", "lib.br.t", "lib.br.u", "lib.br.z", "lib.br.cross", "lib.br.gusset2", "lib.br.gusset3",
        "lib.br.lever2", "lib.br.lever3", "lib.br.motorplate", "lib.br.eyelet", "lib.br.dropeyelet",
        "lib.plate.frame.rect", "lib.plate.frame.square", "lib.plate.frame.round", "lib.plate.centerhole", "lib.plate.grid",
        "lib.plate.chamfer4", "lib.plate.flange.square", "lib.plate.flange.oval",
        "lib.poly.tri.isosceles", "lib.poly.tri.right", "lib.poly.tri.scalene", "lib.poly.trapezoid",
        "lib.curve.sector", "lib.curve.teardrop",
    };

    /// <summary>Je li stari oblik zamijenjen oblikom novog kataloga (skriva se iz kataloga, ostaje za stare pozicije).</summary>
    public static bool IsSupersededId(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (SupersededIds.Contains(id))
        {
            return true;
        }

        // Okrugle prirubnice „s N rupa" / „s otvorom i N rupa" (lib.plate.flange8, lib.plate.flangebore8) → Prirubnica (slobodne mjere).
        foreach (var prefix in new[] { "lib.plate.flangebore", "lib.plate.flange" })
        {
            if (id.StartsWith(prefix, StringComparison.Ordinal) && id.Length > prefix.Length && id[prefix.Length..].All(char.IsDigit))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Grupa oblika u katalogu: nove kategorije svoju, stari profili „Profili", ostali stari „Ostalo".</summary>
    public static string GroupFor(IShapeTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return LegacyProfileIds.Contains(template.Id) ? CategoryLabel(ShapeCategory.ShopProfiles)
            : ShopOtherIds.Contains(template.Id) ? LegacyGroup
            : GroupLabel(template.Category);
    }

    private static int GroupOrderFor(IShapeTemplate template)
        => LegacyProfileIds.Contains(template.Id) ? GroupOrder(ShapeCategory.ShopProfiles)
            : ShopOtherIds.Contains(template.Id) ? GroupOrder(ShapeCategory.Standard)
            : GroupOrder(template.Category);

    /// <summary>Redoslijed grupe: radioničke redom, pa „Moji predlošci" (100), pa „Ostalo" (200).</summary>
    public static int GroupOrder(ShapeCategory category) => category switch
    {
        ShapeCategory.RectPlates => 0,
        ShapeCategory.ShopProfiles => 1,
        ShapeCategory.Triangles => 2,
        ShapeCategory.Lugs => 3,
        ShapeCategory.Links => 4,
        ShapeCategory.Rings => 5,
        ShapeCategory.Flanges => 6,
        ShapeCategory.Washers => 7,
        ShapeCategory.Developments => 8,
        _ => 200,
    };

    /// <summary>Scena oblika za zadane mjere (živi prikaz u dijalogu); neispravne mjere daju što geometrija dade.</summary>
    public RenderScene Preview(IShapeTemplate template, ShapeParameterSet values)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(values);
        return Scene(template.Generate(values));
    }

    /// <summary>Scena iz gotovih entiteta (npr. uvezeni crtež „Mojih predložaka").</summary>
    public RenderScene Scene(IReadOnlyList<ImportedEntity> entities)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var contours = _pipeline.Process(entities, ContourBuildSettings.Default).Contours;
        return new RenderScene(contours, []);
    }
}
