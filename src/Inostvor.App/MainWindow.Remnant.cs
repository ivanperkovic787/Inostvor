using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Inostvor.App;

/// <summary>Dijalog „Ostatak": scenarij zadnjeg reza i pravila (razmak, minimalne širine, zaobljenje kuta).</summary>
public sealed partial class MainWindow
{
    /// <summary>Redoslijed u dijalogu → scenarij.</summary>
    private static readonly (RemnantMode Mode, string Text)[] RemnantChoices =
    [
        (RemnantMode.None, "Bez ostatka"),
        (RemnantMode.Vertical, "Okomita crta — ostatak desno"),
        (RemnantMode.Horizontal, "Vodoravna crta — ostatak gore"),
        (RemnantMode.LShape, "L-crta — jedan ostatak desno i gore"),
        (RemnantMode.TwoTopFull, "Dva ostatka — gore preko cijele širine + desno"),
        (RemnantMode.TwoRightFull, "Dva ostatka — desno preko cijele visine + gore"),
        (RemnantMode.Stepped, "Stepenasta crta — zaobilazi najistureniji komad"),
    ];

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "async void iz događaja: neuhvaćena iznimka ruši proces; greška se logira.")]
    private async void OnRemnantClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var nesting = ViewModel.Nesting;
            if (!nesting.CanEditRemnant)
            {
                return;
            }

            var current = nesting.GetRemnantOptions();
            var currentMode = nesting.GetRemnantMode();

            var list = new ListView { SelectionMode = ListViewSelectionMode.Single, MinWidth = 330 };
            foreach (var (choiceMode, choiceText) in RemnantChoices)
            {
                list.Items.Add(new ListViewItem { Tag = choiceMode, Content = choiceText });
            }

            list.SelectedIndex = Math.Max(0, Array.FindIndex(RemnantChoices, c => c.Mode == currentMode));

            NumberBox Field(string header, double value, string tip) => new()
            {
                Header = header,
                Value = value,
                Minimum = 0,
                SmallChange = 5,
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden,
                Width = 150,
                PlaceholderText = tip,
            };

            var offset = Field("Razmak crte od komada (mm)", current.OffsetMm, "npr. 10");
            var minWidth = Field("Min. širina korisnog ostatka (mm)", current.MinWidthMm, "npr. 100");
            var minX = Field("Min. širina trake X (mm)", current.MinStripXMm, "npr. 100");
            var minY = Field("Min. širina trake Y (mm)", current.MinStripYMm, "npr. 100");
            var radius = Field("Zaobljenje kuta, radijus (mm, 0 = bez)", current.CornerRadiusMm, "0");

            var fields = new StackPanel
            {
                Spacing = 8,
                Children = { offset, minWidth, minX, minY, radius },
            };
            var content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 24,
                Children = { list, fields },
            };

            var dialog = new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = "Ostatak",
                PrimaryButtonText = "Primijeni",
                CloseButtonText = "Odustani",
                DefaultButton = ContentDialogButton.Primary,
                Content = content,
            };

            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }

            static double V(NumberBox b) => double.IsFinite(b.Value) ? Math.Max(0.0, b.Value) : 0.0;

            var mode = list.SelectedItem is ListViewItem { Tag: RemnantMode m } ? m : RemnantMode.None;
            nesting.ApplyRemnantSettings(
                mode,
                new RemnantOptions
                {
                    OffsetMm = V(offset),
                    MinWidthMm = V(minWidth),
                    MinStripXMm = V(minX),
                    MinStripYMm = V(minY),
                    CornerRadiusMm = V(radius),
                });
        }
        catch (Exception ex)
        {
            Microsoft.Extensions.Logging.LoggerExtensions.LogError(
                App.Services.GetRequiredService<Microsoft.Extensions.Logging.ILogger<MainWindow>>(),
                ex,
                "Dijalog Ostatak nije uspio.");
        }
    }
}
