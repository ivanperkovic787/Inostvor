using System.Globalization;
using System.Text.Json.Nodes;
using Inostvor.Data.Project;
using Shouldly;
using Xunit;

namespace Inostvor.Data.Tests;

/// <summary>
/// ADR-045 A-8.2b: <see cref="PathRulesV1ToV2Migration"/> pretvara legacy PathRuleDef → ConditionRuleDef nad JSON-om
/// u top-level Technology I Parts[].Technology. Testira se izravno <c>Migrate(JsonNode)</c> (bez ProjectStore/verzije).
/// Mapiranje = ADR-044 §10 (jedini Core autoritet). Idempotentno; ne dira ništa izvan PathRules sadržaja.
/// </summary>
public sealed class PathRulesV1ToV2MigrationTests
{
    private static readonly PathRulesV1ToV2Migration Migration = new();

    private static JsonObject Migrate(string projectJson)
        => Migration.Migrate(JsonNode.Parse(projectJson)!).AsObject();

    // Legacy PathRuleDef zapis. VAŽNO: brojeve formatiramo INVARIANT (na HR localeu bi 0.6 postao 0,6 → neispravan JSON).
    private static string Legacy(string kind, double threshold, double factor, double dB = 0, double dA = 0, string scope = "All")
    {
        var ci = CultureInfo.InvariantCulture;
        return $$"""
            { "Kind": "{{kind}}", "Threshold": {{threshold.ToString(ci)}}, "FeedFactor": {{factor.ToString(ci)}},
              "DistanceBeforeMm": {{dB.ToString(ci)}}, "DistanceAfterMm": {{dA.ToString(ci)}}, "AppliesTo": "{{scope}}" }
            """;
    }

    private static JsonArray TechRules(JsonObject root)
        => root["Technology"]!["PathRules"]!["Rules"]!.AsArray();

    // ---- #1 top-level ----

    [Fact]
    public void TopLevel_Ruleset_Migrira()
    {
        var root = Migrate($$"""{ "Name": "P", "Technology": { "PathRules": { "Name": "R", "Rules": [ {{Legacy("SmallCircle", 20, 0.6)}} ] } } }""");

        var rule = TechRules(root)[0]!.AsObject();
        rule["MaxArcDiameter"]!.GetValue<double>().ShouldBe(20);
        rule["FeedFactor"]!.GetValue<double>().ShouldBe(0.6);
        rule["Kind"].ShouldBeNull();       // stari Kind uklonjen
        rule["Threshold"].ShouldBeNull();  // stari Threshold uklonjen
        root["Technology"]!["PathRules"]!["Name"]!.GetValue<string>().ShouldBe("R"); // naziv ruleseta očuvan
    }

    // ---- #2 part-level ----

    [Fact]
    public void PartLevel_Ruleset_Migrira()
    {
        var root = Migrate($$"""{ "Parts": [ { "Name": "A", "Technology": { "PathRules": { "Rules": [ {{Legacy("SmallHole", 20, 0.6)}} ] } } } ] }""");

        var rule = root["Parts"]!.AsArray()[0]!["Technology"]!["PathRules"]!["Rules"]!.AsArray()[0]!.AsObject();
        rule["Kind"]!.GetValue<string>().ShouldBe("Hole");
        rule["MinSize"]!.GetValue<double>().ShouldBe(20);   // SmallHole → MinSize (NE MaxSize)
        rule["Threshold"].ShouldBeNull();
    }

    // ---- #3 oboje + #4 više pravila ----

    [Fact]
    public void Kombinirano_TopIPart_VisePravila()
    {
        var root = Migrate($$"""
            {
              "Technology": { "PathRules": { "Rules": [ {{Legacy("SmallCircle", 15, 0.8)}}, {{Legacy("SharpCorner", 45, 0.6)}} ] } },
              "Parts": [ { "Technology": { "PathRules": { "Rules": [ {{Legacy("SmallHole", 10, 0.5)}} ] } } } ]
            }
            """);

        TechRules(root).Count.ShouldBe(2);
        TechRules(root)[0]!["MaxArcDiameter"]!.GetValue<double>().ShouldBe(15);
        TechRules(root)[1]!["MaxCornerAngleDeg"]!.GetValue<double>().ShouldBe(45);
        root["Parts"]!.AsArray()[0]!["Technology"]!["PathRules"]!["Rules"]!.AsArray()[0]!["MinSize"]!.GetValue<double>().ShouldBe(10);
    }

    // ---- #5 sva mapiranja ADR-044 §10 ----

    [Fact]
    public void SharpCorner_Distance_Mapira()
    {
        var root = Migrate($$"""{ "Technology": { "PathRules": { "Rules": [ {{Legacy("SharpCorner", 45, 0.6, dB: 10, dA: 8)}} ] } } }""");
        var rule = TechRules(root)[0]!.AsObject();
        rule["MaxCornerAngleDeg"]!.GetValue<double>().ShouldBe(45);
        rule["DistanceBeforeMm"]!.GetValue<double>().ShouldBe(10);
        rule["DistanceAfterMm"]!.GetValue<double>().ShouldBe(8);
    }

    [Fact]
    public void Scope_Mapira_NaKind()
    {
        var root = Migrate($$"""{ "Technology": { "PathRules": { "Rules": [ {{Legacy("SmallCircle", 20, 0.6, scope: "Hole")}} ] } } }""");
        var rule = TechRules(root)[0]!.AsObject();
        rule["MaxArcDiameter"]!.GetValue<double>().ShouldBe(20);
        rule["Kind"]!.GetValue<string>().ShouldBe("Hole");
    }

    // ---- #6 prazan/nepostojeći PathRules ----

    [Fact]
    public void BezPathRules_NeRusi()
    {
        Should.NotThrow(() => Migrate("""{ "Technology": { "KerfWidth": 2.0 } }"""));
        Should.NotThrow(() => Migrate("""{ "Technology": { "PathRules": { "Rules": [] } } }"""));
    }

    // ---- #7 bez Parts ----

    [Fact]
    public void BezParts_NeRusi()
        => Should.NotThrow(() => Migrate("""{ "Technology": { "PathRules": { "Rules": [] } } }"""));

    // ---- #8 idempotencija / no-op v2 ----

    [Fact]
    public void NoOp_NaVecMigriranom_V2()
    {
        // Već ConditionRuleDef oblik (ima MaxArcDiameter, NEMA Threshold) → migracija ga NE dira.
        const string v2 = """{ "Technology": { "PathRules": { "Rules": [ { "MaxArcDiameter": 20, "FeedFactor": 0.6 } ] } } }""";
        var once = Migrate(v2);
        var rule = TechRules(once)[0]!.AsObject();
        rule["MaxArcDiameter"]!.GetValue<double>().ShouldBe(20);
        rule["FeedFactor"]!.GetValue<double>().ShouldBe(0.6);

        // Dvostruka migracija = jednostruka (idempotencija).
        var twice = Migration.Migrate(once).AsObject();
        TechRules(twice)[0]!["MaxArcDiameter"]!.GetValue<double>().ShouldBe(20);
    }

    // ---- A-8.2b.5: PathRules živi SVUGDJE gdje živi TechnologySettings (rekurzivni pronalazak) ----

    [Fact]
    public void MachineDefaultTechnology_Migrira()
    {
        // Profil stroja nosi DefaultTechnology → i tamo može biti legacy ruleset (uzrok crasha u A-8.3.4 smokeu).
        var root = Migrate($$"""
            { "Machine": { "Name": "EC300", "DefaultTechnology": { "PathRules": { "Rules": [ {{Legacy("SmallCircle", 20, 0.6)}} ] } } } }
            """);

        var rule = root["Machine"]!["DefaultTechnology"]!["PathRules"]!["Rules"]!.AsArray()[0]!.AsObject();
        rule["MaxArcDiameter"]!.GetValue<double>().ShouldBe(20);
        rule["Threshold"].ShouldBeNull();
    }

    [Fact]
    public void PartMachineDefaultTechnology_Migrira()
    {
        var root = Migrate($$"""
            { "Parts": [ { "Machine": { "DefaultTechnology": { "PathRules": { "Rules": [ {{Legacy("SharpCorner", 45, 0.7)}} ] } } } } ] }
            """);

        var rule = root["Parts"]!.AsArray()[0]!["Machine"]!["DefaultTechnology"]!["PathRules"]!["Rules"]!.AsArray()[0]!.AsObject();
        rule["MaxCornerAngleDeg"]!.GetValue<double>().ShouldBe(45);
    }

    [Fact]
    public void SviNositelji_UIstomDokumentu_Migriraju()
    {
        var root = Migrate($$"""
            {
              "Technology": { "PathRules": { "Rules": [ {{Legacy("SmallCircle", 10, 0.5)}} ] } },
              "Machine": { "DefaultTechnology": { "PathRules": { "Rules": [ {{Legacy("SmallHole", 8, 0.4)}} ] } } },
              "Parts": [
                { "Technology": { "PathRules": { "Rules": [ {{Legacy("SharpCorner", 30, 0.6)}} ] } },
                  "Machine": { "DefaultTechnology": { "PathRules": { "Rules": [ {{Legacy("SmallCircle", 12, 0.7)}} ] } } } }
              ]
            }
            """);

        TechRules(root)[0]!["MaxArcDiameter"]!.GetValue<double>().ShouldBe(10);
        root["Machine"]!["DefaultTechnology"]!["PathRules"]!["Rules"]!.AsArray()[0]!["MinSize"]!.GetValue<double>().ShouldBe(8);

        var part = root["Parts"]!.AsArray()[0]!;
        part["Technology"]!["PathRules"]!["Rules"]!.AsArray()[0]!["MaxCornerAngleDeg"]!.GetValue<double>().ShouldBe(30);
        part["Machine"]!["DefaultTechnology"]!["PathRules"]!["Rules"]!.AsArray()[0]!["MaxArcDiameter"]!.GetValue<double>().ShouldBe(12);
    }

    [Fact]
    public void MjesavinaLegacyIV2_UIstomDokumentu()
    {
        // Već migrirano pravilo (v2) ostaje netaknuto; legacy uz njega se migrira.
        var root = Migrate($$"""
            {
              "Technology": { "PathRules": { "Rules": [ { "MaxArcDiameter": 33, "FeedFactor": 0.9 }, {{Legacy("SmallHole", 15, 0.5)}} ] } }
            }
            """);

        TechRules(root)[0]!["MaxArcDiameter"]!.GetValue<double>().ShouldBe(33); // v2 netaknut
        TechRules(root)[0]!["FeedFactor"]!.GetValue<double>().ShouldBe(0.9);
        TechRules(root)[1]!["MinSize"]!.GetValue<double>().ShouldBe(15);        // legacy migriran
        TechRules(root)[1]!["Threshold"].ShouldBeNull();
    }

    [Fact]
    public void ObjektKojiNijeStrukturaPathRules_SeNeDira()
    {
        // Uvjet je STRUKTURNI: "PathRules" mora biti objekt s nizom "Rules". Sve drugo se ne dira.
        var root = Migrate("""{ "Nesto": { "PathRules": "tekst" }, "Drugo": { "PathRules": { "Rules": "nije-niz" } } }""");

        root["Nesto"]!["PathRules"]!.GetValue<string>().ShouldBe("tekst");
        root["Drugo"]!["PathRules"]!["Rules"]!.GetValue<string>().ShouldBe("nije-niz");
    }

    // ---- Ne mijenja ništa izvan PathRules ----

    [Fact]
    public void NeMijenja_SadrzajIzvanPathRules()
    {
        var root = Migrate($$"""
            {
              "Name": "Projekt",
              "Technology": { "KerfWidth": 2.0, "FeedRate": 1000, "PathRules": { "Rules": [ {{Legacy("SmallCircle", 20, 0.6)}} ] } },
              "Machine": { "Name": "EC300" }
            }
            """);

        root["Name"]!.GetValue<string>().ShouldBe("Projekt");
        root["Technology"]!["KerfWidth"]!.GetValue<double>().ShouldBe(2.0);
        root["Technology"]!["FeedRate"]!.GetValue<double>().ShouldBe(1000);
        root["Machine"]!["Name"]!.GetValue<string>().ShouldBe("EC300");
    }
}
