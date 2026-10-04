using System.Globalization;
using System.Text.Json.Nodes;

namespace Inostvor.Data.Project;

/// <summary>
/// N6.0 (v2 → v3): margina i razmak prelaze s profila posla na LIM. Svaki postojeći lim (prazan i popunjen) dobiva
/// vrijednosti iz <c>NestingProfile.MarginFromEdge</c> / <c>SpacingBetweenParts</c> (nema li ih — 10 / 5, zadane
/// vrijednosti profila) s izvorom <c>Fallback</c>. Polja koja već postoje se ne diraju. Ništa drugo se ne mijenja:
/// identitet lima, placementi, redoslijed rezanja i nul-točka ostaju točno kakvi jesu.
/// </summary>
internal sealed class SheetNestingParametersV2ToV3Migration : IProjectMigration
{
    private const double ZadanaMargina = 10.0;
    private const double ZadaniRazmak = 5.0;

    public int FromVersion => 2;

    public JsonNode Migrate(JsonNode projectJson)
    {
        ArgumentNullException.ThrowIfNull(projectJson);

        var profil = projectJson["NestingProfile"];
        var margina = Broj(profil?["MarginFromEdge"]) ?? ZadanaMargina;
        var razmak = Broj(profil?["SpacingBetweenParts"]) ?? ZadaniRazmak;

        if (projectJson["NestingLayout"]?["Sheets"] is JsonArray limovi)
        {
            foreach (var lim in limovi.OfType<JsonObject>())
            {
                if (!lim.ContainsKey("EdgeMarginMm"))
                {
                    lim["EdgeMarginMm"] = Math.Max(0.0, margina);
                    lim["EdgeMarginSource"] = "Fallback";
                }

                if (!lim.ContainsKey("PartSpacingMm"))
                {
                    lim["PartSpacingMm"] = Math.Max(0.0, razmak);
                    lim["PartSpacingSource"] = "Fallback";
                }
            }
        }

        return projectJson;
    }

    private static double? Broj(JsonNode? cvor)
        => cvor is JsonValue v && double.TryParse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
}
