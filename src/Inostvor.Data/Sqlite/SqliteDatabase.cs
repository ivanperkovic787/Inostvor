using System.Text.Json.Nodes;
using Inostvor.Data.Project;
using Microsoft.Data.Sqlite;

namespace Inostvor.Data.Sqlite;

/// <summary>
/// Jedna otvorena SQLite konekcija + shema (ADR-005: SQLite je APLIKACIJSKA
/// razina — biblioteke profila/tehnologija, postavke, nedavni projekti;
/// korisnikov PROJEKT nikad ne živi samo ovdje). Jedna trajna konekcija
/// podržava i ":memory:" u testovima.
///
/// ADR-045 A-8.2b.4: <c>path_rule_sets</c> ima <c>format</c> diskriminator (1 = legacy PathRuleDef JSON,
/// 2 = ConditionRuleDef JSON). Na svakom otvaranju baze radi se EAGER migracija format=1 → 2 u JEDNOJ
/// transakciji, pa repozitorij nakon toga vidi ISKLJUČIVO v2 (bez content-sniffinga). Fail-fast: ako nakon
/// migracije postoji red s format ∉ {2}, otvaranje baze puca (ne nagađamo nepoznati format).
/// </summary>
internal sealed class SqliteDatabase : IDisposable
{
    public SqliteDatabase(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        Connection = new SqliteConnection(connectionString);
        Connection.Open();

        // Ako shema/migracija baci (npr. fail-fast na neočekivan format), NE ostavljaj otvorenu konekciju (lock/leak).
        try
        {
            EnsureSchema();
            MigratePathRulesToV2();
        }
        catch
        {
            Connection.Dispose();
            throw;
        }
    }

    public SqliteConnection Connection { get; }

    private void EnsureSchema()
    {
        using var command = Connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS schema_version (version INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS machine_profiles (
                id     TEXT PRIMARY KEY,
                name   TEXT NOT NULL,
                format INTEGER NOT NULL DEFAULT 2,
                json   TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS technologies (
                id     TEXT PRIMARY KEY,
                name   TEXT NOT NULL,
                format INTEGER NOT NULL DEFAULT 2,
                json   TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS path_rule_sets (
                id     TEXT PRIMARY KEY,
                name   TEXT NOT NULL,
                format INTEGER NOT NULL DEFAULT 2,
                json   TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS settings (
                key   TEXT PRIMARY KEY,
                value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS recent_projects (
                path      TEXT PRIMARY KEY,
                opened_at TEXT NOT NULL);
            INSERT INTO schema_version (version)
                SELECT 1 WHERE NOT EXISTS (SELECT 1 FROM schema_version);
            """;
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// ADR-045 A-8.2b.4/.5: EAGER migracija SVIH tablica koje mogu nositi <c>PathRules</c> — izravno
    /// (<c>path_rule_sets</c>) ili UGNIJEŽĐENO kroz <c>TechnologySettings</c> (<c>technologies</c>,
    /// <c>machine_profiles.DefaultTechnology</c>). Migracija postoji kao SCHEMA INVARIANT, neovisno o tome ima li
    /// danas legacy redaka (prazan <c>PathRules</c> = no-op). Sve u JEDNOJ transakciji PO TABLICI; bilo koja greška
    /// → rollback te tablice i fail-fast otvaranja baze (nikad „preskoči problematični red").
    /// </summary>
    private void MigratePathRulesToV2()
    {
        MigrateTableToV2("path_rule_sets");
        MigrateTableToV2("technologies");
        MigrateTableToV2("machine_profiles");
    }

    /// <summary>
    /// (1) Ako postojeća baza nema <c>format</c> kolonu, dodaje je (postojeći redovi → 1 = legacy). (2) U JEDNOJ
    /// transakciji migrira svaki format=1 red (legacy PathRuleDef JSON → ConditionRuleDef JSON; jedini authority je
    /// <see cref="PathRuleJsonMigration"/>) i postavlja format=2. (3) Fail-fast: nakon migracije NIJEDAN red ne
    /// smije imati format ≠ 2.
    /// </summary>
    private void MigrateTableToV2(string table)
    {
        if (!ColumnExists(table, "format"))
        {
            using var alter = Connection.CreateCommand();
            alter.CommandText = $"ALTER TABLE {table} ADD COLUMN format INTEGER NOT NULL DEFAULT 1";
            alter.ExecuteNonQuery();
        }

        using var transaction = Connection.BeginTransaction();

        var legacy = new List<(string Id, string Json)>();
        using (var select = Connection.CreateCommand())
        {
            select.Transaction = transaction;
            select.CommandText = $"SELECT id, json FROM {table} WHERE format = 1";
            using var reader = select.ExecuteReader();
            while (reader.Read())
            {
                legacy.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        foreach (var (id, json) in legacy)
        {
            var migratedJson = MigrateEntryJson(table, json); // neispravan JSON → iznimka → rollback (fail-fast)
            using var update = Connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = $"UPDATE {table} SET json = @json, format = 2 WHERE id = @id";
            update.Parameters.AddWithValue("@json", migratedJson);
            update.Parameters.AddWithValue("@id", id);
            update.ExecuteNonQuery();
        }

        // Fail-fast: repozitorij smije vidjeti ISKLJUČIVO v2. Nepoznat/neočekivan format (0/3/NULL/…) = prekid.
        using (var check = Connection.CreateCommand())
        {
            check.Transaction = transaction;
            check.CommandText = $"SELECT COUNT(*) FROM {table} WHERE format <> 2 OR format IS NULL";
            var unexpected = Convert.ToInt64(check.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
            if (unexpected > 0)
            {
                throw new InvalidDataException(
                    $"{table}: {unexpected} red(ova) s neočekivanim format-om (očekivano 2) — prekid otvaranja baze.");
            }
        }

        transaction.Commit();
    }

    // Migrira JEDAN spremljeni zapis: PathRuleSetEntry (Rules[] u korijenu) I/ILI ugniježđeni TechnologySettings.PathRules.
    private static string MigrateEntryJson(string table, string json)
    {
        var node = JsonNode.Parse(json)
            ?? throw new InvalidDataException($"{table}: neispravan JSON reda (null).");
        var entry = node.AsObject();
        PathRuleJsonMigration.MigrateStoredEntry(entry);
        return entry.ToJsonString(ProjectJson.Options);
    }

    private bool ColumnExists(string table, string column)
    {
        using var command = Connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({table})"; // table je interni literal (nema injection površine)
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public void Dispose() => Connection.Dispose();
}
