using System.Security.Cryptography;

namespace Inostvor.Import.AcadSharp.Tests;

/// <summary>Putanje do testnih podataka i zaštita izvornika (T-C7: SHA-256 prije = poslije svakog čitanja).</summary>
internal static class TestFiles
{
    private static readonly Lazy<string> Root = new(() =>
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Inostvor.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Korijen repozitorija (Inostvor.sln) nije pronađen iznad " + AppContext.BaseDirectory);
    });

    public static string RepoRoot => Root.Value;

    public static string Dopuna(string fileName) => Path.Combine(RepoRoot, "tests", "TestData", "ByVendor", "dwg dopuna", fileName);

    public static string ReferencesR3(string fileName) => Path.Combine(RepoRoot, "tests", "TestData", "References", "R3", fileName);

    public static string Sha256(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    /// <summary>T-C7: izvornik se samo čita — SHA-256 prije i poslije radnje mora biti jednak.</summary>
    public static T ReadOnly<T>(string path, Func<string, T> action)
    {
        var before = Sha256(path);
        var result = action(path);
        var after = Sha256(path);
        if (!string.Equals(before, after, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Izvorni DWG je promijenjen čitanjem: " + path);
        }

        return result;
    }
}
