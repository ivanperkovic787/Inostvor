using Inostvor.Core.Abstractions;

namespace Inostvor.Sdk.Import;

/// <summary>
/// R3-E (R3-D18): import plugin koji daje identitet svog uvoza za otisak dijela i ključ cachea (F0, ADR-047 §5.4).
/// Zasebno sučelje — <see cref="IImportPlugin"/> je zamrznut (RC1). <see cref="ImportRouter"/> zahtijeva ga od SVAKOG
/// plugina: uvoz bez identiteta ne smije ući u otisak.
/// </summary>
public interface IImportIdentitySource
{
    IImportIdentityProvider CreateIdentityProvider();
}
