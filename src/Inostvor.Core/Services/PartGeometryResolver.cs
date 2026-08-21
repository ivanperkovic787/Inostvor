using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Project;

namespace Inostvor.Core.Services;

/// <summary>
/// Jedinstveni razrješavač geometrije dijela (ADR-010): DXF preko <see cref="IDxfImporter"/>,
/// oblik preko <see cref="IShapeTemplateCatalog"/>. Oboje daje <see cref="ImportedEntity"/> →
/// ista <see cref="IGeometryPipeline"/> nizvodno, bez posebnih grana.
/// </summary>
public sealed class PartGeometryResolver : IPartGeometryResolver
{
    private readonly IDxfImporter _importer;
    private readonly IShapeTemplateCatalog _catalog;

    public PartGeometryResolver(IDxfImporter importer, IShapeTemplateCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(importer);
        ArgumentNullException.ThrowIfNull(catalog);
        _importer = importer;
        _catalog = catalog;
    }

    public IReadOnlyList<ImportedEntity> Resolve(PartSource source, IReadOnlyList<ProjectDxfSource> dxfSources)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(dxfSources);

        return source.Kind switch
        {
            PartSourceKind.Shape => ResolveShape(source),
            PartSourceKind.Dxf => ResolveDxf(source, dxfSources),
            _ => throw new ArgumentOutOfRangeException(nameof(source), source.Kind, "Nepoznat izvor geometrije dijela."),
        };
    }

    private IReadOnlyList<ImportedEntity> ResolveShape(PartSource source)
    {
        var template = _catalog.Find(source.ShapeTemplateId)
            ?? throw new InvalidOperationException(
                FormattableString.Invariant($"Oblik nije u katalogu: '{source.ShapeTemplateId}'."));

        // A2: PartSource još nosi Dictionary (mijenja se u A3); zamotaj u ShapeParameterSet.
        return template.Generate(new ShapeParameterSet(source.ShapeParameters));
    }

    private IReadOnlyList<ImportedEntity> ResolveDxf(PartSource source, IReadOnlyList<ProjectDxfSource> dxfSources)
    {
        var dxf = dxfSources.FirstOrDefault(d => d.Id == source.DxfSourceId)
            ?? throw new InvalidOperationException(
                FormattableString.Invariant($"DXF izvor nije u projektu: {source.DxfSourceId}."));

        var result = _importer.Import(dxf.SourcePath);
        if (!result.Success)
        {
            throw new InvalidOperationException(
                FormattableString.Invariant($"DXF import neuspješan ({dxf.FileName}): {result.Error}"));
        }

        return result.Entities;
    }
}
