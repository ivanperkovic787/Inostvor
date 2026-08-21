using Microsoft.UI;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Inostvor.App.Controls;

/// <summary>
/// bool (IsSelected) → pozadinska kist za jasan row-highlight u stablu (odabrani redak).
/// true = suptilna teal podloga (uz kvačicu), false = prozirno.
/// </summary>
public sealed partial class BoolToHighlightBrushConverter : IValueConverter
{
    private static readonly Brush Selected = new SolidColorBrush(Color.FromArgb(0x40, 0x4E, 0xC9, 0xB0));
    private static readonly Brush Unselected = new SolidColorBrush(Colors.Transparent);

    public object Convert(object value, Type targetType, object parameter, string language)
        => value is true ? Selected : Unselected;

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}
