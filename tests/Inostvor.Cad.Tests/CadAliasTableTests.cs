using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Aliasi naredbenog retka: zadani (acad.pgp), korisnička JSON datoteka, neispravni unosi.</summary>
public sealed class CadAliasTableTests
{
    [Theory]
    [InlineData("L", "LINE")]
    [InlineData("l", "LINE")]
    [InlineData("pl", "PLINE")]
    [InlineData("C", "CIRCLE")]
    [InlineData("REC", "RECT")]
    [InlineData("RECTANG", "RECT")]
    [InlineData("co", "COPY")]
    [InlineData("E", "ERASE")]
    [InlineData("u", "UNDO")]
    [InlineData("line", "LINE")]
    [InlineData("  Trim ", "TRIM")]
    [InlineData("MASSPROP", "MASSPROP")]
    public void Defaults_RazrjesavajuAliasIliCijeliNaziv(string typed, string expected)
        => CadAliasTable.Defaults.Resolve(typed).ShouldBe(expected);

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("XYZ")]
    public void Nepoznato_JeNull(string typed) => CadAliasTable.Defaults.Resolve(typed).ShouldBeNull();

    [Fact]
    public void KorisnickiAlias_NadjacavaZadaniIDodajeNovi()
    {
        var problems = new List<string>();
        var table = CadAliasTable.WithUser(new Dictionary<string, string> { ["L"] = "PLINE", ["kr"] = "circle" }, problems);

        table.Resolve("L").ShouldBe("PLINE");
        table.Resolve("KR").ShouldBe("CIRCLE");
        table.Resolve("C").ShouldBe("CIRCLE");
        problems.ShouldBeEmpty();
    }

    [Fact]
    public void NeispravanKorisnickiUnos_SePreskaceIJavlja()
    {
        var problems = new List<string>();
        var table = CadAliasTable.WithUser(new Dictionary<string, string> { ["Q"] = "NOPE", ["A B"] = "LINE" }, problems);

        table.Resolve("Q").ShouldBeNull();
        table.Resolve("A").ShouldBe("ARC");
        problems.Count.ShouldBe(2);
    }

    [Fact]
    public void LoadOrCreate_BezDatoteke_StvaraJeSaZadanimAliasima()
    {
        var path = Path.Combine(Path.GetTempPath(), "inostvor-alias-" + Guid.NewGuid().ToString("N"), "cad-aliases.json");
        try
        {
            var table = CadAliasTable.LoadOrCreate(path);

            File.Exists(path).ShouldBeTrue();
            File.ReadAllText(path).ShouldContain("\"L\": \"LINE\"");
            table.Resolve("L").ShouldBe("LINE");
            CadAliasTable.LoadOrCreate(path).Resolve("PL").ShouldBe("PLINE");
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, true);
        }
    }

    [Fact]
    public void LoadOrCreate_ProcitaKorisnickuDatoteku()
    {
        var path = Path.Combine(Path.GetTempPath(), "inostvor-alias-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, "{ // komentar\n \"aliases\": { \"x\": \"erase\", }, }");

            var problems = new List<string>();
            var table = CadAliasTable.LoadOrCreate(path, problems);

            table.Resolve("X").ShouldBe("ERASE");
            table.Resolve("L").ShouldBe("LINE");
            problems.ShouldBeEmpty();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void LoadOrCreate_PokvarenaDatoteka_VracaZadaneIJavlja()
    {
        var path = Path.Combine(Path.GetTempPath(), "inostvor-alias-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, "{ nije json");

            var problems = new List<string>();
            var table = CadAliasTable.LoadOrCreate(path, problems);

            table.Resolve("L").ShouldBe("LINE");
            problems.Count.ShouldBe(1);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
