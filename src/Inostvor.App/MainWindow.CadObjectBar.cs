using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Inostvor.App;

/// <summary>
/// Traka Object Properties (kao AutoCAD): izbornik slojeva, boja, tip i debljina linije. Bez odabira izbornici mijenjaju zadana svojstva
/// novih objekata, s odabirom svojstva odabranih objekata. „Other …” otvara paletu boja odnosno biblioteku tipova linije.
/// </summary>
public sealed partial class MainWindow
{
    private const string KeyColor = "COLOR";
    private const string KeyLinetype = "LINETYPE";
    private const string KeyLineweight = "LINEWEIGHT";

    private bool _buildingObjectBar;

    private void InitializeCadObjectBar()
    {
        CadLayerPickerHost.Child = new Controls.CadLayerPicker(CadViewer, ReturnFocusToCadCommandLine, ReportLayerProblem).Root;
        HookBarCombo(CadBarColorCombo, KeyColor);
        HookBarCombo(CadBarLinetypeCombo, KeyLinetype);
        HookBarCombo(CadBarLineweightCombo, KeyLineweight);
        CadViewer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CadViewer.ObjectBarProperties))
            {
                // Odgođeno: promjena se često događa unutar SelectionChanged samog izbornika, a popis se ne smije mijenjati usred toga.
                DispatcherQueue.TryEnqueue(RebuildCadObjectBar);
            }
        };
        RebuildCadObjectBar();
    }

    private void HookBarCombo(ComboBox combo, string key)
    {
        combo.SelectionChanged += async (_, _) =>
        {
            if (_buildingObjectBar || combo.SelectedItem is not ComboBoxItem { Tag: string tag })
            {
                return;
            }

            var text = tag;
            if (string.Equals(tag, OtherTag, StringComparison.Ordinal))
            {
                text = key == KeyColor ? await PickAciColorAsync() : await PickLinetypeAsync();
                if (text is null)
                {
                    RebuildCadObjectBar(); // odustajanje: natrag na stvarnu vrijednost
                    ReturnFocusToCadCommandLine();
                    return;
                }
            }

            ReportLayerProblem(CadViewer.SetObjectBarProperty(key, text) ?? string.Empty);
            ReturnFocusToCadCommandLine();
        };
        combo.DropDownClosed += (_, _) => ReturnFocusToCadCommandLine();
    }

    private void RebuildCadObjectBar()
    {
        _buildingObjectBar = true;
        try
        {
            var rows = CadViewer.ObjectBarProperties;
            FillBarCombo(CadBarColorCombo, rows.FirstOrDefault(r => r.Key == KeyColor));
            FillBarCombo(CadBarLinetypeCombo, rows.FirstOrDefault(r => r.Key == KeyLinetype));
            FillBarCombo(CadBarLineweightCombo, rows.FirstOrDefault(r => r.Key == KeyLineweight));
        }
        finally
        {
            _buildingObjectBar = false;
        }
    }

    private static void FillBarCombo(ComboBox combo, CadGeneralPropertyRow? row)
    {
        combo.Items.Clear();
        if (row is null)
        {
            return;
        }

        var values = new List<string>(row.Options);
        if (row.Value.Length > 0 && !values.Contains(row.Value))
        {
            values.Add(row.Value);
        }

        foreach (var value in values)
        {
            combo.Items.Add(new ComboBoxItem { Tag = value, Content = BuildGeneralOptionContent(row.Key, value) });
        }

        if (row.Key is KeyColor or KeyLinetype)
        {
            combo.Items.Add(new ComboBoxItem { Tag = OtherTag, Content = new TextBlock { Text = "Other ..." } });
        }

        combo.PlaceholderText = row.Value.Length == 0 ? "različito" : string.Empty;
        combo.SelectedItem = row.Value.Length == 0
            ? null
            : combo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals(i.Tag as string, row.Value, StringComparison.Ordinal));
    }

    /// <summary>Biblioteka tipova linije (25 uobičajenih za strojarstvo i građevinu) s pregledom crte; vraća naziv ili <c>null</c> kad se odustane.</summary>
    private async Task<string?> PickLinetypeAsync()
    {
        var list = new ListView { Height = 360, Width = 430, SelectionMode = ListViewSelectionMode.Single };
        foreach (var def in CadLinetypeLibrary.All)
        {
            var preview = BuildGeneralOptionContent(KeyLinetype, def.Name);
            var text = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                Children = { preview, new TextBlock { Text = def.Description, FontSize = 11, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center } },
            };
            list.Items.Add(new ListViewItem { Tag = def.Name, Content = text });
        }

        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Tip linije",
            PrimaryButtonText = "U redu",
            CloseButtonText = "Odustani",
            DefaultButton = ContentDialogButton.Primary,
            Content = list,
        };
        var result = await dialog.ShowAsync();
        return result == ContentDialogResult.Primary && list.SelectedItem is ListViewItem { Tag: string name } ? name : null;
    }
}
