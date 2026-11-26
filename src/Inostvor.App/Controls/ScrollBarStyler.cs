using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace Inostvor.App.Controls;

/// <summary>
/// Vodoravna traka pomicanja koja se lako hvata (Nesting s puno pozicija): debela i stalno raširena umjesto tanke crte koja se širi
/// tek kad pokazivač stane točno na nju. Primjenjuje se samo na zadani ScrollViewer, bez globalnog mijenjanja izgleda aplikacije.
/// </summary>
internal static class ScrollBarStyler
{
    private const double Thickness = 18;

    /// <summary>Povećava veličinu trake i drži je raširenom; poziva se jednom kad se kontrola učita.</summary>
    public static void MakeThick(ScrollViewer viewer)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        viewer.Resources["ScrollBarSize"] = Thickness;
        viewer.Resources["ScrollBarThumbFill"] = new SolidColorBrush(Windows.UI.Color.FromArgb(0xCC, 0xF5, 0x9E, 0x0B));
        viewer.Resources["ScrollBarThumbFillPointerOver"] = new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0xFF, 0xB3, 0x2A));
        viewer.Resources["ScrollBarThumbFillPressed"] = new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0xFF, 0x9F, 0x1C));
        viewer.Resources["ScrollBarTrackFill"] = new SolidColorBrush(Windows.UI.Color.FromArgb(0x40, 0x80, 0x80, 0x80));

        void Apply()
        {
            foreach (var bar in Descendants<ScrollBar>(viewer))
            {
                bar.IndicatorMode = ScrollingIndicatorMode.MouseIndicator;
                if (bar.Orientation == Orientation.Horizontal)
                {
                    bar.MinHeight = Thickness;
                }
            }
        }

        if (viewer.IsLoaded)
        {
            Apply();
        }

        viewer.Loaded += (_, _) => Apply();
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var nested in Descendants<T>(child))
            {
                yield return nested;
            }
        }
    }
}
