using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Inostvor.Integration.Tests.R0;

/// <summary>
/// R0 (ADR-047 §10.4; docs/design/R0-ZLATNA-BAZA-PLAN.md): putanje, manifest, isključenja, sažetak i referentni zapisi.
/// Mjerodavan je RASPAKIRANI sadržaj zapisa — gzip bajtovi nisu kriterij jednakosti.
/// </summary>
internal static class R0Baseline
{
    public const string BlessVariable = "INOSTVOR_R0_BLESS";
    public const string CommitVariable = "INOSTVOR_R0_COMMIT";

    /// <summary>
    /// Isključene mape (relativno na tests/TestData), vrijede i ako ih git kasnije počne pratiti:
    /// <c>ByVendor/dwg dopuna/</c> — referentni DXF-ovi parova za C0.2 (par DWG-u), nisu dio postojećeg DXF ponašanja;
    /// <c>ByVendor/examples dwg dxf/</c> — mogući kupčevi crteži bez odobrenja vlasnika.
    /// </summary>
    public static readonly IReadOnlyList<string> ExcludedPrefixes = ["ByVendor/dwg dopuna/", "ByVendor/examples dwg dxf/"];

    private const string ManifestPrefix = "tests/TestData/";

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

    public static string TestDataRoot => Path.Combine(RepoRoot, "tests", "TestData");

    public static string GoldenRoot => Path.Combine(RepoRoot, "tests", "Inostvor.Integration.Tests", "Golden", "R0");

    public static string ManifestPath => Path.Combine(GoldenRoot, "manifest.txt");

    public static string BaselinePath => Path.Combine(GoldenRoot, "baseline.tsv");

    public static string RecordsRoot => Path.Combine(GoldenRoot, "records");

    public static string DiagnosticsRoot => Path.Combine(AppContext.BaseDirectory, "r0-dijagnostika");

    public static bool IsBlessMode
        => string.Equals(Environment.GetEnvironmentVariable(BlessVariable), "1", StringComparison.Ordinal);

    /// <summary>E1 (C): popis datoteka za selektivni blagoslov (relativno na tests/TestData, odvojeno s ';').</summary>
    public const string BlessOnlyVariable = "INOSTVOR_R0_BLESS_ONLY";

    public static IReadOnlySet<string> BlessOnly
        => (Environment.GetEnvironmentVariable(BlessOnlyVariable) ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Replace('\\', '/'))
            .ToHashSet(StringComparer.Ordinal);

    public static string AbsolutePath(string relative) => Path.Combine(TestDataRoot, relative.Replace('/', Path.DirectorySeparatorChar));

    public static bool IsDxf(string path) => path.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase);

    public static bool IsExcluded(string relative)
        => ExcludedPrefixes.Any(p => relative.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    /// <summary>Manifest = izlaz <c>git ls-files</c>; vraća relativne putanje (na tests/TestData) DXF-ova bez isključenih, ordinalno.</summary>
    public static List<string> ReadManifest()
    {
        if (!File.Exists(ManifestPath))
        {
            return [];
        }

        return File.ReadAllLines(ManifestPath)
            .Select(l => l.Trim().Trim('"').Replace('\\', '/'))
            .Where(l => l.Length > 0)
            .Select(l => l.StartsWith(ManifestPrefix, StringComparison.Ordinal) ? l[ManifestPrefix.Length..] : l)
            .Where(IsDxf)
            .Where(l => !IsExcluded(l))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(l => l, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>DXF-ovi na disku (bez isključenih), relativno, ordinalno.</summary>
    public static List<string> ReadDisk()
        => Directory.EnumerateFiles(TestDataRoot, "*", SearchOption.AllDirectories)
            .Where(IsDxf)
            .Select(p => Path.GetRelativePath(TestDataRoot, p).Replace('\\', '/'))
            .Where(l => !IsExcluded(l))
            .OrderBy(l => l, StringComparer.Ordinal)
            .ToList();

    public static string Sha256Hex(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    public static string Sha256Hex(string text) => Sha256Hex(Encoding.UTF8.GetBytes(text));

    public static string RecordPath(string relative, string level)
        => Path.Combine(RecordsRoot, relative.Replace('/', Path.DirectorySeparatorChar) + "." + level + ".txt.gz");

    /// <summary>Raspakirani referentni zapis ili <c>null</c> ako ga nema.</summary>
    public static string? ReadRecord(string relative, string level)
    {
        var path = RecordPath(relative, level);
        if (!File.Exists(path))
        {
            return null;
        }

        using var file = File.OpenRead(path);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>Zapisuje zapis SAMO ako se raspakirani sadržaj razlikuje (drugi zlib/runtime ne stvara lažni diff). Vraća je li zapisano.</summary>
    public static bool WriteRecordIfChanged(string relative, string level, string content)
    {
        if (string.Equals(ReadRecord(relative, level), content, StringComparison.Ordinal))
        {
            return false;
        }

        var path = RecordPath(relative, level);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = File.Create(path);
        using var gzip = new GZipStream(file, CompressionLevel.SmallestSize);
        var bytes = Encoding.UTF8.GetBytes(content);
        gzip.Write(bytes, 0, bytes.Length);
        return true;
    }

    public static long RecordsTotalBytes()
        => Directory.Exists(RecordsRoot)
            ? Directory.EnumerateFiles(RecordsRoot, "*.gz", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length)
            : 0;

    // ---- sažetak (baseline.tsv) ----

    public static Dictionary<string, R0Summary> ReadBaseline()
    {
        var rows = new Dictionary<string, R0Summary>(StringComparer.Ordinal);
        if (!File.Exists(BaselinePath))
        {
            return rows;
        }

        foreach (var line in File.ReadAllLines(BaselinePath))
        {
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var summary = R0Summary.Parse(line);
            rows[summary.Path] = summary;
        }

        return rows;
    }

    public static void WriteBaseline(IEnumerable<R0Summary> rows, IEnumerable<string> headerLines)
    {
        var sb = new StringBuilder();
        foreach (var h in headerLines)
        {
            sb.Append("# ").Append(h).Append('\n');
        }

        sb.Append("# ").Append(R0Summary.Columns).Append('\n');
        foreach (var row in rows.OrderBy(r => r.Path, StringComparer.Ordinal))
        {
            sb.Append(row.ToLine()).Append('\n');
        }

        Directory.CreateDirectory(GoldenRoot);
        File.WriteAllText(BaselinePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }
}

/// <summary>Jedan redak sažetka zlatne baze.</summary>
internal sealed record R0Summary(
    string Path,
    long Size,
    string InputSha,
    string Status,
    int Entities,
    int Segments,
    int Warnings,
    string L1Sha,
    int Outer,
    int Hole,
    int Open,
    string L2Sha)
{
    public const string Columns = "putanja\tvelicina\tsha256_ulaza\tstatus\tentiteti\tsegmenti\tupozorenja\tsha256_L1\tvanjske\trupe\totvorene\tsha256_L2";

    public string ToLine() => string.Join('\t',
        Path,
        Size.ToString(CultureInfo.InvariantCulture),
        InputSha,
        Status,
        Entities.ToString(CultureInfo.InvariantCulture),
        Segments.ToString(CultureInfo.InvariantCulture),
        Warnings.ToString(CultureInfo.InvariantCulture),
        L1Sha,
        Outer.ToString(CultureInfo.InvariantCulture),
        Hole.ToString(CultureInfo.InvariantCulture),
        Open.ToString(CultureInfo.InvariantCulture),
        L2Sha);

    public static R0Summary Parse(string line)
    {
        var f = line.TrimEnd('\r').Split('\t');
        if (f.Length != 12)
        {
            throw new FormatException("Neispravan redak baseline.tsv (očekivano 12 stupaca): " + line);
        }

        return new R0Summary(
            f[0],
            long.Parse(f[1], CultureInfo.InvariantCulture),
            f[2],
            f[3],
            int.Parse(f[4], CultureInfo.InvariantCulture),
            int.Parse(f[5], CultureInfo.InvariantCulture),
            int.Parse(f[6], CultureInfo.InvariantCulture),
            f[7],
            int.Parse(f[8], CultureInfo.InvariantCulture),
            int.Parse(f[9], CultureInfo.InvariantCulture),
            int.Parse(f[10], CultureInfo.InvariantCulture),
            f[11]);
    }
}
