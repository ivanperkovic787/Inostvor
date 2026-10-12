using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// F0 (ADR-047 §5.4): jedno mjesto za testni otisak. Fiksni testni identitet importera — testovi koji ne provjeravaju
/// identitet ne ovise o stvarnoj verziji netDxf-a.
/// </summary>
internal static class TestFingerprints
{
    public static readonly ImportIdentity Identity = new("DXF", "test-importer", 1, "0.0.0-test");

    public static IImportIdentityProvider Identities { get; } = new FixedImportIdentityProvider(Identity);

    public static PartFingerprintService Create() => new(Identities);

    public static PartFingerprintService Create(ImportIdentity identity) => new(new FixedImportIdentityProvider(identity));
}

/// <summary>Testni provider: isti identitet za svaki izvor.</summary>
internal sealed class FixedImportIdentityProvider : IImportIdentityProvider
{
    private readonly ImportIdentity _identity;

    public FixedImportIdentityProvider(ImportIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        _identity = identity;
    }

    public ImportIdentity GetIdentity(ProjectDxfSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return _identity;
    }
}
