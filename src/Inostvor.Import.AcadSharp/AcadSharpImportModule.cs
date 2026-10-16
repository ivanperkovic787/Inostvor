namespace Inostvor.Import.AcadSharp;

/// <summary>
/// R3-C: jedino mjesto koje stvara dijelove DWG modula (plugin, identitet). Namjerno NIJE javna DI ekstenzija:
/// registracija i usmjeravanje po formatu dolaze s R3-D (vidi <see cref="AcadSharpImportPlugin"/>). Koriste ga testovi.
/// </summary>
internal static class AcadSharpImportModule
{
    public static AcadSharpImportPlugin CreatePlugin() => new();

    public static AcadSharpImportIdentityProvider CreateIdentityProvider() => new();
}
