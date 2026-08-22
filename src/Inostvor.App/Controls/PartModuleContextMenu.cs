using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Inostvor.ViewModels;

namespace Inostvor.App.Controls;

/// <summary>
/// ADR-037 kontekstni ruter (2·C-1) — JEDNO mjesto istine za izbornik modula nad Partom, dijele ga
/// Explorer (stablo) i galerija. Pozivatelj prvo učini Part aktivnim (Current, O2), a ovaj samo
/// prikaže izbornik: Single Part (aktivno) · Uredi/Nesting („uskoro", disabled). Mode/„← Natrag"
/// dolaze u 2·C-2/3; ovdje Single Part samo aktivira postojeći Single Part tab (selection-driven).
/// </summary>
internal static class PartModuleContextMenu
{
    public static void ShowFor(FrameworkElement target, Windows.Foundation.Point position)
    {
        ArgumentNullException.ThrowIfNull(target);

        var flyout = new MenuFlyout();
        var singlePart = new MenuFlyoutItem { Text = "Single Part" };
        singlePart.Click += (_, _) => EnterSinglePart();
        flyout.Items.Add(singlePart);
        flyout.Items.Add(new MenuFlyoutItem { Text = "Uredi", IsEnabled = false });   // uskoro (CAD)
        flyout.Items.Add(new MenuFlyoutItem { Text = "Nesting", IsEnabled = false });  // uskoro

        flyout.ShowAt(target, new FlyoutShowOptions { Position = position });
    }

    // ADR-035 Inc 2·C-2: „Single Part" ulazi u SinglePart MODE (layout swap). Pozicija (Current) je
    // već postavljena desnim klikom; mode ne dira Job state. (Do 2·C-2 je ovo biralo Single Part tab.)
    private static void EnterSinglePart()
        => App.Services.GetRequiredService<MainViewModel>().EnterSinglePartCommand.Execute(null);
}
