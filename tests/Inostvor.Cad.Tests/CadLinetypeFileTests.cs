using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Paket D-17: čitanje/pisanje AutoCAD .lin datoteka i korisnička biblioteka tipova linije.</summary>
public sealed class CadLinetypeFileTests
{
    private static readonly double[] P_12d0_6d0 = [12.0, 6.0];
    private static readonly double[] P_0d5_6d0 = [0.5, 6.0];
    private static readonly double[] P_12d0_12d0 = [12.0, 12.0];
    private static readonly double[] P_12d0_3d0 = [12.0, 3.0];
    private static readonly double[] P_2d0_1d0 = [2.0, 1.0];
    private static readonly double[] P_4d0_2d0 = [4.0, 2.0];
    private static readonly double[] P_12d0_6d0_0d5_6d0 = [12.0, 6.0, 0.5, 6.0];
    private static readonly double[] P_10d0_5d0 = [10.0, 5.0];
    private static readonly double[] RtTestPattern = [12, 6, 0.5, 6];
    private static readonly double[] UserPattern = [10, 5];
    private static readonly double[] ClashPattern = [1, 1];

    [Fact]
    public void Parse_JednostavanTip_CrtaIRazmak()
    {
        var result = CadLinetypeFile.Parse("*MOJA_CRTKANA,Moja crtkana __ __\nA,12,-6\n");

        result.Warnings.ShouldBeEmpty();
        var type = result.Types.ShouldHaveSingleItem();
        type.Name.ShouldBe("MOJA_CRTKANA");
        type.Description.ShouldBe("Moja crtkana __ __");
        type.Pattern.ShouldBe(P_12d0_6d0);
    }

    [Fact]
    public void Parse_NulaJeTocka()
    {
        var type = CadLinetypeFile.Parse("*TOCKE,t\nA,0,-6\n").Types.ShouldHaveSingleItem();

        type.Pattern.ShouldBe(P_0d5_6d0);
    }

    [Fact]
    public void Parse_PocetniRazmakSePremjestaNaKraj()
    {
        // -6, +12, -6 → kružno ekvivalentno 12, 12 (crta, razmak 6+6).
        var type = CadLinetypeFile.Parse("*X,x\nA,-6,12,-6\n").Types.ShouldHaveSingleItem();

        type.Pattern.ShouldBe(P_12d0_12d0);
    }

    [Fact]
    public void Parse_ZavrsnaCrtaSeSpajaSPocetnom()
    {
        var type = CadLinetypeFile.Parse("*Y,y\nA,6,-3,6\n").Types.ShouldHaveSingleItem();

        type.Pattern.ShouldBe(P_12d0_3d0);
    }

    [Fact]
    public void Parse_KomentariIPrazniRetciSePreskacu()
    {
        var result = CadLinetypeFile.Parse(";; komentar\r\n\r\n*A1,opis\r\n; usred\r\nA,2,-1\r\n");

        result.Warnings.ShouldBeEmpty();
        result.Types.ShouldHaveSingleItem().Pattern.ShouldBe(P_2d0_1d0);
    }

    [Fact]
    public void Parse_SlozeniTipSePreskaceSUpozorenjem()
    {
        var result = CadLinetypeFile.Parse("*TOPLO,t\nA,12,-6,[\"HW\",STANDARD,S=1],-6\n");

        result.Types.ShouldBeEmpty();
        result.Warnings.ShouldHaveSingleItem().ShouldContain("TOPLO");
    }

    [Fact]
    public void Parse_UgradjeniNazivSePreskace()
    {
        var result = CadLinetypeFile.Parse("*DASHED,vlastiti\nA,1,-1\n");

        result.Types.ShouldBeEmpty();
        result.Warnings.ShouldHaveSingleItem().ShouldContain("DASHED");
    }

    [Fact]
    public void Parse_TipBezUzorkaNePrekidaSljedeci()
    {
        var result = CadLinetypeFile.Parse("*PRAZAN,p\n*DRUGI,d\nA,4,-2\n");

        result.Types.ShouldHaveSingleItem().Name.ShouldBe("DRUGI");
        result.Warnings.ShouldHaveSingleItem().ShouldContain("PRAZAN");
    }

    [Fact]
    public void Parse_DuplikatZadrzavaPrvuDefiniciju()
    {
        var result = CadLinetypeFile.Parse("*DUP,a\nA,4,-2\n*dup,b\nA,8,-4\n");

        result.Types.ShouldHaveSingleItem().Pattern.ShouldBe(P_4d0_2d0);
        result.Warnings.ShouldHaveSingleItem();
    }

    [Fact]
    public void Parse_NeispravanBrojSePreskace()
    {
        var result = CadLinetypeFile.Parse("*LOS,l\nA,12,abc\n");

        result.Types.ShouldBeEmpty();
        result.Warnings.ShouldHaveSingleItem();
    }

    [Fact]
    public void ToLin_ZatimParse_VracaIstiUzorak()
    {
        var original = new CadLinetypeDef("RT_TEST", "Test", RtTestPattern);

        var text = CadLinetypeFile.ToLin([original]);
        var back = CadLinetypeFile.Parse(text).Types.ShouldHaveSingleItem();

        back.Name.ShouldBe("RT_TEST");
        back.Description.ShouldBe("Test");
        back.Pattern.ShouldBe(P_12d0_6d0_0d5_6d0);
    }

    [Theory]
    [InlineData("MOJ_TIP", true)]
    [InlineData("Moj tip 2", true)]
    [InlineData("", false)]
    [InlineData(" X", false)]
    [InlineData("A,B", false)]
    [InlineData("A*B", false)]
    public void IsValidName_PravilaKaoUAutoCadu(string name, bool expected)
        => CadLinetypeFile.IsValidName(name).ShouldBe(expected);

    [Fact]
    public void KorisnickaBiblioteka_FindAvailableIBezUgradjenih()
    {
        var user = new CadLinetypeDef("UT_KORISNIK_TIP", "t", UserPattern);
        var builtInClash = new CadLinetypeDef("Dashed", "ne smije nadjacati", ClashPattern);
        try
        {
            CadLinetypeLibrary.SetUserDefined([user, builtInClash, user with { Description = "duplikat" }]);

            CadLinetypeLibrary.UserDefined.ShouldHaveSingleItem().Name.ShouldBe("UT_KORISNIK_TIP");
            CadLinetypeLibrary.Find("ut_korisnik_tip").ShouldNotBeNull().Pattern.ShouldBe(P_10d0_5d0);
            CadLinetypeLibrary.Available.Count.ShouldBe(CadLinetypeLibrary.All.Count + 1);
            CadLinetypeLibrary.Find("Dashed")!.Pattern.ShouldBe(P_12d0_6d0);
            CadEntityStyle.CanonicalLinetype("UT_korisnik_TIP").ShouldBe("UT_KORISNIK_TIP");
            CadEntityStyle.AvailableLinetypes.ShouldContain("UT_KORISNIK_TIP");
            CadEntityStyle.Linetypes.ShouldNotContain("UT_KORISNIK_TIP"); // popis ugrađenih se ne mijenja
            CadLinetypeLibrary.All.Count.ShouldBe(25);
        }
        finally
        {
            CadLinetypeLibrary.SetUserDefined([]);
        }

        CadLinetypeLibrary.Find("UT_KORISNIK_TIP").ShouldBeNull();
    }
}
