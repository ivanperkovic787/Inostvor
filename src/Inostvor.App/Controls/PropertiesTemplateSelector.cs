using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Inostvor.App.Controls;

/// <summary>
/// Bira Properties predložak po TIPU odabranog modela (ADR-013 rev.2 §6/§7) — bez switcha u
/// jezgri. Novi modul dodaje svoj tip + predložak; selektor jezgre se ne mijenja (samo se
/// registrira novi DataTemplate). Predlošci se postavljaju iz XAML resursa.
/// </summary>
public sealed partial class PropertiesTemplateSelector : DataTemplateSelector
{
    public DataTemplate? PartTemplate { get; set; }

    /// <summary>ADR-036: Properties nad selekcijom (> 1 Part) — agregat s Mixed vrijednostima.</summary>
    public DataTemplate? SelectionTemplate { get; set; }

    public DataTemplate? SheetTemplate { get; set; }

    public DataTemplate? TechnologyTemplate { get; set; }

    public DataTemplate? MachineTemplate { get; set; }

    public DataTemplate? ReportTemplate { get; set; }

    public DataTemplate? EmptyTemplate { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item switch
    {
        SelectionPropertiesViewModel => SelectionTemplate, // ADR-036: > 1 Part → agregat (prije PartItemViewModel)
        PartItemViewModel => PartTemplate,
        SheetStock => SheetTemplate,
        TechnologyEntry => TechnologyTemplate,
        MachineProfileEditorViewModel => MachineTemplate,   // E1b-0: edit-buffer, ne goli record
        ManufacturingReport => ReportTemplate,
        _ => EmptyTemplate,
    };

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container)
        => SelectTemplateCore(item);
}
