using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace Inostvor.App.Controls;

/// <summary>
/// WinUI ne prikazuje opis (ToolTip) nad onemogućenim (zasivljenim) gumbom, pa operater ne vidi čemu ikona služi dok ne postane
/// aktivna. Rješenje: gumb s opisom stavlja se u prozirni okvir koji preuzima opis; okvir ostaje „živ” i kad je gumb zasivljen.
/// Primjenjuje se jednom po učitanom stablu; već omotani i dinamički (ne-tekstualni) opisi ne diraju se.
/// </summary>
internal static class DisabledTooltips
{
    /// <summary>Omota sve gumbe s tekstualnim opisom ispod <paramref name="root"/>. Siguran za ponovni poziv.</summary>
    public static void Apply(DependencyObject root)
    {
        ArgumentNullException.ThrowIfNull(root);
        var targets = new List<ButtonBase>();
        Collect(root, targets);
        foreach (var button in targets)
        {
            Wrap(button);
        }
    }

    private static void Collect(DependencyObject node, List<ButtonBase> into)
    {
        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is ButtonBase button && button is not RepeatButton && ToolTipService.GetToolTip(button) is string { Length: > 0 }
                && VisualTreeHelper.GetParent(button) is StackPanel or Grid)
            {
                into.Add(button);
            }

            // Unutar predložaka stavki (ListView, ComboBox, TreeView) ne dira se ništa: njihovi gumbi se stvaraju i brišu po potrebi.
            if (child is not (ListViewBase or ComboBox or TreeView or MenuFlyoutPresenter))
            {
                Collect(child, into);
            }
        }
    }

    private static void Wrap(ButtonBase button)
    {
        var parent = VisualTreeHelper.GetParent(button);
        var tip = (string)ToolTipService.GetToolTip(button);
        var wrapper = new Border
        {
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            HorizontalAlignment = button.HorizontalAlignment,
            VerticalAlignment = button.VerticalAlignment,
            Margin = button.Margin,
        };
        ToolTipService.SetToolTip(wrapper, tip);

        switch (parent)
        {
            case StackPanel stack:
            {
                var index = stack.Children.IndexOf(button);
                if (index < 0)
                {
                    return;
                }

                stack.Children.RemoveAt(index);
                button.Margin = default;
                ToolTipService.SetToolTip(button, null);
                wrapper.Child = button;
                stack.Children.Insert(index, wrapper);
                break;
            }

            case Grid grid:
            {
                var index = grid.Children.IndexOf(button);
                if (index < 0)
                {
                    return;
                }

                Grid.SetRow(wrapper, Grid.GetRow(button));
                Grid.SetColumn(wrapper, Grid.GetColumn(button));
                Grid.SetRowSpan(wrapper, Grid.GetRowSpan(button));
                Grid.SetColumnSpan(wrapper, Grid.GetColumnSpan(button));
                grid.Children.RemoveAt(index);
                button.Margin = default;
                ToolTipService.SetToolTip(button, null);
                wrapper.Child = button;
                grid.Children.Insert(index, wrapper);
                break;
            }
        }
    }
}
