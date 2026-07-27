using Inostvor.Core.Abstractions;

namespace Inostvor.Geometry.Shapes;

/// <summary>Katalog parametarskih oblika — rezolucija po stabilnom id-u (kao PostProcessorCatalog).</summary>
internal sealed class ShapeTemplateCatalog : IShapeTemplateCatalog
{
    public ShapeTemplateCatalog(IEnumerable<IShapeTemplate> templates)
    {
        ArgumentNullException.ThrowIfNull(templates);
        Templates = templates.ToList();
    }

    public IReadOnlyList<IShapeTemplate> Templates { get; }

    public IShapeTemplate? Find(string id)
        => Templates.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.Ordinal));
}
