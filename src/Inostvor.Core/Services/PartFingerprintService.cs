using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;

namespace Inostvor.Core.Services;

/// <summary>
/// Deterministički otisak CAM-ulaza dijela (ADR-014). Kanonski tekst → SHA-256. Tehnologija ide
/// kroz <see cref="CacheKey.CanonicalTechnology"/> (jedno mjesto istine s ADR-006 cacheom); DXF
/// nosi Sha256 sadržaja (promjena datoteke invalidira otisak); oblik nosi sortirane parametre.
/// </summary>
public sealed class PartFingerprintService : IPartFingerprintService
{
    private readonly IImportIdentityProvider _importIdentities;

    /// <param name="importIdentities">
    /// F0 (ADR-047 §5.4): identitet importera ulazi u otisak CAD dijela. Obavezan — bez zadane ili „nepoznate" vrijednosti.
    /// </param>
    public PartFingerprintService(IImportIdentityProvider importIdentities)
    {
        ArgumentNullException.ThrowIfNull(importIdentities);
        _importIdentities = importIdentities;
    }

    public PartProcessingFingerprint Compute(Part part, IReadOnlyList<ProjectDxfSource> dxfSources)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(dxfSources);

        var builder = new StringBuilder();
        builder.Append("kind=").Append(part.Source.Kind).Append('\n');

        if (part.Source.Kind == PartSourceKind.Dxf)
        {
            ProjectDxfSource? found = null;
            foreach (var source in dxfSources)
            {
                if (source.Id == part.Source.DxfSourceId)
                {
                    found = source;
                    break;
                }
            }

            builder.Append("dxf=").Append(part.Source.DxfSourceId).Append(':').Append(found?.Sha256 ?? "").Append('\n');

            // F0: identitet pretvorbe (format, importer, naša pravila, verzija paketa). Samo CAD grana — oblici ga ne dobivaju.
            // Nepostojeći izvor nema što uvesti; dio se ionako ne može razriješiti, pa je izričit „none" dovoljan.
            builder.Append(found is null ? "import=none" : _importIdentities.GetIdentity(found).Canonical()).Append('\n');
        }
        else
        {
            builder.Append("shape=").Append(part.Source.ShapeTemplateId).Append('\n');
            foreach (var pair in part.Source.ShapeParameters.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                builder.Append(pair.Key).Append('=')
                    .Append(pair.Value.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
            }
        }

        builder.Append("thickness=").Append(part.ThicknessMm.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
        builder.Append("origin=")
            .Append(part.OriginOffset.X.ToString("R", CultureInfo.InvariantCulture)).Append(',')
            .Append(part.OriginOffset.Y.ToString("R", CultureInfo.InvariantCulture)).Append('\n');

        // ADR-024: „NE REZATI" mijenja putanju → mora u otisak (sortirano, deterministički).
        builder.Append("excluded=");
        foreach (var id in part.ExcludedContourIds.Select(c => c.Value).OrderBy(v => v))
        {
            builder.Append(id).Append(',');
        }

        builder.Append('\n');

        // Namjena konture „Zadrži lim" mijenja putanju → u otisak (sortirano). Prazno = zadano; red se dodaje samo kad
        // postoji, da otisci postojećih poslova ostanu NEPROMIJENJENI (cache i potvrde odstupanja ostaju valjani).
        if (part.KeepSheetContourIds.Count > 0)
        {
            builder.Append("keepsheet=");
            foreach (var id in part.KeepSheetContourIds.Select(c => c.Value).OrderBy(v => v))
            {
                builder.Append(id).Append(',');
            }

            builder.Append('\n');
        }

        // „Rez po liniji" (kerf 0 po konturi) mijenja putanju → u otisak, uz isto pravilo: red samo kad postoji.
        // Strana lead-in/out mijenja položaj proboda → u otisak, red samo kad nije zadano (Auto = nepromijenjen otisak).
        if (part.LeadSide != Model.Project.LeadSide.Auto)
        {
            builder.Append("leadside=").Append((int)part.LeadSide).Append('\n');
        }

        if (part.CutOnLineContourIds.Count > 0)
        {
            builder.Append("onlinecut=");
            foreach (var id in part.CutOnLineContourIds.Select(c => c.Value).OrderBy(v => v))
            {
                builder.Append(id).Append(',');
            }

            builder.Append('\n');
        }

        // ADR-016: bez tehnologije = geometrija-only otisak. Dodjela tehnologije mijenja otisak
        // → reprocess proizvede putanju; to je jedini mehanizam invalidacije CAM rezultata.
        builder.Append(part.Technology is null
            ? "tech=none\n"
            : CacheKey.CanonicalTechnology(part.Technology));

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())))
            .ToLowerInvariant();
        return new PartProcessingFingerprint(hash);
    }
}

/// <summary>
/// Inkrementalni reprocess (ADR-014): dekorator <see cref="IPartProcessor"/> s cacheom INDEKSIRANIM
/// PO FINGERPRINTU (ne po PartId-u). Isti otisak ⇒ vrati spremljeni <see cref="PartResult"/> (bez
/// Geometry/CAM/Review), uz re-bind na traženi <see cref="Part.Id"/> (derivirani podaci su lokalni
/// i identični za identične ulaze). Promjena količine/materijala/naziva ne mijenja otisak → cache
/// pogodak; promjena geometrije/tehnologije/debljine mijenja SAMO otisak tog dijela → reprocess.
/// </summary>
public sealed class CachingPartProcessor : IPartProcessor
{
    private readonly IPartProcessor _inner;
    private readonly IPartFingerprintService _fingerprints;
    private readonly Dictionary<PartProcessingFingerprint, PartResult> _cache = new();

    public CachingPartProcessor(IPartProcessor inner, IPartFingerprintService fingerprints)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(fingerprints);
        _inner = inner;
        _fingerprints = fingerprints;
    }

    public PartResult Process(Part part, IReadOnlyList<ProjectDxfSource> dxfSources)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(dxfSources);

        var fingerprint = _fingerprints.Compute(part, dxfSources);
        if (_cache.TryGetValue(fingerprint, out var cached))
        {
            return cached.PartId == part.Id ? cached : cached with { PartId = part.Id };
        }

        var result = _inner.Process(part, dxfSources);
        _cache[fingerprint] = result;
        return result;
    }
}
