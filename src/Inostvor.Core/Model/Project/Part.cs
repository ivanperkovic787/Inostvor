using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Core.Model.Project;

/// <summary>Izvor geometrije dijela: uvezeni DXF ili parametarski oblik iz kataloga.</summary>
public enum PartSourceKind
{
    Dxf = 0,
    Shape = 1,
}

/// <summary>
/// Odakle dolazi geometrija dijela — ILI referenca na DXF izvor u projektu (po Id-u),
/// ILI parametarski oblik (id templatea + vrijednosti parametara). Oboje se generira u
/// iste konture i teče kroz isti cjevovod (entity-šav), pa dio ne zna razliku nizvodno.
/// </summary>
public sealed record PartSource
{
    public PartSourceKind Kind { get; init; }

    /// <summary>Za Kind=Dxf: stabilan Id <see cref="ProjectDxfSource"/> u projektu.</summary>
    public Guid DxfSourceId { get; init; }

    /// <summary>Za Kind=Shape: id oblika (npr. "inostvor.shape.ring").</summary>
    public string ShapeTemplateId { get; init; } = "";

    /// <summary>Za Kind=Shape: vrijednosti parametara oblika.</summary>
    public IReadOnlyDictionary<string, double> ShapeParameters { get; init; } =
        new Dictionary<string, double>(StringComparer.Ordinal);

    public static PartSource FromDxf(Guid dxfSourceId)
        => new() { Kind = PartSourceKind.Dxf, DxfSourceId = dxfSourceId };

    public static PartSource FromShape(string shapeTemplateId, IReadOnlyDictionary<string, double> parameters)
        => new() { Kind = PartSourceKind.Shape, ShapeTemplateId = shapeTemplateId, ShapeParameters = parameters };
}

/// <summary>
/// Jedan dio u poslu: geometrija (DXF ili oblik) + materijal/debljina (biraju tehnologiju)
/// + količina + boja (za prepoznavanje na limu). Tehnologija je UGRAĐENA kopija (samodostatnost
/// kao i projekt), a <see cref="TechnologyId"/> pamti iz koje je bibliotečne stavke došla.
/// </summary>
public sealed record Part
{
    /// <summary>Stabilan identitet dijela (ADR-006).</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    public required string Name { get; init; }

    public required PartSource Source { get; init; }

    public string Material { get; init; } = "";

    /// <summary>Debljina lima dijela. [mm]</summary>
    public double ThicknessMm { get; init; }

    /// <summary>Id tehnologije iz biblioteke iz koje su parametri kopirani (Empty = ručno).</summary>
    public Guid TechnologyId { get; init; }

    /// <summary>Ugrađena kopija parametara rezanja (kerf, feed, visine, leadovi…) za ovaj dio.</summary>
    public TechnologySettings Technology { get; init; } = TechnologySettings.Default;

    /// <summary>Potreban broj komada.</summary>
    public int Quantity { get; init; } = 1;

    /// <summary>Boja za prikaz/ispunu na limu (hex "#RRGGBB" ili prazno = automatska).</summary>
    public string Color { get; init; } = "";
}
