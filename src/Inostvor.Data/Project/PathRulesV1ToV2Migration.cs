using System.Text.Json;
using System.Text.Json.Nodes;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Data.Project;

/// <summary>
/// ADR-045 A-8.2b: migracija formata projekta v1 → v2 — pretvara legacy <see cref="PathRuleDef"/> zapise u
/// <see cref="ConditionRuleDef"/> (WHEN→THEN) u OBA mjesta gdje `PathRules` živi: top-level <c>Technology</c> i
/// svaki <c>Parts[].Technology</c>. Radi ISKLJUČIVO nad <see cref="JsonNode"/>-om (stari tip ne mora imati živuće
/// polje). Mapiranje = JEDINI autoritet <see cref="ConditionRuleDef.FromLegacy"/> (ADR-044 §10). Idempotentno:
/// migrira samo legacy oblik (marker <c>"Threshold"</c>), pa je no-op na već migriranim (v2) zapisima.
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

        MigrateTechnology(root["Technology"]);

        if (root["Parts"] is JsonArray parts)
        {
            foreach (var part in parts)
            {
                MigrateTechnology(part?["Technology"]);
            }
        }

        return root;
    }

    private static void MigrateTechnology(JsonNode? technology)
    {
        if (technology?["PathRules"]?["Rules"] is not JsonArray rules)
        {
            return; // nema pravila (prazan/nepostojeći PathRules) → ništa
        }

        for (var i = 0; i < rules.Count; i++)
        {
            // Migriraj SAMO legacy oblik (ima "Threshold"); ConditionRuleDef ga nema → idempotencija (no-op na v2).
            if (rules[i] is not JsonObject ruleObj || ruleObj["Threshold"] is null)
            {
                continue;
            }

            var legacy = ruleObj.Deserialize<PathRuleDef>(ProjectJson.Options);
            if (legacy is null)
            {
                continue;
            }

            rules[i] = JsonSerializer.SerializeToNode(ConditionRuleDef.FromLegacy(legacy), ProjectJson.Options);
        }
    }
}
