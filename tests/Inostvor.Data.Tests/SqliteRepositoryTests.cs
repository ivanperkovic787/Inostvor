using Dapper;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Data;
using Inostvor.Data.Sqlite;
using Shouldly;
using Xunit;

namespace Inostvor.Data.Tests;

public sealed class SqliteRepositoryTests : IDisposable
{
    private readonly SqliteDatabase _db = new("Data Source=:memory:");

    public void Dispose() => _db.Dispose();

    [Fact]
    public void MachineProfile_CrudRoundTrip_SvaPolja()
    {
        var repo = new MachineProfileRepository(_db);
        var profile = new MachineProfile
        {
            Name = "EC300 Plasma",
            Manufacturer = "DIY",
            Capabilities = [MachineCapability.Thc],
            PostProcessorId = "inostvor.post.ec300",
            Process = CutProcess.Plasma,
            TableWidth = 900,
            TableHeight = 1200,
            SafeZ = 38.0,
            ProbeMacro = "M101",
            DefaultTechnology = TechnologySettings.Default with { KerfWidth = 1.4, PierceHeight = 3.8, CutHeight = 1.5 },
        };

        repo.Save(profile);
        var loaded = repo.GetAll().ShouldHaveSingleItem();

        loaded.Id.ShouldBe(profile.Id); // stabilan identitet preživio round-trip
        loaded.Has(MachineCapability.Thc).ShouldBeTrue();
        loaded.ProbeMacro.ShouldBe("M101");
        loaded.DefaultTechnology.KerfWidth.ShouldBe(1.4);
    }

    /// <summary>
    /// E1b-2: JEDINI mehanizam migracije za <c>TouchOff</c>.
    ///
    /// <para>Zapis spremljen prije postojanja polja nema to svojstvo u JSON-u, pa ga deserijalizacija
    /// postavlja na <c>default</c>. Zato <see cref="TouchOffMode.NotSet"/> MORA biti 0 — bez toga bi
    /// stotine zatečenih profila i projektnih snimaka tiho dobile neku drugu tvrdnju o stroju.</para>
    ///
    /// <para>Zapis se ovdje ubacuje izravno u tablicu, bez <c>MachineProfile</c> objekta, jer je to
    /// jedini način da se doista napiše JSON BEZ tog svojstva.</para>
    /// </summary>
    [Fact]
    public void MachineProfile_StariZapisBezTouchOffa_UcitavaSeKaoNotSet()
    {
        var id = Guid.NewGuid();
        var legacyJson = FormattableString.Invariant(
            $$"""{"Id":"{{id:D}}","Name":"UC300ETH Plasma","PostProcessorId":"inostvor.post.mach3","ProbeMacro":""}""");

        _db.Connection.Execute(
            "INSERT INTO machine_profiles (id, name, format, json) VALUES (@Id, @Name, 2, @Json)",
            new { Id = id.ToString("D"), Name = "UC300ETH Plasma", Json = legacyJson });

        var loaded = new MachineProfileRepository(_db).GetAll().ShouldHaveSingleItem();

        loaded.TouchOff.ShouldBe(TouchOffMode.NotSet);
        loaded.ProbeMacro.ShouldBeEmpty();
    }

    /// <summary>Nova vrijednost preživljava round-trip — inače deklaracija ne bi bila trajna.</summary>
    [Fact]
    public void MachineProfile_TouchOff_PrezivljavaRoundTrip()
    {
        var repo = new MachineProfileRepository(_db);
        var profile = new MachineProfile
        {
            Name = "S makroom",
            PostProcessorId = "inostvor.post.mach3",
            TouchOff = TouchOffMode.Macro,
            ProbeMacro = "M31",
        };

        repo.Save(profile);

        repo.GetAll().ShouldHaveSingleItem().TouchOff.ShouldBe(TouchOffMode.Macro);
    }

    [Fact]
    public void MachineProfile_UpsertPoStabilnomIdu_PreimenovanjeNeStvaraDuplikat()
    {
        var repo = new MachineProfileRepository(_db);
        var profile = new MachineProfile { Name = "A", PostProcessorId = "x" };
        repo.Save(profile);

        // Preimenovanje istog profila (isti Id) — mora UPDATEATI, ne stvoriti drugi zapis.
        repo.Save(profile with { Name = "A (novo ime)", PostProcessorId = "y" });

        var all = repo.GetAll().ShouldHaveSingleItem();
        all.Id.ShouldBe(profile.Id);
        all.Name.ShouldBe("A (novo ime)");
        all.PostProcessorId.ShouldBe("y");

        repo.Delete(profile.Id);
        repo.GetAll().ShouldBeEmpty();
    }

    [Fact]
    public void Technology_CrudRoundTrip()
    {
        var repo = new TechnologyRepository(_db);
        var machineId = Guid.NewGuid();
        var entry = new TechnologyEntry
        {
            Name = "Steel 2 mm",
            Material = "S235",
            ThicknessMm = 2.0,
            Gas = "O2",
            Amperage = 45,
            Settings = TechnologySettings.Default with
            {
                KerfWidth = 1.3, FeedRate = 3200, PierceTime = 0.4,
                PierceHeight = 3.2, CutHeight = 1.2, ThcEnabled = false,
            },
            DefaultMachineProfileId = machineId,
            DefaultPostProcessorId = "inostvor.post.mach3",
        };

        repo.Save(entry);
        var loaded = repo.GetAll().ShouldHaveSingleItem();

        loaded.Id.ShouldBe(entry.Id);
        loaded.Name.ShouldBe("Steel 2 mm");
        loaded.Amperage.ShouldBe(45);
        loaded.Gas.ShouldBe("O2");
        loaded.Settings.FeedRate.ShouldBe(3200);
        // Nova cut-chart polja preživljavaju JSON round-trip (bez migracije sheme).
        loaded.Settings.PierceHeight.ShouldBe(3.2);
        loaded.Settings.CutHeight.ShouldBe(1.2);
        loaded.Settings.ThcEnabled.ShouldBeFalse();
        loaded.DefaultMachineProfileId.ShouldBe(machineId);
        loaded.DefaultPostProcessorId.ShouldBe("inostvor.post.mach3");

        repo.Delete(entry.Id);
        repo.GetAll().ShouldBeEmpty();
    }

    [Fact]
    public void PathRuleSet_CrudRoundTrip_SvaPolja()
    {
        var repo = new PathRuleSetRepository(_db);
        var entry = new PathRuleSetEntry
        {
            Name = "Plasma – Fine contours",
            Rules =
            [
                new ConditionRuleDef { MaxArcDiameter = 30, FeedFactor = 0.8 },
                new ConditionRuleDef { MaxCornerAngleDeg = 90, FeedFactor = 0.6, Kind = ContourKind.Hole },
            ],
        };

        repo.Save(entry);
        var loaded = repo.GetAll().ShouldHaveSingleItem();

        loaded.Id.ShouldBe(entry.Id); // stabilan identitet preživio round-trip
        loaded.Name.ShouldBe("Plasma – Fine contours");
        loaded.Rules.Count.ShouldBe(2);
        loaded.Rules[0].MaxArcDiameter.ShouldBe(30);
        loaded.Rules[0].FeedFactor.ShouldBe(0.8);
        loaded.Rules[1].MaxCornerAngleDeg.ShouldBe(90);
        loaded.Rules[1].Kind.ShouldBe(ContourKind.Hole); // WHEN Kind preživio JSON round-trip

        // Upsert po stabilnom Id-u — preimenovanje UPDATEA, ne stvara duplikat.
        repo.Save(entry with { Name = "Plasma – Fine (v2)" });
        repo.GetAll().ShouldHaveSingleItem().Name.ShouldBe("Plasma – Fine (v2)");

        repo.Delete(entry.Id);
        repo.GetAll().ShouldBeEmpty();
    }

    [Fact]
    public void Settings_KeyValue()
    {
        var repo = new SettingsRepository(_db);
        repo.GetValue("tema").ShouldBeNull();

        repo.SetValue("tema", "tamna");
        repo.GetValue("tema").ShouldBe("tamna");

        repo.SetValue("tema", "svijetla");
        repo.GetValue("tema").ShouldBe("svijetla");
    }

    [Fact]
    public void PortService_IzvozPaUvozUNovuBazu_IdenticniPodaci()
    {
        var machines = new MachineProfileRepository(_db);
        var technologies = new TechnologyRepository(_db);
        machines.Save(new MachineProfile { Name = "Stroj 1", PostProcessorId = "inostvor.post.mach3", Capabilities = [MachineCapability.Thc] });
        technologies.Save(new TechnologyEntry { Name = "Steel 3 mm", ThicknessMm = 3, Amperage = 60 });

        var json = new SettingsPortService(machines, technologies).ExportToJson();

        using var freshDb = new SqliteDatabase("Data Source=:memory:");
        var freshMachines = new MachineProfileRepository(freshDb);
        var freshTechnologies = new TechnologyRepository(freshDb);
        var summary = new SettingsPortService(freshMachines, freshTechnologies).ImportFromJson(json);

        summary.ShouldContain("1 profila");
        freshMachines.GetAll().ShouldHaveSingleItem().Has(MachineCapability.Thc).ShouldBeTrue();
        freshTechnologies.GetAll().ShouldHaveSingleItem().Amperage.ShouldBe(60);
    }
}
