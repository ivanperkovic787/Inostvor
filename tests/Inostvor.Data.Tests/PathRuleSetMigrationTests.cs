using System.Globalization;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Data.Sqlite;
using Shouldly;
using Xunit;

namespace Inostvor.Data.Tests;

/// <summary>
/// ADR-045 A-8.2b.4: SQLite <c>path_rule_sets.format</c> diskriminator + EAGER migracija v1→v2 na otvaranju baze.
/// Testira se STVARNI upgrade put (file DB, ponovno otvaranje) + fail-fast/rollback. Migracija koristi jedini Core
/// authority (FromLegacy). Nakon migracije repozitorij vidi ISKLJUČIVO v2 (bez content-sniffinga).
/// </summary>
public sealed class PathRuleSetMigrationTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("inostvor_sqlmig_").FullName;
    private int _seq;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    // Pooling=False: bez toga Microsoft.Data.Sqlite zadrži handle datoteke u poolu i Dispose (brisanje temp dira) puca.
    private string NewDbPath() => $"Data Source={Path.Combine(_dir, $"lib_{_seq++}.db")};Pooling=False";

    // ---- helperi ----

    private static void Exec(SqliteDatabase db, string sql)
    {
        using var cmd = db.Connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static long Format(SqliteDatabase db, string id, string table = "path_rule_sets")
    {
        using var cmd = db.Connection.CreateCommand();
        cmd.CommandText = $"SELECT format FROM {table} WHERE id = @id";
        cmd.Parameters.AddWithValue("@id", id);
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    // Legacy PathRuleDef zapis — INVARIANT brojevi (na HR localeu bi 0.6 → 0,6 = neispravan JSON).
    private static string LegacyRule(string kind, double threshold, double factor, double before = 0, double after = 0, string scope = "All")
    {
        var ci = CultureInfo.InvariantCulture;
        return $$"""
            { "Kind": "{{kind}}", "Threshold": {{threshold.ToString(ci)}}, "FeedFactor": {{factor.ToString(ci)}},
              "DistanceBeforeMm": {{before.ToString(ci)}}, "DistanceAfterMm": {{after.ToString(ci)}}, "AppliesTo": "{{scope}}" }
            """;
    }

    private static string Entry(string id, string name, params string[] rules)
        => $$"""{ "Id": "{{id}}", "Name": "{{name}}", "Rules": [ {{string.Join(",", rules)}} ] }""";

    // Ubaci legacy (format=1) red u NOVU shemu (koja već ima format kolonu).
    private static string InsertLegacy(SqliteDatabase db, string name, params string[] rules)
    {
        var id = Guid.NewGuid().ToString("D");
        using var cmd = db.Connection.CreateCommand();
        cmd.CommandText = "INSERT INTO path_rule_sets (id, name, format, json) VALUES (@id, @name, 1, @json)";
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@name", name);
        cmd.Parameters.AddWithValue("@json", Entry(id, name, rules));
        cmd.ExecuteNonQuery();
        return id;
    }

    private static PathRuleSetRepository Repo(SqliteDatabase db) => new(db);

    // ---- Fresh DB ----

    [Fact]
    public void FreshBaza_ImaFormatKolonu_NoviSaveJeV2()
    {
        var conn = NewDbPath();
        using var db = new SqliteDatabase(conn);
        var repo = Repo(db);

        var entry = new PathRuleSetEntry { Name = "R", Rules = [new ConditionRuleDef { MaxArcDiameter = 20, FeedFactor = 0.6 }] };
        repo.Save(entry);

        Format(db, entry.Id.ToString("D")).ShouldBe(2); // Save eksplicitno piše format=2
        repo.GetAll().ShouldHaveSingleItem().Rules[0].MaxArcDiameter.ShouldBe(20);
    }

    // ---- Postojeća baza BEZ format kolone → ALTER + migracija ----

    [Fact]
    public void StaraBazaBezFormatKolone_DobijeFormat_IMigrira()
    {
        var conn = NewDbPath();
        string id;
        using (var db1 = new SqliteDatabase(conn))
        {
            // Simuliraj v1 bazu: STARA shema path_rule_sets (bez format kolone) + legacy red.
            Exec(db1, "DROP TABLE path_rule_sets");
            Exec(db1, "CREATE TABLE path_rule_sets (id TEXT PRIMARY KEY, name TEXT NOT NULL, json TEXT NOT NULL)");
            id = Guid.NewGuid().ToString("D");
            using var cmd = db1.Connection.CreateCommand();
            cmd.CommandText = "INSERT INTO path_rule_sets (id, name, json) VALUES (@id, @name, @json)";
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@name", "Legacy");
            cmd.Parameters.AddWithValue("@json", Entry(id, "Legacy", LegacyRule("SmallCircle", 20, 0.6)));
            cmd.ExecuteNonQuery();
        }

        using var db2 = new SqliteDatabase(conn); // EnsureSchema doda format (red→1), pa EAGER migracija →2
        Format(db2, id).ShouldBe(2);
        var loaded = Repo(db2).GetAll().ShouldHaveSingleItem();
        loaded.Rules.ShouldHaveSingleItem().MaxArcDiameter.ShouldBe(20);
        loaded.Rules[0].FeedFactor.ShouldBe(0.6);
    }

    // ---- Jedan / više / prazan ----

    [Fact]
    public void JedanLegacyRuleset_Migrira()
    {
        var conn = NewDbPath();
        string id;
        using (var db1 = new SqliteDatabase(conn))
        {
            id = InsertLegacy(db1, "R", LegacyRule("SmallCircle", 20, 0.6));
        }

        using var db2 = new SqliteDatabase(conn);
        Format(db2, id).ShouldBe(2);
        Repo(db2).GetAll().ShouldHaveSingleItem().Rules[0].MaxArcDiameter.ShouldBe(20);
    }

    [Fact]
    public void ViseLegacyRuleseta_SviMigriraju()
    {
        var conn = NewDbPath();
        using (var db1 = new SqliteDatabase(conn))
        {
            InsertLegacy(db1, "A", LegacyRule("SmallCircle", 10, 0.5));
            InsertLegacy(db1, "B", LegacyRule("SharpCorner", 45, 0.7));
            InsertLegacy(db1, "C", LegacyRule("SmallHole", 8, 0.6));
        }

        using var db2 = new SqliteDatabase(conn);
        Repo(db2).GetAll().Count.ShouldBe(3);

        using var count = db2.Connection.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM path_rule_sets WHERE format <> 2";
        Convert.ToInt64(count.ExecuteScalar(), CultureInfo.InvariantCulture).ShouldBe(0);
    }

    [Fact]
    public void PrazanLegacyRuleset_Migrira_NaV2()
    {
        var conn = NewDbPath();
        string id;
        using (var db1 = new SqliteDatabase(conn))
        {
            id = InsertLegacy(db1, "Prazan"); // bez pravila → Rules: []
        }

        using var db2 = new SqliteDatabase(conn);
        Format(db2, id).ShouldBe(2);
        Repo(db2).GetAll().ShouldHaveSingleItem().Rules.ShouldBeEmpty();
    }

    // ---- Svi legacy PathRuleKind + scope ----

    [Fact]
    public void SviLegacyKindovi_Mapiraju_PoAdr044()
    {
        var conn = NewDbPath();
        using (var db1 = new SqliteDatabase(conn))
        {
            InsertLegacy(db1, "Mix",
                LegacyRule("SmallCircle", 20, 0.6),
                LegacyRule("SharpCorner", 45, 0.7, before: 10, after: 8),
                LegacyRule("SmallHole", 12, 0.5),
                LegacyRule("SmallCircle", 15, 0.9, scope: "Hole"));
        }

        using var db2 = new SqliteDatabase(conn);
        var rules = Repo(db2).GetAll().ShouldHaveSingleItem().Rules;
        rules.Count.ShouldBe(4);

        rules[0].MaxArcDiameter.ShouldBe(20);                          // SmallCircle
        rules[1].MaxCornerAngleDeg.ShouldBe(45);                       // SharpCorner + distance
        rules[1].DistanceBeforeMm.ShouldBe(10);
        rules[1].DistanceAfterMm.ShouldBe(8);
        rules[2].Kind.ShouldBe(ContourKind.Hole);                      // SmallHole → Kind=Hole + MinSize
        rules[2].MinSize.ShouldBe(12);
        rules[3].MaxArcDiameter.ShouldBe(15);                          // scope Hole → Kind uvjet
        rules[3].Kind.ShouldBe(ContourKind.Hole);
    }

    // ---- Idempotencija / već v2 ----

    [Fact]
    public void DrugiOpen_NemaStoMigrirati_IdenticanRezultat()
    {
        var conn = NewDbPath();
        using (var db1 = new SqliteDatabase(conn))
        {
            InsertLegacy(db1, "R", LegacyRule("SmallCircle", 20, 0.6));
        }

        string jsonAfterFirst;
        using (var db2 = new SqliteDatabase(conn)) // migrira
        {
            using var read = db2.Connection.CreateCommand();
            read.CommandText = "SELECT json FROM path_rule_sets";
            jsonAfterFirst = (string)read.ExecuteScalar()!;
        }

        using var db3 = new SqliteDatabase(conn); // drugi open — ništa za migrirati
        using var read2 = db3.Connection.CreateCommand();
        read2.CommandText = "SELECT json FROM path_rule_sets";
        ((string)read2.ExecuteScalar()!).ShouldBe(jsonAfterFirst); // nepromijenjeno (idempotentno)
    }

    [Fact]
    public void VecV2Red_SeNeDira()
    {
        var conn = NewDbPath();
        using (var db1 = new SqliteDatabase(conn))
        {
            Repo(db1).Save(new PathRuleSetEntry { Name = "V2", Rules = [new ConditionRuleDef { MaxCornerAngleDeg = 30, FeedFactor = 0.4 }] });
        }

        using var db2 = new SqliteDatabase(conn);
        var loaded = Repo(db2).GetAll().ShouldHaveSingleItem();
        loaded.Rules[0].MaxCornerAngleDeg.ShouldBe(30);
        loaded.Rules[0].FeedFactor.ShouldBe(0.4);
    }

    // ---- A-8.2b.5: technologies / machine_profiles nose PathRules UGNIJEŽĐENO (TechnologySettings) ----

    // Legacy TechnologyEntry JSON: Settings.PathRules.Rules[] u starom obliku.
    private static string InsertLegacyTechnology(SqliteDatabase db, string name, string rule)
    {
        var id = Guid.NewGuid().ToString("D");
        using var cmd = db.Connection.CreateCommand();
        cmd.CommandText = "INSERT INTO technologies (id, name, format, json) VALUES (@id, @name, 1, @json)";
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@name", name);
        cmd.Parameters.AddWithValue("@json", $$"""
            { "Id": "{{id}}", "Name": "{{name}}", "Material": "S235", "ThicknessMm": 2,
              "Settings": { "KerfWidth": 1.5, "PathRules": { "Name": "R", "Rules": [ {{rule}} ] } } }
            """);
        cmd.ExecuteNonQuery();
        return id;
    }

    // Legacy MachineProfile JSON: DefaultTechnology.PathRules.Rules[] u starom obliku.
    private static string InsertLegacyMachine(SqliteDatabase db, string name, string rule)
    {
        var id = Guid.NewGuid().ToString("D");
        using var cmd = db.Connection.CreateCommand();
        cmd.CommandText = "INSERT INTO machine_profiles (id, name, format, json) VALUES (@id, @name, 1, @json)";
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@name", name);
        cmd.Parameters.AddWithValue("@json", $$"""
            { "Id": "{{id}}", "Name": "{{name}}", "PostProcessorId": "inostvor.post.mach3",
              "DefaultTechnology": { "KerfWidth": 1.4, "PathRules": { "Rules": [ {{rule}} ] } } }
            """);
        cmd.ExecuteNonQuery();
        return id;
    }

    [Fact]
    public void LegacyTehnologija_Migrira_IGetAllRadi()
    {
        var conn = NewDbPath();
        using (var db1 = new SqliteDatabase(conn))
        {
            InsertLegacyTechnology(db1, "Steel 2 mm", LegacyRule("SmallCircle", 20, 0.6));
        }

        using var db2 = new SqliteDatabase(conn);

        // Ovo je točno scenarij koji je pucao u A-8.3.4 smokeu (JsonException na Settings.PathRules.Rules[0].Kind).
        var loaded = new TechnologyRepository(db2).GetAll().ShouldHaveSingleItem();
        loaded.Name.ShouldBe("Steel 2 mm");
        loaded.Settings.KerfWidth.ShouldBe(1.5);            // ostatak tehnologije netaknut
        loaded.Settings.PathRules.Rules.ShouldHaveSingleItem().MaxArcDiameter.ShouldBe(20);
    }

    [Fact]
    public void LegacyProfilStroja_Migrira_IGetAllRadi()
    {
        var conn = NewDbPath();
        using (var db1 = new SqliteDatabase(conn))
        {
            InsertLegacyMachine(db1, "EC300", LegacyRule("SmallHole", 12, 0.5));
        }

        using var db2 = new SqliteDatabase(conn);

        var loaded = new MachineProfileRepository(db2).GetAll().ShouldHaveSingleItem();
        loaded.Name.ShouldBe("EC300");
        loaded.DefaultTechnology.KerfWidth.ShouldBe(1.4);
        var rule = loaded.DefaultTechnology.PathRules.Rules.ShouldHaveSingleItem();
        rule.Kind.ShouldBe(ContourKind.Hole);
        rule.MinSize.ShouldBe(12);
    }

    [Fact]
    public void ObjeTablice_IstodobnoLegacy_ObjeMigriraju()
    {
        var conn = NewDbPath();
        using (var db1 = new SqliteDatabase(conn))
        {
            InsertLegacyTechnology(db1, "T", LegacyRule("SharpCorner", 45, 0.7));
            InsertLegacyMachine(db1, "M", LegacyRule("SmallCircle", 18, 0.8));
            InsertLegacy(db1, "R", LegacyRule("SmallHole", 9, 0.4)); // + path_rule_sets
        }

        using var db2 = new SqliteDatabase(conn);

        new TechnologyRepository(db2).GetAll().ShouldHaveSingleItem()
            .Settings.PathRules.Rules[0].MaxCornerAngleDeg.ShouldBe(45);
        new MachineProfileRepository(db2).GetAll().ShouldHaveSingleItem()
            .DefaultTechnology.PathRules.Rules[0].MaxArcDiameter.ShouldBe(18);
        Repo(db2).GetAll().ShouldHaveSingleItem().Rules[0].MinSize.ShouldBe(9);

        foreach (var table in new[] { "technologies", "machine_profiles", "path_rule_sets" })
        {
            using var count = db2.Connection.CreateCommand();
            count.CommandText = $"SELECT COUNT(*) FROM {table} WHERE format <> 2";
            Convert.ToInt64(count.ExecuteScalar(), CultureInfo.InvariantCulture).ShouldBe(0);
        }
    }

    [Fact]
    public void TehnologijaBezPathRules_JeNoOp()
    {
        var conn = NewDbPath();
        string id;
        using (var db1 = new SqliteDatabase(conn))
        {
            id = Guid.NewGuid().ToString("D");
            using var cmd = db1.Connection.CreateCommand();
            cmd.CommandText = "INSERT INTO technologies (id, name, format, json) VALUES (@id, 'T', 1, @json)";
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@json", $$"""{ "Id": "{{id}}", "Name": "T", "Settings": { "KerfWidth": 1.2 } }""");
            cmd.ExecuteNonQuery();
        }

        using var db2 = new SqliteDatabase(conn);
        Format(db2, id, "technologies").ShouldBe(2); // migracija postoji kao invariant; prazan PathRules = no-op
        new TechnologyRepository(db2).GetAll().ShouldHaveSingleItem().Settings.PathRules.IsEmpty.ShouldBeTrue();
    }

    [Fact]
    public void StaraTablicaTehnologijaBezFormatKolone_DobijeFormat_IMigrira()
    {
        var conn = NewDbPath();
        string id;
        using (var db1 = new SqliteDatabase(conn))
        {
            Exec(db1, "DROP TABLE technologies");
            Exec(db1, "CREATE TABLE technologies (id TEXT PRIMARY KEY, name TEXT NOT NULL, json TEXT NOT NULL)");
            id = Guid.NewGuid().ToString("D");
            using var cmd = db1.Connection.CreateCommand();
            cmd.CommandText = "INSERT INTO technologies (id, name, json) VALUES (@id, 'Legacy', @json)";
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@json", $$"""
                { "Id": "{{id}}", "Name": "Legacy",
                  "Settings": { "PathRules": { "Rules": [ {{LegacyRule("SmallCircle", 25, 0.6)}} ] } } }
                """);
            cmd.ExecuteNonQuery();
        }

        using var db2 = new SqliteDatabase(conn);
        Format(db2, id, "technologies").ShouldBe(2);
        new TechnologyRepository(db2).GetAll().ShouldHaveSingleItem()
            .Settings.PathRules.Rules[0].MaxArcDiameter.ShouldBe(25);
    }

    [Fact]
    public void NepoznatFormat_UTehnologijama_FailFast()
    {
        var conn = NewDbPath();
        using var inspector = new SqliteDatabase(conn);
        using (var cmd = inspector.Connection.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO technologies (id, name, format, json) VALUES ('x', 'T', 3, '{}')";
            cmd.ExecuteNonQuery();
        }

        Should.Throw<Exception>(() =>
        {
            using var db2 = new SqliteDatabase(conn);
        });
    }

    // ---- Rollback: neispravan legacy red → cijela transakcija rollback ----

    [Fact]
    public void NeispravanLegacyRed_Rollback_DobarRedOstajeV1()
    {
        var conn = NewDbPath();
        using var inspector = new SqliteDatabase(conn); // ostaje otvoren kao promatrač

        var goodId = InsertLegacy(inspector, "Dobar", LegacyRule("SmallCircle", 20, 0.6));

        // Neispravan JSON u format=1 redu → migracija baca → rollback.
        var badId = Guid.NewGuid().ToString("D");
        using (var cmd = inspector.Connection.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO path_rule_sets (id, name, format, json) VALUES (@id, 'Lom', 1, '{ neispravan')";
            cmd.Parameters.AddWithValue("@id", badId);
            cmd.ExecuteNonQuery();
        }

        Should.Throw<Exception>(() =>
        {
            using var db2 = new SqliteDatabase(conn);
        });

        // Atomarnost: DOBAR red NIJE napola migriran — ostaje format=1 (transakcija se rollbackala).
        Format(inspector, goodId).ShouldBe(1);
        Format(inspector, badId).ShouldBe(1);
    }
}
