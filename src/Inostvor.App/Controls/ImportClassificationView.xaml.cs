using Inostvor.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace Inostvor.App.Controls;

/// <summary>ADR-033 korak 4: sadržaj dijaloga klasifikacije uvoza (Stroj/Materijal/Debljina/Količina).</summary>
public sealed partial class ImportClassificationView : UserControl
{
    public ImportClassificationView(ImportClassificationViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public ImportClassificationViewModel ViewModel { get; }
}
