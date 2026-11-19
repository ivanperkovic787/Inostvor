using System.Collections.ObjectModel;
using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// Više istovremeno otvorenih crteža. Pregledač je i dalje JEDAN pogled na JEDAN aktivni dokument (zato Undo/Redo, Spremi, Spremi kao,
/// odabir i naredbe uvijek djeluju na aktivnu karticu); kartice samo drže dokumente i spremljeno stanje rada neaktivnih crteža.
/// Povijest Undo/Redo i Dirty žive u <see cref="CadDocument"/> pa se prebacivanjem ne gube i ne miješaju. Prebacivanje najprije
/// prekida aktivnu naredbu (kao Esc), snima stanje aktivne kartice, a zatim vraća stanje odabrane.
/// </summary>
public sealed partial class CadViewerViewModel
{
    private readonly ObservableCollection<CadDrawingTab> _tabs = [];
    private ReadOnlyObservableCollection<CadDrawingTab>? _tabsView;
    private CadDrawingTab? _activeTab;

    /// <summary>Otvoreni crteži (kartice), redom otvaranja.</summary>
    public ReadOnlyObservableCollection<CadDrawingTab> Tabs => _tabsView ??= new ReadOnlyObservableCollection<CadDrawingTab>(_tabs);

    /// <summary>Aktivna kartica (dokument koji pregledač trenutno prikazuje) ili <c>null</c> kad nema otvorenog crteža.</summary>
    public CadDrawingTab? ActiveTab => _activeTab;

    /// <summary>Postoji barem jedan otvoren crtež.</summary>
    public bool HasTabs => _tabs.Count > 0;

    private void RaiseTabsState()
    {
        Raise(nameof(ActiveTab));
        Raise(nameof(HasTabs));
    }

    /// <summary>Otvara crtež u NOVOJ kartici (aktivna kartica ostaje otvorena sa svim stanjem). Već otvoren isti crtež samo se aktivira.</summary>
    public bool OpenInNewTab(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (_isSaving || _decisionPending)
        {
            return false;
        }

        if (FindOpenTab(path) is { } existing)
        {
            return ActivateTab(existing);
        }

        _openVersion++;
        IsLoading = false;
        return ApplyAsNewTab(path, Prepare(path));
    }

    /// <summary>Kao <see cref="OpenInNewTab"/>, ali čitanje i izgradnja scene idu na pozadinsku nit. <c>false</c> = neuspjeh ili zastarjeli zahtjev.</summary>
    public async Task<bool> OpenInNewTabAsync(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (_isSaving || _decisionPending)
        {
            return false;
        }

        if (FindOpenTab(path) is { } existing)
        {
            return ActivateTab(existing);
        }

        var version = ++_openVersion;
        IsLoading = true;
        try
        {
            var prepared = await Task.Run(() => Prepare(path)).ConfigureAwait(true);
            if (version != _openVersion)
            {
                return false;
            }

            IsLoading = false;
            return ApplyAsNewTab(path, prepared);
        }
        finally
        {
            if (version == _openVersion)
            {
                IsLoading = false;
            }
        }
    }

    /// <summary>Novi prazan crtež u novoj kartici.</summary>
    public bool NewDrawingInNewTab()
    {
        if (_isLoading || _isSaving || _decisionPending)
        {
            return false;
        }

        _openVersion++;
        AbortActiveWork();
        CaptureActiveTab();
        var document = new CadDocument();
        var tab = new CadDrawingTab(document)
        {
            Built = CadSceneBuilder.Build(document),
            HudName = "Novi crtež",
            HudStage = "CAD crtanje",
            HasView = true,
            ViewCenter = new Point2(100, 75),
            ViewScale = 4.0,
        };
        tab.CommandLog.Add("Novi crtež");
        AddAndActivate(tab);
        return true;
    }

    /// <summary>
    /// Prebacuje na odabranu karticu: aktivna naredba se prekida (bez promjene dokumenta), stanje aktivne kartice se pamti, a stanje
    /// odabrane vraća u cijelosti. <c>false</c> = kartica nije otvorena ili je spremanje/odluka u tijeku.
    /// </summary>
    public bool ActivateTab(CadDrawingTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (ReferenceEquals(tab, _activeTab))
        {
            return true;
        }

        if (!_tabs.Contains(tab) || _isSaving || _decisionPending)
        {
            return false;
        }

        AbortActiveWork();
        CaptureActiveTab();
        _activeTab = tab;
        InstallTab(tab);
        RaiseTabsState();
        return true;
    }

    /// <summary>
    /// Zatvara jednu karticu; ostale ostaju netaknute. Nespremljen crtež najprije postaje aktivan i pita Spremi / Ne spremaj / Odustani;
    /// Odustani (ili neuspjelo spremanje) ostavlja karticu otvorenom. Zatvaranjem aktivne aktivira se susjedna.
    /// </summary>
    public async Task<bool> CloseTabAsync(CadDrawingTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (!_tabs.Contains(tab) || _isSaving || _decisionPending)
        {
            return false;
        }

        if (tab.IsDirty)
        {
            if (!ActivateTab(tab) || !await ConfirmDiscardActiveAsync().ConfigureAwait(true) || !_tabs.Contains(tab))
            {
                return false;
            }
        }

        RemoveTab(tab);
        return true;
    }

    private CadDrawingTab? FindOpenTab(string path)
    {
        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        return _tabs.FirstOrDefault(t =>
            (t.Document.FilePath ?? t.Document.SourcePath) is { } open
            && string.Equals(SafeFullPath(open), full, StringComparison.OrdinalIgnoreCase));
    }

    private static string SafeFullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    private bool ApplyAsNewTab(string path, PreparedOpen prepared)
    {
        var result = prepared.Result;
        if (!result.Succeeded)
        {
            // Neuspjelo otvaranje ne dira otvorene crteže: samo poruka.
            Error = string.IsNullOrWhiteSpace(result.Error) ? "Datoteka se ne moze otvoriti." : result.Error;
            FinishOpenProfile();
            return false;
        }

        var applyPhase = Inostvor.Kernel.OpenProfile.Phase("5. primjena na UI niti (nova kartica: InstallTab, PushScene, viewport)");
        AbortActiveWork();
        CaptureActiveTab();
        var name = Path.GetFileName(path);
        var tab = new CadDrawingTab(result.Document!)
        {
            Built = prepared.Built,
            UnsupportedNotice = prepared.UnsupportedNotice,
            WarningsText = prepared.Warnings,
            HudName = name,
            HudStage = "CAD mode",
            HudFootprint = prepared.Footprint,
        };
        tab.CommandLog.Add("Otvoreno: " + name);
        AddAndActivate(tab);

        // Crtež se prvi put prikazuje u pogledu iz datoteke (zadnji pogled pri spremanju), a ne uklopljen na cijeli crtež.
        _savedViewPending = result.Document!.SavedView is not null;
        result.Document.ViewChanged = false;
        applyPhase.Dispose();
        FinishOpenProfile();
        return true;
    }

    private void AddAndActivate(CadDrawingTab tab)
    {
        _tabs.Add(tab);
        _activeTab = tab;
        InstallTab(tab);
        RaiseTabsState();
    }

    /// <summary>Prekida što je u tijeku na aktivnom crtežu (naredba, povlačenje gripa, mjerenje) bez gubitka onoga što je već u dokumentu.</summary>
    private void AbortActiveWork()
    {
        CancelGripDrag();
        AbortTool();
        ResetGesture();
    }

    private void CaptureActiveTab()
    {
        if (_activeTab is not { } tab || _document is null || !ReferenceEquals(tab.Document, _document))
        {
            return;
        }

        tab.Built = _built;
        tab.UnsupportedNotice = UnsupportedNotice;
        tab.WarningsText = WarningsText;
        tab.HudName = HudName;
        tab.HudFootprint = HudFootprint;
        tab.HudStage = HudStage;
        tab.HasView = _built is not null;
        tab.ViewCenter = Viewport.Camera.Center;
        tab.ViewScale = Viewport.Camera.Scale;
        tab.ViewHistory.Clear();
        tab.ViewHistory.AddRange(_viewHistory);
        tab.SelectionIds = [.. _selection.Ids];
        tab.ActiveLayerName = _activeLayerName;
        tab.PreviousLayerName = _previousLayerName;
        tab.DimStyleName = _activeDimStyleName;
        tab.SnapKinds = _snapKinds;
        tab.CommandLog.Clear();
        tab.CommandLog.AddRange(_commandLog);
        tab.LastPoint = _lastPoint;
        tab.SaveStatus = SaveStatus;
    }

    /// <summary>Postavlja dokument kartice kao aktivni i vraća njezino spremljeno stanje (zamjena dokumenta resetira pogled na zadano).</summary>
    private void InstallTab(CadDrawingTab tab)
    {
        var document = tab.Document;
        _savedViewPending = false; // tab ima vlastiti pogled (HasView); pogled iz datoteke vrijedi samo pri prvom otvaranju
        _selection.Clear();
        ResetGesture();
        _previewPaths = [];
        Document = document; // resetira upit, log, sloj, snap i svojstva na zadano; ispod se vraća što je kartica pamtila
        Error = null;
        _built = tab.Built ??= CadSceneBuilder.Build(document);
        UnsupportedNotice = tab.UnsupportedNotice;
        WarningsText = tab.WarningsText;
        HudName = tab.HudName;
        HudFootprint = tab.HudFootprint;
        HudStage = tab.HudStage;
        CursorText = string.Empty;
        _lastPoint = tab.LastPoint;
        _activeDimStyleName = tab.DimStyleName ?? CadDimStyle.DefaultName;
        RaiseDimStyleState();
        SetSnapKindsSilently(tab.SnapKinds ?? _defaultSnapKinds);

        _commandLog.Clear();
        _commandLog.AddRange(tab.CommandLog);
        Raise(nameof(CommandLineText));

        if (tab.ActiveLayerName is { } layer && document.FindLayer(layer) is { } found)
        {
            _activeLayerName = found.Name;
        }

        _layerHistory.Clear();
        _layerSession = null;
        _previousLayerName = tab.PreviousLayerName is { } previous && document.FindLayer(previous) is not null ? previous : null;
        Raise(nameof(ActiveLayerName));
        Raise(nameof(CanLayerPrevious));
        Raise(nameof(ActiveLayer));

        _viewHistory.Clear();
        _viewHistory.AddRange(tab.ViewHistory);
        SaveStatus = tab.SaveStatus;

        _selection.Set(tab.SelectionIds.Where(id => document.FindEntity(id) is not null));
        _lastLoggedSelectionCount = _selection.Count;
        UpdateSelectionText();
        RaiseSelectionState();
        RefreshProperties();

        PushScene(keepView: false);
        if (tab.HasView)
        {
            Viewport.Camera.CenterOn(tab.ViewCenter, tab.ViewScale);
            PushScene(keepView: true);
        }

        UpdateHudScale();
        RaiseSaveState();
    }

    private void RemoveTab(CadDrawingTab tab)
    {
        var index = _tabs.IndexOf(tab);
        ForgetEditSession(tab.Document);
        if (!ReferenceEquals(tab, _activeTab))
        {
            tab.Detach();
            _tabs.RemoveAt(index);
            RaiseTabsState();
            return;
        }

        AbortActiveWork();
        tab.Detach();
        _tabs.RemoveAt(index);
        _activeTab = null;
        if (_tabs.Count == 0)
        {
            ResetViewer();
        }
        else
        {
            _activeTab = _tabs[Math.Min(index, _tabs.Count - 1)];
            InstallTab(_activeTab);
        }

        RaiseTabsState();
    }

    /// <summary>Zamjena dokumenta aktivne kartice (Otvori/Novi crtež bez nove kartice) ili prva kartica kad još nema nijedne.</summary>
    private void BindDocumentToActiveTab(CadDocument document)
    {
        _viewHistory.Clear();
        if (_activeTab is null)
        {
            var tab = new CadDrawingTab(document);
            _tabs.Add(tab);
            _activeTab = tab;
        }
        else
        {
            if (!ReferenceEquals(_activeTab.Document, document))
            {
                ForgetEditSession(_activeTab.Document); // zamijenjen dokument više ne uređuje poziciju
            }

            _activeTab.Rebind(document);
        }

        RaiseTabsState();
    }

    private void ClearAllTabs()
    {
        foreach (var tab in _tabs)
        {
            ForgetEditSession(tab.Document);
            tab.Detach();
        }

        _tabs.Clear();
        _activeTab = null;
        _viewHistory.Clear();
        RaiseTabsState();
    }

    /// <summary>Otvaranje u aktivnoj kartici nije uspjelo: kartica bez dokumenta nestaje, a susjedna (ako postoji) postaje aktivna.</summary>
    private void ActivateNeighbourAfterLoss()
    {
        var index = _activeTab is null ? 0 : _tabs.IndexOf(_activeTab);
        if (_activeTab is { } lost)
        {
            lost.Detach();
            _tabs.Remove(lost);
            _activeTab = null;
        }

        if (_tabs.Count > 0)
        {
            var message = Error;
            _activeTab = _tabs[Math.Clamp(index, 0, _tabs.Count - 1)];
            InstallTab(_activeTab);
            Error = message;
        }

        RaiseTabsState();
    }
}
