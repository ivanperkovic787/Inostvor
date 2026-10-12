using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Inostvor.Core.Abstractions;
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
    /// F0 (ADR-047 §5.4): granica je lista <c>ImportedEntity</c>. Promjene PRIJE nje (paket, pravila uvoza/pretvorbe CAD-a)
    /// NE diraju ovaj broj nego <see cref="Inostvor.Core.Abstractions.ImportIdentity.RulesVersion"/> importera; promjene
    /// NAKON nje (i katalog oblika) diraju samo ovaj broj. Svaka promjena povećava točno jedan brojač.
    /// </summary>
    // v10: nalaz 7.4 (A) — u Single Partu bez lima nula DIJELA je nula PROGRAMA. Placement više ne normalizira
    //      dio po bounding boxu, pa se odabrana nul-točka doista prenosi u koordinate izlaza. MIJENJA G-kod.
    // v11: T2 — `CutSequence` nosi vlastiti `PierceTime`. G-kod se NE mijenja, ali mijenja se SEMANTIKA
    //      cacheiranog `ToolpathProgram`-a: spremljene sekvence iz v10 nemaju to polje, pa bi im deserijalizacija
    //      dala default umjesto stvarne tehnologije — tiho krivo vrijeme u simulaciji i planiranju pauza.
    //      Bump je jedini način da takav zapis nikad ne uđe u runtime; migracija se namjerno ne uvodi (cache
    //      nije izvor istine, putanja se preračuna).
    public const int PipelineVersion = 11;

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
    /// <remarks>
    /// F0 (ADR-047 §5.4): svaki izvor nosi i identitet importera — promjena paketa ili naših pravila uvoza mijenja hash.
    /// Projekt bez DXF izvora daje IDENTIČAN hash kao prije F0 (provider se tada ne poziva i smije biti <c>null</c>).
    /// Za projekt s izvorima <c>null</c> provider baca <see cref="InvalidOperationException"/>: pozivatelj tada cache
    /// ne smije ni spremiti ni prihvatiti.
    /// </remarks>
    public static string ComputeInputHash(
        IReadOnlyList<ProjectDxfSource> sources, TechnologySettings technology, IImportIdentityProvider? importIdentities)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(technology);
        if (sources.Count > 0 && importIdentities is null)
        {
            throw new InvalidOperationException("Projekt ima DXF izvore, a identitet importera nije dostupan (F0).");
        }

        var builder = new StringBuilder();
        foreach (var source in sources)
        {
            builder.Append(source.FileName).Append('|').Append(source.Sha256).Append('|')
                .Append(importIdentities!.GetIdentity(source).Canonical()).Append('\n');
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

        // ADR-045 A-8.2b.3: canonical je sada definiran nad NOVIM modelom (ConditionRuleDef, WHEN→THEN). Prazan
        // ruleset i dalje daje IDENTIČAN canonical kao „bez PathRules" (backward-compat za tehnologije bez pravila).
        // Ne-prazan ulazi deterministički: redoslijed = deklarirani; svaki def nosi SVE uvjete/akciju, pa promjena
        // bilo kojeg WHEN ili THEN parametra (ili redoslijeda) mijenja fingerprint. Name je PROVENANCE → NE ulazi.
        // NAPOMENA: rulesetima S PRAVILIMA se fingerprint namjerno mijenja (nova reprezentacija) → jednokratni cache
        // miss/regeneracija je prihvaćena posljedica (A-8.2b odluka 3); PipelineVersion se NE bumpa (izlaz nepromijenjen).
        if (t.PathRules.Rules.Count == 0)
        {
            return baseText;
        }

        var builder = new StringBuilder(baseText).Append("\npathRules=");
        foreach (var rule in t.PathRules.Rules)
        {
            // Fiksni redoslijed polja; null uvjet = prazno (deterministički). WHEN: kind/shape/min/max/arc/ang. THEN: f/d.
            builder.Append(string.Create(CultureInfo.InvariantCulture,
                $"k={rule.Kind}:sh={rule.Shape}:min={Opt(rule.MinSize)}:max={Opt(rule.MaxSize)}:arc={Opt(rule.MaxArcDiameter)}:ang={Opt(rule.MaxCornerAngleDeg)}:f={rule.FeedFactor:R}:d={rule.DistanceBeforeMm:R},{rule.DistanceAfterMm:R}|"));
        }

        return builder.ToString();
    }

    // Opcijski uvjet u canonical: vrijednost (invariant, "R") ili prazno kad je null. Deterministički.
    private static string Opt(double? value)
        => value.HasValue ? value.Value.ToString("R", CultureInfo.InvariantCulture) : string.Empty;
}
