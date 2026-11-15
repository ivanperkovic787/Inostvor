using System.Globalization;
using Inostvor.Cad;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace Inostvor.App;

/// <summary>JOB → „Izvezi odabrane pozicije": svaka odabrana pozicija u zasebnu DXF ili DWG datoteku u odabranoj mapi.</summary>
public sealed partial class MainWindow
{
    private bool _exportPartsOpen;

    private static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string([.. name.Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c)]).Trim().TrimEnd('.');
        return cleaned.Length == 0 ? "pozicija" : cleaned;
    }

    /// <summary>Slobodno ime datoteke u mapi (postojeće se nikad ne prepisuje): naziv, pa naziv (2), (3)…</summary>
    private static string UniquePath(string folder, string baseName, string extension, HashSet<string> used)
    {
        var candidate = Path.Combine(folder, baseName + extension);
        for (var i = 2; used.Contains(candidate) || File.Exists(candidate); i++)
        {
            candidate = Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{baseName} ({i}){extension}"));
        }

        used.Add(candidate);
        return candidate;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "async void iz događaja: neuhvaćena iznimka ruši proces; greška se logira i javlja korisniku.")]
    private async void OnExportPartsClick(object sender, RoutedEventArgs e)
    {
        if (_exportPartsOpen)
        {
            return;
        }

        _exportPartsOpen = true;
        try
        {
            var messages = App.Services.GetRequiredService<Inostvor.Core.Abstractions.IMessageService>();
            var drawings = ViewModel.BuildSelectedPartDrawings();
            if (drawings.Count == 0)
            {
                await messages.ShowAsync("Izvoz pozicija", "Nema odabranih pozicija. Odaberi jednu ili više pozicija u stablu ili galeriji.");
                return;
            }

            var format = new RadioButtons { Header = "Format", SelectedIndex = 0, Items = { "DXF", "DWG (AutoCAD 2004)" } };
            var list = new TextBlock
            {
                TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                MaxWidth = 420,
                Opacity = 0.7,
                Text = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Pozicije ({drawings.Count}): {string.Join(", ", drawings.Take(8).Select(d => d.Name))}{(drawings.Count > 8 ? ", …" : string.Empty)}. Svaka ide u zasebnu datoteku pod svojim nazivom; postojeće datoteke se ne prepisuju."),
            };

            var dialog = new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = "Izvezi odabrane pozicije",
                Content = new StackPanel { Spacing = 12, Children = { format, list } },
                PrimaryButtonText = "Odaberi mapu i izvezi",
                CloseButtonText = "Zatvori",
                DefaultButton = ContentDialogButton.Primary,
            };

            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }

            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            picker.FileTypeFilter.Add("*");
            var folder = await picker.PickSingleFolderAsync();
            if (folder is null)
            {
                return;
            }

            var extension = format.SelectedIndex == 1 ? ".dwg" : ".dxf";
            var saver = App.Services.GetRequiredService<ICadDocumentSaver>();
            var target = folder.Path;

            var (saved, errors) = await Task.Run(() =>
            {
                var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var ok = 0;
                var failed = new List<string>();
                foreach (var (name, document) in drawings)
                {
                    var path = UniquePath(target, SafeFileName(name), extension, used);
                    var result = saver.Save(document, path, new CadSaveRequest(CadSaveMode.ExportCopy, AcknowledgeLoss: true));
                    if (result.Success)
                    {
                        ok++;
                    }
                    else
                    {
                        failed.Add(string.Create(CultureInfo.InvariantCulture, $"{name}: {result.Error}"));
                    }
                }

                return (ok, failed);
            });

            ViewModel.StatusText = string.Create(CultureInfo.InvariantCulture, $"Izvezeno pozicija: {saved} od {drawings.Count} ({extension.ToUpperInvariant().TrimStart('.')}) u {target}");
            if (errors.Count > 0)
            {
                await messages.ShowAsync("Izvoz pozicija", "Neke pozicije nisu izvezene:\n" + string.Join("\n", errors));
            }
        }
        catch (Exception ex)
        {
            Microsoft.Extensions.Logging.LoggerExtensions.LogError(
                App.Services.GetRequiredService<Microsoft.Extensions.Logging.ILogger<MainWindow>>(),
                ex,
                "Izvoz odabranih pozicija nije uspio.");
            await App.Services.GetRequiredService<Inostvor.Core.Abstractions.IMessageService>().ShowAsync("Izvoz pozicija nije uspio", ex.Message);
        }
        finally
        {
            _exportPartsOpen = false;
        }
    }
}
