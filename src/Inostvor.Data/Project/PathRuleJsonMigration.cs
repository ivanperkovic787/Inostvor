using System.Text.Json;
using System.Text.Json.Nodes;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Data.Project;

/// <summary>
/// ADR-045 A-8.2b: JEDINI mehanizam koji migrira legacy <see cref="PathRuleDef"/> JSON → <see cref="ConditionRuleDef"/>
/// JSON. Mapiranje je JEDAN autoritet (<see cref="ConditionRuleDef.FromLegacy"/>); ostatak je samo PRONALAŽENJE
/// (traversal), bez paralelne logike.
///
/// A-8.2b.5 (invariant): <c>PathRules</c> živi SVUGDJE gdje živi <c>TechnologySettings</c> — projekt, dio, stroj
/// (<c>Machine.DefaultTechnology</c>), biblioteka tehnologija… Zato se putanje VIŠE NE NABRAJAJU: <see cref="MigrateAll"/>
/// rekurzivno pronalazi SVAKI ugniježđeni <c>PathRules.Rules[]</c>. Idempotentno (migrira samo legacy marker
/// <c>"Threshold"</c>), pa je no-op na već migriranim (v2) zapisima.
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

    /// <summary>
    /// A-8.2b.5: rekurzivno pronađi i migriraj SVAKI ugniježđeni ruleset. Uvjet je STRUKTURNI — objekt mora imati
    /// <c>PathRules</c> koji je objekt s nizom <c>Rules</c> (ne migrira se ništa samo zato što se zove „PathRules").
    /// Traversal je samo pronalaženje; mapiranje radi <see cref="MigrateRules"/>.
    /// </summary>
    public static void MigrateAll(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                if (obj["PathRules"] is JsonObject pathRules && pathRules["Rules"] is JsonArray rules)
                {
                    MigrateRules(rules);
                }

                foreach (var property in obj)
                {
                    MigrateAll(property.Value);
                }

                break;

            case JsonArray array:
                foreach (var item in array)
                {
                    MigrateAll(item);
                }

                break;
        }
    }

    /// <summary>
    /// A-8.2b.5: migrira JEDAN spremljeni JSON zapis iz SQLite biblioteke, neovisno o tablici. Pokriva oba oblika:
    /// (a) <c>PathRuleSetEntry</c> — pravila su niz <c>Rules</c> u KORIJENU; (b) bilo koji zapis koji UGNIJEŽĐENO
    /// nosi <c>TechnologySettings.PathRules</c> (tehnologija, profil stroja…).
    /// </summary>
    public static void MigrateStoredEntry(JsonObject root)
    {
        ArgumentNullException.ThrowIfNull(root);

        if (root["Rules"] is JsonArray directRules)
        {
            MigrateRules(directRules); // PathRuleSetEntry (biblioteka path_rule_sets)
        }

        MigrateAll(root); // svi ugniježđeni TechnologySettings.PathRules
    }
}
