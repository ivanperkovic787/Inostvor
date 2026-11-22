using Inostvor.ViewModels.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Inostvor.App;

/// <summary>CAD ↔ JOB: dijalog spremanja izmijenjene pozicije i naredba „Dodaj crtež u JOB".</summary>
public sealed partial class MainWindow
{
    private void WireCadJobLink()
    {
        CadViewer.EditSavePrompt = AskEditSaveAsync;
        CadViewer.DrawingNamePrompt = AskDrawingNameAsync;
        CadViewer.EditSessionOpened += (_, _) => CadCanvas.RequestFit();
        CadMenuAddToJob.Click += OnCadAddToJobClick;
        CadMenuAddSelectionToJob.Click += OnCadAddSelectionToJobClick;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "async void iz događaja: neuhvaćena iznimka ruši proces; greška se prijavljuje korisniku.")]
    private async void OnCadAddSelectionToJobClick(object sender, RoutedEventArgs e)
    {
        try
        {
            await CadViewer.AddSelectionToJobAsync();
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "async void iz događaja: neuhvaćena iznimka ruši proces; greška se prijavljuje korisniku.")]
    private async void OnCadAddToJobClick(object sender, RoutedEventArgs e)
    {
        try
        {
            await CadViewer.AddDrawingToJobAsync();
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
        }
    }

    private async Task<string?> AskDrawingNameAsync(string suggested)
    {
        var name = new TextBox { Header = "Naziv pozicije", Text = suggested, MinWidth = 340 };
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Dodaj crtež u JOB",
            Content = name,
            PrimaryButtonText = "Dodaj",
            CloseButtonText = "Odustani",
            DefaultButton = ContentDialogButton.Primary,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? name.Text : null;
    }

    /// <summary>Tri izbora: prepiši poziciju (povratak u JOB), spremi kao novu poziciju (povratak u JOB), spremi kao crtež u mapu (ostaje u CAD-u).</summary>
    private async Task<CadEditSaveDecision> AskEditSaveAsync(string partName, bool convertsShape, string suggestedNewName)
    {
        var options = new RadioButtons
        {
            SelectedIndex = 0,
            Items =
            {
                $"Prepiši postojeću poziciju \"{partName}\" i vrati se u JOB",
                "Spremi kao novu poziciju i vrati se u JOB",
                "Spremi kao crtež u mapu (bez povratka u JOB)",
            },
        };

        var newName = new TextBox { Header = "Naziv nove pozicije", Text = suggestedNewName, IsEnabled = false };
        options.SelectionChanged += (_, _) => newName.IsEnabled = options.SelectedIndex == 1;

        var panel = new StackPanel { Spacing = 12, MinWidth = 380 };
        if (convertsShape)
        {
            panel.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = "Pozicija je parametarski oblik: prepisivanjem postaje DXF pozicija i parametri oblika se gube.",
            });
        }

        panel.Children.Add(options);
        panel.Children.Add(newName);

        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Spremi izmjene pozicije",
            Content = panel,
            PrimaryButtonText = "Spremi",
            CloseButtonText = "Odustani",
            DefaultButton = ContentDialogButton.Primary,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return new CadEditSaveDecision(CadEditSaveChoice.Cancel);
        }

        return options.SelectedIndex switch
        {
            0 => new CadEditSaveDecision(CadEditSaveChoice.OverwritePosition),
            1 => new CadEditSaveDecision(CadEditSaveChoice.SaveAsNewPosition, newName.Text),
            _ => new CadEditSaveDecision(CadEditSaveChoice.SaveAsDrawing),
        };
    }
}
