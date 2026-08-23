using Microsoft.UI;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;

namespace Inostvor.App.Controls;

/// <summary>ADR-032 hard-gate: prošao → „✓", pao → „✗" (za Single Part checklistu).</summary>
public sealed partial class GateGlyphConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
        => value is true ? "✓" : "✗";

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}

/// <summary>ADR-032: zelena kad drži, crvena kad pada — za gate glyph i agregirani Ready banner.</summary>
public sealed partial class GateBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
        => new SolidColorBrush(value is true ? Colors.MediumSeaGreen : Colors.IndianRed);

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}

/// <summary>
/// ADR-035 (2·C-3b1e): 3×3 origin picker — ODABRANO sidro puno „◉", ostala prazna „○".
/// value = <c>OriginAnchor?</c> (SelectedOriginAnchor), parameter = ime sidra (npr. „BottomLeft").
/// Uspoređuje po imenu (bez ovisnosti o enum tipu u App sloju).
/// </summary>
public sealed partial class OriginAnchorGlyphConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
        => string.Equals(value?.ToString(), parameter as string, StringComparison.Ordinal) ? "◉" : "○";

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}

/// <summary>ADR-032 odluka C: eksplicitno agregirano stanje umjesto šest badgeova.</summary>
public sealed partial class ReadyTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
        => value is true ? "\U0001F7E2 Spremno za G-kod" : "\U0001F534 Nije spremno za G-kod";

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}
