using Inostvor.ViewModels.Workspace;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Inostvor.App.Controls;

/// <summary>
/// Bira predložak sadržaja Workspace taba po TIPU panel-VM-a (ADR-013 rev.2 §6) — otvoren skup,
/// bez switcha u jezgri. Novi tab (Validation, Review, Output…) dodaje svoj tip + predložak.
/// </summary>
public sealed partial class WorkspacePanelContentSelector : DataTemplateSelector
{
    public DataTemplate? PropertiesTemplate { get; set; }

    public DataTemplate? ValidationTemplate { get; set; }

    public DataTemplate? SinglePartTemplate { get; set; }

    public DataTemplate? EmptyTemplate { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item switch
    {
        PropertiesPanelViewModel => PropertiesTemplate,
        ValidationPanelViewModel => ValidationTemplate,
        SinglePartPanelViewModel => SinglePartTemplate,
        _ => EmptyTemplate,
    };

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container)
        => SelectTemplateCore(item);
}
