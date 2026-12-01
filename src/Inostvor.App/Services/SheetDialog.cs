using System.Globalization;
using Inostvor.Core.Model.Project;
using Inostvor.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Inostvor.App.Services;

/// <summary>
/// N2a: WinUI dijalog za dodavanje lima. Materijal i debljina se PRIKAZUJU, ne uređuju — dolaze iz
/// proizvodne grupe, pa lim koji joj ne odgovara ovdje nije moguće napraviti. Operater upisuje samo
/// dimenzije i količinu.
///
/// Brojevi se parsiraju INVARIANT kulturom, dosljedno s ostatkom sučelja (npr. „Duljina reza: 1882.32 mm").
/// Neispravan ili nepozitivan unos gasi „Dodaj" umjesto da se tiho pretvori u nulu.
/// </summary>
public sealed class SheetDialog : ISheetDialog
{
    private readonly Func<XamlRoot?> _xamlRoot;

    public SheetDialog(Func<XamlRoot?> xamlRoot)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);
        _xamlRoot = xamlRoot;
    }

    public Task<SheetDefinition?> AskAsync(string material, double thicknessMm)
        => ShowAsync("Dodaj lim", "Dodaj", material, thicknessMm, JobDefaults.DefaultSheetWidthMm, JobDefaults.DefaultSheetHeightMm, JobDefaults.DefaultSheetQuantity); // količina 0 = neograničeno

    /// <summary>
    /// N2c: ista forma, popunjena vrijednostima postojeće zalihe. Promjena ovdje vrijedi za SVU količinu te
    /// zalihe — mijenja se sirovina, ne pojedini komad lima.
    /// </summary>
    public Task<SheetDefinition?> EditAsync(SheetStock current)
    {
        ArgumentNullException.ThrowIfNull(current);
        return ShowAsync(
            "Svojstva lima", "Spremi",
            current.Material, current.ThicknessMm,
            current.Width, current.Height, current.Quantity);
    }

    private async Task<SheetDefinition?> ShowAsync(
        string title,
        string confirmText,
        string material,
        double thicknessMm,
        double initialWidth,
        double initialHeight,
        int initialQuantity)
    {
        var root = _xamlRoot();
        if (root is null)
        {
            return null;
        }

        var width = NumberBox("Širina (mm)", initialWidth);
        var height = NumberBox("Visina (mm)", initialHeight);
        var quantity = NumberBox("Količina *", initialQuantity);

        var panel = new StackPanel { Spacing = 10, MinWidth = 280 };
        panel.Children.Add(new TextBlock
        {
            Text = string.Create(CultureInfo.InvariantCulture, $"{material} · {thicknessMm:0.#} mm"),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        });
        panel.Children.Add(new TextBlock
        {
            Text = "Materijal i debljina dolaze iz grupe i ne mijenjaju se ovdje.",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
        });
        panel.Children.Add(width.Container);
        panel.Children.Add(height.Container);
        panel.Children.Add(quantity.Container);
        panel.Children.Add(new TextBlock
        {
            Text = "* 0 = neograničena količina (složit će se onoliko limova koliko treba)",
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
        });

        var dialog = new ContentDialog
        {
            Title = title,
            XamlRoot = root,
            PrimaryButtonText = confirmText,
            CloseButtonText = "Odustani",
            DefaultButton = ContentDialogButton.Primary,
            Content = panel,
        };

        void Revalidate(object? sender, TextChangedEventArgs e)
            => dialog.IsPrimaryButtonEnabled =
                Parse(width.Input) > 0 && Parse(height.Input) > 0 && Parse(quantity.Input) >= 0;

        width.Input.TextChanged += Revalidate;
        height.Input.TextChanged += Revalidate;
        quantity.Input.TextChanged += Revalidate;
        Revalidate(null, null!);

        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary)
        {
            return null;
        }

        return new SheetDefinition
        {
            Width = Parse(width.Input),
            Height = Parse(height.Input),
            Quantity = (int)Parse(quantity.Input),
        };
    }

    /// <summary>Neispravan unos daje -1, što svaka provjera iznad odbacuje — nikad tiha nula.</summary>
    private static double Parse(TextBox box)
        => double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : -1.0;

    private static (StackPanel Container, TextBox Input) NumberBox(string label, double initial)
    {
        var input = new TextBox
        {
            Text = string.Create(CultureInfo.InvariantCulture, $"{initial:0.#}"),
        };

        var container = new StackPanel { Spacing = 2 };
        container.Children.Add(new TextBlock { Text = label, FontSize = 12 });
        container.Children.Add(input);
        return (container, input);
    }
}
