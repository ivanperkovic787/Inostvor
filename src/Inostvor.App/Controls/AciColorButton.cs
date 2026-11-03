using System.Globalization;
using Inostvor.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace Inostvor.App.Controls;

/// <summary>
/// Odabir boje kao u Layer Manageru: bojica s ACI brojem na gumbu, paleta bojica i unos ACI 1–255. Za boju ispisa (<c>allowNone</c>) postoji
/// i izbor „kao objekt" (bez boje). Boja koja nije ACI (npr. iz ručno uređene tablice) prikazuje se kao „RGB" i ostaje sačuvana dok se ne zamijeni.
/// </summary>
internal sealed class AciColorButton : Button
{
    private static readonly int[] SwatchIndexes = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 30, 50, 70, 90, 110, 130, 150, 170, 190, 210, 230, 250, 251, 252, 253, 254, 255];

    private readonly bool _allowNone;
    private readonly string _noneText;
    private readonly Border _swatch = new() { Width = 14, Height = 14, BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Gray) };
    private readonly TextBlock _label = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly Flyout _flyout = new();
    private uint? _rgb;

    public AciColorButton(bool allowNone, string noneText, uint? rgb)
    {
        _allowNone = allowNone;
        _noneText = noneText;
        Padding = new Thickness(6, 3, 6, 3);
        MinHeight = 0;
        MinWidth = 0;
        Width = 104;
        HorizontalContentAlignment = HorizontalAlignment.Left;
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        content.Children.Add(_swatch);
        content.Children.Add(_label);
        Content = content;
        Flyout = _flyout;
        BuildFlyout();
        Rgb = rgb;
    }

    /// <summary>Odabrana boja kao 0xRRGGBB; <c>null</c> = „kao objekt" (samo kad je dopušteno).</summary>
    public uint? Rgb
    {
        get => _rgb;
        set
        {
            _rgb = value is { } v ? v & 0xFFFFFF : null;
            Refresh();
        }
    }

    public event EventHandler? Changed;

    /// <summary>ACI indeks (1–255) čija je boja jednaka zadanoj; <c>null</c> ako je nema.</summary>
    public static int? AciOf(uint rgb)
    {
        for (var i = 1; i <= 255; i++)
        {
            if (CadAci.ToRgb(i) == (rgb & 0xFFFFFF))
            {
                return i;
            }
        }

        return null;
    }

    private static Windows.UI.Color ColorOf(uint rgb) => Windows.UI.Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private void Refresh()
    {
        if (_rgb is not { } rgb)
        {
            _swatch.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
            _label.Text = _noneText;
            return;
        }

        _swatch.Background = new SolidColorBrush(ColorOf(rgb));
        _label.Text = AciOf(rgb) is { } aci ? aci.ToString(CultureInfo.InvariantCulture) : "RGB";
    }

    private void Choose(uint? rgb)
    {
        _flyout.Hide();
        Rgb = rgb;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void BuildFlyout()
    {
        var palette = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, MaximumRowsOrColumns = 9, ItemWidth = 26, ItemHeight = 26 };
        foreach (var index in SwatchIndexes)
        {
            var pick = new Button { Width = 22, Height = 22, Padding = new Thickness(0), MinHeight = 0, MinWidth = 0, Background = new SolidColorBrush(ColorOf(CadAci.ToRgb(index))) };
            ToolTipService.SetToolTip(pick, index.ToString(CultureInfo.InvariantCulture));
            var chosen = index;
            pick.Click += (_, _) => Choose(CadAci.ToRgb(chosen));
            palette.Children.Add(pick);
        }

        var entry = new TextBox { PlaceholderText = "ACI 1–255", Width = 110 };
        var apply = new Button { Content = "OK" };
        apply.Click += (_, _) =>
        {
            if (int.TryParse(entry.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value is >= 1 and <= 255)
            {
                Choose(CadAci.ToRgb(value));
            }
        };
        var entryRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 8, 0, 0) };
        entryRow.Children.Add(entry);
        entryRow.Children.Add(apply);
        var holder = new StackPanel();
        holder.Children.Add(palette);
        holder.Children.Add(entryRow);
        if (_allowNone)
        {
            var none = new Button { Content = _noneText, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
            none.Click += (_, _) => Choose(null);
            holder.Children.Add(none);
        }

        _flyout.Content = holder;
    }
}
