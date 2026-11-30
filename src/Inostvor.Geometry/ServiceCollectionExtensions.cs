using Inostvor.Core.Abstractions;
using Inostvor.Geometry.Contours;
using Inostvor.Geometry.Rules;
using Inostvor.Geometry.Shapes;
using Inostvor.Geometry.Validation;
using Inostvor.Sdk.Validation;
using Microsoft.Extensions.DependencyInjection;

namespace Inostvor.Geometry;

/// <summary>
/// Jedina javna ulazna točka modula (M3): registrira detekciju kontura,
/// klasifikaciju i validaciju. Implementacije su internal — modul skriva
/// svoje unutarnje tipove, vanjski svijet vidi samo Core/Sdk kontrakte.
/// </summary>
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddInostvorGeometry(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IContourBuilder, ContourBuilder>();
        services.AddSingleton<IContourClassifier, ContourClassifier>();

        // Ugrađena pravila kroz isti IValidationRule kontrakt kao buduća plugin pravila.
        services.AddSingleton<IValidationRule, OpenContourRule>();
        services.AddSingleton<IValidationRule, JoinedGapsRule>();
        services.AddSingleton<IValidationRule, SelfIntersectionRule>();
        services.AddSingleton<IValidationRule, DuplicateGeometryRule>();
        services.AddSingleton<IValidationRule, HoleContainmentRule>(); // ADR-018: rupa unutar vanjske
        services.AddSingleton<IValidationRule, OriginReferenceRule>(); // ADR-020: origin izvan gabarita
        services.AddSingleton<IToolpathValidator, ToolpathValidator>();

        // Parametarski oblici (rezanje bez CAD-a) — otvoren skup, isti obrazac kao
        // pravila/leadovi/postprocesori. Generiraju ImportedEntity → isti cjevovod.
        services.AddSingleton<IShapeTemplate, CircleTemplate>();
        services.AddSingleton<IShapeTemplate, RectangleTemplate>();
        services.AddSingleton<IShapeTemplate, SlotTemplate>();
        services.AddSingleton<IShapeTemplate, HexagonTemplate>();
        services.AddSingleton<IShapeTemplate, TestCutTemplate>();
        services.AddSingleton<IShapeTemplate, RingTemplate>();
        services.AddSingleton<IShapeTemplate, PlateWith4HolesTemplate>();
        foreach (var template in ShapeLibrary.Create())
        {
            services.AddSingleton<IShapeTemplate>(template);
        }

        // Novi radionički katalog (shop.*): Lantek oznake mjera + shema s kotama (IShapeDimensioned).
        foreach (var template in ShopShapes.Create())
        {
            services.AddSingleton<IShapeTemplate>(template);
        }

        services.AddSingleton<IShapeTemplateCatalog, ShapeTemplateCatalog>();

        return services;
    }
}
