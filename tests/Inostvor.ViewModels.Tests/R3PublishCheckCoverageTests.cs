using System.Text.Json;
using System.Text.RegularExpressions;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// R1 + R4 (distribucijske obavijesti): dvije provjere koje su prije izostajale iz gatea, a hvataju upravo ono što je
/// propustio R3-D19 b. (1) popis obveznih datoteka u <c>tools/publish-check.ps1</c> pokriva SVE projektne assemblyje
/// (tranzitivni ProjectReference skup Inostvor.App), pa novi projekt bez zapisa ne može tiho izostati; (2) kazalo
/// obavijesti (THIRD-PARTY-NOTICES.txt) sadrži svaki NuGet paket koji u razriješenom grafu aplikacije (win-x64) nosi
/// stvarne runtime/native datoteke. Stvarni izlaz builda i publisha i dalje provjerava sama skripta.
/// </summary>
public sealed partial class R3PublishCheckCoverageTests
{
    private static readonly string[] AssetKinds = ["runtime", "native", "resources"];

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Inostvor.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Korijen repozitorija (Inostvor.sln) nije pronađen.");
    }

    [GeneratedRegex(@"\$requiredFiles\s*=\s*@\((?<body>.*?)\r?\n\)", RegexOptions.Singleline)]
    private static partial Regex RequiredFilesPattern();

    [GeneratedRegex(@"'(?<name>[^']+)'")]
    private static partial Regex QuotedPattern();

    [GeneratedRegex(@"<ProjectReference\s+Include=""(?<path>[^""]+)""")]
    private static partial Regex ProjectReferencePattern();

    /// <summary>Imena svih projekata u tranzitivnom ProjectReference skupu Inostvor.App (uključujući sam Inostvor.App).</summary>
    private static HashSet<string> ProjectClosure(string root)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>();
        pending.Push(Path.Combine(root, "src", "Inostvor.App", "Inostvor.App.csproj"));
        while (pending.Count > 0)
        {
            var csproj = Path.GetFullPath(pending.Pop());
            if (!result.Add(Path.GetFileNameWithoutExtension(csproj)))
            {
                continue;
            }

            var directory = Path.GetDirectoryName(csproj)!;
            foreach (Match match in ProjectReferencePattern().Matches(File.ReadAllText(csproj)))
            {
                var relative = match.Groups["path"].Value.Replace('\\', Path.DirectorySeparatorChar);
                pending.Push(Path.Combine(directory, relative));
            }
        }

        return result;
    }

    [Fact]
    public void PublishCheck_ObveznaDatotekeObuhvacajuSveProjektneAssemblyje()
    {
        var root = RepoRoot();
        var script = File.ReadAllText(Path.Combine(root, "tools", "publish-check.ps1"));
        var block = RequiredFilesPattern().Match(script);
        block.Success.ShouldBeTrue("u tools/publish-check.ps1 nema bloka $requiredFiles");
        var required = QuotedPattern().Matches(block.Groups["body"].Value)
            .Select(m => m.Groups["name"].Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var projects = ProjectClosure(root);
        projects.ShouldContain("Inostvor.Cad");
        projects.ShouldContain("Inostvor.Cad.Dxf");
        projects.ShouldContain("Inostvor.Cad.Dwg");
        foreach (var project in projects)
        {
            var expected = project == "Inostvor.App" ? "Inostvor.App.exe" : project + ".dll";
            required.ShouldContain(expected, $"publish-check.ps1 ne traži {expected} (projekt {project})");
        }

        required.ShouldContain("Inostvor.App.dll");
        required.ShouldContain("THIRD-PARTY-NOTICES.txt");
    }

    [Fact]
    public void Kazalo_PokrivaSvakiPaketSDistribuiranimDatotekamaIzAssetsa()
    {
        var root = RepoRoot();
        var assetsPath = Path.Combine(root, "src", "Inostvor.App", "obj", "project.assets.json");
        File.Exists(assetsPath).ShouldBeTrue("nema obj/project.assets.json: najprije dotnet restore/build");

        using var assets = JsonDocument.Parse(File.ReadAllText(assetsPath));
        var win = assets.RootElement.GetProperty("targets").EnumerateObject()
            .Single(t => t.Name.EndsWith("/win-x64", StringComparison.Ordinal)).Value;

        var withFiles = new List<string>();
        foreach (var library in win.EnumerateObject())
        {
            if (!library.Value.TryGetProperty("type", out var type) || type.GetString() != "package")
            {
                continue;
            }

            var hasFiles = false;
            foreach (var kind in AssetKinds)
            {
                if (library.Value.TryGetProperty(kind, out var group))
                {
                    hasFiles |= group.EnumerateObject().Any(a => !a.Name.EndsWith("/_._", StringComparison.Ordinal));
                }
            }

            if (hasFiles)
            {
                withFiles.Add(library.Name);
            }
        }

        withFiles.ShouldNotBeEmpty();

        var indexPackages = File.ReadLines(Path.Combine(root, "src", "Inostvor.App", "THIRD-PARTY-NOTICES.txt"))
            .Where(l => l.StartsWith("Packages:", StringComparison.Ordinal))
            .SelectMany(l => l["Packages:".Length..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var missing = withFiles.Where(p => !indexPackages.Contains(p)).ToList();
        missing.ShouldBeEmpty("paketi s datotekama u izlazu, a bez zapisa u kazalu obavijesti: " + string.Join(", ", missing));
    }
}
