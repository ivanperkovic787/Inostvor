using System.Text;
using Inostvor.Cad;
using Inostvor.Rendering.Scene;

namespace Inostvor.App.Services;

/// <summary>
/// Korisnička biblioteka tipova linije: datoteka <c>cad-linetypes.lin</c> u mapi postavki (AutoCAD .lin format). Učitava se pri pokretanju;
/// promjene iz upravitelja tipova linije odmah se zapisuju i primjenjuju na CAD biblioteku i na renderer.
/// </summary>
internal static class CadLinetypeStore
{
    public static string Path { get; } = System.IO.Path.Combine(CadUserSettings.Directory, "cad-linetypes.lin");

    /// <summary>Učitava spremljene tipove (nikad ne baca: oštećena datoteka = samo ugrađeni tipovi).</summary>
    public static void Load()
    {
        try
        {
            if (File.Exists(Path))
            {
                Apply(CadLinetypeFile.Parse(File.ReadAllText(Path, Encoding.UTF8)).Types);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Apply([]);
        }
    }

    /// <summary>Zapisuje korisničke tipove i primjenjuje ih (biblioteka CAD-a + uzorci renderera).</summary>
    public static void SaveAndApply(IReadOnlyList<CadLinetypeDef> user)
    {
        ArgumentNullException.ThrowIfNull(user);
        Directory.CreateDirectory(CadUserSettings.Directory);
        File.WriteAllText(Path, CadLinetypeFile.ToLin(user), new UTF8Encoding(false));
        Apply(user);
    }

    /// <summary>Primjena bez zapisa: CAD biblioteka i uzorci renderera ostaju usklađeni.</summary>
    public static void Apply(IEnumerable<CadLinetypeDef> user)
    {
        CadLinetypeLibrary.SetUserDefined(user);
        LinetypePatternLibrary.SetUserPatterns(
            CadLinetypeLibrary.UserDefined.Select(d => KeyValuePair.Create(d.Name, d.Pattern.Select(v => (float)v).ToArray())));
    }
}
