using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// R3-D19 b: kazalo obavijesti (THIRD-PARTY-NOTICES.txt, blok INDEX) i bajtno identične datoteke licenci
/// (src/Inostvor.App/licenses). SHA-256 datoteka računa se nad SIROVIM bajtovima (bez normalizacije redaka) —
/// datoteke su kopije iz točno distribuiranih paketa ili izvornih repozitorija na commitu/tagu, a .gitattributes
/// (-text) jamči da ih git ne mijenja. Očekivane vrijednosti su neovisne o kazalu (izračunate iz izvora:
/// artifacts/r3d19b/inventory.log i fetch-upstream.log). Pokrivenost STVARNOG izlaza (deps.json, sve datoteke u
/// build/publish mapi) provjerava tools/publish-check.ps1.
/// </summary>
public sealed partial class R3d19bLicenseFilesTests
{
    /// <summary>Relativna putanja (od src/Inostvor.App) → SHA-256 sirovih bajtova.</summary>
    private static readonly Dictionary<string, string> ExpectedFiles = new(StringComparer.Ordinal)
    {
        ["licenses/Apache-2.0/LICENSE-2.0.txt"] = "CFC7749B96F63BD31C3C42B5C471BF756814053E847C10F3EB003417BC523D30",
        ["licenses/Clipper2/License.txt"] = "36266A8FD073568394CB81CDB2B124F7FDAE2C64C1A7ED09DB34B4D22EFA2951",
        ["licenses/CommunityToolkit.Mvvm/License.md"] = "651997EF19DBB9ECB8DD660DBC86444A65AF21F18CFE08DAA69BF201CD5CFDFC",
        ["licenses/CommunityToolkit.Mvvm/ThirdPartyNotices.txt"] = "7774F8B0AB66BFB47EC154CE24A2D6D574FEBC44A74D940B8A037D1C56756163",
        ["licenses/CsWinRT/LICENSE"] = "9906940F61B1F0B533FA7D99BAF55178B2808FBE113EA51DFBFAD8572CCD5F2B",
        ["licenses/Dapper/License.txt"] = "9148EBECF47CE49421B0ADC69192384B0619BCDC22C67B8BB30D26882B8A7DB9",
        ["licenses/SQLitePCLRaw/LICENSE.TXT"] = "CFC7749B96F63BD31C3C42B5C471BF756814053E847C10F3EB003417BC523D30",
        ["licenses/SQLitePCLRaw/NOTICE.TXT"] = "485B276B3D2BFAA26DF348E1E5C84DF3648981E09B88531A6A53006F0705C24B",
        ["licenses/Serilog.Extensions.Hosting/LICENSE"] = "B40930BBCF80744C86C46A12BC9DA056641D722716C378F5659B9E555EF833E1",
        ["licenses/Serilog.Extensions.Logging/LICENSE"] = "C6596EB7BE8581C18BE736C846FB9173B69ECCF6EF94C5135893EC56BD92BA08",
        ["licenses/Serilog.Sinks.File/LICENSE"] = "B40930BBCF80744C86C46A12BC9DA056641D722716C378F5659B9E555EF833E1",
        ["licenses/Serilog/LICENSE"] = "73BA74DFAA520B49A401B5D21459A8523A146F3B7518A833EEA5EFA85130BF68",
        ["licenses/SkiaSharp/LICENSE.txt"] = "89101E35A8C66FD4D6DFFC1763259161D35CB564C169714EC227A768C89F2938",
        ["licenses/SkiaSharp/THIRD-PARTY-NOTICES.txt"] = "21504C46C4C58AA64C1055BD2DCBC5F9A136B4B8C412ED3CC6740E22C5B127F5",
        ["licenses/WebView2/LICENSE.txt"] = "0AF8F1B807512AAE39C2AC1AA4D0CAE65CABECB6FD554B8439A5162A0D6ECA55",
        ["licenses/WebView2/NOTICE.txt"] = "106423785C5B7EBA0A8E61D1837F2132E9C828E20AD530F565D981C1DF60DD90",
        ["licenses/WindowsAppSDK/NOTICE.txt"] = "E25393C0D340A1821827B093FA4DBBFCCCD8FEB7BF769E7FA773E3955CD5314B",
        ["licenses/WindowsAppSDK/license.txt"] = "B3EE2DBFDF34393650B5AFCC4988173EB06FB3CFB94906058F76F24494DF0FDC",
        ["licenses/WindowsSDK/sdk_license.rtf"] = "DD07EB178E00C6BBA4148457FC00FF77CD4887EB521D504186FE59C9EC8BBE62",
        ["licenses/dotnet-runtime/LICENSE.TXT"] = "D7A68596AB69B06F51CA278A6545148E4269A9381C26D597C13DF5D88E08CF5B",
        ["licenses/dotnet-runtime/THIRD-PARTY-NOTICES.TXT"] = "40686C6447A7D5B5D3693068E4571B5F483D7ED335AEEE773EF662440DE4C5D5",
        ["licenses/efcore/LICENSE.txt"] = "AE48DF11A335DC1A615F4F938B69CBA73BCF4485C4F97AF49B38EFB0F216353B",
        ["licenses/netDxf/LICENSE"] = "317F37AF0616171536E8CA9C5E51EDDE6E8CBAB1F6986402008F98EA97656F8E",
        ["licenses/winforms/THIRD-PARTY-NOTICES.TXT"] = "5A412B38EFAE0B162DC0893B319023F4CD14A8985A0F9F9AE01AC052B37A36EB",
    };

    private static readonly string[] RequiredFields = ["Version", "License", "Files", "Source"];

    private static readonly string[] InlineEntries = ["ACadSharp", "CSUtilities (ugrađen u ACadSharp)"];

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Inostvor.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Korijen repozitorija (Inostvor.sln) nije pronađen.");
    }

    private static string AppDir => Path.Combine(RepoRoot(), "src", "Inostvor.App");

    [Fact]
    public void Kazalo_SvakiZapisImaObveznaPolja()
    {
        var index = ReadIndex();
        index.Count.ShouldBe(22);
        foreach (var (name, fields) in index)
        {
            foreach (var key in RequiredFields)
            {
                fields.ContainsKey(key).ShouldBeTrue($"{name}: nema polja {key}");
                fields[key].ShouldNotBeNullOrWhiteSpace($"{name}: prazno polje {key}");
            }

            (fields.ContainsKey("Packages") ^ fields.ContainsKey("EmbeddedIn")).ShouldBeTrue($"{name}: točno jedno od Packages/EmbeddedIn");
        }
    }

    [Fact]
    public void Kazalo_PaketiJedinstveniUFormatuIdVerzija()
    {
        var packages = ReadIndex().Values.Where(f => f.ContainsKey("Packages")).SelectMany(f => SplitList(f["Packages"], ',')).ToList();
        packages.Count.ShouldBe(51);
        packages.Distinct(StringComparer.OrdinalIgnoreCase).Count().ShouldBe(packages.Count);
        packages.ShouldAllBe(p => PackageIdPattern().IsMatch(p));
        packages.ShouldNotContain(p => p.StartsWith("Microsoft.Data.Sqlite/", StringComparison.OrdinalIgnoreCase), "metapaket bez datoteka u izlazu");
    }

    [Fact]
    public void Kazalo_EmbeddedInUpucujeNaPaketIzKazala()
    {
        var index = ReadIndex();
        var packages = index.Values.Where(f => f.ContainsKey("Packages")).SelectMany(f => SplitList(f["Packages"], ',')).ToHashSet(StringComparer.Ordinal);
        foreach (var (name, fields) in index.Where(e => e.Value.ContainsKey("EmbeddedIn")))
        {
            packages.ShouldContain(fields["EmbeddedIn"], $"{name}: EmbeddedIn nije paket iz kazala");
        }
    }

    /// <summary>AboutInfo navodi TOČNO komponente iz kazala, s istom licencom; razvojne komponente nisu navedene.</summary>
    [Fact]
    public void AboutInfo_JednakoKazalu()
    {
        var index = ReadIndex();
        AboutInfo.Licenses.Select(l => l.Component).ShouldBe(index.Keys, ignoreOrder: true);
        foreach (var l in AboutInfo.Licenses)
        {
            index[l.Component]["License"].ShouldBe(l.License, l.Component);
        }

        AboutInfo.Licenses.ShouldNotContain(l => l.Component == "xUnit" || l.Component == "Shouldly" || l.Component == "BenchmarkDotNet");
    }

    /// <summary>Datoteke iz kazala = očekivane datoteke = stvarne datoteke u mapi licenses (bez viška i manjka).</summary>
    [Fact]
    public void Datoteke_KazaloOcekivanoIStvarnoJednako()
    {
        var fromIndex = ReadIndex().Values.SelectMany(f => SplitList(f["Files"], ';')).Where(f => f != "inline").ToHashSet(StringComparer.Ordinal);
        fromIndex.ShouldBe(ExpectedFiles.Keys, ignoreOrder: true);

        var root = Path.Combine(AppDir, "licenses");
        var actual = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(p => "licenses/" + Path.GetRelativePath(root, p).Replace('\\', '/'))
            .ToList();
        actual.ShouldBe(ExpectedFiles.Keys, ignoreOrder: true);
    }

    /// <summary>Bajtna istovjetnost s izvorom: SHA-256 sirovih bajtova, bez normalizacije završetaka redaka.</summary>
    [Fact]
    public void Datoteke_BajtnoIdenticneIzvoru()
    {
        foreach (var (rel, sha) in ExpectedFiles)
        {
            var bytes = File.ReadAllBytes(Path.Combine(AppDir, rel.Replace('/', Path.DirectorySeparatorChar)));
            Convert.ToHexString(SHA256.HashData(bytes)).ShouldBe(sha, rel);
        }
    }

    /// <summary>Zapisi "Files: inline" imaju blok BEGIN/END LICENSE (E3: ACadSharp, CSUtilities).</summary>
    [Fact]
    public void Kazalo_InlineZapisiImajuBlokLicence()
    {
        var text = File.ReadAllText(Path.Combine(AppDir, "THIRD-PARTY-NOTICES.txt")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var inline = ReadIndex().Where(e => e.Value["Files"] == "inline").Select(e => e.Key).ToList();
        inline.ShouldBe(InlineEntries, ignoreOrder: true);
        text.ShouldContain("===== BEGIN LICENSE: ACadSharp =====\n");
        text.ShouldContain("===== BEGIN LICENSE: CSUtilities =====\n");
    }

    /// <summary>Kopiranje u build/publish i zaštita bajtova u gitu su zadani.</summary>
    [Fact]
    public void Projekt_KopiraLicenceIGitIhNeMijenja()
    {
        File.ReadAllText(Path.Combine(AppDir, "Inostvor.App.csproj"))
            .ShouldContain("<None Update=\"licenses\\**\\*\" CopyToOutputDirectory=\"PreserveNewest\" CopyToPublishDirectory=\"PreserveNewest\" />");
        File.ReadAllLines(Path.Combine(RepoRoot(), ".gitattributes"))
            .Select(l => l.Trim())
            .ShouldContain("src/Inostvor.App/licenses/** -text -whitespace");
    }

    private static Dictionary<string, Dictionary<string, string>> ReadIndex()
    {
        var text = File.ReadAllText(Path.Combine(AppDir, "THIRD-PARTY-NOTICES.txt")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var m = IndexPattern().Match(text);
        m.Success.ShouldBeTrue("nema bloka BEGIN/END INDEX");

        var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        Dictionary<string, string>? current = null;
        foreach (var raw in m.Groups["body"].Value.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                current = new Dictionary<string, string>(StringComparer.Ordinal);
                result.Add(line[1..^1], current);
                continue;
            }

            if (current is null)
            {
                throw new InvalidOperationException("Redak izvan zapisa kazala: " + line);
            }

            var colon = line.IndexOf(':', StringComparison.Ordinal);
            colon.ShouldBeGreaterThan(0, line);
            current.Add(line[..colon], line[(colon + 1)..].Trim());
        }

        return result;
    }

    private static List<string> SplitList(string value, char separator)
        => value.Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    [GeneratedRegex(@"^===== BEGIN INDEX =====\n(?<body>.*?)\n===== END INDEX =====$", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex IndexPattern();

    [GeneratedRegex(@"^[A-Za-z0-9_.\-]+/[0-9][0-9A-Za-z.\-]*$")]
    private static partial Regex PackageIdPattern();
}
