namespace Inostvor.Import.AcadSharp;

/// <summary>
/// R3-C: interna tvornica dijelova DWG modula (plugin, identitet) za testove. Javna registracija je
/// <see cref="ServiceCollectionExtensions.AddInostvorDwgImport"/> (R3-E).
/// </summary>
internal static class AcadSharpImportModule
{
    public static AcadSharpImportPlugin CreatePlugin() => new();

    public static AcadSharpImportIdentityProvider CreateIdentityProvider() => new();
}
