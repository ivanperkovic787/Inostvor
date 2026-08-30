using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Core.Model.Project;

/// <summary>
/// Računanje ključa valjanosti cachea (ADR-006). Cache je valjan ISKLJUČIVO ako
/// se hash SVIH ulaza podudara i ako je PipelineVersion identičan.
/// </summary>
public static class CacheKey
{
    /// <summary>
    /// Verzija CAM cjevovoda — POVEĆATI pri svakoj promjeni koja može promijeniti
    /// izlaz (kerf, arc fitting, leadovi, redoslijed, IR). Time se svi postojeći
    /// cachevi automatski odbacuju; NIJE potrebna migracija projekata.
    /// </summary>
    public const int PipelineVersion = 7; // v7: ADR-040 A-7.1 distance-around-corner (sub-segment split mijenja izlaz)

    /// <summary>SHA-256 datoteke (hex, mala slova).</summary>
    public static string HashFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    /// <summary>
    /// Hash svih ulaza: hashevi DXF izvora (redoslijedom u projektu) + tehnologija.
    /// Tehnologija ulazi kao njena kanonska tekstualna reprezentacija (record →
    /// deterministički ToString je nepouzdan, pa se polja ispisuju eksplicitno).
    /// </summary>
    public static string ComputeInputHash(IReadOnlyList<ProjectDxfSource> sources, TechnologySettings technology)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(technology);

        var builder = new StringBuilder();
        foreach (var source in sources)
        {
            builder.Append(source.FileName).Append('|').Append(source.Sha256).Append('\n');
        }

        builder.Append(CanonicalTechnology(technology));

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()))).ToLowerInvariant();
    }

    /// <summary>
    /// Kanonska tekstualna reprezentacija CAM-relevantnih polja tehnologije (deterministička).
    /// JEDNO mjesto istine — koriste je i ADR-006 cache putanje i ADR-014 fingerprint dijela.
    /// Namjerno NE uključuje visine/THC (to su postprocesorski/cut-chart parametri, ne utječu na
    /// neutralni toolpath — ADR-009).
    /// </summary>
    public static string CanonicalTechnology(TechnologySettings t)
    {
        ArgumentNullException.ThrowIfNull(t);
        var baseText = string.Create(CultureInfo.InvariantCulture,
        $"""
         process={t.Process}
         kerf={t.KerfWidth:R}
         feed={t.FeedRate:R}
         rapid={t.RapidRate:R}
         pierce={t.PierceTime:R}
         leadIn={t.LeadInStyle}:{t.LeadInLength:R}
         leadOut={t.LeadOutStyle}:{t.LeadOutLength:R}
         overcut={t.OvercutLength:R}
         arcFit={t.EnableArcFitting}:{t.ArcFittingTolerance:R}
         offsetTol={t.OffsetTessellationTolerance:R}
         cutOrder={t.CutOrderStrategyId}
         """);

        // ADR-040 A-3: path-pravila ulaze SAMO kad su ne-prazna → prazan/default ruleset daje IDENTIČAN
        // canonical kao prije (backward-compat, bez PipelineVersion bumpa). Redoslijed = deklarirani (deterministički);
        // svaki def nosi SVE parametre → promjena bilo kojeg parametra ili ruleseta mijenja fingerprint.
        if (t.PathRules.Rules.Count == 0)
        {
            return baseText;
        }

        var builder = new StringBuilder(baseText).Append("\npathRules=");
        foreach (var rule in t.PathRules.Rules)
        {
            builder.Append(string.Create(CultureInfo.InvariantCulture,
                $"{rule.Kind}:{rule.Threshold:R},{rule.FeedFactor:R}"));

            // A-7.1: distance parametri ulaze SAMO kad su aktivni → defovi bez distance (A-1/A-3) daju IDENTIČAN
            // token kao prije (backward-compat fingerprinta; PipelineVersion gatea odvojeno).
            if (rule.DistanceBeforeMm > 0.0 || rule.DistanceAfterMm > 0.0)
            {
                builder.Append(string.Create(CultureInfo.InvariantCulture,
                    $",d{rule.DistanceBeforeMm:R},{rule.DistanceAfterMm:R}"));
            }

            // A-7.2b: scope ulazi SAMO kad ≠ All → All (i postojeći defovi) daju IDENTIČAN token (backward-compat).
            if (rule.AppliesTo != RuleScope.All)
            {
                builder.Append(CultureInfo.InvariantCulture, $",s{rule.AppliesTo}");
            }

            builder.Append('|');
        }

        return builder.ToString();
    }
}
