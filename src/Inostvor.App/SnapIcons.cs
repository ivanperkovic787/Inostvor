using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace Inostvor.App;

/// <summary>
/// Ikone object snapa za izbornik (Shift/Ctrl + desni klik), postavke snapa i Alati → Opcije. Crteži su ISTI kao na alatnoj traci
/// (obris + narančasta točka); XAML je u <see cref="SnapIconXaml"/>.
/// </summary>
internal static class SnapIcons
{
    /// <summary>Kod vrste snapa (END, MID, …) iz naziva „Završna točka (END)"; <c>null</c> kad naziv nema kod u zagradi.</summary>
    internal static string? CodeOf(string name)
    {
        var open = name.IndexOf('(', StringComparison.Ordinal);
        var close = name.IndexOf(')', StringComparison.Ordinal);
        return open < 0 || close < open + 2 ? null : name.Substring(open + 1, close - open - 1);
    }

    /// <summary>Nova ikona (svaki element se gradi iznova); <c>null</c> za nepoznati kod.</summary>
    internal static UIElement? Create(string code)
        => SnapIconXaml.For(code) is { } xaml ? (UIElement)XamlReader.Load(xaml) : null;

    /// <summary>Sadržaj stavke/potvrdnog okvira: ikona snapa ispred teksta.</summary>
    internal static StackPanel Label(string name, string text)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (CodeOf(name) is { } code && Create(code) is { } icon)
        {
            panel.Children.Add(icon);
        }

        panel.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        return panel;
    }
}
