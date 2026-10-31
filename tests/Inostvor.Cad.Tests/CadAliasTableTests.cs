using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Aliasi naredbenog retka: zadani (acad.pgp), korisnička JSON datoteka, neispravni unosi.</summary>
public sealed class CadAliasTableTests
{
    private static readonly string[] SortedKeys = ["B", "m", "z"];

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
    [InlineData("redo", "REDO")]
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
            table.Resolve("L").ShouldBeNull(); // datoteka je potpuna tablica: što u njoj nema, ne postoji
            table.Resolve("LINE").ShouldBe("LINE"); // cijeli naziv naredbe uvijek radi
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

    [Theory]
    [InlineData("", "LINE", "prazan")]
    [InlineData("a b", "LINE", "samo slova")]
    [InlineData("a-b", "LINE", "samo slova")]
    [InlineData("LINE", "ARC", "naziv naredbe")]
    [InlineData("zz", "NOPE", "odaberite naredbu")]
    [InlineData("zz", null, "odaberite naredbu")]
    [InlineData("l", "LINE", "već postoji")]
    public void ValidateEntry_JavljaGreske(string alias, string? command, string expected)
        => CadAliasTable.ValidateEntry(alias, command, ["L", "PL"]).ShouldNotBeNull().ShouldContain(expected);

    [Fact]
    public void ValidateEntry_IspravanUnos_JeNull()
        => CadAliasTable.ValidateEntry("kr_2", "circle", ["L"]).ShouldBeNull();

    [Fact]
    public void FromEntries_JeSamoOnoStoJeDano_BezZadanih()
    {
        var problems = new List<string>();
        var table = CadAliasTable.FromEntries(
            [new("kr", "CIRCLE"), new("KR", "ARC"), new("", "LINE"), new("q", "NOPE")], problems);

        table.Entries.Count.ShouldBe(1);
        table.Resolve("kr").ShouldBe("CIRCLE");
        table.Resolve("L").ShouldBeNull();
        problems.Count.ShouldBe(3);
    }

    [Fact]
    public void Entries_SuAbecedne()
    {
        var table = CadAliasTable.FromEntries([new("z", "LINE"), new("B", "ARC"), new("m", "MOVE")]);

        table.Entries.Select(e => e.Key).ShouldBe(SortedKeys);
    }

    [Fact]
    public void Save_PaLoad_ZadrzavaIzmjeneUkljucivoBrisanjeZadanog()
    {
        var path = Path.Combine(Path.GetTempPath(), "inostvor-alias-" + Guid.NewGuid().ToString("N"), "cad-aliases.json");
        try
        {
            var edited = CadAliasTable.FromEntries(CadAliasTable.Defaults.Entries.Where(e => e.Key != "L").Append(new("kr", "CIRCLE")));
            edited.Save(path);

            var loaded = CadAliasTable.LoadOrCreate(path);

            loaded.Resolve("kr").ShouldBe("CIRCLE");
            loaded.Resolve("L").ShouldBeNull(); // obrisani zadani alias se NE vraća pri sljedećem učitavanju
            loaded.Resolve("PL").ShouldBe("PLINE");
            File.Exists(path + ".tmp").ShouldBeFalse();
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, true);
        }
    }

    [Fact]
    public void VratiZadano_Defaults_ImajuSveZadaneAliase()
        => CadAliasTable.Defaults.Entries.Count.ShouldBe(CadAliasTable.DefaultAliases.Count);
}
