using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Korisničke CAD postavke: zadane vrste snapa, spremanje i ponovno učitavanje.</summary>
public sealed class CadUserOptionsTests
{
    private static string TempPath() => Path.Combine(Path.GetTempPath(), "inostvor-options-" + Guid.NewGuid().ToString("N"), "cad-options.json");

    [Fact]
    public void Tvornicke_SuEndMidCenInt()
        => CadUserOptions.Defaults.DefaultSnapKinds.ShouldBe(
            CadSnapKinds.Endpoint | CadSnapKinds.Midpoint | CadSnapKinds.Center | CadSnapKinds.Intersection);

    [Fact]
    public void AllKinds_SuSamoPojedinacneZastavice_BezNoneIAll()
    {
        CadUserOptions.AllKinds.Count.ShouldBe(13);
        CadUserOptions.AllKinds.ShouldNotContain(CadSnapKinds.None);
        CadUserOptions.AllKinds.ShouldNotContain(CadSnapKinds.All);
        CadUserOptions.AllKinds.Aggregate(CadSnapKinds.None, (a, k) => a | k).ShouldBe(CadSnapKinds.All);
    }

    [Fact]
    public void BezDatoteke_StvaraJeSTvornickimVrijednostima()
    {
        var path = TempPath();
        try
        {
            var options = CadUserOptions.LoadOrCreate(path);

            File.Exists(path).ShouldBeTrue();
            options.DefaultSnapKinds.ShouldBe(CadUserOptions.FactorySnapKinds);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, true);
        }
    }

    [Fact]
    public void SaveILoad_ZadrzavajuOdabraneVrste()
    {
        var path = TempPath();
        try
        {
            var chosen = CadSnapKinds.Perpendicular | CadSnapKinds.Nearest | CadSnapKinds.Quadrant;
            new CadUserOptions(chosen).Save(path);

            var problems = new List<string>();
            CadUserOptions.LoadOrCreate(path, problems).DefaultSnapKinds.ShouldBe(chosen);
            problems.ShouldBeEmpty();
            File.Exists(path + ".tmp").ShouldBeFalse();
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, true);
        }
    }

    [Fact]
    public void PraznaListaVrsta_JeDopustena()
    {
        var path = TempPath();
        try
        {
            new CadUserOptions(CadSnapKinds.None).Save(path);

            CadUserOptions.LoadOrCreate(path).DefaultSnapKinds.ShouldBe(CadSnapKinds.None);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, true);
        }
    }

    [Fact]
    public void NepoznataVrsta_SePreskaceIJavlja()
    {
        var path = TempPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            File.WriteAllText(path, "{ \"defaultSnapKinds\": [\"Endpoint\", \"Bogus\", \"7\", \"All\"] }");

            var problems = new List<string>();
            var options = CadUserOptions.LoadOrCreate(path, problems);

            options.DefaultSnapKinds.ShouldBe(CadSnapKinds.Endpoint);
            problems.Count.ShouldBe(3);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, true);
        }
    }

    [Fact]
    public void PokvarenaDatoteka_VracaTvornickeIJavlja()
    {
        var path = TempPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            File.WriteAllText(path, "{ nije json");

            var problems = new List<string>();
            CadUserOptions.LoadOrCreate(path, problems).DefaultSnapKinds.ShouldBe(CadUserOptions.FactorySnapKinds);
            problems.Count.ShouldBe(1);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, true);
        }
    }
}
