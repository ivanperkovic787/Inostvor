using System.Collections.Specialized;
using Inostvor.ViewModels.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Inostvor.App;

/// <summary>
/// Traka kartica otvorenih CAD crteža. Izvor istine je <see cref="CadViewerViewModel.Tabs"/> / <see cref="CadViewerViewModel.ActiveTab"/>;
/// traka ih samo prikazuje, a klik i zatvaranje prosljeđuje VM-u (ActivateTab / CloseTabAsync). VM može odbiti (npr. spremanje u tijeku
/// ili Odustani), pa se odabir tada vraća na stvarno aktivnu karticu.
/// </summary>
public sealed partial class MainWindow
{
    private bool _syncingCadTabs;

    private void InitializeCadTabStrip()
    {
        ((INotifyCollectionChanged)CadViewer.Tabs).CollectionChanged += OnCadTabsChanged;
        CadViewer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CadViewer.ActiveTab))
            {
                SelectActiveCadTab();
            }
        };
        CadTabView.SelectionChanged += OnCadTabSelectionChanged;
        CadTabView.TabCloseRequested += OnCadTabCloseRequested;
        RebuildCadTabStrip();
    }

    private void OnCadTabsChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildCadTabStrip();

    private void RebuildCadTabStrip()
    {
        _syncingCadTabs = true;
        try
        {
            CadTabView.TabItems.Clear();
            foreach (var tab in CadViewer.Tabs)
            {
                var item = new TabViewItem { Tag = tab };
                UpdateCadTabItem(item, tab);
                tab.PropertyChanged += (_, _) => UpdateCadTabItem(item, tab);
                CadTabView.TabItems.Add(item);
            }
        }
        finally
        {
            _syncingCadTabs = false;
        }

        CadTabView.Visibility = CadViewer.Tabs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SelectActiveCadTab();
    }

    private static void UpdateCadTabItem(TabViewItem item, CadDrawingTab tab)
    {
        item.Header = tab.IsDirty ? tab.Title + " *" : tab.Title;
        ToolTipService.SetToolTip(item, tab.DisplayPath.Length > 0 ? tab.DisplayPath : tab.Title);
    }

    private void SelectActiveCadTab()
    {
        var active = CadViewer.ActiveTab;
        _syncingCadTabs = true;
        try
        {
            foreach (var entry in CadTabView.TabItems)
            {
                if (entry is TabViewItem item && ReferenceEquals(item.Tag, active))
                {
                    CadTabView.SelectedItem = item;
                    return;
                }
            }

            CadTabView.SelectedItem = null;
        }
        finally
        {
            _syncingCadTabs = false;
        }
    }

    private void OnCadTabSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingCadTabs || CadTabView.SelectedItem is not TabViewItem { Tag: CadDrawingTab tab })
        {
            return;
        }

        if (!ReferenceEquals(tab, CadViewer.ActiveTab) && !CadViewer.ActivateTab(tab))
        {
            SelectActiveCadTab(); // VM je odbio prebacivanje (spremanje u tijeku): traka opet pokazuje aktivnu karticu
            return;
        }

        FocusCadCommandLine();
    }

    private async void OnCadTabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args)
    {
        if (args.Tab.Tag is not CadDrawingTab tab)
        {
            return;
        }

        await CadViewer.CloseTabAsync(tab).ConfigureAwait(true);
        SelectActiveCadTab(); // Odustani / neuspjelo spremanje: kartica ostaje, traka mora pokazivati stvarno aktivnu
        FocusCadCommandLine();
    }

    private void FocusCadCommandLine()
    {
        if (ViewModel.IsCadMode && CadViewer.CanInquire)
        {
            CadCommandInput.Focus(FocusState.Programmatic);
        }
    }
}
