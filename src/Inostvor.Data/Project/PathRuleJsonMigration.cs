using System.Text.Json;
using System.Text.Json.Nodes;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Data.Project;

/// <summary>
/// ADR-045 A-8.2b: JEDINO mjesto koje migrira legacy <see cref="PathRuleDef"/> JSON → <see cref="ConditionRuleDef"/>
/// JSON nad JsonArray-om pravila. Dijele ga OBJE migracije formata — projekt <c>.ino</c>
/// (<see cref="PathRulesV1ToV2Migration"/>) i SQLite biblioteka (A-8.2b.4) — da NE divergiraju od jedinog Core
/// autoriteta <see cref="ConditionRuleDef.FromLegacy"/>. Idempotentno: migrira SAMO legacy oblik (marker
/// <c>"Threshold"</c>); već-v2 pravila (bez <c>"Threshold"</c>) se preskaču (no-op).
/// </summary>
internal static class PathRuleJsonMigration
{
    /// <summary>Migrira <paramref name="rules"/> IN-PLACE: svaki legacy <see cref="PathRuleDef"/> element → <see cref="ConditionRuleDef"/>.</summary>
    public static void MigrateRules(JsonArray rules)
    {
        ArgumentNullException.ThrowIfNull(rules);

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
