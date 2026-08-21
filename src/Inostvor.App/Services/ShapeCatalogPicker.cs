using Inostvor.App.Controls;
using Inostvor.Core.Abstractions;
using Inostvor.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Inostvor.App.Services;

/// <summary>
/// WinUI implementacija vizualnog kataloga oblika (ADR-017 Faza B). Za svaki oblik pre-renderira
/// piktogram iz njegove PREVIEW scene (<see cref="ThumbnailRenderer"/>), prikaže rešetku pločica u
/// <see cref="ContentDialog"/> i vrati Id odabranog oblika.
/// </summary>
public sealed class ShapeCatalogPicker : IShapeCatalogPicker
{
    private const int ThumbnailSize = 96;

    private readonly Func<ShapeCatalogViewModel> _catalog;
    private readonly Func<XamlRoot?> _xamlRoot;

    public ShapeCatalogPicker(Func<ShapeCatalogViewModel> catalog, Func<XamlRoot?> xamlRoot)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(xamlRoot);
        _catalog = catalog;
        _xamlRoot = xamlRoot;
    }

    public async Task<string?> PickShapeAsync()
    {
        var root = _xamlRoot();
        if (root is null)
        {
            return null;
        }

        var tiles = _catalog().Entries
            .Select(e => new ShapeTile(e.Id, e.DisplayName, e.Category, ThumbnailRenderer.Render(e.Preview, ThumbnailSize)))
            .ToList();

        var view = new ShapeCatalogView(tiles);
        var dialog = new ContentDialog
        {
            Title = "Novi oblik",
            XamlRoot = root,
            CloseButtonText = "Odustani",
            Content = view,
        };

        string? picked = null;
        view.ShapeChosen += id =>
        {
            picked = id;
            dialog.Hide();
        };

        await dialog.ShowAsync();
        return picked;
    }
}
