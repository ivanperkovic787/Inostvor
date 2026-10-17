using System.Reflection;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;

namespace Inostvor.Import.AcadSharp;

/// <summary>
/// R3-C (plan §13.6, R3-D8): identitet DWG uvoza za otisak CAD dijela — <c>import=DWG:ACadSharp.a2@r5+3.8.0</c>.
/// Format je dio identiteta, pa DWG i DXF nikad ne dijele ključ cachea. Verzija paketa čita se iz STVARNOG assemblyja.
/// Nije registriran u aplikaciji (R3-C); usmjeravanje po formatu dolazi s R3-D.
/// </summary>
internal sealed class AcadSharpImportIdentityProvider : IImportIdentityProvider
{
    public const string FormatDwg = "DWG";

    /// <summary>
    /// Revizija adaptera: promjena preslikavanja koja može promijeniti izlaz podiže broj.
    /// a2 (R3-D15): ELLIPSE iz DWG-a uvozi se (prije: nepodržan s razlogom); pravila Common-a nepromijenjena (r5).
    /// </summary>
    public const string ImporterId = "ACadSharp.a2";

    private readonly ImportIdentity _identity;

    public AcadSharpImportIdentityProvider()
        : this(PackageVersionOf(typeof(global::ACadSharp.CadDocument).Assembly), AcadSharpImporter.ConversionRulesVersion)
    {
    }

    /// <summary>Za testove: isti tok s izričitom verzijom paketa/pravila.</summary>
    internal AcadSharpImportIdentityProvider(string packageVersion, int rulesVersion)
        => _identity = new ImportIdentity(FormatDwg, ImporterId, rulesVersion, packageVersion);

    public ImportIdentity GetIdentity(ProjectDxfSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return _identity;
    }

    /// <summary>
    /// Verzija paketa: <see cref="AssemblyInformationalVersionAttribute"/> bez metapodataka iza '+'
    /// ("3.8.0+3a1c66b…" → "3.8.0"); bez nje verzija assemblyja. Bez ijedne → iznimka (nikad „nepoznato").
    /// Isto pravilo kao netDxf identitet (namjerno kopirano: adapteri ne ovise jedan o drugome).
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
