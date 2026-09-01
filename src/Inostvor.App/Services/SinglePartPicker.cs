using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Inostvor.App.Services;

/// <summary>
/// WinUI implementacija <see cref="ISinglePartPicker"/> (ADR-037 §5) — ContentDialog s listom VEĆ
/// OTVORENIH pozicija. „Otvori" je onemogućen dok korisnik EKSPLICITNO ne izabere jednu (bez auto-prve);
/// vraća odabranu poziciju ili null (Odustani). XamlRoot se dohvaća lijeno (kao <see cref="MessageService"/>).
/// </summary>
internal sealed class SinglePartPicker : ISinglePartPicker
{
    private readonly Func<XamlRoot?> _xamlRoot;

    public SinglePartPicker(Func<XamlRoot?> xamlRoot)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);
        _xamlRoot = xamlRoot;
    }

    public async Task<Part?> PickAsync(IReadOnlyList<Part> openPositions, string prompt)
    {
        ArgumentNullException.ThrowIfNull(openPositions);
        if (openPositions.Count == 0)
        {
            return null; // nema što ponuditi
        }

        var list = new ListView
        {
            ItemsSource = openPositions.ToList(),
            SelectionMode = ListViewSelectionMode.Single,
            DisplayMemberPath = nameof(Part.Name),
            MinWidth = 280,
            MaxHeight = 320,
        };

        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(list);

        var dialog = new ContentDialog
        {
            XamlRoot = _xamlRoot(),
            Title = "Odaberi poziciju",
            Content = panel,
            PrimaryButtonText = "Otvori",
            CloseButtonText = "Odustani",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false, // bez auto-prve — „Otvori" tek nakon izbora
        };

        list.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = list.SelectedItem is Part;

        return await dialog.ShowAsync() == ContentDialogResult.Primary
            ? list.SelectedItem as Part
            : null;
    }
}
