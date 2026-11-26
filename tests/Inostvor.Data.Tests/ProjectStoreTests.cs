using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Data.Project;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Data.Tests;

public sealed class ProjectStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("inostvor_test_").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string WriteFakeDxf(string name, string content = "0\nSECTION\n0\nEOF\n")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static ProjectDocument Document(string dxfPath) => new()
    {
        Name = "Testni projekt",
        DxfSources = [ProjectDxfSource.Create(Path.GetFileName(dxfPath), dxfPath, CacheKey.HashFile(dxfPath))],
        Technology = TechnologySettings.Default with { KerfWidth = 1.7, CutOrderStrategyId = "nearest-neighbor" },
        Machine = new MachineProfile
        {
            Name = "EC300 Plasma (900x1200)",
            PostProcessorId = "inostvor.post.ec300",
            Manufacturer = "DIY",
            Capabilities = [MachineCapability.FloatingHead],
            TableWidth = 900,
            TableHeight = 1200,
        },
        SimulationTimeSeconds = 12.5,
        SimulationSpeed = 2.0,
    };

    [Fact]
    public async Task RoundTrip_DokumentIDxfBajtoviOcuvani()
    {
        var dxf = WriteFakeDxf("ploca.dxf", "ORIGINALNI DXF SADRZAJ 123");
        var path = Path.Combine(_dir, "projekt.ino");
        var store = new ProjectStore([]);

        await store.SaveAsync(Document(dxf), path);
        var loaded = await store.LoadAsync(path);

        loaded.FormatVersion.ShouldBe(3); // N6.0: tekući format je v3 (margina / razmak na limu)
        var doc = loaded.Document;
        doc.Name.ShouldBe("Testni projekt");
        doc.Technology.KerfWidth.ShouldBe(1.7);
        doc.Technology.CutOrderStrategyId.ShouldBe("nearest-neighbor");
        doc.Machine.Name.ShouldBe("EC300 Plasma (900x1200)");
        doc.Machine.Manufacturer.ShouldBe("DIY");
        doc.SimulationTimeSeconds.ShouldBe(12.5);

        var extracted = doc.DxfSources.ShouldHaveSingleItem();
        File.ReadAllText(extracted.SourcePath).ShouldBe("ORIGINALNI DXF SADRZAJ 123");
    }

    [Fact]
    public async Task RoundTrip_PausePolicy_Ocuvana()
    {
        // ADR-027: politika operaterske pauze putuje s projektom (Job/Project razina).
        var dxf = WriteFakeDxf("pauza.dxf");
        var path = Path.Combine(_dir, "pauza.ino");
        var store = new ProjectStore([]);
        var doc = Document(dxf) with { Pause = new PausePolicy { Enabled = true, IntervalMinutes = 7.5 } };

        await store.SaveAsync(doc, path);
        var loaded = (await store.LoadAsync(path)).Document;

        loaded.Pause.Enabled.ShouldBeTrue();
        loaded.Pause.IntervalMinutes.ShouldBe(7.5);
    }

    [Fact]
    public async Task RoundTrip_DioBezTehnologije_OstajeNull_STehnologijomSacuvana()
    {
        // ADR-016: dio može biti bez tehnologije (null) — round-trip ga čuva takvim;
        // dio s tehnologijom (stari projekti) i dalje se učitava s parametrima.
        var dxf = WriteFakeDxf("parts.dxf");
        var doc = Document(dxf) with
        {
            Parts =
            [
                new Part { Name = "Sirovi", Source = PartSource.FromShape("x", new Dictionary<string, double>()) },
                new Part
                {
                    Name = "S tehnologijom",
                    Source = PartSource.FromShape("y", new Dictionary<string, double>()),
                    Technology = TechnologySettings.Default with { KerfWidth = 2.2 },
                },
            ],
        };
        var path = Path.Combine(_dir, "parts.ino");
        var store = new ProjectStore([]);

        await store.SaveAsync(doc, path);
        var loaded = (await store.LoadAsync(path)).Document;

        loaded.Parts.Single(p => p.Name == "Sirovi").Technology.ShouldBeNull();
        loaded.Parts.Single(p => p.Name == "S tehnologijom").Technology
            .ShouldNotBeNull().KerfWidth.ShouldBe(2.2);
    }

    /// <summary>
    /// N3: REDOSLIJED placementa je autoritet redoslijeda rezanja, pa mora preživjeti Save/Open TOČNO takav
    /// kakav jest.
    ///
    /// Zašto zaseban test: svi dotadašnji round-trip testovi imali su JEDAN placement, pa bi promjena poretka
    /// prošla neprimijećeno. To je rupa koju je pronašao inventar N3, a ne neuspjeli test.
    /// </summary>
    [Fact]
    public async Task RoundTrip_RedoslijedPlacementa_Ocuvan()
    {
        var dxf = WriteFakeDxf("order.dxf");
        var sheetId = Guid.NewGuid();
        var partId = Guid.NewGuid();

        Placement At(double x) => new()
        {
            PartId = partId,
            SheetId = sheetId,
            Position = new Point2(x, 0),
            BoundingBox = new Aabb(x, 0, x + 10, 10),
        };

        // Namjerno NE po X koordinati: da se vidi da se čuva zadani poredak, a ne neki izvedeni.
        var first = At(300);
        var second = At(100);
        var third = At(200);

        var doc = Document(dxf) with
        {
            NestingLayout = new NestingLayout
            {
                Sheets =
                [
                    new NestedSheet { Id = sheetId, SheetStockId = Guid.NewGuid(), Placements = [first, second, third] },
                ],
            },
        };

        var path = Path.Combine(_dir, "order.ino");
        var store = new ProjectStore([]);

        await store.SaveAsync(doc, path);
        var loaded = (await store.LoadAsync(path)).Document;

        loaded.NestingLayout!.Sheets.ShouldHaveSingleItem().Placements
            .Select(p => p.Id)
            .ShouldBe(new[] { first.Id, second.Id, third.Id });
    }

    [Fact]
    public async Task RoundTrip_NestingLayout_PersistiranKaoOdluka()
    {
        // ADR-011: nesting raspored je korisnička ODLUKA — reproducira se identično, uklj.
        // LockedByUser i Aabb (kroz AabbJsonConverter u ProjectJson.Options).
        var dxf = WriteFakeDxf("c.dxf");
        var partId = Guid.NewGuid();
        var sheetId = Guid.NewGuid();
        var placement = new Placement
        {
            PartId = partId,
            SheetId = sheetId,
            Position = new Point2(120, 60),
            RotationDegrees = 90,
            Mirror = MirrorMode.Horizontal,
            BoundingBox = new Aabb(120, 60, 220, 110),
            LockedByUser = true,
        };
        var doc = Document(dxf) with
        {
            NestingProfile = NestingProfile.Default with { MarginFromEdge = 12 },
            NestingLayout = new NestingLayout
            {
                NestingProfileId = Guid.NewGuid(),
                Sheets =
                [
                    // N2c (odluka A1): lim iz zalihe NE nosi kopiju dimenzija — one se razrješavaju iz
                    // `SheetStock` kroz `NestedSheetSize.Resolve`. Round-trip zato mora raditi i BEZ njih.
                    new NestedSheet
                    {
                        Id = sheetId, SheetStockId = Guid.NewGuid(),
                        Utilization = 0.42, Placements = [placement],
                    },
                ],
            },
        };
        var path = Path.Combine(_dir, "nest.ino");
        var store = new ProjectStore([]);

        await store.SaveAsync(doc, path);
        var loaded = (await store.LoadAsync(path)).Document;

        loaded.NestingProfile.MarginFromEdge.ShouldBe(12);
        loaded.NestingProfile.StrategyId.ShouldBe("inostvor.nesting.shelf");
        loaded.NestingLayout.ShouldNotBeNull();

        var sheet = loaded.NestingLayout!.Sheets.ShouldHaveSingleItem();
        sheet.Utilization.ShouldBe(0.42);
        sheet.Id.ShouldBe(sheetId);
        sheet.Width.ShouldBe(0.0);  // nije zapisano jer se ne koristi za lim iz zalihe

        var p = sheet.Placements.ShouldHaveSingleItem();
        p.PartId.ShouldBe(partId);
        p.LockedByUser.ShouldBeTrue();
        p.RotationDegrees.ShouldBe(90);
        p.Mirror.ShouldBe(MirrorMode.Horizontal);
        p.Position.X.ShouldBe(120);
        p.BoundingBox.MinY.ShouldBe(60);
        p.BoundingBox.Width.ShouldBe(100); // 220 - 120, Aabb round-trip
    }

    [Fact]
    public async Task RoundTrip_CutOrderStrategyId_IRedPrezive()
    {
        // N4c: red rezanja je MATERIJALIZIRAN u Placements i sprema se točno takav. Oznaka strategije putuje
        // uz njega kao trag za sučelje — ali red se pri učitavanju NE preračunava iz nje.
        var dxf = WriteFakeDxf("n4c.dxf");
        var sheetId = Guid.NewGuid();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var third = Guid.NewGuid();

        Placement At(Guid partId, double x) => new()
        {
            PartId = partId,
            SheetId = sheetId,
            Position = new Point2(x, 0),
            BoundingBox = new Aabb(x, 0, x + 100, 100),
        };

        var doc = Document(dxf) with
        {
            NestingLayout = new NestingLayout
            {
                Sheets =
                [
                    new NestedSheet
                    {
                        Id = sheetId,
                        SheetStockId = Guid.NewGuid(),
                        CutOrderStrategyId = "zig-zag",

                        // NAMJERNO nije sortirano po X: da učitavanje ikad presloži red, ovo bi ispalo rastuće.
                        Placements = [At(third, 500), At(first, 0), At(second, 250)],
                    },
                ],
            },
        };
        var path = Path.Combine(_dir, "n4c.ino");
        var store = new ProjectStore([]);

        await store.SaveAsync(doc, path);
        var loaded = (await store.LoadAsync(path)).Document;

        var sheet = loaded.NestingLayout!.Sheets.ShouldHaveSingleItem();
        sheet.CutOrderStrategyId.ShouldBe("zig-zag");
        sheet.Placements.Select(p => p.PartId).ShouldBe([third, first, second]);
        sheet.Placements.Select(p => p.Position.X).ShouldBe([500.0, 0.0, 250.0]);
    }

    [Fact]
    public async Task RoundTrip_WorkOrigin_Prezivi()
    {
        // C: nul-točka lima je korisnička odluka o tome gdje je X0 Y0 na fizičkom limu — mora se vratiti
        // točno takva, jer o njoj ovisi svaki G-kod generiran iz tog rasporeda.
        var dxf = WriteFakeDxf("nula.dxf");
        var doc = Document(dxf) with
        {
            NestingLayout = new NestingLayout
            {
                Sheets =
                [
                    new NestedSheet
                    {
                        SheetStockId = Guid.NewGuid(),
                        WorkOrigin = new Point2(250, 300),
                    },
                ],
            },
        };
        var path = Path.Combine(_dir, "nula.ino");
        var store = new ProjectStore([]);

        await store.SaveAsync(doc, path);
        var loaded = (await store.LoadAsync(path)).Document;

        var sheet = loaded.NestingLayout!.Sheets.ShouldHaveSingleItem();
        sheet.WorkOrigin.X.ShouldBe(250.0);
        sheet.WorkOrigin.Y.ShouldBe(300.0);
    }

    [Fact]
    public async Task StariProjekt_BezWorkOrigin_UcitaIshodiste()
    {
        // Kompatibilnost unatrag: raspored spremljen prije C nema to polje. Nula tada pada na kut lima —
        // isto ponašanje koje je i vrijedilo, pa stari projekti daju isti G-kod kao i dosad.
        var path = Path.Combine(_dir, "bez_nule.ino");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            await using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
            {
                await w.WriteAsync("""{ "formatVersion": 2 }""");
            }

            await using (var w = new StreamWriter(zip.CreateEntry("project.json").Open()))
            {
                await w.WriteAsync("""
                    {
                      "Name": "Stari raspored",
                      "NestingLayout": {
                        "Sheets": [ { "SheetStockId": "11111111-1111-1111-1111-111111111111" } ]
                      }
                    }
                    """);
            }
        }

        var loaded = (await new ProjectStore([new SheetNestingParametersV2ToV3Migration()]).LoadAsync(path)).Document;

        loaded.NestingLayout!.Sheets.ShouldHaveSingleItem().WorkOrigin.ShouldBe(Point2.Origin);
    }

    [Fact]
    public async Task StariProjekt_BezCutOrderStrategyId_UcitaPrazno()
    {
        // Kompatibilnost unatrag: raspored spremljen prije N4c nema to polje. Mora se učitati bez greške, s
        // praznom oznakom (koju sučelje čita kao „ručni redoslijed") i NETAKNUTIM redom.
        var path = Path.Combine(_dir, "bez_strategije.ino");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            await using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
            {
                await w.WriteAsync("""{ "formatVersion": 2 }""");
            }

            await using (var w = new StreamWriter(zip.CreateEntry("project.json").Open()))
            {
                await w.WriteAsync("""
                    {
                      "Name": "Stari raspored",
                      "NestingLayout": {
                        "Sheets": [
                          {
                            "SheetStockId": "11111111-1111-1111-1111-111111111111",
                            "Placements": [
                              { "PartId": "22222222-2222-2222-2222-222222222222", "SheetId": "33333333-3333-3333-3333-333333333333", "Position": { "X": 500, "Y": 0 } },
                              { "PartId": "44444444-4444-4444-4444-444444444444", "SheetId": "33333333-3333-3333-3333-333333333333", "Position": { "X": 0, "Y": 0 } }
                            ]
                          }
                        ]
                      }
                    }
                    """);
            }
        }

        var loaded = (await new ProjectStore([new SheetNestingParametersV2ToV3Migration()]).LoadAsync(path)).Document;

        var sheet = loaded.NestingLayout!.Sheets.ShouldHaveSingleItem();
        sheet.CutOrderStrategyId.ShouldBe("");
        sheet.Placements.Select(p => p.Position.X).ShouldBe([500.0, 0.0]);
    }

    [Fact]
    public async Task RoundTrip_PartRotationDegrees_Ocuvana()
    {
        // ADR-035 (P2): orijentacija pripreme Single Part dijela putuje s projektom (Save→Load).
        var dxf = WriteFakeDxf("rot.dxf");
        var doc = Document(dxf) with
        {
            Parts =
            [
                new Part { Name = "Zarotiran", Source = PartSource.FromShape("x", new Dictionary<string, double>()), RotationDegrees = 90 },
                new Part { Name = "Default", Source = PartSource.FromShape("y", new Dictionary<string, double>()) },
            ],
        };
        var path = Path.Combine(_dir, "rot.ino");
        var store = new ProjectStore([]);

        await store.SaveAsync(doc, path);
        var loaded = (await store.LoadAsync(path)).Document;

        loaded.Parts.Single(p => p.Name == "Zarotiran").RotationDegrees.ShouldBe(90);
        loaded.Parts.Single(p => p.Name == "Default").RotationDegrees.ShouldBe(0); // bez polja → 0 (kompatibilnost)
    }

    [Fact]
    public async Task StariProjekt_BezRotationDegrees_Ucita0()
    {
        // Kompatibilnost unatrag: „v1" project.json bez RotationDegrees na dijelu → default 0 (bez migracije).
        var path = Path.Combine(_dir, "bez_rot.ino");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            await using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
            {
                await w.WriteAsync("""{ "formatVersion": 1 }""");
            }

            await using (var w = new StreamWriter(zip.CreateEntry("project.json").Open()))
            {
                await w.WriteAsync("""
                    { "Name": "Stari", "Parts": [ { "Name": "P", "Source": { "Kind": "Shape", "ShapeTemplateId": "x", "ShapeParameters": {} } } ] }
                    """);
            }
        }

        // A-8.2b.3: v1 → treba lanac do v2; ovaj projekt nema PathRules pa je v1→v2 migracija no-op.
        var loaded = (await new ProjectStore([new PathRulesV1ToV2Migration(), new SheetNestingParametersV2ToV3Migration()]).LoadAsync(path)).Document;

        loaded.Parts.ShouldHaveSingleItem().RotationDegrees.ShouldBe(0);
    }

    [Fact]
    public async Task RoundTrip_NamjenaKonture_OcuvanaPoPoziciji()
    {
        var dxf = WriteFakeDxf("namjena.dxf");
        var doc = Document(dxf) with
        {
            Parts =
            [
                new Part
                {
                    Name = "Lim",
                    Source = PartSource.FromShape("x", new Dictionary<string, double>()),
                    KeepSheetContourIds = [new ContourId(0), new ContourId(4)],
                    CutOnLineContourIds = [new ContourId(2)],
                },
                new Part { Name = "Komad", Source = PartSource.FromShape("y", new Dictionary<string, double>()) },
            ],
        };
        var path = Path.Combine(_dir, "namjena.ino");
        var store = new ProjectStore([]);

        await store.SaveAsync(doc, path);
        var loaded = (await store.LoadAsync(path)).Document;

        var lim = loaded.Parts.Single(p => p.Name == "Lim");
        lim.KeepSheetContourIds.Select(c => c.Value).ShouldBe([0, 4]);
        lim.CutOnLineContourIds.Select(c => c.Value).ShouldBe([2]);
        lim.PurposeOf(0).ShouldBe(ContourPurpose.KeepSheet);
        lim.PurposeOf(2).ShouldBe(ContourPurpose.CutOnLine);
        lim.PurposeOf(1).ShouldBe(ContourPurpose.KeepPiece);

        var komad = loaded.Parts.Single(p => p.Name == "Komad");
        komad.KeepSheetContourIds.ShouldBeEmpty();
        komad.CutOnLineContourIds.ShouldBeEmpty();
    }

    [Fact]
    public async Task RoundTrip_StranaLeada_Ocuvana_StariJobJeAutomatski()
    {
        var dxf = WriteFakeDxf("strana.dxf");
        var doc = Document(dxf) with
        {
            Parts =
            [
                new Part { Name = "Unutra", Source = PartSource.FromShape("x", new Dictionary<string, double>()), LeadSide = LeadSide.Inside },
                new Part { Name = "Zadano", Source = PartSource.FromShape("y", new Dictionary<string, double>()) },
            ],
        };
        var path = Path.Combine(_dir, "strana.ino");
        var store = new ProjectStore([]);

        await store.SaveAsync(doc, path);
        var loaded = (await store.LoadAsync(path)).Document;

        loaded.Parts.Single(p => p.Name == "Unutra").LeadSide.ShouldBe(LeadSide.Inside);
        loaded.Parts.Single(p => p.Name == "Zadano").LeadSide.ShouldBe(LeadSide.Auto); // bez polja = Automatski
    }

    [Fact]
    public async Task StariProjekt_BezNamjeneKonture_UcitaZadrziKomad()
    {
        // Kompatibilnost unatrag: JOB spremljen prije „Namjene konture" nema ni jedno od polja.
        var path = Path.Combine(_dir, "bez_namjene.ino");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            await using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
            {
                await w.WriteAsync("""{ "formatVersion": 3 }""");
            }

            await using (var w = new StreamWriter(zip.CreateEntry("project.json").Open()))
            {
                await w.WriteAsync("""
                    { "Name": "Stari", "Parts": [ { "Name": "P", "Source": { "Kind": "Shape", "ShapeTemplateId": "x", "ShapeParameters": {} } } ] }
                    """);
            }
        }

        var loaded = (await new ProjectStore([]).LoadAsync(path)).Document;

        var part = loaded.Parts.ShouldHaveSingleItem();
        part.KeepSheetContourIds.ShouldBeEmpty();
        part.CutOnLineContourIds.ShouldBeEmpty();
        part.PurposeOf(0).ShouldBe(ContourPurpose.KeepPiece);
    }

    [Fact]
    public async Task NepoznateExtensions_OcuvaneURoundTripu()
    {
        // Sekcija budućeg modula (nesting) — ova verzija je NE razumije, ali je NE SMIJE izgubiti.
        var dxf = WriteFakeDxf("a.dxf");
        var nesting = JsonSerializer.Deserialize<JsonElement>("""{"sheets":[{"w":1500,"h":3000}],"algo":"rect"}""");
        var doc = Document(dxf) with
        {
            Extensions = new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["nesting"] = nesting },
        };
        var path = Path.Combine(_dir, "p.ino");
        var store = new ProjectStore([]);

        await store.SaveAsync(doc, path);
        var loaded = await store.LoadAsync(path);

        loaded.Document.Extensions.ContainsKey("nesting").ShouldBeTrue();
        loaded.Document.Extensions["nesting"].GetProperty("algo").GetString().ShouldBe("rect");
        loaded.Document.Extensions["nesting"].GetProperty("sheets")[0].GetProperty("w").GetDouble().ShouldBe(1500);
    }

    [Fact]
    public async Task NovijiFormat_JasnaGreska()
    {
        var path = Path.Combine(_dir, "buducnost.ino");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            await using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
            {
                await w.WriteAsync("""{ "formatVersion": 99 }""");
            }

            await using (var w = new StreamWriter(zip.CreateEntry("project.json").Open()))
            {
                await w.WriteAsync("{}");
            }
        }

        var ex = await Should.ThrowAsync<InvalidDataException>(() => new ProjectStore([]).LoadAsync(path));
        ex.Message.ShouldContain("v99");
    }

    [Fact]
    public async Task Migracija_StarijiFormat_ProlaziKrozLanac()
    {
        // Ručno složen "v0" projekt: polje se zvalo "title" umjesto "Name".
        var path = Path.Combine(_dir, "stari.ino");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            await using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
            {
                await w.WriteAsync("""{ "formatVersion": 0 }""");
            }

            await using (var w = new StreamWriter(zip.CreateEntry("project.json").Open()))
            {
                await w.WriteAsync("""{ "title": "Stari projekt" }""");
            }
        }

        // A-8.2b.3: lanac v0 → v1 (RenameTitle) → v2 (PathRules; no-op jer nema pravila) → dokaz da walk ide do Current.
        var store = new ProjectStore([new RenameTitleMigration(), new PathRulesV1ToV2Migration(), new SheetNestingParametersV2ToV3Migration()]);
        var loaded = await store.LoadAsync(path);

        loaded.Document.Name.ShouldBe("Stari projekt");
        loaded.FormatVersion.ShouldBe(3);
    }

    [Fact]
    public async Task Migracija_Nedostaje_JasnaGreska()
    {
        var path = Path.Combine(_dir, "stari2.ino");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            await using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
            {
                await w.WriteAsync("""{ "formatVersion": 0 }""");
            }

            await using (var w = new StreamWriter(zip.CreateEntry("project.json").Open()))
            {
                await w.WriteAsync("{}");
            }
        }

        var ex = await Should.ThrowAsync<InvalidDataException>(() => new ProjectStore([]).LoadAsync(path));
        ex.Message.ShouldContain("v0");
    }

    [Fact]
    public async Task Spremanje_JeAtomarno_TmpNeOstaje()
    {
        var dxf = WriteFakeDxf("b.dxf");
        var path = Path.Combine(_dir, "atomarno.ino");

        await new ProjectStore([]).SaveAsync(Document(dxf), path);

        File.Exists(path).ShouldBeTrue();
        File.Exists(path + ".tmp").ShouldBeFalse();
    }

    private sealed class RenameTitleMigration : IProjectMigration
    {
        public int FromVersion => 0;

        public JsonNode Migrate(JsonNode projectJson)
        {
            var obj = projectJson.AsObject();
            if (obj.TryGetPropertyValue("title", out var title))
            {
                obj.Remove("title");
                obj["Name"] = title?.GetValue<string>() ?? "Bez imena";
            }

            return obj;
        }
    }
}
