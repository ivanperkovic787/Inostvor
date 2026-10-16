using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Inostvor.Import.NetDxf;
using Shouldly;
using Xunit;

namespace Inostvor.Import.Common.Tests;

/// <summary>
/// R3 P-B0 (docs/design/R3-DWG-PLAN.md §12.5, §12.8): KARAKTERIZACIJA današnjeg DXF izlaza za uzorke periodičnih
/// splineova i cjelovitost fiksnih referenci. Ne tvrdi da je današnji izlaz ispravan (S1 se danas odbija) — samo ga
/// zaključava, da P-B ne promijeni ništa nenamjerno, a P-C promijeni samo ono što je izričito najavljeno.
/// <para>Snimka: <c>tests/TestData/References/R3/dxf-characterization.json</c>. Prvo snimanje: varijabla okoline
/// <c>INOSTVOR_R3_CHAR_RECORD=1</c> — test zapiše snimku i namjerno PADNE (nikad tihi blagoslov); zatim se pokreće bez
/// varijable.</para>
/// </summary>
public sealed class R3PeriodicCharacterizationTests
{
    private const string RecordVariable = "INOSTVOR_R3_CHAR_RECORD";

    // R3 P-C (§12.16): snimanje SAMO navedenih uzoraka (zarez); ostali blokovi preuzimaju se iz postojeće snimke bez izmjene.
    private const string RecordOnlyVariable = "INOSTVOR_R3_CHAR_RECORD_ONLY";
    private static readonly string[] DxfSamples = ["S1_Closed", "S1_Coincident_open", "S2_rational", "S3_periodic_deg2"];
    private static readonly string[] ReferenceSamples = ["S1_Closed", "S2_rational", "S3_periodic_deg2"];

    // CA1869: jedna instanca opcija za sve serijalizacije.
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private static string Root => Acis.AcisRegionReaderTests.RepoRoot();

    private static string SampleFolder => Path.Combine(Root, "tests", "TestData", "ByVendor", "dwg dopuna");

    private static string ReferenceFolder => Path.Combine(Root, "tests", "TestData", "References", "R3");

    [Fact]
    public void R3PB0_DanasnjiDxfIzlaz_JednakSnimci()
    {
        var current = new SortedDictionary<string, object>(StringComparer.Ordinal);
        foreach (var name in DxfSamples)
        {
            var import = new NetDxfImporter().Import(Path.Combine(SampleFolder, name + ".dxf"));
            var segments = import.Entities.SelectMany(e => e.Segments.Select(s => string.Create(
                CultureInfo.InvariantCulture,
                $"{e.SourceType}|{e.Handle}|{s.GetType().Name}|{s.StartPoint.X:R}|{s.StartPoint.Y:R}|{s.EndPoint.X:R}|{s.EndPoint.Y:R}|{s.Length:R}|{s.PointAt(0.5).X:R}|{s.PointAt(0.5).Y:R}")))
                .ToList();
            current[name] = new SortedDictionary<string, object>(StringComparer.Ordinal)
            {
                ["success"] = import.Success,
                ["entities"] = import.Entities.Count,
                ["segments"] = segments.Count,
                ["segmentsSha256"] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", segments)))),
                ["warnings"] = import.Warnings.Select(w => w.Code + " | " + w.Message + " | " + w.Handle).ToList(),
            };
        }

        var snapshot = Path.Combine(ReferenceFolder, "dxf-characterization.json");
        var only = Environment.GetEnvironmentVariable(RecordOnlyVariable);
        if (Environment.GetEnvironmentVariable(RecordVariable) == "1" && !string.IsNullOrWhiteSpace(only) && File.Exists(snapshot))
        {
            var keep = only.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
            using var existing = JsonDocument.Parse(File.ReadAllText(snapshot));
            foreach (var entry in existing.RootElement.EnumerateObject().Where(e => !keep.Contains(e.Name)))
            {
                current[entry.Name] = entry.Value.Clone();
            }
        }

        var json = JsonSerializer.Serialize(current, Indented).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
        if (Environment.GetEnvironmentVariable(RecordVariable) == "1")
        {
            File.WriteAllText(snapshot, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            Assert.Fail("Snimka zapisana (" + snapshot + "). Pokreni ponovno BEZ " + RecordVariable + ".");
        }

        File.Exists(snapshot).ShouldBeTrue("Snimka ne postoji: " + snapshot);
        json.ShouldBe(File.ReadAllText(snapshot).Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [Fact]
    public void R3PB0_Reference_IzIstihUzoraka()
    {
        using var refs = JsonDocument.Parse(File.ReadAllText(Path.Combine(ReferenceFolder, "periodic-refs.json")));
        using var dwg = JsonDocument.Parse(File.ReadAllText(Path.Combine(ReferenceFolder, "periodic-dwg-raw.json")));
        foreach (var name in ReferenceSamples)
        {
            var r = refs.RootElement.GetProperty("samples").GetProperty(name);
            r.GetProperty("dxfSha256").GetString().ShouldBe(Sha(Path.Combine(SampleFolder, name + ".dxf")), name + " DXF");
            r.GetProperty("dwgSha256").GetString().ShouldBe(Sha(Path.Combine(SampleFolder, name + ".dwg")), name + " DWG (reference)");
            r.GetProperty("raw").GetProperty("verifiedAgainstDxfText").GetBoolean().ShouldBeTrue(name);
            dwg.RootElement.GetProperty("samples").GetProperty(name).GetProperty("dwgSha256").GetString()
                .ShouldBe(Sha(Path.Combine(SampleFolder, name + ".dwg")), name + " DWG (fikstura)");
        }
    }

    private static string Sha(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
