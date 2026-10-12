using System.Globalization;
using Inostvor.Core.Model.Project;

namespace Inostvor.Core.Abstractions;

/// <summary>
/// F0 (ADR-047 §5.4): identitet pretvorbe CAD izvora u <c>ImportedEntity</c> — ulazi u otisak CAD dijela i u
/// ključ projektnog cachea (ADR-006). Promjena BILO KOJEG dijela (format, importer, naša pravila, verzija paketa)
/// mijenja otisak → spremljene putanje tog dijela se ne koriste.
///
/// Pravilo brojača (§6 plana F0): sve PRIJE <c>ImportedEntity</c> → <see cref="RulesVersion"/> importera (paket
/// automatski kroz <see cref="PackageVersion"/>); sve NAKON → globalni <see cref="CacheKey.PipelineVersion"/>.
/// Svaka promjena povećava točno jedan brojač.
/// </summary>
public sealed class ImportIdentity
{
    public ImportIdentity(string format, string importerId, int rulesVersion, string packageVersion)
    {
        Format = RequireToken(format, nameof(format));
        ImporterId = RequireToken(importerId, nameof(importerId));
        ArgumentOutOfRangeException.ThrowIfLessThan(rulesVersion, 1);
        RulesVersion = rulesVersion;
        ArgumentException.ThrowIfNullOrWhiteSpace(packageVersion);
        if (packageVersion.Contains('\n', StringComparison.Ordinal))
        {
            throw new ArgumentException("Verzija paketa ne smije sadržavati novi red.", nameof(packageVersion));
        }

        PackageVersion = packageVersion;
    }

    /// <summary>Format izvora (npr. "DXF", "DWG").</summary>
    public string Format { get; }

    /// <summary>Importer (npr. "netDxf", "ACadSharp").</summary>
    public string ImporterId { get; }

    /// <summary>Ručna verzija NAŠIH pravila uvoza/pretvorbe — povećati pri svakoj promjeni koja može promijeniti geometriju.</summary>
    public int RulesVersion { get; }

    /// <summary>Verzija korištenog paketa, pročitana iz stvarnog assemblyja.</summary>
    public string PackageVersion { get; }

    /// <summary>Kanonski redak za otisak: <c>import=&lt;Format&gt;:&lt;ImporterId&gt;@r&lt;RulesVersion&gt;+&lt;PackageVersion&gt;</c>.</summary>
    public string Canonical()
        => string.Create(CultureInfo.InvariantCulture, $"import={Format}:{ImporterId}@r{RulesVersion}+{PackageVersion}");

    // Separatori kanonskog retka ne smiju se pojaviti u dijelovima — inače bi dva različita identiteta mogla dati isti redak.
    private static string RequireToken(string value, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, name);
        foreach (var separator in ":@+\n")
        {
            if (value.Contains(separator, StringComparison.Ordinal))
            {
                throw new ArgumentException("Vrijednost ne smije sadržavati ':', '@', '+' ni novi red.", name);
            }
        }

        return value;
    }
}

/// <summary>
/// F0: daje <see cref="ImportIdentity"/> za CAD izvor. Implementira ga sloj importera (Core ne zna biblioteke).
/// Nema zadane ni „nepoznate" implementacije — krivo ožičen DI mora pasti, a ne tiho dati otisak bez importera.
/// </summary>
public interface IImportIdentityProvider
{
    ImportIdentity GetIdentity(ProjectDxfSource source);
}
