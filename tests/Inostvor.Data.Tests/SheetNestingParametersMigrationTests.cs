using System.IO.Compression;
using System.Text.Json.Nodes;
using Inostvor.Core.Model.Project;
using Inostvor.Data.Project;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Data.Tests;

/// <summary>
/// N6.0 (<c>docs/design/N6-0-MINIPLAN-MARGINE.md</c>): migracija v2 → v3 — margina i razmak prelaze s profila posla na
/// lim. Prazan i popunjen lim dobivaju vrijednosti profila (izvor <c>Fallback</c>); identitet lima, placementi,
/// redoslijed rezanja i nul-točka ostaju netaknuti; ponovno spremanje (v3) i učitavanje ništa ne gubi.
/// </summary>
public sealed class SheetNestingParametersMigrationTests : IDisposable
{
    private const string PrazanLimId = "aaaaaaaa-0000-0000-0000-000000000001";
    private const string PuniLimId = "aaaaaaaa-0000-0000-0000-000000000002";
    private const string ZalihaId = "11111111-1111-1111-1111-111111111111";
    private const string StrojId = "55555555-5555-5555-5555-555555555555";
    private const string KomadA = "bbbbbbbb-0000-0000-0000-000000000001";
    private const string KomadB = "bbbbbbbb-0000-0000-0000-000000000002";
    private const string KomadC = "bbbbbbbb-0000-0000-0000-000000000003";

    private readonly string _dir = Directory.CreateTempSubdirectory("inostvor_n60_").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public async Task StariV2_PrazanIPopunjenLim_DobivajuVrijednostiProfila_SveOstaloNetaknuto()
    {
        var path = await StariV2("stari.ino", profil: """{ "Name": "Zadani", "MarginFromEdge": 12, "SpacingBetweenParts": 7 }""");

        var loaded = await Lanac().LoadAsync(path);

        loaded.FormatVersion.ShouldBe(3);
        ProvjeriLimove(loaded.Document, margina: 12.0, razmak: 7.0);
    }

    [Fact]
    public async Task StariV2_BezProfila_ZadaneVrijednosti10i5()
    {
        var path = await StariV2("bez_profila.ino", profil: null);

        var loaded = await Lanac().LoadAsync(path);

        ProvjeriLimove(loaded.Document, margina: 10.0, razmak: 5.0);
    }

    /// <summary>Mali gate N6.0: stari v2 → spremi kao v3 → ponovno otvori (bez migracija) → sve isto.</summary>
    [Fact]
    public async Task StariV2_SpremiKaoV3_PonovnoOtvori_SveSacuvano()
    {
        var path = await StariV2("stari.ino", profil: """{ "Name": "Zadani", "MarginFromEdge": 12, "SpacingBetweenParts": 7 }""");
        var migriran = (await Lanac().LoadAsync(path)).Document;

        var v3 = Path.Combine(_dir, "v3.ino");
        await new ProjectStore([]).SaveAsync(migriran, v3);
        var ponovno = await new ProjectStore([]).LoadAsync(v3);

        ponovno.FormatVersion.ShouldBe(3);
        ProvjeriLimove(ponovno.Document, margina: 12.0, razmak: 7.0);
    }

    [Fact]
    public async Task V3_VrijednostiIIzvorLima_PrezivljavajuSpremanje()
    {
        var lim = new NestedSheet
        {
            SheetStockId = Guid.NewGuid(),
            EdgeMarginMm = 15.5,
            EdgeMarginSource = NestingValueSource.Manual,
            PartSpacingMm = 3.0,
            PartSpacingSource = NestingValueSource.Technology,
        };
        var doc = new ProjectDocument { Name = "V3", NestingLayout = new NestingLayout { Sheets = [lim] } };
        var path = Path.Combine(_dir, "v3_izvor.ino");

        await new ProjectStore([]).SaveAsync(doc, path);
        var ucitan = (await new ProjectStore([]).LoadAsync(path)).Document.NestingLayout!.Sheets.ShouldHaveSingleItem();

        ucitan.EdgeMarginMm.ShouldBe(15.5);
        ucitan.EdgeMarginSource.ShouldBe(NestingValueSource.Manual);
        ucitan.PartSpacingMm.ShouldBe(3.0);
        ucitan.PartSpacingSource.ShouldBe(NestingValueSource.Technology);
    }

    [Fact]
    public void Migracija_PostojecaPoljaLima_NeDira()
    {
        var node = JsonNode.Parse("""
            {
              "NestingProfile": { "MarginFromEdge": 12, "SpacingBetweenParts": 7 },
              "NestingLayout": { "Sheets": [ { "EdgeMarginMm": 20, "EdgeMarginSource": "Manual", "PartSpacingMm": 2, "PartSpacingSource": "Technology" } ] }
            }
            """)!;

        var lim = new SheetNestingParametersV2ToV3Migration().Migrate(node)["NestingLayout"]!["Sheets"]![0]!;

        lim["EdgeMarginMm"]!.GetValue<double>().ShouldBe(20.0);
        lim["EdgeMarginSource"]!.GetValue<string>().ShouldBe("Manual");
        lim["PartSpacingMm"]!.GetValue<double>().ShouldBe(2.0);
        lim["PartSpacingSource"]!.GetValue<string>().ShouldBe("Technology");
    }

    [Fact]
    public void Migracija_BezRasporeda_NoOp()
    {
        var node = JsonNode.Parse("""{ "Name": "Bez rasporeda" }""")!;

        var izlaz = new SheetNestingParametersV2ToV3Migration().Migrate(node);

        izlaz.ToJsonString().ShouldBe("""{"Name":"Bez rasporeda"}""");
    }

    // ---- Pomoćno ------------------------------------------------------------------------------------------------

    private static ProjectStore Lanac()
        => new([new PathRulesV1ToV2Migration(), new SheetNestingParametersV2ToV3Migration()]);

    private static void ProvjeriLimove(ProjectDocument doc, double margina, double razmak)
    {
        var limovi = doc.NestingLayout.ShouldNotBeNull().Sheets;
        limovi.Count.ShouldBe(2);

        foreach (var lim in limovi)
        {
            lim.EdgeMarginMm.ShouldBe(margina);
            lim.EdgeMarginSource.ShouldBe(NestingValueSource.Fallback);
            lim.PartSpacingMm.ShouldBe(razmak);
            lim.PartSpacingSource.ShouldBe(NestingValueSource.Fallback);
            lim.SheetStockId.ShouldBe(Guid.Parse(ZalihaId));
            lim.MachineId.ShouldBe(Guid.Parse(StrojId));
        }

        var prazan = limovi[0];
        prazan.Id.ShouldBe(Guid.Parse(PrazanLimId));
        prazan.Placements.ShouldBeEmpty();
        prazan.WorkOrigin.ShouldBe(new Point2(100.0, 50.0));

        var pun = limovi[1];
        pun.Id.ShouldBe(Guid.Parse(PuniLimId));
        pun.WorkOrigin.ShouldBe(new Point2(-20.0, 30.0));
        pun.CutOrderStrategyId.ShouldBe("nearest-neighbor");
        pun.Placements.Select(p => p.Id).ShouldBe([Guid.Parse(KomadC), Guid.Parse(KomadA), Guid.Parse(KomadB)]);   // redoslijed rezanja
        pun.Placements.Select(p => p.Position.X).ShouldBe([500.0, 0.0, 250.0]);
        pun.Placements.Select(p => p.RotationDegrees).ShouldBe([90.0, 0.0, 0.0]);
        pun.Placements[1].LockedByUser.ShouldBeTrue();
    }

    private async Task<string> StariV2(string ime, string? profil)
    {
        var profilJson = profil is null ? "" : $"\"NestingProfile\": {profil},";
        var path = Path.Combine(_dir, ime);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        await using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
        {
            await w.WriteAsync("""{ "formatVersion": 2 }""");
        }

        await using (var w = new StreamWriter(zip.CreateEntry("project.json").Open()))
        {
            await w.WriteAsync($$"""
                {
                  "Name": "Stari v2",
                  {{profilJson}}
                  "NestingLayout": {
                    "Sheets": [
                      { "Id": "{{PrazanLimId}}", "SheetStockId": "{{ZalihaId}}", "MachineId": "{{StrojId}}", "WorkOrigin": { "X": 100, "Y": 50 } },
                      {
                        "Id": "{{PuniLimId}}", "SheetStockId": "{{ZalihaId}}", "MachineId": "{{StrojId}}",
                        "WorkOrigin": { "X": -20, "Y": 30 }, "CutOrderStrategyId": "nearest-neighbor",
                        "Placements": [
                          { "Id": "{{KomadC}}", "PartId": "22222222-2222-2222-2222-222222222222", "SheetId": "{{PuniLimId}}", "Position": { "X": 500, "Y": 0 }, "RotationDegrees": 90 },
                          { "Id": "{{KomadA}}", "PartId": "22222222-2222-2222-2222-222222222222", "SheetId": "{{PuniLimId}}", "Position": { "X": 0, "Y": 0 }, "LockedByUser": true },
                          { "Id": "{{KomadB}}", "PartId": "44444444-4444-4444-4444-444444444444", "SheetId": "{{PuniLimId}}", "Position": { "X": 250, "Y": 0 } }
                        ]
                      }
                    ]
                  }
                }
                """);
        }

        return path;
    }
}
