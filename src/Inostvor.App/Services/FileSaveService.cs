using Windows.Storage;
using Windows.Storage.Pickers;
using Inostvor.Core.Abstractions;

namespace Inostvor.App.Services;

/// <summary>WinUI 3 FileSavePicker (unpackaged: HWND inicijalizacija kao kod open pickera).</summary>
public sealed class FileSaveService : IFileSaveService
{
    private readonly Func<nint> _windowHandleProvider;

    public FileSaveService(Func<nint> windowHandleProvider)
    {
        ArgumentNullException.ThrowIfNull(windowHandleProvider);
        _windowHandleProvider = windowHandleProvider;
    }

    public async Task<string?> SaveTextAsync(string suggestedFileName, string extension, string content)
    {
        ArgumentNullException.ThrowIfNull(content);

        var file = await PickAsync(suggestedFileName, extension);
        if (file is null)
        {
            return null;
        }

        await FileIO.WriteTextAsync(file, content);
        return file.Path;
    }

    public async Task<string?> PickSavePathAsync(string suggestedFileName, string extension)
    {
        var file = await PickAsync(suggestedFileName, extension);
        if (file is null)
        {
            return null;
        }

        await DeleteEmptyPlaceholderAsync(file);
        return file.Path;
    }

    /// <summary>
    /// FileSavePicker stvara PRAZNU datoteku (0 B) čim se odabere ime. Ako se spremanje poslije odbije ili otkaže, ta bi prazna
    /// datoteka ostala i izgledala bi kao pokvaren crtež. Pozivatelj spremanje ionako obavlja sam (atomski, i na nepostojeće odredište),
    /// pa se prazan rezervirani zapis odmah briše; postojeća datoteka sa sadržajem se ne dira.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "čišćenje je usputno: neuspjeh brisanja ne smije spriječiti spremanje; odredište se i dalje može prepisati.")]
    private static async Task DeleteEmptyPlaceholderAsync(StorageFile file)
    {
        try
        {
            var properties = await file.GetBasicPropertiesAsync();
            if (properties.Size == 0)
            {
                await file.DeleteAsync(StorageDeleteOption.PermanentDelete);
            }
        }
        catch (Exception)
        {
            // ostaje prazna datoteka kao i do sada; spremanje je i dalje valjano
        }
    }

    private async Task<StorageFile?> PickAsync(string suggestedFileName, string extension)
    {
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = suggestedFileName,
        };
        // Više formata odvojeno s ';' (npr. ".dxf;.dwg"): svaki je zasebna vrsta datoteke u pickeru, prva je zadana.
        foreach (var ext in extension.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            picker.FileTypeChoices.Add(
                ext == ".ino" ? "Inostvor projekt" : ext == ".dxf" ? "DXF crtež" : ext == ".dwg" ? "DWG crtež (AutoCAD 2004)" : "G-kod",
                new List<string> { ext });
        }
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _windowHandleProvider());

        return await picker.PickSaveFileAsync();
    }
}
