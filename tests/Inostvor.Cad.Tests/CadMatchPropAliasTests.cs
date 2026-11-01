using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

public sealed class CadMatchPropAliasTests
{
    [Fact]
    public void Aliasi_MatchpropIProperties_Razrjesavaju()
    {
        CadAliasTable.Defaults.Resolve("MA").ShouldBe("MATCHPROP");
        CadAliasTable.Defaults.Resolve("matchprop").ShouldBe("MATCHPROP");
        CadAliasTable.Defaults.Resolve("PR").ShouldBe("PROPERTIES");
        CadAliasTable.Defaults.Resolve("PROPS").ShouldBe("PROPERTIES");
    }
}
