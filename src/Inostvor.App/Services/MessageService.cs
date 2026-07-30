using Inostvor.Core.Abstractions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Inostvor.App.Services;

/// <summary>
/// WinUI implementacija <see cref="IMessageService"/> (ADR-013 rev.2 §11.5) — potvrde/obavijesti
/// preko ContentDialoga. XamlRoot se dohvaća lijeno (u trenutku prikaza), kao kod
/// <see cref="FilePickerService"/>, jer prozor postoji tek nakon izgradnje hosta.
/// </summary>
internal sealed class MessageService : IMessageService
{
    private readonly Func<XamlRoot?> _xamlRoot;

    public MessageService(Func<XamlRoot?> xamlRoot)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);
        _xamlRoot = xamlRoot;
    }

    public async Task<bool> ConfirmAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = _xamlRoot(),
            Title = title,
            Content = message,
            PrimaryButtonText = "U redu",
            CloseButtonText = "Odustani",
            DefaultButton = ContentDialogButton.Primary,
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    public async Task ShowAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = _xamlRoot(),
            Title = title,
            Content = message,
            CloseButtonText = "U redu",
        };

        await dialog.ShowAsync();
    }
}
