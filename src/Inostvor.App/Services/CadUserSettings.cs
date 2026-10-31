namespace Inostvor.App.Services;

/// <summary>Mjesta korisničkih CAD datoteka (aliasi naredbi, zadane vrste snapa): mapa aplikacije u LocalAppData.</summary>
internal static class CadUserSettings
{
    public static string Directory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Inostvor");

    public static string AliasPath { get; } = Path.Combine(Directory, "cad-aliases.json");

    public static string OptionsPath { get; } = Path.Combine(Directory, "cad-options.json");
}
