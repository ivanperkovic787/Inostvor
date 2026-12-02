using System.Collections.Specialized;
using Inostvor.App.Controls;
using Inostvor.ViewModels.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Inostvor.App;

/// <summary>
/// Traka kartica otvorenih CAD crteža: niska, uske kartice; aktivna je istaknuta (pozadina + narančasta crta), neaktivne su
/// zasivljene ali čitljive. Izvor istine je <see cref="CadViewerViewModel.Tabs"/> / <see cref="CadViewerViewModel.ActiveTab"/>;
/// traka ih samo prikazuje, a klik i zatvaranje prosljeđuje VM-u (ActivateTab / CloseTabAsync). VM može odbiti (spremanje u tijeku
/// ili Odustani), pa traka tada opet pokazuje stvarno aktivnu karticu.
/// </summary>
public sealed partial class MainWindow
{
    private const double CadTabMaxWidth = 150;

    private void InitializeCadTabStrip()
    {
        ((INotifyCollectionChanged)CadViewer.Tabs).CollectionChanged += (_, _) => RebuildCadTabStrip();
        CadViewer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CadViewer.ActiveTab))
            {
                RefreshCadTabStrip();
            }
        };
        RebuildCadTabStrip();
    }

    private void RebuildCadTabStrip()
    {
        CadTabPanel.Children.Clear();
        foreach (var tab in CadViewer.Tabs)
        {
            CadTabPanel.Children.Add(BuildCadTabItem(tab));
        }

        // "+" je uvijek vidljiv (i bez otvorenih crteža), pa se novi crtež može započeti odmah.
        CadTabPanel.Children.Add(BuildNewCadTabButton());
        CadTabStrip.Visibility = Visibility.Visible;
        RefreshCadTabStrip();
    }

    /// <summary>Polu-kartica „+“ iza zadnjeg crteža: otvara idući novi crtež (kao New), bez odlaska u izbornik.</summary>
    private Button BuildNewCadTabButton()
    {
        var button = new Button
        {
            Width = 26,
            Height = 22,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            Content = new FontIcon { Glyph = "", FontSize = 14, Foreground = (Brush)Application.Current.Resources["CadAccentBrush"] },
        };
        ToolTipService.SetToolTip(button, "Novi crtež");
        button.Click += (_, _) =>
        {
            if (CadViewer.NewDrawingInNewTab())
            {
                FocusCadCommandLineDeferred();
            }
        };
        return button;
    }

    private Border BuildCadTabItem(CadDrawingTab tab)
    {
        var title = new TextBlock
        {
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = CadTabMaxWidth - 34,
        };
        var close = new Button
        {
            Width = 22,
            Height = 22,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(0),
            Margin = new Thickness(4, 0, 0, 0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            Content = new FontIcon { Glyph = "", FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.Bold }, // X mora biti jasno vidljiv na tamnoj traci
        };
        ToolTipService.SetToolTip(close, "Zatvori crtež");
        close.Click += async (_, _) => await CloseCadTabAsync(tab).ConfigureAwait(true);

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(title);
        row.Children.Add(close);

        var item = new Border
        {
            Tag = tab,
            Child = row,
            Padding = new Thickness(8, 1, 3, 1),
            Margin = new Thickness(0, 0, 2, 0),
            MinHeight = 22,
            BorderThickness = new Thickness(0, 0, 0, 2),
            MaxWidth = CadTabMaxWidth,
        };
        item.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(item).Properties.IsLeftButtonPressed && !ReferenceEquals(tab, CadViewer.ActiveTab))
            {
                if (!CadViewer.ActivateTab(tab))
                {
                    RefreshCadTabStrip(); // VM je odbio prebacivanje (spremanje u tijeku)
                    return;
                }

                FocusCadCommandLineDeferred();
            }
        };
        item.PointerReleased += (_, _) => FocusCadCommandLineDeferred(); // klik na karticu: fokus se uzima tek nakon što je sustav obradio klik
        tab.PropertyChanged += (_, _) => RefreshCadTabStrip();
        item.ActualThemeChanged += (_, _) => RefreshCadTabStrip(); // nijansa crvenog X-a prati temu trake
        return item;
    }

    /// <summary>Naslovi (s * kad je nespremljeno), tooltipovi i isticanje aktivne kartice.</summary>
    private void RefreshCadTabStrip()
    {
        var active = CadViewer.ActiveTab;
        foreach (var element in CadTabPanel.Children)
        {
            if (element is not Border { Tag: CadDrawingTab tab } item || item.Child is not StackPanel row || row.Children[0] is not TextBlock title)
            {
                continue;
            }

            var isActive = ReferenceEquals(tab, active);
            title.Text = tab.IsDirty ? tab.Title + " *" : tab.Title;
            // Boja teksta se nasljeđuje iz STVARNE teme trake (svijetla/tamna iz Opcija), a ne iz teme aplikacije;
            // neaktivna kartica je samo prigušena, a podloga je neutralna siva koja se vidi na obje pozadine.
            title.ClearValue(TextBlock.ForegroundProperty);
            title.Opacity = isActive ? 1.0 : 0.72;
            title.FontWeight = isActive ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
            // X za zatvaranje je crven; nijansa prati STVARNU temu trake radi kontrasta (svijetla pozadina: tamnija crvena,
            // tamna pozadina: svjetlija crvena; oba oko 5:1 prema pozadini kartice).
            if (row.Children.Count > 1 && row.Children[1] is Button { Content: FontIcon closeIcon })
            {
                closeIcon.Foreground = new SolidColorBrush(item.ActualTheme == ElementTheme.Light
                    ? Windows.UI.Color.FromArgb(0xFF, 0xC6, 0x28, 0x28)
                    : Windows.UI.Color.FromArgb(0xFF, 0xFF, 0x52, 0x52));
            }

            item.Background = new SolidColorBrush(isActive
                ? Windows.UI.Color.FromArgb(0x38, 0x80, 0x80, 0x80)
                : Windows.UI.Color.FromArgb(0x14, 0x80, 0x80, 0x80));
            item.BorderBrush = isActive
                ? (Brush)Application.Current.Resources["CadAccentBrush"]
                : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            ToolTipService.SetToolTip(item, tab.DisplayPath.Length > 0 ? tab.DisplayPath : tab.Title);
        }
    }

    private async Task CloseCadTabAsync(CadDrawingTab tab)
    {
        await CadViewer.CloseTabAsync(tab).ConfigureAwait(true);
        RefreshCadTabStrip(); // Odustani / neuspjelo spremanje: kartica ostaje, traka mora pokazivati stvarno aktivnu
        FocusCadCommandLineDeferred();
    }

    /// <summary>Fokus u naredbeni redak nakon završetka obrade klika (inače ga klik na karticu odmah preuzima).</summary>
    private void FocusCadCommandLineDeferred()
    {
        // Prebacivanje kartice pokreće više asinkronih osvježavanja (scena, odabir, svojstva) koja mogu preuzeti fokus POSLIJE prvog
        // poziva; zato se fokus kratko ponavlja dok se ne zadrži u naredbenom retku (zadnji zahtjev poništava prethodne).
        var token = ++_cadFocusToken;
        var attempts = 0;
        _cadFocusTimer?.Stop();
        var timer = DispatcherQueue.CreateTimer();
        _cadFocusTimer = timer; // jaka referenca: bez nje GC može pokupiti mjerač usred Tick-a (AccessViolation u WinRT.Runtime)
        timer.Interval = TimeSpan.FromMilliseconds(60);
        timer.IsRepeating = true;
        timer.Tick += (_, _) =>
        {
            attempts++;
            if (token != _cadFocusToken || attempts > 8)
            {
                timer.Stop();
                return;
            }

            FocusCadCommandLine();
            if (attempts >= 3 && CadCommandInput.FocusState != FocusState.Unfocused)
            {
                timer.Stop();
            }
        };
        timer.Start();
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _cadFocusTimer;

    private int _cadFocusToken;

    private void FocusCadCommandLine()
    {
        if (ViewModel.IsCadMode && CadViewer.CanInquire && !CadCanvas.IsTextEditing)
        {
            CadCommandInput.Focus(FocusState.Programmatic);
        }
    }

    /// <summary>Neaktivna (onemogućena) ikona povijesti je prigušena; aktivna ima punu boju.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance", "CA1822:Mark members as static",
        Justification = "Ne smije biti static — generirani x:Bind kod je zove instancno (this.EnabledOpacity).")]
    public double EnabledOpacity(bool enabled) => enabled ? 1.0 : 0.35;
}
