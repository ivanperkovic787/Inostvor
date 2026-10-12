using System.Reflection;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;

namespace Inostvor.Import.NetDxf;

/// <summary>
/// F0 (ADR-047 §5.4): identitet netDxf uvoza za otisak CAD dijela. Verzija paketa čita se iz STVARNOG assemblyja
/// (nadogradnja paketa automatski mijenja otisak); <see cref="NetDxfImporter.ConversionRulesVersion"/> je ručna verzija
/// naših pravila (promjena pravila mijenja otisak i bez nadogradnje paketa).
/// </summary>
internal sealed class NetDxfImportIdentityProvider : IImportIdentityProvider
{
    public const string FormatDxf = "DXF";
    public const string ImporterId = "netDxf";

    private readonly ImportIdentity _identity;

    public NetDxfImportIdentityProvider()
        : this(PackageVersionOf(typeof(global::netDxf.DxfDocument).Assembly), NetDxfImporter.ConversionRulesVersion)
    {
    }

    /// <summary>Za testove: isti tok s izričitom verzijom paketa/pravila.</summary>
    internal NetDxfImportIdentityProvider(string packageVersion, int rulesVersion)
        => _identity = new ImportIdentity(FormatDxf, ImporterId, rulesVersion, packageVersion);

    public ImportIdentity GetIdentity(ProjectDxfSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return _identity; // danas su svi izvori DXF; usmjeravanje po formatu dolazi s T7/R3
    }

    /// <summary>
    /// Verzija paketa: <see cref="AssemblyInformationalVersionAttribute"/> bez metapodataka iza '+' (npr. "3.0.1+3d24…" → "3.0.1");
    /// ako ga nema, verzija assemblyja. Bez ijedne → iznimka (nikad „nepoznato").
    /// </summary>
    internal static string PackageVersionOf(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var plus = informational.IndexOf('+', StringComparison.Ordinal);
            return plus > 0 ? informational[..plus] : informational;
        }

        return assembly.GetName().Version?.ToString()
            ?? throw new InvalidOperationException($"Assembly '{assembly.GetName().Name}' nema verziju — identitet importera se ne može odrediti.");
    }
}
