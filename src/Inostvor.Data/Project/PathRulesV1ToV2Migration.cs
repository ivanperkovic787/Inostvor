using System.Text.Json.Nodes;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Data.Project;

/// <summary>
/// ADR-045 A-8.2b: migracija formata projekta v1 → v2 — pretvara legacy <see cref="PathRuleDef"/> zapise u
/// <see cref="ConditionRuleDef"/> (WHEN→THEN) SVUGDJE u dokumentu (A-8.2b.5: rekurzivno, jer <c>PathRules</c> živi
/// u svakom <c>TechnologySettings</c> — projekt, dio, <c>Machine.DefaultTechnology</c>…). Radi ISKLJUČIVO nad
/// <see cref="JsonNode"/>-om (stari tip ne mora imati živuće polje). Mapiranje = JEDINI autoritet
/// <see cref="ConditionRuleDef.FromLegacy"/> (ADR-044 §10). Idempotentno (marker <c>"Threshold"</c>) → no-op na v2.
///
/// NAPOMENA: <c>CurrentFormatVersion</c> bump + registracija ide ZAJEDNO sa storage swapom (A-8.2b.3), jer tek
/// tada je deserijalizacijski cilj <see cref="ConditionRuleDef"/> pa migrirani JSON round-trip-a bez gubitka.
/// </summary>
internal sealed class PathRulesV1ToV2Migration : IProjectMigration
{
    public int FromVersion => 1;

    public JsonNode Migrate(JsonNode projectJson)
    {
        ArgumentNullException.ThrowIfNull(projectJson);
        var root = projectJson.AsObject();

        // A-8.2b.5: NE nabrajamo putanje. PathRules živi svugdje gdje živi TechnologySettings — top-level Technology,
        // Parts[].Technology, Machine.DefaultTechnology, Parts[].Machine.DefaultTechnology… Rekurzivni traversal
        // pronalazi SVE (i buduće nositelje); mapiranje ostaje jedini Core autoritet (FromLegacy).
        PathRuleJsonMigration.MigrateAll(root);

        return root;
    }
}
