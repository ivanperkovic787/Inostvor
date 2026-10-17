using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// R3-E E3 (R3-D14, R3-D19 a): obavijesti za ACadSharp i CSUtilities. Tekstovi licenci su DOSLOVNI (LICENSE na commitima
/// 3a1c66b i b1f53ee); provjera SHA-256 radi nad STABILNIM blokom između redaka BEGIN/END LICENSE, s normaliziranim
/// završecima redaka (CRLF → LF) — isti algoritam kao <c>tools/publish-check.ps1</c>. Zapisi u <see cref="AboutInfo"/>
/// moraju odgovarati blokovima u datoteci obavijesti. Prisutnost u STVARNOM izlazu builda/publisha provjerava skripta.
/// </summary>
public sealed partial class R3eLicenseNoticesTests
{
    // SHA-256 normaliziranog bloka (LF, bez praznina na rubovima); izračunato iz LICENSE datoteka na navedenim commitima.
    private const string AcadSharpSha = "E0F8D7CEB64FEABD72CD58D526692283BB08C34142E82A603D06139F9CCA22F2";
    private const string CsUtilitiesSha = "E6A25B6D80220BC31C4391DB542DF02942F0D6971FCDFB90D287C7669290D8E2";

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Inostvor.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Korijen repozitorija (Inostvor.sln) nije pronađen.");
    }

    private static string NoticesPath => Path.Combine(RepoRoot(), "src", "Inostvor.App", "THIRD-PARTY-NOTICES.txt");

    [Fact]
    public void AboutInfo_SadrziACadSharpICsUtilities_Mit()
    {
        AboutInfo.Licenses.ShouldContain(l => l.Component == "ACadSharp" && l.License == "MIT");
        AboutInfo.Licenses.ShouldContain(l => l.Component == "CSUtilities (ugrađen u ACadSharp)" && l.License == "MIT");
    }

    [Fact]
    public void Obavijesti_DoslovniMitTekstovi_StabilniBlokovi()
    {
        var blocks = Blocks(File.ReadAllText(NoticesPath));
        Sha(blocks["ACadSharp"]).ShouldBe(AcadSharpSha);
        Sha(blocks["CSUtilities"]).ShouldBe(CsUtilitiesSha);
        blocks["ACadSharp"].ShouldStartWith("MIT License\n\nCopyright (c) 2021 Albert Domenech\n");
        blocks["CSUtilities"].ShouldStartWith("MIT License\n\nCopyright (c) 2020 Albert Domenech\n");
    }

    /// <summary>Isti blokovi i kad git na checkoutu pretvori završetke redaka u CRLF.</summary>
    [Fact]
    public void Obavijesti_CrlfDajeIstiSha()
    {
        var crlf = File.ReadAllText(NoticesPath).Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);
        var blocks = Blocks(crlf);
        Sha(blocks["ACadSharp"]).ShouldBe(AcadSharpSha);
        Sha(blocks["CSUtilities"]).ShouldBe(CsUtilitiesSha);
    }

    /// <summary>Svaki R3-E zapis u AboutInfo ima svoj blok licence (i obrnuto), s istom licencom (MIT).</summary>
    [Fact]
    public void AboutInfo_OdgovaraBlokovimaObavijesti()
    {
        var blocks = Blocks(File.ReadAllText(NoticesPath));
        blocks.Keys.Order(StringComparer.Ordinal).ShouldBe(BlockNames);
        foreach (var name in blocks.Keys)
        {
            var entry = AboutInfo.Licenses.Single(l => l.Component.StartsWith(name, StringComparison.Ordinal));
            blocks[name].ShouldStartWith(entry.License + " License");
        }
    }

    /// <summary>Kopiranje u izlaz builda i publisha je zadano u projektu aplikacije (stvarne datoteke: publish-check.ps1).</summary>
    [Fact]
    public void Aplikacija_KopiraObavijestiUBuildIPublish()
    {
        var csproj = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Inostvor.App", "Inostvor.App.csproj"));
        csproj.ShouldContain("<None Update=\"THIRD-PARTY-NOTICES.txt\" CopyToOutputDirectory=\"PreserveNewest\" CopyToPublishDirectory=\"PreserveNewest\" />");
    }

    private static readonly string[] BlockNames = ["ACadSharp", "CSUtilities"];

    /// <summary>Blokovi između „===== BEGIN LICENSE: ime =====" i „===== END LICENSE: ime =====", LF, bez rubnih praznina.</summary>
    private static Dictionary<string, string> Blocks(string text)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match m in BlockPattern().Matches(normalized))
        {
            result[m.Groups["name"].Value] = m.Groups["body"].Value.Trim();
        }

        return result;
    }

    private static string Sha(string block) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(block)));

    [GeneratedRegex(@"^===== BEGIN LICENSE: (?<name>[^=\n]+?) =====\n(?<body>.*?)\n===== END LICENSE: \k<name> =====$", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex BlockPattern();
}
