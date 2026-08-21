using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Inostvor.App.Controls;

/// <summary>Jedna pločica u vizualnom katalogu oblika: piktogram + naziv + kategorija.</summary>
public sealed class ShapeTile
{
    public ShapeTile(string id, string name, string category, ImageSource thumbnail)
    {
        Id = id;
        Name = name;
        Category = category;
        Thumbnail = thumbnail;
    }

    public string Id { get; }

    public string Name { get; }

    public string Category { get; }

    public ImageSource Thumbnail { get; }
}

/// <summary>
/// Sadržaj dijaloga „Novi oblik" (ADR-017 Faza B): rešetka pločica s piktogramima. Klik na pločicu
/// javlja <see cref="ShapeChosen"/> sa stabilnim Id-om oblika; dijalog to koristi za zatvaranje.
/// </summary>
public sealed partial class ShapeCatalogView : UserControl
{
    public ShapeCatalogView(IReadOnlyList<ShapeTile> tiles)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        InitializeComponent();
        Grid.ItemsSource = tiles;
    }

    public event Action<string>? ShapeChosen;

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ShapeTile tile)
        {
            ShapeChosen?.Invoke(tile.Id);
        }
    }
}
