using System.Globalization;
using Inostvor.Cad;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Windows.Storage.Pickers;

namespace Inostvor.App;

/// <summary>Nesting → DXF otvorenog lima (s izrezima i vodovima) i DXF ostatka lima.</summary>
public sealed partial class MainWindow
{
    /// <summary>Stanje stavki se računa pri otvaranju izbornika (ostatak se mijenja i bez promjene popisa pozicija).</summary>
    private void OnSheetDxfMenuOpening(object? sender, object e)
    {
        SheetDxfMenuSheet.IsEnabled = ViewModel.Nesting.CanSaveSheetDrawing;
        SheetDxfMenuRemnant.IsEnabled = ViewModel.Nesting.CanSaveRemnantDrawing;
    }

    /// <summary>
    /// „Rasporedi preostale": postojeći komadi ostaju na mjestu; ako su u galeriji odabrane pozicije, slažu se samo one
    /// (ostale kasnije idu u rupe i ostatak lima), inače sve preostale količine.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "async void iz događaja: neuhvaćena iznimka ruši proces; greška se javlja korisniku.")]
    private async void OnArrangeRemainingClick(object sender, RoutedEventArgs e)
    {
        var nesting = ViewModel.Nesting;
        if (!nesting.CanArrangeRemaining)
        {
            return;
        }

        try
        {
            var selected = App.Services.GetRequiredService<Inostvor.ViewModels.ISelectionService>()
                .SelectedItems.OfType<Inostvor.Core.Model.Project.Part>().Select(p => p.Id).ToList();
            await nesting.ArrangeRemainingOnOpenSheetAsync(selected, CancellationToken.None);
        }
        catch (Exception ex)
        {
            await App.Services.GetRequiredService<Inostvor.Core.Abstractions.IMessageService>()
                .ShowAsync("Rasporedi preostale", ex.Message);
        }
    }

    private void OnSaveSheetDxfClick(object sender, RoutedEventArgs e) => SaveSheetDxf(ViewModel.Nesting.BuildSheetDrawing());

    private void OnSaveRemnantDxfClick(object sender, RoutedEventArgs e) => SaveSheetDxf(ViewModel.Nesting.BuildRemnantDrawing());

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "async void iz događaja: neuhvaćena iznimka ruši proces; greška se logira i javlja korisniku.")]
    private async void SaveSheetDxf((string Name, CadDocument Document)? drawing)
    {
        if (drawing is not { } item)
        {
            return;
        }

        Inostvor.App.Controls.CursorBlanker.EnsureVisible();   // strelica miša mora biti vidljiva u pickeru (i brojač ShowCursor)
        var messages = App.Services.GetRequiredService<Inostvor.Core.Abstractions.IMessageService>();
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = SafeFileName(item.Name),
            };
            picker.FileTypeChoices.Add("DXF", [".dxf"]);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            var file = await picker.PickSaveFileAsync();
            if (file is null)
            {
                return;
            }

            var saver = App.Services.GetRequiredService<ICadDocumentSaver>();
            var path = file.Path;
            var result = await Task.Run(() => saver.Save(item.Document, path, new CadSaveRequest(CadSaveMode.ExportCopy, AcknowledgeLoss: true)));
            if (result.Success)
            {
                ViewModel.StatusText = string.Create(CultureInfo.InvariantCulture, $"Spremljeno: {path}");
            }
            else
            {
                await messages.ShowAsync("DXF lima", "Spremanje nije uspjelo: " + result.Error);
            }
        }
        catch (Exception ex)
        {
            Microsoft.Extensions.Logging.LoggerExtensions.LogError(
                App.Services.GetRequiredService<Microsoft.Extensions.Logging.ILogger<MainWindow>>(),
                ex,
                "Izvoz DXF-a lima nije uspio.");
            await messages.ShowAsync("DXF lima", ex.Message);
        }
    }
}
