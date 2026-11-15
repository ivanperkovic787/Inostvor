using System.Globalization;
using Inostvor.Rendering.Report;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace Inostvor.App;

/// <summary>A4 izvještaj rezanja otvorenog lima: broj ponavljanja, spremanje u PDF i ispis.</summary>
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

            var repeat = new NumberBox
            {
                Header = "Broj ponavljanja lima",
                Value = nesting.OpenSheetRepeatCount,
                Minimum = 1,
                SmallChange = 1,
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
                Width = 220,
            };
            var info = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 320, Opacity = 0.7, Text = "A4 izvještaj otvorenog lima: skica, pozicije, vrijeme, mase." };

            var dialog = new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = "Izvještaj rezanja",
                Content = new StackPanel { Spacing = 12, Children = { info, repeat } },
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

            // Izvještaj se gradi TEK sada (vrijeme ispisa = trenutak klika; broj ponavljanja već je upisan u lim).
            var report = nesting.BuildCuttingReport(ViewModel.ProjectDisplayName, DateTime.Now, LoadReportLogo());
            if (report is null)
            {
                return;
            }

            if (result == ContentDialogResult.Primary)
            {
                var picker = new FileSavePicker
                {
                    SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                    SuggestedFileName = string.Create(CultureInfo.InvariantCulture, $"{ViewModel.ProjectDisplayName} - {report.SheetLabel}"),
                };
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
                    using var stream = File.Create(path);
                    CuttingReportRenderer.WritePdf(stream, report);
                });
            }
            else
            {
                // Ispis: privremeni PDF otvara se u zadanom pregledniku (Ctrl+P ondje); datoteka ostaje u privremenoj mapi.
                var temp = Path.Combine(Path.GetTempPath(), string.Create(CultureInfo.InvariantCulture, $"inostvor-izvjestaj-{Guid.NewGuid():N}.pdf"));
                await Task.Run(() =>
                {
                    using var stream = File.Create(temp);
                    CuttingReportRenderer.WritePdf(stream, report);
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
