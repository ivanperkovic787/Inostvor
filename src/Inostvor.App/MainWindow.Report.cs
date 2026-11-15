using System.Globalization;
using Inostvor.Rendering.Report;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace Inostvor.App;

/// <summary>
/// Izvještaj rezanja (A4 PDF): jedan lim ILI cijeli JOB (rekapitulacija — jesu li sve pozicije složene — pa svi limovi po stroju,
/// materijalu i debljini). Jedna naredba: izbor opsega, broj ponavljanja otvorenog lima, spremanje u PDF ili ispis.
/// </summary>
public sealed partial class MainWindow
{
    private bool _reportOpen;

    /// <summary>Logotip za okvir izvještaja: <c>logo.png</c> ili <c>logo.jpg</c> uz program (nema ga = prazan okvir „LOGO").</summary>
    private static byte[]? LoadReportLogo()
    {
        foreach (var name in new[] { "logo.png", "logo.jpg" })
        {
            var path = Path.Combine(AppContext.BaseDirectory, name);
            if (File.Exists(path))
            {
                return File.ReadAllBytes(path);
            }
        }

        return null;
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // ostaje; nije vrijedno prekidati prijavu prave greške
        }
        catch (UnauthorizedAccessException)
        {
            // ostaje; nije vrijedno prekidati prijavu prave greške
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "async void iz događaja: neuhvaćena iznimka ruši proces; greška se logira i javlja korisniku.")]
    private async void OnReportClick(object sender, RoutedEventArgs e)
    {
        if (_reportOpen)
        {
            return;
        }

        _reportOpen = true;
        try
        {
            var nesting = ViewModel.Nesting;
            if (nesting.BuildCuttingReport(ViewModel.ProjectDisplayName, DateTime.Now) is null)
            {
                return;
            }

            var scope = new RadioButtons
            {
                Header = "Opseg izvještaja",
                SelectedIndex = 0,
                Items =
                {
                    "Cijeli JOB — rekapitulacija (jesu li sve pozicije složene) + svi limovi po stroju, materijalu i debljini",
                    "Samo otvoreni lim",
                },
            };
            var repeat = new NumberBox
            {
                Header = "Broj ponavljanja otvorenog lima",
                Value = nesting.OpenSheetRepeatCount,
                Minimum = 1,
                SmallChange = 1,
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
                Width = 220,
            };
            var info = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 420,
                Opacity = 0.7,
                Text = "Broj ponavljanja se zapisuje u lim (vrijeme i mase u izvještaju množe se njime). Svaki lim ima svoj broj ponavljanja; ovdje se postavlja onom koji je otvoren.",
            };

            var dialog = new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = "Izvještaj rezanja",
                Content = new StackPanel { Spacing = 12, Children = { scope, repeat, info } },
                PrimaryButtonText = "Spremi PDF",
                SecondaryButtonText = "Ispiši",
                CloseButtonText = "Zatvori",
                DefaultButton = ContentDialogButton.Primary,
            };

            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.None)
            {
                return;
            }

            var count = double.IsFinite(repeat.Value) ? (int)Math.Max(1, Math.Round(repeat.Value)) : 1;
            nesting.SetOpenSheetRepeatCount(count);

            // Izvještaj se gradi TEK sada (vrijeme ispisa = trenutak klika; broj ponavljanja već je upisan u lim). Gradnja radi na UI dretvi
            // jer privremeno otvara limove; crtanje u PDF ide u pozadinu.
            var now = DateTime.Now;
            var logo = LoadReportLogo();
            Action<Stream> write;
            string suggested;
            if (scope.SelectedIndex == 0)
            {
                var job = nesting.BuildJobReport(ViewModel.ProjectDisplayName, now, logo);
                write = stream => CuttingReportRenderer.WritePdf(stream, job);
                suggested = string.Create(CultureInfo.InvariantCulture, $"{ViewModel.ProjectDisplayName} - izvjestaj JOB");
            }
            else
            {
                var report = nesting.BuildCuttingReport(ViewModel.ProjectDisplayName, now, logo);
                if (report is null)
                {
                    return;
                }

                write = stream => CuttingReportRenderer.WritePdf(stream, report);
                suggested = string.Create(CultureInfo.InvariantCulture, $"{ViewModel.ProjectDisplayName} - {report.SheetLabel}");
            }

            if (result == ContentDialogResult.Primary)
            {
                var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = suggested };
                picker.FileTypeChoices.Add("PDF", new List<string> { ".pdf" });
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                var file = await picker.PickSaveFileAsync();
                if (file is null)
                {
                    return;
                }

                var path = file.Path;
                await Task.Run(() =>
                {
                    // Picker je već stvorio praznu datoteku: ako crtanje ne uspije, ne ostavlja se prazan PDF od 0 KB.
                    var written = false;
                    try
                    {
                        using (var stream = File.Create(path))
                        {
                            write(stream);
                        }

                        written = true;
                    }
                    finally
                    {
                        if (!written)
                        {
                            DeleteQuietly(path);
                        }
                    }
                });
            }
            else
            {
                // Ispis: privremeni PDF otvara se u zadanom pregledniku (Ctrl+P ondje); datoteka ostaje u privremenoj mapi.
                var temp = Path.Combine(Path.GetTempPath(), string.Create(CultureInfo.InvariantCulture, $"inostvor-izvjestaj-{Guid.NewGuid():N}.pdf"));
                await Task.Run(() =>
                {
                    using var stream = File.Create(temp);
                    write(stream);
                });
                _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(temp) { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            Microsoft.Extensions.Logging.LoggerExtensions.LogError(
                App.Services.GetRequiredService<Microsoft.Extensions.Logging.ILogger<MainWindow>>(),
                ex,
                "Izvještaj rezanja nije uspio.");
        }
        finally
        {
            _reportOpen = false;
        }
    }
}
