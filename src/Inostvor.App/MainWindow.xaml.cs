using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Inostvor.ViewModels;

namespace Inostvor.App;

public sealed partial class MainWindow : Window
{
    private bool _consoleExpanded; // F2 razvuče Output konzolu (AutoCAD stil)
    private bool _nestingSheetOpen; // N2b-2: prati PRIJELAZ otvaranja lima (fit samo tada, ne na svaki pomak)

    public MainWindow()
    {
        ViewModel = App.Services.GetRequiredService<MainViewModel>();
        Console = App.Services.GetRequiredService<ConsoleViewModel>();
        SinglePartHost = App.Services.GetRequiredService<SinglePartHost>();
        NestingSheetHost = App.Services.GetRequiredService<NestingSheetHost>();
        CadViewer = App.Services.GetRequiredService<Inostvor.ViewModels.Cad.CadViewerViewModel>();

        InitializeComponent();
        Inostvor.App.Services.CadLinetypeStore.Load(); // korisnički tipovi linije (.lin) prije gradnje traka
        Inostvor.App.Services.CadUiColors.LoadAndApply(); // akcentna boja ikona iz korisničkih postavki (zadano narančasta)
        CadCanvas.BackgroundRgb = Inostvor.App.Services.CadUiColors.BackgroundRgb;
        Inostvor.App.Services.CadUiColors.BackgroundChanged += rgb => CadCanvas.BackgroundRgb = rgb;
        void ApplyJobColors()
        {
            var bg = Inostvor.App.Services.CadUiColors.JobBackgroundRgb;
            var fill = Inostvor.App.Services.CadUiColors.JobSheetFillRgb;
            var edge = Inostvor.App.Services.CadUiColors.JobSheetEdgeRgb;
            JobCanvas.ApplyJobColors(bg, fill, edge);
            SinglePartCanvas.ApplyJobColors(bg, fill, edge);
            NestingSheetCanvas.ApplyJobColors(bg, fill, edge);
            ApplyPanel(JobToolbar, "toolbar");
            ApplyPanel(JobMainGrid, "side");
            ApplyPanel(JobConsole, "console");
            var galleryColor = Inostvor.App.Services.CadUiColors.PanelColor("gallery", out var galleryDark);
            JobGallery.ApplyBackground(galleryColor, galleryDark);
        }

        static void ApplyPanel(Panel panel, string key)
        {
            var color = Inostvor.App.Services.CadUiColors.PanelColor(key, out var dark);
            panel.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(color);
            panel.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        }

        ApplyJobColors();
        Inostvor.App.Services.CadUiColors.JobColorsChanged += ApplyJobColors;
        CadCanvas.ApplyElementColors(Inostvor.App.Services.CadUiColors.SceneColors, Inostvor.App.Services.CadUiColors.CrosshairColor);
        ApplyCadChrome();
        Inostvor.App.Services.CadUiColors.ElementsChanged += () =>
        {
            CadCanvas.ApplyElementColors(Inostvor.App.Services.CadUiColors.SceneColors, Inostvor.App.Services.CadUiColors.CrosshairColor);
            ApplyCadChrome();
        };

        // Klik na CAD gumb (traka, paleta crtanja/izmjene/kota) ne smije oteti fokus naredbenom retku.
        if (Content is FrameworkElement root)
        {
            root.Loaded += (_, _) =>
            {
                foreach (var host in new FrameworkElement[] { CadToolbar, CadPanelDraw, CadPanelModify, CadPanelDim, CadPanelSpecial, CadGroupStrip })
                {
                    DisableFocusOnButtons(host);
                }

                // Zasivljeni gumbi moraju i dalje pokazivati opis (WinUI ga inače ne prikazuje nad onemogućenim gumbom).
                Controls.DisabledTooltips.Apply(root);
            };
        }

        // C1 izrez 2: CAD gumbi se spajaju OVDJE (ne x:Bind) — isti razlog kao Single Part Undo/Redo.
        EnterCadButton.Command = ViewModel.EnterCadModeCommand;
        CadBackButton.Command = ViewModel.BackFromCadCommand;

        // JOB > Nedavno: projekt se na popis stavlja kad se otvori/spremi; popis se crta iz pamćenih putanja (bez pristupa disku).
        ViewModel.ProjectFileUsed += (_, path) =>
        {
            _recentProjects.Touch(path);
            RebuildRecentMenu();
        };
        RebuildRecentMenu();
        // CAD se pri prelasku u JOB samo parkira (crtež, odabir, povijest i pogled ostaju); povratak zatiče ostavljeno stanje.
        // Nespremljene izmjene štiti zatvaranje prozora (ConfirmCloseAsync) i otvaranje drugog crteža u CAD-u.
        CadNewButton.Click += OnCadNewClick;
        CadOpenButton.Click += OnCadOpenClick;
        CadSaveButton.Click += OnCadSaveClick;
        CadSaveAsButton.Click += OnCadSaveAsClick;
        CadDeleteButton.Click += (_, _) => StartCadTool("ERASE");
        CadUndoButton.Click += (_, _) => RunCadHistory(undo: true);
        CadRedoButton.Click += (_, _) => RunCadHistory(undo: false);
        CadFitButton.Click += (_, _) => FitAndRestoreFocus();
        CadZoomButton.Click += (_, _) => StartCadTool("ZOOM");
        CadDistButton.Click += (_, _) => StartCadDistance();
        CadCommandInput.KeyDown += OnCadCommandInputKeyDown;
        CadAreaButton.Click += (_, _) =>
        {
            CadViewer.AreaSelected();
            CadAreaButton.IsChecked = CadViewer.IsAreaActive;
        };
        CadMassButton.Click += (_, _) =>
        {
            CadViewer.MassPropsSelected();
            CadMassButton.IsChecked = CadViewer.IsMassActive;
        };
        CadListButton.Click += (_, _) =>
        {
            CadViewer.ListSelected();
            CadListButton.IsChecked = CadViewer.IsListActive;
        };

        // Izbornik: iste radnje kao gumbi (jedan put izvođenja, bez dupliciranja logike).
        CadMenuOpen.Click += OnCadOpenClick;
        CadMenuSave.Click += OnCadSaveClick;
        CadMenuSaveAs.Click += OnCadSaveAsClick;
        CadMenuBack.Click += (_, _) => ViewModel.BackFromCadCommand.Execute(null);
        CadMenuUndo.Click += (_, _) => RunCadHistory(undo: true);
        CadMenuRedo.Click += (_, _) => RunCadHistory(undo: false);
        CadMenuSelectAll.Click += (_, _) => CadViewer.SelectAll();
        CadMenuDelete.Click += (_, _) => StartCadTool("ERASE");
        CadMenuFit.Click += (_, _) => FitAndRestoreFocus();
        CadMenuDist.Click += (_, _) => StartCadDistance();
        CadMenuArea.Click += (_, _) => CadViewer.AreaSelected();
        CadMenuList.Click += (_, _) => CadViewer.ListSelected();
        CadMenuMass.Click += (_, _) => CadViewer.MassPropsSelected();
        CadMenuNew.Click += OnCadNewClick;

        // Slojevi: upravitelj, trenutni sloj iz objekta, prethodni sloj i prekidači trenutnog sloja (jedan put prema modelu).
        CadLayersButton.Click += (_, _) => OpenLayerManager();
        CadLayerMakeCurrentButton.Click += (_, _) => ReportLayerProblem(CadViewer.MakeObjectLayerCurrent());
        CadLayerPrevButton.Click += (_, _) => CadViewer.LayerPrevious();
        InitializeCadObjectBar();

        // Bez otvorenog crteža sve je zasivljeno osim izbornika Datoteka, Novi i Otvori; platno kaže što treba napraviti.
        CadViewer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(CadViewer.HasDocument))
            {
                ApplyCadNoDocumentState();
                if (CadViewer.HasDocument && ViewModel.IsCadMode)
                {
                    CadCanvas.Focus(FocusState.Programmatic); // otvoren crtež: tipkanje odmah ide u naredbeni redak
                }
            }
        };
        // Kartica Vector Texta se zatvara (potvrda, Esc, X): fokus iz skrivenog polja vraća se u naredbeni redak.
        CadViewer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(CadViewer.IsVectorTextActive) or nameof(CadViewer.IsVectorTextEditing)
                && !CadViewer.IsVectorTextActive && !CadViewer.IsVectorTextEditing
                && ViewModel.IsCadMode && CadViewer.HasDocument)
            {
                FocusCadCommandLineDeferred();
            }
        };
        ApplyCadNoDocumentState();
        InitializeCadTabStrip();
        InitializeCadDimProps();
        InitializeCadGeneralProps();

        // MATCHPROP i PROPERTIES: gumbi trake, izbornik Izmjena i X na prozoru Svojstva (isti VM, jedno mjesto stanja).
        CadMatchPropButton.Click += (_, _) => StartCadTool("MATCHPROP");
        CadMenuProperties.Click += (_, _) => CadViewer.ShowProperties();
        CadPropertiesButton.Click += (_, _) =>
        {
            CadViewer.IsPropertiesVisible = !CadViewer.IsPropertiesVisible;
            CadPropertiesButton.IsChecked = CadViewer.IsPropertiesVisible;
        };
        CadPropertiesCloseButton.Click += (_, _) => CadViewer.HideProperties();
        // Pregled teksta uživo: vrijednost se prihvaća već dok se tipka, ne tek na Enter/gubitak fokusa.
        LiveNumber(CadVectorTextHeightBox, v => CadViewer.VectorText.Height = v, 0.001);
        LiveNumber(CadVectorTextCurveHeightBox, v => CadViewer.VectorText.Height = v, 0.001);
        LiveNumber(CadVectorTextOffsetBox, v => CadViewer.VectorText.Offset = v, 0);
        CadVectorTextCloseButton.Click += (_, _) => CadViewer.CancelGesture();
        CadVectorTextOkButton.Click += (_, _) => CadViewer.ConfirmVectorText();
        CadVectorTextCurveCloseButton.Click += (_, _) => CadViewer.CancelGesture();
        CadVectorTextCurveOkButton.Click += (_, _) => CadViewer.ConfirmVectorText();
        CadVectorTextToCurveButton.Click += (_, _) => CadViewer.VectorText.ModeIndex = 2;
        CadVectorTextCurveBackButton.Click += (_, _) => CadViewer.VectorText.ModeIndex = 0;
        CadVectorTextPickCurveButton.Click += (_, _) => CadViewer.PickVectorTextCurve();
        CadVectorTextCreateOnCurveButton.Click += (_, _) => CadViewer.CreateVectorTextOnCurve();
        CadVectorTextCurveResizeThumb.DragDelta += (_, e) =>
            CadVectorTextCurveCard.Width = Math.Clamp(CadVectorTextCurveCard.Width + e.HorizontalChange, 260, 800);
        CadVectorTextResizeThumb.DragDelta += (_, e) =>
            CadVectorTextCard.Width = Math.Clamp(CadVectorTextCard.Width + e.HorizontalChange, 260, 800);
        InitializeCadMenuIcons();
        InitializeVectorTextFavorites();

        // Naredbeni redak: starije linije prigušene, zadnja (aktualni upit) svijetla, a naziv naredbe naglašen.
        CadViewer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CadViewer.CommandLineText))
            {
                RenderCadCommandLog();
            }
        };
        RenderCadCommandLog();

        // Naredbe crtanja i izmjene: gumbi palete i stavke izbornika pokreću ISTU naredbu (StartTool); stanje gumba prati VM.
        ToggleButton[] toolButtons =
        [
            CadToolLine, CadToolPline, CadToolCircle, CadToolArc, CadToolRect, CadToolPolygon, CadToolEllipse, CadToolSpline, CadToolPoint,
            CadToolMove, CadToolCopy, CadToolRotate, CadToolScale, CadToolStretch, CadToolMirror, CadToolOffset, CadToolTrim, CadToolExtend,
            CadToolFillet, CadToolChamfer, CadToolPedit, CadToolJoin, CadToolExplode, CadToolBreak, CadToolLengthen,
            CadToolDimLinear, CadToolDimAligned, CadToolDimContinue, CadToolDimBaseline, CadToolDimRadius, CadToolDimDiameter,
            CadToolDimArc, CadToolDimCenter, CadToolDimAngular, CadToolDimOrdinate, CadToolDimBreak,
            CadToolVText,
        ];
        foreach (var toolButton in toolButtons)
        {
            toolButton.Click += (_, _) =>
            {
                StartCadTool((string)toolButton.Tag);
                SyncCadToolButtons(toolButtons);
            };
        }

        MenuFlyoutItem[] toolMenuItems =
        [
            CadMenuLine, CadMenuPline, CadMenuCircle, CadMenuArc, CadMenuRect, CadMenuPolygon, CadMenuEllipse, CadMenuSpline, CadMenuPoint,
            CadMenuDonut, CadMenuCenterAxes, CadMenuCenterMark, CadMenuZigzag, CadMenuTemplate, CadMenuDimFit, CadMenuSurfText, CadMenuBalloon, CadMenuBom,
            CadMenuMove, CadMenuCopy, CadMenuRotate, CadMenuScale, CadMenuStretch, CadMenuZoom, CadMenuMirror, CadMenuOffset, CadMenuTrim, CadMenuExtend,
            CadMenuFillet, CadMenuChamfer, CadMenuMatchProp,
            CadMenuDimLinear, CadMenuDimAligned, CadMenuDimContinue, CadMenuDimBaseline, CadMenuDimRadius, CadMenuDimDiameter,
            CadMenuDimArc, CadMenuDimCenter, CadMenuDimAngular, CadMenuDimOrdinate, CadMenuDimBreak,
        ];
        foreach (var menuItem in toolMenuItems)
        {
            menuItem.Click += (_, _) => StartCadTool((string)menuItem.Tag);
        }

        // RECT+ (RECTP): skrivena naredba iza trokutića na ikoni RECT i stavka izbornika. Otvara dijalog; naredbu pokreće „U redu”.
        CadMenuRectPlus.Click += (_, _) => CadViewer.RunCommandByName("RECTP");
        BuildRectPlusFlyout();
        CadMenuCirclePlus.Click += (_, _) => CadViewer.RunCommandByName("CIRCLEP");
        BuildCirclePlusFlyout();
        BuildLinePlusFlyout();
        BuildAlignGroupFlyout();
        NestingPrevSheetButton.Click += (_, _) => ViewModel.Nesting.OpenPreviousSheet();
        NestingNextSheetButton.Click += (_, _) => ViewModel.Nesting.OpenNextSheet();
        ViewModel.Nesting.SheetSeriesOpened += (_, _) => BlinkSheetPositionLabel();

        // Kotiranje: DIMREGEN i DIMSTYLE nisu alati (nemaju stanje koraka) pa idu kroz naredbu; DIMSTYLE iz naredbenog retka
        // javlja VM događajem, a sučelje otvara upravitelj stilova.
        CadDimRegenButton.Click += (_, _) => CadViewer.RunCommandByName("DIMREGEN");
        CadMenuDimRegen.Click += (_, _) => CadViewer.RunCommandByName("DIMREGEN");
        CadDimStyleButton.Click += (_, _) => CadViewer.RunCommandByName("DIMSTYLE");
        CadMenuDimStyle.Click += (_, _) => CadViewer.RunCommandByName("DIMSTYLE");
        CadViewer.DimStyleManagerRequested += (_, _) => OpenDimStyleManager();
        CadViewer.UiCommandRequested += (_, command) =>
        {
            switch (command)
            {
                case "OSNAP":
                    OnCadSnapSettings();
                    break;
                case "DSETTINGS":
                    OnCadDraftingSettings();
                    break;
                case "SSSETTINGS":
                    OnSelectSimilarSettings();
                    break;
                case "LINETYPE":
                    OpenLinetypeManager();
                    break;
                case "LAYER":
                    OpenLayerManager();
                    break;
                case "OPTIONS" or "ALIASEDIT":
                    // ALIASEDIT otvara isti dijalog kao OPTIONS; kartica „Skraćenice" je prva pa je odmah odabrana.
                    OpenOptions(Controls.OptionsMode.Cad);
                    break;
                case "UNITS":
                    OpenUnitsDialog();
                    break;
                case "HATCH" or "HATCHPANEL":
                    OpenHatchDialog();
                    break;
                case "RECTP":
                    OpenRectPlusDialog();
                    break;
                case "CIRCLEP":
                    OpenCirclePlusDialog();
                    break;
                case "ALIGNGROUP":
                    OpenAlignGroupDialog();
                    break;
                case "TEMPLATE":
                    OpenTemplateDialog();
                    break;
            }
        };
        CadMenuPlot.Click += (_, _) => CadViewer.RunCommandByName("PLOT");
        CadPlotButton.Click += (_, _) => CadViewer.RunCommandByName("PLOT");
        CadViewer.PlotRequested += (_, _) => OpenPlotDialog();
        CadViewer.BlockDialogRequested += (_, _) => OpenBlockDialog();
        CadViewer.ArrayDialogRequested += (_, _) => OpenArrayDialog();
        CadViewer.InsertDialogRequested += (_, _) => OpenInsertDialog();
        CadViewer.WblockDialogRequested += (_, _) => OpenWblockDialog();
        CadViewer.PartExportDialogRequested += (_, _) => OpenPartExportDialog();
        // CAD → JOB: zapisane datoteke (Spremi uz uključenu opciju, WBLOCK, WB+) postaju pozicije tekućeg posla.
        CadViewer.AddToJobPrompt = async path =>
        {
            var dialog = new ContentDialog
            {
                XamlRoot = ((FrameworkElement)Content).XamlRoot,
                Title = "Dodaj u JOB",
                Content = $"Datoteka je spremljena:\n{path}\n\nDodati je kao poziciju u tekući JOB? Slijedi odabir stroja, materijala, debljine i količine.",
                PrimaryButtonText = "Dodaj u JOB",
                CloseButtonText = "Samo spremi",
                DefaultButton = ContentDialogButton.Primary,
            };
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        };
        CadViewer.FilesWritten += async (_, paths) =>
        {
            try
            {
                await ViewModel.SendFilesToJobAsync(paths);
            }
            catch (Exception ex)
            {
                ViewModel.ReportRecoveryFailure(ex);
            }
        };
        WireCadJobLink();
        CadToolWblockPlus.Click += (_, _) => CadViewer.RunCommandByName("WBLOCKP");
        CadSpGroup.Click += (_, _) => CadViewer.RunCommandByName("GROUP");
        CadSpUngroup.Click += (_, _) => CadViewer.RunCommandByName("UNGROUP");
        CadSpAlignGroup.Click += (_, _) => CadViewer.RunCommandByName("ALIGNGROUP");
        CadSpOverkill.Click += (_, _) => CadViewer.RunCommandByName("OVERKILL");
        CadSpCorrector.Click += (_, _) => CadViewer.RunCommandByName("CORRECTOR");
        CadSpBridgeAuto.Click += (_, _) => CadViewer.RunCommandByName("BRIDGEAUTO");
        CadSpBridge.Click += (_, _) => CadViewer.RunCommandByName("BRIDGE");
        CadViewer.QuickSelectRequested += (_, _) => OpenQuickSelectDialog(null);

        CadViewer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CadViewer.ActiveToolName))
            {
                SyncCadToolButtons(toolButtons);
                if (CadViewer.ActiveToolName?.StartsWith("DIM", StringComparison.Ordinal) == true)
                {
                    ShowCadToolGroup(CadToolGroup.Dim); // naredba kotiranja pokrenuta tipkanjem: paleta pokazuje skupinu kota
                }
                else if (CadViewer.ActiveToolName == "VTEXT")
                {
                    ShowCadToolGroup(CadToolGroup.Special);
                }
            }
        };

        // Object snap: gumbi vrsta, prekidači OSNAP/OTRACK na statusnoj traci i izbornik (Shift + desni klik na crtežu).
        (ToggleButton Button, Inostvor.Cad.CadSnapKinds Kind)[] snapButtons =
        [
            (CadSnapENDButton, Inostvor.Cad.CadSnapKinds.Endpoint),
            (CadSnapMIDButton, Inostvor.Cad.CadSnapKinds.Midpoint),
            (CadSnapCENButton, Inostvor.Cad.CadSnapKinds.Center),
            (CadSnapQUAButton, Inostvor.Cad.CadSnapKinds.Quadrant),
            (CadSnapNODButton, Inostvor.Cad.CadSnapKinds.Node),
            (CadSnapINTButton, Inostvor.Cad.CadSnapKinds.Intersection),
            (CadSnapAPPButton, Inostvor.Cad.CadSnapKinds.ApparentIntersection),
            (CadSnapEXTButton, Inostvor.Cad.CadSnapKinds.Extension),
            (CadSnapPERButton, Inostvor.Cad.CadSnapKinds.Perpendicular),
            (CadSnapTANButton, Inostvor.Cad.CadSnapKinds.Tangent),
            (CadSnapPARButton, Inostvor.Cad.CadSnapKinds.Parallel),
            (CadSnapNEAButton, Inostvor.Cad.CadSnapKinds.Nearest),
        ];
        foreach (var (button, kind) in snapButtons)
        {
            button.Click += (_, _) =>
            {
                CadViewer.ToggleSnapKind(kind);
                button.IsChecked = CadViewer.IsSnapKindOn(kind);
            };
        }

        CadOsnapStatusButton.Click += (_, _) =>
        {
            CadViewer.ToggleOsnap();
            CadOsnapStatusButton.IsChecked = CadViewer.IsOsnapOn;
        };
        CadOtrackStatusButton.Click += (_, _) =>
        {
            CadViewer.ToggleOtrack();
            CadOtrackStatusButton.IsChecked = CadViewer.IsOtrackOn;
        };
        CadGroupDraw.Click += (_, _) => ShowCadToolGroup(CadToolGroup.Draw);
        CadGroupModify.Click += (_, _) => ShowCadToolGroup(CadToolGroup.Modify);
        CadGroupDim.Click += (_, _) => ShowCadToolGroup(CadToolGroup.Dim);
        CadGroupSpecial.Click += (_, _) => ShowCadToolGroup(CadToolGroup.Special);
        // Desni klik na SNAP/GRID/ORTHO/POLAR otvara Drafting Settings (kao u AutoCAD-u).
        foreach (var statusButton in new[] { CadSnapStatusButton, CadGridStatusButton, CadOrthoStatusButton, CadPolarStatusButton })
        {
            statusButton.RightTapped += (_, e) =>
            {
                e.Handled = true;
                OnCadDraftingSettings();
            };
        }

        CadGridStatusButton.Click += (_, _) =>
        {
            CadViewer.ToggleGrid();
            CadGridStatusButton.IsChecked = CadViewer.IsGridOn;
        };
        CadOrthoStatusButton.Click += (_, _) =>
        {
            CadViewer.ToggleOrtho();
            CadOrthoStatusButton.IsChecked = CadViewer.IsOrthoOn;
            CadPolarStatusButton.IsChecked = CadViewer.IsPolarOn;
        };
        CadSnapStatusButton.Click += (_, _) =>
        {
            CadViewer.ToggleSnap();
            CadSnapStatusButton.IsChecked = CadViewer.IsSnapOn;
        };
        CadPolarStatusButton.Click += (_, _) =>
        {
            CadViewer.TogglePolar();
            CadPolarStatusButton.IsChecked = CadViewer.IsPolarOn;
            CadOrthoStatusButton.IsChecked = CadViewer.IsOrthoOn;
        };
        CadLwtStatusButton.Click += (_, _) =>
        {
            CadViewer.ToggleLwt();
            CadLwtStatusButton.IsChecked = CadViewer.IsLwtOn;
        };
        CadFillStatusButton.Click += (_, _) =>
        {
            CadViewer.ToggleTextFill();
            CadFillStatusButton.IsChecked = CadViewer.IsTextFillOn;
        };
        CadViewer.TextEditRequested += (_, request) => CadCanvas.BeginTextEdit(request);
        CadCanvas.TextEditClosed += (_, _) => ReturnFocusToCadCommandLine();
        CadCanvas.ContextMenuRequested += OnCadContextMenuRequested;

        // Kad naredba završi, polje za unos se onemogući i WinUI bi fokus bacio na prvi element (izbornik Datoteka);
        // zato fokus eksplicitno ostaje na crtežu (Enter/Esc tada ne otvaraju izbornik).
        CadCanvas.IsTabStop = true;

        // Strelica miša: pri gubitku aktivnosti prozora (dijalog Spremi kao, druga aplikacija) i pri spremanju vraća se sistemska strelica.
        Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated)
            {
                CadCanvas.ReleaseSystemCursor();
            }
        };
        Controls.CadBlockDialogs.DialogPointerOver += () => CadCanvas.ReleaseSystemCursor();
        CadViewer.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(CadViewer.IsSaving) && CadViewer.IsSaving)
            {
                CadCanvas.ReleaseSystemCursor();
            }
        };

        // Klik na crtež preuzima fokus iz kartice (npr. polja za tekst Vector Texta): inače Enter i Esc završe u kartici, a ne u naredbi.
        CadCanvas.AddHandler(
            UIElement.PointerPressedEvent,
            new Microsoft.UI.Xaml.Input.PointerEventHandler((_, pointerArgs) =>
            {
                // Klik u polje za uređivanje teksta na crtežu (DDEDIT) ne smije mu oteti fokus.
                if (CadCanvas.IsTextEditing && CadCanvas.IsTextEditorSource(pointerArgs.OriginalSource))
                {
                    return;
                }

                // Naredbeni redak zadržava fokus (kao u AutoCAD-u); fokus se uzima samo iz polja kartica i sličnih kontrola.
                if (ViewModel.IsCadMode
                    && Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(CadCanvas.XamlRoot) is Control focused
                    && !ReferenceEquals(focused, CadCommandInput)
                    && !ReferenceEquals(focused, CadCanvas))
                {
                    CadCanvas.Focus(FocusState.Pointer);
                }
            }),
            handledEventsToo: true);
        CadCommandInput.IsEnabledChanged += (_, _) =>
        {
            if (!CadCommandInput.IsEnabled && ViewModel.IsCadMode)
            {
                CadCanvas.Focus(FocusState.Programmatic);
            }
            else if (CadCommandInput.IsEnabled && ViewModel.IsCadMode && CadViewer.HasDocument)
            {
                FocusCadCommandLineDeferred(); // ponovno omogućen (kraj učitavanja/spremanja): fokus natrag u naredbeni redak
            }
        };

        // Naredbeni redak: aliasi iz korisničke datoteke (stvara se sa zadanim aliasima, uređuje se običnim uređivačem teksta).
        var settingsProblems = new List<string>();
        var aliasTable = Inostvor.Cad.CadAliasTable.LoadOrCreate(Inostvor.App.Services.CadUserSettings.AliasPath, settingsProblems);
        var optionsProblems = new List<string>();
        var options = Inostvor.Cad.CadUserOptions.LoadOrCreate(Inostvor.App.Services.CadUserSettings.OptionsPath, optionsProblems);
        CadViewer.UseDefaultSnapKinds(options.DefaultSnapKinds);
        CadViewer.UsePointStyle(options.PointStyle);
        CadViewer.UseDefaultTextStyle(options.TextStyle);
        CadViewer.UseAliases(aliasTable, settingsProblems.Concat(optionsProblems.Select(problem => "cad-options.json: " + problem)));

        // Alati → Opcije (CAD izbornik) i desni klik na alatnu traku svakog moda otvaraju isti dijalog.
        CadMenuOptions.Click += (_, _) => OpenOptions(Controls.OptionsMode.Cad);

        // Stavke izbornika s Tag="CMD:NAZIV" izvode naredbu kao da je upisana u naredbeni redak (isti put kao alias).
        foreach (var menu in CadMenuBar.Items)
        {
            foreach (var entry in menu.Items.OfType<MenuFlyoutItem>())
            {
                if (entry.Tag is string tag && tag.StartsWith("CMD:", StringComparison.Ordinal))
                {
                    var command = tag[4..];
                    entry.Click += (_, _) =>
                    {
                        CadViewer.RunCommandByName(command);
                        FocusCadCommandLineDeferred();
                    };
                }
            }
        }
        CadToolbar.RightTapped += (toolbar, tapped) => OnToolbarRightTapped(toolbar, tapped, Controls.OptionsMode.Cad);
        JobToolbar.RightTapped += (toolbar, tapped) => OnToolbarRightTapped(toolbar, tapped, Controls.OptionsMode.Job);
        SinglePartToolbar.RightTapped += (toolbar, tapped) => OnToolbarRightTapped(toolbar, tapped, Controls.OptionsMode.SinglePart);

        // Nakon promjene sloja fokus se vraća u naredbeni redak (inače tipkanje ostaje u izborniku slojeva).
        CadLayerMakeCurrentButton.Click += (_, _) => ReturnFocusToCadCommand();
        CadLayerPrevButton.Click += (_, _) => ReturnFocusToCadCommand();

        // VTEXT: tekst je upisan u kartici, a naredba traži točku. Kad pokazivač dođe na crtež, fokus iz kartice prelazi u naredbeni redak
        // da se koordinate mogu upisati (kartica se ponovno aktivira klikom u nju).
        CadCanvas.PointerEntered += (_, _) =>
        {
            if (ViewModel.IsCadMode && CadViewer.IsVectorTextActive && CadViewer.ActiveToolName == "VTEXT" && CadCommandInput.IsEnabled
                && Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(Content.XamlRoot) is Microsoft.UI.Xaml.Controls.TextBox focusedBox
                && !ReferenceEquals(focusedBox, CadCommandInput) && CadVectorTextCard.Visibility == Visibility.Visible)
            {
                CadCommandInput.Focus(FocusState.Programmatic);
            }
        };

        // Tipkanje na crtežu ide u naredbeni redak (kao u AutoCAD-u): prvi znak prebacuje fokus i ostaje upisan.
        CadCanvas.CharacterReceived += (_, e) =>
        {
            var ch = e.Character;
            if (CadCanvas.IsTextEditing || !CadViewer.CanInquire || !CadCommandInput.IsEnabled || char.IsControl(ch) || char.IsWhiteSpace(ch) || IsControlDown())
            {
                return;
            }

            CadCommandInput.Focus(FocusState.Programmatic);
            CadCommandInput.Text += ch;
            CadCommandInput.SelectionStart = CadCommandInput.Text.Length;
            e.Handled = true;
        };

        Title = ViewModel.WindowTitle;
        SystemBackdrop = new MicaBackdrop();

        // Nalaz 10.2c (dopuna): Undo/Redo u Single Part traci spajaju se OVDJE, ne preko x:Bind — vidi
        // obrazloženje u MainWindow.xaml. Iste komande kao u Job traci, pa CanExecute sivi jednako.
        SinglePartUndoButton.Command = ViewModel.UndoCommand;
        SinglePartRedoButton.Command = ViewModel.RedoCommand;
        SinglePartSaveButton.Command = ViewModel.SaveProjectCommand;

        // Grafičko izostavljanje kontura: desni KLIK na Single Part crtežu. Izbornik se gradi u kodu (bez XAML-a).
        SinglePartCanvas.ContextMenuRequested += OnSinglePartContextMenuRequested;

        // CAD: tek otvoreni crtež prikazuje se u pogledu iz datoteke (kao pri spremanju), a ne uklopljen na cijeli crtež.
        CadCanvas.FitView = CadViewer.TryTakeSavedView;

        // ADR-035 2·C-3: pri ulasku u Single Part mode canvas tek postaje vidljiv (0×0 → stvarna veličina).
        // RequestFit uklopi scenu na PRVOM crtanju sa stvarnom veličinom (deterministički, u OnPaintSurface).
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.WorkspaceMode) && ViewModel.IsSinglePartMode)
            {
                SinglePartCanvas.RequestFit();
            }

            // C1 izrez 2: canvas CAD pregleda je do ulaska skriven (0×0) — uklopi tek kad postane vidljiv.
            // Povratak u CAD s već otvorenim crtežom zadržava ostavljeni pogled (bez ponovnog uklapanja).
            if (e.PropertyName == nameof(MainViewModel.WorkspaceMode) && ViewModel.IsCadMode && !CadViewer.HasDocument)
            {
                CadCanvas.RequestFit();
            }

            // Povratak u CAD (iz JOB-a): fokus ide u naredbeni redak, kao pri promjeni kartice.
            if (e.PropertyName == nameof(MainViewModel.WorkspaceMode) && ViewModel.IsCadMode && CadViewer.HasDocument)
            {
                FocusCadCommandLineDeferred();
            }

            // Povratak iz Single Parta na OTVORENI lim: canvas lima je bio skriven (0×0) — uklopi ga ponovno.
            if (e.PropertyName == nameof(MainViewModel.WorkspaceMode) && ViewModel.IsNestingMode
                && ViewModel.Nesting.HasOpenSheet)
            {
                NestingSheetCanvas.RequestFit();
            }

            // Nalaz 6.4: Window.Title nije DependencyProperty i ne može se x:Bind-ati — jedini put je
            // ručno postavljanje na promjenu. Statusna traka se veže normalno (x:Bind na ProjectStateText).
            if (e.PropertyName == nameof(MainViewModel.WindowTitle))
            {
                Title = ViewModel.WindowTitle;
            }
        };

        // N2b-1: isti razlog kao gore za Single Part — canvas lima postoji u stablu, ali je do otvaranja
        // lima sakriven i ima veličinu 0×0. Bez RequestFit prvi prikaz lima bio bi izvan kadra.
        //
        // N2b-2 (uzrok „miče se i lim" pri povlačenju): `OpenSheet` se mijenja na SVAKI pomak komada, a
        // `HasOpenSheet` je na njega vezan preko NotifyPropertyChangedFor — pa je obavijest stizala i usred
        // povlačenja i uklapala pogled iznova. Fit smije ići SAMO na PRIJELAZ zatvoreno → otvoreno.
        ViewModel.Nesting.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(NestingViewModel.HasOpenSheet))
            {
                return;
            }

            var open = ViewModel.Nesting.HasOpenSheet;
            if (open && !_nestingSheetOpen)
            {
                NestingSheetCanvas.RequestFit();
            }

            _nestingSheetOpen = open;
        };

        // Poruke nestinga (Popuni, Presloži, Rasporedi sve… — ishod, trajanje, preseljenja) se zapisuju i u OUTPUT CONSOLE,
        // jer skočni status nestane s idućom radnjom. Napredak („lim 2 - komad 14 / 40") se NE zapisuje: samo poruka
        // nakon što operacija završi, i samo kad se promijeni.
        var zadnjaZapisana = "";
        ViewModel.Nesting.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not (nameof(NestingViewModel.ArrangeStatus) or nameof(NestingViewModel.IsArranging)))
            {
                return;
            }

            var tekst = ViewModel.Nesting.ArrangeStatus;
            if (ViewModel.Nesting.IsArranging || string.IsNullOrWhiteSpace(tekst) || tekst == zadnjaZapisana)
            {
                return;
            }

            zadnjaZapisana = tekst;
            Console.Receive(new Inostvor.ViewModels.Messages.LogMessage(DateTimeOffset.Now, "NEST", tekst));
        };

        // N2c: klik na RUB lima traži svojstva. ViewModel ne zna za prozore — samo javi da je zatraženo,
        // a App sloj odluči čime će pitati. Isti obrazac kao ostali dijalozi u ovom prozoru.
        ViewModel.Nesting.SheetPropertiesRequested += OnSheetPropertiesRequested;

        // Auto Save svakih 60 s (samo ako ima uvezene geometrije; tiho na pogrešku).
        _autoSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _autoSaveTimer.Tick += async (_, _) =>
        {
            try
            {
                await ViewModel.AutoSaveAsync();
            }
            catch (IOException)
            {
                // Autosave nikad ne smije srušiti rad korisnika.
            }
        };
        _autoSaveTimer.Start();

        Activated += OnFirstActivation;

        // Pri pokretanju prozor se širi na cijeli radni prostor monitora (maksimiziran), da ga ne treba svaki put povećavati.
        if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
        {
            presenter.Maximize();
        }

        // Nalaz 6.2: zaštita od zatvaranja s nespremljenim radom. MORA ići preko AppWindow.Closing, ne Closed —
        // Closed se okida NAKON zatvaranja i ne može se otkazati, pa „Odustani" ondje ne postoji. Dijalog je
        // async, a događaj sinkron: zato se zatvaranje najprije OTKAŽE, pa se pita, pa se po potrebi zatvori
        // programski. Time nema utrke i prozor se ne može zatvoriti prije korisnikova odgovora.
        AppWindow.Closing += OnAppWindowClosing;

        Closed += (_, _) =>
        {
            _autoSaveTimer.Stop();
            // 6.2e: dovde se stiže SAMO kroz potvrđeno zatvaranje (spremljeno ili svjesno odbačeno) — oboje je
            // uredan izlaz. „Odustani" nikad ne dođe ovamo, pa sentinel ostaje živ i oporavak ostaje ponuđen.
            ViewModel.Project.MarkCleanExit();
        };
    }

    /// <summary>Postavlja se dok traje programsko zatvaranje, da se guard ne pita drugi put.</summary>
    private bool _closeConfirmed;

    private async void OnAppWindowClosing(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        if (_closeConfirmed)
        {
            return; // drugi prolaz: korisnik je već odlučio
        }

        args.Cancel = true; // zaustavi zatvaranje DOK se ne dobije odgovor

        // Faza A: odluka (CAD pa JOB, single-flight) živi u ViewModelu; ponovljeni Closing dok je dijalog otvoren ostaje otkazan.
        var mayClose = await ViewModel.ConfirmCloseAsync();
        if (!mayClose)
        {
            return; // Odustani → aplikacija ostaje otvorena, sesija i dalje prljava
        }

        _closeConfirmed = true;
        Close();
    }

    private readonly DispatcherTimer _autoSaveTimer;
    private bool _recoveryChecked;

    /// <summary>
    /// Nakon pada prošle sesije ponudi oporavak zadnjeg autosavea.
    ///
    /// CIJELO tijelo je u try/catch: ovo je async void event handler, pa BILO KOJA
    /// neuhvaćena iznimka odavde tvrdo ruši proces prije nego se aplikacija stigne
    /// prikazati. Ne samo OpenProjectAsync — i sama ContentDialog konstrukcija /
    /// ShowAsync može baciti (XamlRoot još null pri prvoj aktivaciji, COM greška),
    /// a to je i rušilo start na starom autosaveu iz prijašnjeg formata. Oporavak
    /// je zgodna dodatna funkcija; ako zakaže, aplikacija se MORA pokrenuti prazna.
    /// </summary>
    private async void OnFirstActivation(object sender, WindowActivatedEventArgs e)
    {
        if (_recoveryChecked)
        {
            return;
        }

        _recoveryChecked = true;
        Activated -= OnFirstActivation;

        if (!ViewModel.Project.RecoveryAvailable)
        {
            return;
        }

        // 1) Dijalog: XamlRoot postoji tek kad je sadržaj prozora učitan; pri prvoj aktivaciji još može biti null.
        //    Ako dijalog ne uspije prikazati, autosave se NE briše (korisnik ga nije ni vidio) — ponudit će se pri sljedećem pokretanju.
        ContentDialogResult choice;
        try
        {
            var content = (FrameworkElement)Content;
            if (content.XamlRoot is null)
            {
                var loaded = new TaskCompletionSource();
                void OnLoaded(object s, RoutedEventArgs a)
                {
                    content.Loaded -= OnLoaded;
                    loaded.TrySetResult();
                }

                content.Loaded += OnLoaded;
                await Task.WhenAny(loaded.Task, Task.Delay(TimeSpan.FromSeconds(5)));
                content.Loaded -= OnLoaded;
            }

            if (content.XamlRoot is null)
            {
                ViewModel.ReportRecoveryFailure(new InvalidOperationException("Oporavak: XamlRoot nije dostupan; autosave je sačuvan za sljedeće pokretanje."));
                return;
            }

            var dialog = new ContentDialog
            {
                XamlRoot = content.XamlRoot,
                Title = "Oporavak rada",
                Content = "Prethodna sesija nije uredno završena. Želiš li otvoriti automatski spremljeni projekt?",
                PrimaryButtonText = "Oporavi",
                CloseButtonText = "Odbaci",
                DefaultButton = ContentDialogButton.Primary,
            };

            choice = await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
            return;
        }

        // 2) Korisnikov izbor: oporavak ili odbacivanje. Pokvaren autosave (npr. stariji format) se odbacuje i aplikacija nastavlja prazna.
        try
        {
            if (choice == ContentDialogResult.Primary)
            {
                await ViewModel.OpenProjectAsync(ViewModel.Project.AutoSavePath);
            }
            else
            {
                ViewModel.Project.ClearAutoSave();
            }
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
            ViewModel.Project.ClearAutoSave();
        }
    }

    /// <summary>
    /// Otvara biblioteku tehnologija u dijalogu. Cijelo tijelo je u try/catch: ContentDialog
    /// baca ako je već otvoren neki drugi dialog ili XamlRoot nije spreman — a otvaranje
    /// editora nikad ne smije srušiti glavni prozor.
    /// </summary>
    private async void OnOpenTechnologyLibrary(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = "Biblioteka tehnologija",
                Content = new Controls.TechnologyLibraryView(),
                CloseButtonText = "Zatvori",
            };

            // Default ContentDialog MaxWidth/Height je malen i reže široku formu — proširi ga.
            dialog.Resources["ContentDialogMaxWidth"] = 1200.0;
            dialog.Resources["ContentDialogMaxHeight"] = 820.0;

            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
        }
    }

    /// <summary>ADR-040 A-5: biblioteka Path Rules (feed modifikatori). Isti dijalog-obrazac kao tehnologije.</summary>
    private async void OnOpenPathRuleLibrary(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = "Biblioteka Path Rules",
                Content = new Controls.PathRuleSetLibraryView(),
                CloseButtonText = "Zatvori",
            };

            dialog.Resources["ContentDialogMaxWidth"] = 1100.0;
            dialog.Resources["ContentDialogMaxHeight"] = 840.0;

            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
        }
    }

    private static readonly Microsoft.UI.Xaml.Media.SolidColorBrush ApplyDirtyBrush = new(Windows.UI.Color.FromArgb(255, 0xFF, 0x9F, 0x1C));

    /// <summary>„Primijeni izmjene” (VTEXT): narančasta pozadina dok u kartici ima neprimijenjenih izmjena, inače zadani izgled gumba.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance", "CA1822:Mark members as static",
        Justification = "Ne smije biti static — generirani x:Bind kod je zove instancno.")]
    public Microsoft.UI.Xaml.Media.Brush ApplyButtonBrush(bool dirty)
        => dirty ? ApplyDirtyBrush : (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["ControlFillColorDefaultBrush"];

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance", "CA1822:Mark members as static",
        Justification = "Ne smije biti static — generirani x:Bind kod je zove instancno.")]
    public Windows.UI.Text.FontWeight ApplyButtonWeight(bool dirty)
        => dirty ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal;

    private readonly Dictionary<FrameworkElement, Microsoft.UI.Xaml.Media.Brush?> _cadChromeOriginal = new();

    /// <summary>Kopiraj: svi retci OUTPUT CONSOLE (vrijeme, razina, tekst) u međuspremnik.</summary>
    private void OnConsoleCopyClick(object sender, RoutedEventArgs e)
    {
        var tekst = string.Join(
            Environment.NewLine,
            Console.Lines.Select(l => l.Timestamp + " " + l.Level + " " + l.Text));
        var paket = new Windows.ApplicationModel.DataTransfer.DataPackage();
        paket.SetText(tekst);
        Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(paket);
        ViewModel.StatusText = Console.Lines.Count == 0
            ? "Konzola je prazna."
            : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Kopirano {Console.Lines.Count} redaka konzole u međuspremnik.");
    }

    /// <summary>
    /// CAD tema i okviri CAD-a: trake (izbornik, ikone, sloj, status), bočni paneli (paleta, Svojstva, kartice teksta) i naredbeni
    /// redak. Zadana vrijednost = izvorna boja iz teme aplikacije; inače zadana boja + svijetli/tamni tekst prema pozadini.
    /// </summary>
    private void ApplyCadChrome()
    {
        void Paint(string key, params FrameworkElement[] targets)
        {
            var color = Inostvor.App.Services.CadUiColors.CadChromeColor(key, out var dark);
            foreach (var target in targets)
            {
                if (!_cadChromeOriginal.ContainsKey(target))
                {
                    _cadChromeOriginal[target] = target switch
                    {
                        Panel p => p.Background,
                        Border b => b.Background,
                        Control c => c.Background,
                        _ => null,
                    };
                }

                var brush = color is { } c2 ? new Microsoft.UI.Xaml.Media.SolidColorBrush(c2) : _cadChromeOriginal[target];
                switch (target)
                {
                    case Panel p:
                        p.Background = brush;
                        break;
                    case Border b:
                        b.Background = brush;
                        break;
                    case Control c:
                        c.Background = brush;
                        break;
                }

                target.RequestedTheme = color is null ? ElementTheme.Default : dark ? ElementTheme.Dark : ElementTheme.Light;
            }
        }

        Paint("cadToolbar", CadMenuRow, CadToolbar, CadLayerBar, CadStatusBar);
        Paint("cadSide", CadPaletteBar, CadPropsPanel, CadVectorTextCard, CadVectorTextCurveCard);
        Paint("cadConsole", CadCommandBar);
    }

    /// <summary>Gumb na dnu kartice Vector Text: „U redu" za novi tekst, „Primijeni izmjene" pri uređivanju postojećeg.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "x:Bind funkcija.")]
    public string VectorTextOkLabel(bool editing) => editing ? "Primijeni izmjene" : "U redu";

    /// <summary>
    /// x:Bind funkcija: bool → Visibility (WinUI x:Bind nema implicitnu konverziju). NIJE static —
    /// x:Bind generira instancni poziv (this.BoolToVisibility). Koristi se za mode layout swap (2·C-2).
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance", "CA1822:Mark members as static",
        Justification = "Ne smije biti static — generirani x:Bind kod je zove instancno (this.BoolToVisibility).")]
    public Visibility BoolToVisibility(bool value)
        => value ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// Nalaz 10.7: znak upozorenja uz „G-kod" se GASI, a ne skriva — Visibility bi mu oduzela prostor i
    /// pomaknula susjedne gumbe, što je upravo bolest koju 10.7 liječi. NIJE static (x:Bind, isto kao gore).
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance", "CA1822:Mark members as static",
        Justification = "Ne smije biti static — generirani x:Bind kod je zove instancno (this.WarnOpacity).")]
    public double WarnOpacity(string reason)
        => string.IsNullOrWhiteSpace(reason) ? 0.0 : 1.0;

    public MainViewModel ViewModel { get; }

    public ConsoleViewModel Console { get; }

    /// <summary>ADR-035 2·C-3: prezentacijski host za Single Part canvas (dio na limu).</summary>
    public SinglePartHost SinglePartHost { get; }

    /// <summary>C1 izrez 2: host CAD pregleda (samo citanje; vlastiti viewport, bez veze s JOB-om).</summary>
    public Inostvor.ViewModels.Cad.CadViewerViewModel CadViewer { get; }

    // Izrez „Spremi / Spremi kao": sva logika (dijalozi, potvrde, zapis, stanje) je u CadViewerViewModel; ovdje samo poziv.
    // Neuspjeh/otkazivanje se prijavljuje kroz IMessageService, a stanje dokumenta se tada ne mijenja.
    private async void OnCadSaveClick(object sender, RoutedEventArgs e) => await CadViewer.SaveAsync();

    private async void OnCadSaveAsClick(object sender, RoutedEventArgs e) => await CadViewer.SaveAsAsync();

    private bool _cadOpenInProgress;

    private async void OnCadOpenClick(object sender, RoutedEventArgs e)
    {
        if (_cadOpenInProgress)
        {
            return; // picker/odluka/učitavanje već traje
        }

        _cadOpenInProgress = true;
        try
        {
            await OpenCadFileAsync();
        }
        finally
        {
            _cadOpenInProgress = false;
        }
    }

    private async Task OpenCadFileAsync()
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker
        {
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary,
        };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        picker.FileTypeFilter.Add(".dxf");
        picker.FileTypeFilter.Add(".dwg");

        Windows.Storage.StorageFile? file;
        try
        {
            file = await picker.PickSingleFileAsync();
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            // Dijalog nije mogao biti otvoren (npr. proces pokrenut s povišenim pravima): poruka umjesto pada aplikacije.
            Serilog.Log.Warning(ex, "Dijalog Otvori nije se mogao otvoriti.");
            await App.Services.GetRequiredService<Inostvor.Core.Abstractions.IMessageService>().ShowAsync(
                "Dijalog Otvori nije dostupan",
                "Windows nije otvorio dijalog za odabir datoteke (greška 0x80004005). Ako je Inostvor pokrenut kao administrator, "
                + "pokreni ga običnim korisnikom. Detalji su u dnevniku.");
            FocusCadCommandLineDeferred();
            return;
        }

        if (file is null)
        {
            FocusCadCommandLineDeferred(); // dijalog je zatvoren: fokus se vraća u naredbeni redak
            return;
        }

        // Samo citanje: loader nikad ne pise u izvor. Neuspjeh = poruka u pregledniku, ne iznimka.
        // Izrez 9b: citanje i izgradnja scene idu na pozadinsku nit; rezultat se primjenjuje ovdje (UI nit). Uklapanje samo
        // ako je rezultat primijenjen (zastarjeli zahtjev ili Close ne smiju uklopiti tudji dokument).
        // Faza A: otvaranje drugog crteža ne smije tiho odbaciti nespremljene izmjene (odluka tek NAKON odabira datoteke).
        // Kartice: crtež se otvara u NOVOJ kartici (aktivni ostaje netaknut, pa nema pitanja o spremanju); isti crtež se samo aktivira.
        var before = CadViewer.Tabs.Count;
        if (await CadViewer.OpenInNewTabAsync(file.Path).ConfigureAwait(true) && CadViewer.Tabs.Count > before)
        {
            CadCanvas.RequestFit();
        }

        // Dok se crtež učitava, naredbeni redak je onemogućen (fokus ode na platno/izbornik); po završetku se vraća u njega.
        FocusCadCommandLineDeferred();
    }

    /// <summary>Nesting N2b-1: host canvasa otvorenog lima.</summary>
    public NestingSheetHost NestingSheetHost { get; }

    /// <summary>N2b-2: ukloni odabrani komad s lima. Isto što i Delete nad canvasom, ali uvijek dostupno.</summary>
    private void OnRemovePlacementClick(object sender, RoutedEventArgs e)
        => ViewModel.Nesting.RemoveSelectedPlacement();

    /// <summary>
    /// C: sidro nul-točke lima. `Tag` nosi ime <c>OriginAnchor</c> člana — isti obrazac kao 9-pozicijski
    /// birač u Single Partu, pa se ne uvodi drugi način prijenosa istog podatka.
    /// </summary>
    private void OnWorkOriginAnchorClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string name }
            && Enum.TryParse<Inostvor.Core.Services.OriginAnchor>(name, out var anchor))
        {
            ViewModel.Nesting.SetWorkOriginAnchor(anchor);
        }
    }

    /// <summary>
    /// Raster 3×3 nul-točke: „◉" za aktivno sidro, „○" za ostala.
    ///
    /// <para>Single Part isti prikaz dobiva kroz <c>OriginAnchorGlyphConverter</c> u svojim resursima. Ovdje to
    /// NE IDE: <c>MainWindow</c> je <c>Window</c>, a <c>Window</c> u WinUI 3 nije <c>FrameworkElement</c>, pa
    /// generirani <c>x:Bind</c> kod ne može postaviti korijen za traženje <c>StaticResource</c> konvertera
    /// (<c>SetConverterLookupRoot</c> prima <c>FrameworkElement</c>). Zato x:Bind FUNKCIJA — isti izlaz, isti
    /// vizualni jezik, bez konvertera; identičan obrazac kao <see cref="BoolToVisibility"/> ispod.</para>
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance", "CA1822:Mark members as static",
        Justification = "Ne smije biti static — generirani x:Bind kod je zove instancno.")]
    public string AnchorGlyph(Inostvor.Core.Services.OriginAnchor? selected, string anchor)
        => string.Equals(selected?.ToString(), anchor, StringComparison.Ordinal) ? "◉" : "○";

    /// <summary>Rotacija sustava stroja (gumb u izborniku nul-točke): „◉ 90°" za aktivnu, „○ 90°" za ostale. Isti razlog za x:Bind funkciju kao <see cref="AnchorGlyph"/>.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance", "CA1822:Mark members as static",
        Justification = "Ne smije biti static — generirani x:Bind kod je zove instancno.")]
    public string RotationLabel(int current, int degrees)
        => (current == degrees ? "◉ " : "○ ") + degrees.ToString(System.Globalization.CultureInfo.InvariantCulture) + "°";

    /// <summary>Gumb nul-točke na traci otvara/zatvara pomičan panel nul-točke (plutajući, ne Flyout — ostaje otvoren dok se gleda lim).</summary>
    private void OnWorkOriginToggleClick(object sender, RoutedEventArgs e)
        => WorkOriginPanel.Visibility = WorkOriginPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    private void OnWorkOriginPanelClose(object sender, RoutedEventArgs e)
        => WorkOriginPanel.Visibility = Visibility.Collapsed;

    /// <summary>
    /// Povlačenje panela za naslov. Granice su platno lima (ne cijeli prozor): panel ne ulazi u traku ni uz rub, uz razmak od 12 px
    /// (zadani položaj je uz lijevi rub s istim razmakom, pa je 0 najmanji pomak).
    /// </summary>
    private void OnWorkOriginPanelDelta(object sender, Microsoft.UI.Xaml.Input.ManipulationDeltaRoutedEventArgs e)
    {
        const double margin = 12;
        var maxX = Math.Max(0, NestingSheetCanvas.ActualWidth - WorkOriginPanel.ActualWidth - (2 * margin));
        var maxY = Math.Max(0, NestingSheetCanvas.ActualHeight - WorkOriginPanel.ActualHeight - (2 * margin));
        WorkOriginPanelMove.TranslateX = Math.Clamp(WorkOriginPanelMove.TranslateX + e.Delta.Translation.X, 0, maxX);
        WorkOriginPanelMove.TranslateY = Math.Clamp(WorkOriginPanelMove.TranslateY + e.Delta.Translation.Y, 0, maxY);
        e.Handled = true;
    }

    /// <summary>Rotacija sustava stroja otvorenog lima. `Tag` nosi kut u stupnjevima (0/90/180/270).</summary>
    private void OnWorkRotationClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string text }
            && int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var degrees))
        {
            ViewModel.Nesting.SetWorkRotation(degrees);
        }
    }

    /// <summary>
    /// Redoslijed rezanja: ponovni klik na pritisnutu strategiju = povratak na ručni (ništa se ne mijenja).
    /// Klik na drugu = primjena na komade otvorenog lima, UZ POTVRDU (raspored je operaterov rad; Undo vraća).
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "async void iz događaja: neuhvaćena iznimka ruši proces; greška se logira.")]
    private async void OnCutOrderStrategyClick(object sender, RoutedEventArgs e)
    {
        var nesting = ViewModel.Nesting;
        try
        {
            if (sender is not FrameworkElement { Tag: string id })
            {
                return;
            }

            if (string.Equals(nesting.SelectedCutOrderStrategyId, id, StringComparison.Ordinal))
            {
                nesting.SelectedCutOrderStrategyId = "manual";
                return;
            }

            if (!nesting.ApplyCutOrderCommand.CanExecute(null))
            {
                return;
            }

            var name = nesting.CutOrderStrategies.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.Ordinal))?.DisplayName ?? id;
            var potvrda = await App.Services.GetRequiredService<Inostvor.Core.Abstractions.IMessageService>()
                .ConfirmAsync(
                    "Redoslijed rezanja",
                    $"Redoslijed rezanja komada na ovom limu bit će preslagan strategijom „{name}“. Položaji komada se ne mijenjaju. Undo vraća prijašnji redoslijed.\n\nNastaviti?")
                .ConfigureAwait(true);

            if (potvrda)
            {
                nesting.SelectedCutOrderStrategyId = id;
                nesting.ApplyCutOrderStrategy(id);
            }
        }
        catch (Exception ex)
        {
            Microsoft.Extensions.Logging.LoggerExtensions.LogError(
                App.Services.GetRequiredService<Microsoft.Extensions.Logging.ILogger<MainWindow>>(),
                ex,
                "Primjena redoslijeda rezanja nije uspjela.");
        }
        finally
        {
            nesting.RefreshStrategySelection();
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "async void iz događaja: neuhvaćena iznimka ruši proces; greška se logira.")]
    private async void OnResetGroupNestingClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var upozorenje = ViewModel.Nesting.ResetGroupNestingWarning();
            if (upozorenje is null)
            {
                return;
            }

            var potvrda = await App.Services.GetRequiredService<Inostvor.Core.Abstractions.IMessageService>()
                .ConfirmAsync("Poništi nesting grupe", upozorenje).ConfigureAwait(true);

            if (potvrda)
            {
                ViewModel.Nesting.ResetGroupNesting();
            }
        }
        catch (Exception ex)
        {
            Microsoft.Extensions.Logging.LoggerExtensions.LogError(
                App.Services.GetRequiredService<Microsoft.Extensions.Logging.ILogger<MainWindow>>(),
                ex,
                "Poništavanje nestinga grupe nije uspjelo.");
        }
    }

    private void OnArrangeStrategyClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
        {
            ViewModel.Nesting.SelectedArrangeStrategyId = id switch
            {
                "rows" => "inostvor.arrange.rows",
                "nfp" => "inostvor.arrange.nfp",
                _ => id,
            };
            ViewModel.Nesting.RefreshStrategySelection();
        }
    }

    /// <summary>
    /// Desni KLIK na limu (bez povlačenja — pan je i dalje na desnom POVLAČENJU). Izbornik se otvara samo kad
    /// je pogođen komad: <c>PrepareContextMenu</c> to javi i usput pripremi selekciju, a ako nije pogođeno
    /// ništa, desni klik prođe bez ikakvog traga — kao i dosad.
    /// </summary>
    /// <summary>„Otvori u Single Part" (naredbu izvršava Command): paleta je light-dismiss, pa se zatvara izričito.</summary>
    private void OnOpenSinglePartFromSheetClick(object sender, RoutedEventArgs e) => PlacementFlyout.Hide();

    /// <summary>
    /// Shift ILI Ctrl + desni klik na CAD crtežu: izbornik JEDNOKRATNOG object snapa u rasporedu AutoCAD-a (ikona svake vrste).
    /// Stavke koje model ne podržava (čvor, umetanje) vidljive su, ali sive. Bez modifikatora desni klik tijekom naredbe radi kao Enter.
    /// Bez modifikatora desni klik ne radi ništa.
    /// </summary>
    private void OnCadContextMenuRequested(object? sender, Controls.CanvasContextMenuEventArgs e)
    {
        if (!ViewModel.IsCadMode)
        {
            return;
        }

        if (!e.Shift)
        {
            if (CadCommandInput.Text.Length > 0)
            {
                SubmitCadCommandInput(); // upisano u naredbenom retku: desni klik = Enter nad tim tekstom
                if (CadViewer.IsToolActive)
                {
                    CadCommandInput.Focus(FocusState.Programmatic);
                }

                return;
            }

            // Obični desni klik = Enter: u naredbi potvrdi/završi, bez naredbe ponovi zadnju (isto kao tipka Enter).
            if ((CadViewer.FinishTool() || CadViewer.RepeatLastTool()) && CadViewer.IsToolActive)
            {
                CadCommandInput.Focus(FocusState.Programmatic);
            }

            return;
        }

        // Jednokratno nadjačavanje (kao u AutoCAD-u): vrijedi samo za sljedeću točku naredbe (ili rastezanje grippa); trajne vrste
        // mijenjaju se gumbima alatne trake, F3/F11 i prekidačima na statusnoj traci. Bez aktivne točke stavke su sive.
        // Izbornik je Flyout s gumbima (a ne MenuFlyout) jer MenuFlyoutItem prima samo jednostavne ikone, a ovdje su ISTE slike kao na traci.
        var flyout = new Flyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Bottom };
        var list = new StackPanel { Spacing = 0, MinWidth = 300 };
        var active = CadViewer.IsPointInputActive;

        Button Row(string name, string? code, Inostvor.Cad.CadSnapKinds? kind, bool enabled, string? text = null)
        {
            var button = new Button
            {
                Content = code is null ? new TextBlock { Text = text ?? name } : SnapIcons.Label(name, text ?? name),
                IsEnabled = enabled,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(10, 5, 10, 5),
                MinHeight = 0,
            };
            if (kind is { } k)
            {
                button.Click += (_, _) =>
                {
                    flyout.Hide();
                    CadViewer.SetOneShotSnap(k);
                };
            }

            return button;
        }

        (string Name, Inostvor.Cad.CadSnapKinds? Kind)[] rows =
        [
            ("Završna točka (END)", Inostvor.Cad.CadSnapKinds.Endpoint),
            ("Sredina (MID)", Inostvor.Cad.CadSnapKinds.Midpoint),
            ("Središte (CEN)", Inostvor.Cad.CadSnapKinds.Center),
            ("Geometrijsko središte (GEO)", Inostvor.Cad.CadSnapKinds.GeometricCenter),
            ("Čvor (NOD)", Inostvor.Cad.CadSnapKinds.Node),
            ("Kvadrant (QUA)", Inostvor.Cad.CadSnapKinds.Quadrant),
            ("Sjecište (INT)", Inostvor.Cad.CadSnapKinds.Intersection),
            ("Produžetak (EXT)", Inostvor.Cad.CadSnapKinds.Extension),
            ("Umetanje (INS)", null),
            ("Okomito (PER)", Inostvor.Cad.CadSnapKinds.Perpendicular),
            ("Tangenta (TAN)", Inostvor.Cad.CadSnapKinds.Tangent),
            ("Najbliže (NEA)", Inostvor.Cad.CadSnapKinds.Nearest),
            ("Prividno sjecište (APP)", Inostvor.Cad.CadSnapKinds.ApparentIntersection),
            ("Paralelno (PAR)", Inostvor.Cad.CadSnapKinds.Parallel),
        ];
        foreach (var (name, kind) in rows)
        {
            list.Children.Add(Row(name, SnapIcons.CodeOf(name), kind, kind is not null && active, kind is null ? name + " — nije podržano (model nema ovaj objekt)" : name));
        }

        list.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 4, 0, 4), Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Gray) { Opacity = 0.4 } });
        var none = Row("Ništa (sljedeća točka bez snapa)", null, Inostvor.Cad.CadSnapKinds.None, active);
        list.Children.Add(none);
        var settings = Row("Postavke object snapa…", null, null, true);
        settings.Click += (_, _) =>
        {
            flyout.Hide();
            OnCadSnapSettings();
        };
        list.Children.Add(settings);
        flyout.Content = list;
        flyout.ShowAt(CadCanvas, new FlyoutShowOptions { Position = e.Position });
    }


    private void OnSinglePartContextMenuRequested(object? sender, Controls.CanvasContextMenuEventArgs e)
    {
        // Neodabrana kontura → postaje jedini odabir; odabrana → odabir ostaje; prazno + odabir → izbornik za odabir;
        // prazno bez odabira → ništa.
        if (!SinglePartHost.PrepareContourMenu(e.World))
        {
            return;
        }

        var panel = SinglePartHost.Panel;
        var excludable = panel.ExcludableSelectedCount;
        var includable = panel.IncludableSelectedCount;

        var exclude = new MenuFlyoutItem
        {
            Text = excludable > 0 ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Izostavi iz rezanja ({excludable})") : "Izostavi iz rezanja",
            Icon = new FontIcon { Glyph = "" },
            IsEnabled = excludable > 0,
        };
        exclude.Click += (_, _) => panel.ExcludeSelectedContours();

        var include = new MenuFlyoutItem
        {
            Text = includable > 0 ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Vrati u rezanje ({includable})") : "Vrati u rezanje",
            Icon = new FontIcon { Glyph = "" },
            IsEnabled = includable > 0,
        };
        include.Click += (_, _) => panel.IncludeSelectedContours();

        var sameSize = new MenuFlyoutItem
        {
            Text = "Odaberi sve rupe iste veličine (kružne)",
            IsEnabled = panel.CanSelectSameSizeHoles,
        };
        sameSize.Click += (_, _) => panel.SelectSameSizeHoles();

        var clear = new MenuFlyoutItem { Text = "Poništi odabir" };
        clear.Click += (_, _) => panel.ClearContourSelection();

        var menu = new MenuFlyout();
        menu.Items.Add(exclude);
        menu.Items.Add(include);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(sameSize);
        menu.Items.Add(clear);
        menu.ShowAt(SinglePartCanvas, new FlyoutShowOptions { Position = e.Position });
    }

    private void OnSheetContextMenuRequested(object? sender, Controls.CanvasContextMenuEventArgs e)
    {
        if (NestingSheetHost.IsPickingRemnant)
        {
            NestingSheetHost.FinishRemnantLinePick();   // desni klik = kraj unosa linije ostatka
            return;
        }

        if (!ViewModel.Nesting.PrepareContextMenu(e.World))
        {
            return;
        }

        PlacementFlyout.ShowAt(NestingSheetCanvas, new FlyoutShowOptions { Position = e.Position });
    }

    /// <summary>
    /// N5.11 M4: „Rasporedi odabrano" je dugotrajna operacija, pa zatvara paletu. Paleta je light-dismiss: dok je
    /// otvorena, PRVI klik izvan nje samo je zatvara — klik na „Prekini" u skočnom statusu tako se gubio (nalaz Ivana:
    /// gumb aktivan, klik bez učinka, raspored ide do kraja). Naredbu i dalje izvršava `Command`.
    /// </summary>
    private void OnArrangeSelectionClick(object sender, RoutedEventArgs e) => PlacementFlyout.Hide();

    /// <summary>N6.0 (odluka A): otvaranje flyouta margine / razmaka — polja se pune stvarnim stanjem lima.</summary>
    private void OnSheetSpacingFlyoutOpening(object sender, object e) => ViewModel.Nesting.BeginSheetSpacingEdit();

    /// <summary>
    /// N6.0 (odluka A): zatvaranje flyouta primjenjuje valjanu izmjenu. `Closing` (ne `Closed`) — događa se na
    /// pritisak izvan flyouta, dakle PRIJE klika na naredbu (npr. Presloži lim), pa ona radi s novim vrijednostima.
    /// </summary>
    private void OnSheetSpacingFlyoutClosing(FlyoutBase sender, FlyoutBaseClosingEventArgs args)
        => ViewModel.Nesting.CommitSheetSpacingEdit();

    /// <summary>
    /// „Primijeni" zatvara okvir. Zatvaranje je odgođeno za nakon naredbe (WinUI nakon Click izvršava Command), pa
    /// se vrijednosti primijene prije zatvaranja; Closing ih potom samo potvrdi.
    /// </summary>
    private void OnSheetSpacingApplyClick(object sender, RoutedEventArgs e)
        => DispatcherQueue.TryEnqueue(() => SheetSpacingFlyout.Hide());

    /// <summary>N6.0: Enter u polju margine / razmaka primjenjuje vrijednosti (isti obrazac kao A2.2).</summary>
    private void OnSheetSpacingKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter)
        {
            return;
        }

        e.Handled = true;
        if (ViewModel.Nesting.ApplySheetSpacingCommand.CanExecute(null))
        {
            ViewModel.Nesting.ApplySheetSpacingCommand.Execute(null);
        }
    }

    /// <summary>
    /// A2.2: Enter u polju koordinate premješta komad — isti obrazac kao u Single Partu, gdje se upisani kut i
    /// koordinate potvrđuju tipkom, ne samo gumbom. Bez toga se nakon tipkanja mora tražiti miš.
    /// </summary>
    private void OnPositionKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter)
        {
            return;
        }

        e.Handled = true;
        if (ViewModel.Nesting.ApplyPositionCommand.CanExecute(null))
        {
            ViewModel.Nesting.ApplyPositionCommand.Execute(null);
        }
    }

    /// <summary>
    /// N2c: svojstva lima (klik na rub). Uređuju se ZALIHA — širina, visina i količina — pa promjena vrijedi
    /// za svaki lim te zalihe. Materijal i debljina se samo prikazuju: oni određuju kojoj grupi lim pripada.
    ///
    /// CIJELO tijelo je u try/catch: ovo je async void event handler, pa bi neuhvaćena iznimka srušila
    /// proces (isti obrazac kao OnOpenTechnologyLibrary).
    /// </summary>
    private async void OnSheetPropertiesRequested(object? sender, EventArgs e)
    {
        try
        {
            if (ViewModel.Nesting.OpenSheetStock is not { } stock)
            {
                return; // lim bez zalihe — nema što uređivati (N2c: nevaljano stanje se ne prikriva)
            }

            var dialog = App.Services.GetRequiredService<ISheetDialog>();
            var definition = await dialog.EditAsync(stock);
            if (definition is null)
            {
                return;
            }

            // N2c correction: spajanje se odbija kad obje zalihe imaju lim ISTOG stroja s komadima. ViewModel
            // vraća razlog, App ga izriče — tekst je jedino što ovdje pripada prezentaciji.
            if (ViewModel.Nesting.ApplySheetProperties(definition) == SheetPropertiesOutcome.RejectedSheetsInUse)
            {
                await App.Services.GetRequiredService<Inostvor.Core.Abstractions.IMessageService>().ShowAsync(
                    "Spajanje nije moguće",
                    "Obje zalihe imaju lim istog stroja s postavljenim komadima. Ništa nije promijenjeno — "
                    + "isprazni jedan od ta dva lima, pa ponovi.");
            }
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
        }
    }

    /// <summary>
    /// F2 razvuče/skupi Output konzolu (kompaktno ~3 retka ↔ cijela, AutoCAD stil), Ctrl+Z/Ctrl+Y su
    /// Poništi/Ponovi. Sve kroz KeyDown (ne KeyboardAccelerator) da WinUI NE prikazuje lebdeće KeyTipove
    /// preko canvasa — isti razlog kao za F2 od ranije.
    ///
    /// Nalaz 10.2c: prečaci su bili OBEĆANI u tooltipu gumba, a nisu postojali — u cijeloj aplikaciji
    /// nije bilo nijednog akceleratora. Uz to je alatna traka skrivena u Single Part modeu, pa Undo ondje
    /// nije bio dostupan nikako — a rotacija se mijenja isključivo ondje. Handler je na korijenskom
    /// Gridu, pa radi u oba moda.
    /// </summary>
    private enum CadToolGroup
    {
        Draw,
        Modify,
        Dim,
        Special,
    }

    /// <summary>Paleta: ikone grupa gore, ispod su naredbe odabrane grupe (Crtanje, Izmjena ili Kotiranje).</summary>
    private void ShowCadToolGroup(CadToolGroup group)
    {
        CadGroupDraw.IsChecked = group == CadToolGroup.Draw;
        CadGroupModify.IsChecked = group == CadToolGroup.Modify;
        CadGroupDim.IsChecked = group == CadToolGroup.Dim;
        CadDrawFrame.Visibility = group == CadToolGroup.Draw ? Visibility.Visible : Visibility.Collapsed;
        CadModifyFrame.Visibility = group == CadToolGroup.Modify ? Visibility.Visible : Visibility.Collapsed;
        CadDimFrame.Visibility = group == CadToolGroup.Dim ? Visibility.Visible : Visibility.Collapsed;
        CadGroupSpecial.IsChecked = group == CadToolGroup.Special;
        CadSpecialFrame.Visibility = group == CadToolGroup.Special ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>UNITS: jedinice crteža te vrsta i točnost prikaza mjera.</summary>
    private async void OpenUnitsDialog()
    {
        try
        {
            await Controls.UnitsDialog.ShowAsync(((FrameworkElement)Content).XamlRoot, CadViewer);
            ReturnFocusToCadCommand();
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
        }
    }

    /// <summary>Izbornik trokutića uz RECT: jedna ikona (RECT+) koja otvara dijalog; ikona je isti crtež kao ostale u paleti (ukošen kut i osi).</summary>
    private void BuildRectPlusFlyout()
    {
        const string iconXaml =
            "<Viewbox xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" Width=\"20\" Height=\"20\">"
            + "<Canvas Width=\"20\" Height=\"20\">"
            + "<Path Data=\"M5,5 H17 V12 L14,15 H3 V8 Z\" Stroke=\"{ThemeResource TextFillColorPrimaryBrush}\" StrokeThickness=\"1.4\" StrokeLineJoin=\"Round\" />"
            + "<Path Data=\"M1,10 H19 M10,2 V18\" Stroke=\"#C040C0\" StrokeThickness=\"0.9\" StrokeDashArray=\"4 2\" />"
            + "</Canvas></Viewbox>";
        var button = new Button
        {
            Content = (UIElement)Microsoft.UI.Xaml.Markup.XamlReader.Load(iconXaml),
            Width = 38,
            Height = 34,
            Padding = new Thickness(0),
            MinHeight = 0,
            MinWidth = 0,
            IsTabStop = false,
        };
        ToolTipService.SetToolTip(button, "RECTP — pravokutnik+: širina i visina, zaobljenje ili ukošenje (A, kut, B), osi (sloj AXIS), hvatište i rotacija.");
        var flyout = new Flyout { Content = button, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.RightEdgeAlignedBottom };
        button.Click += (_, _) =>
        {
            flyout.Hide();
            CadViewer.RunCommandByName("RECTP");
        };
        CadRectMoreButton.Flyout = flyout;
    }

    /// <summary>Izbornik trokutića uz CIRCLE: jedna ikona (CIRCLE+) koja otvara dijalog.</summary>
    private void BuildCirclePlusFlyout()
    {
        const string iconXaml =
            "<Viewbox xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" Width=\"20\" Height=\"20\">"
            + "<Canvas Width=\"20\" Height=\"20\">"
            + "<Ellipse Width=\"12\" Height=\"12\" Canvas.Left=\"4\" Canvas.Top=\"4\" Stroke=\"{ThemeResource TextFillColorPrimaryBrush}\" StrokeThickness=\"1.4\" />"
            + "<Path Data=\"M1,10 H19 M10,1 V19\" Stroke=\"#C040C0\" StrokeThickness=\"0.9\" StrokeDashArray=\"4 2\" />"
            + "</Canvas></Viewbox>";
        var button = new Button
        {
            Content = (UIElement)Microsoft.UI.Xaml.Markup.XamlReader.Load(iconXaml),
            Width = 38,
            Height = 34,
            Padding = new Thickness(0),
            MinHeight = 0,
            MinWidth = 0,
            IsTabStop = false,
        };
        ToolTipService.SetToolTip(button, "CIRCLEP — kružnica+: središte i polumjer, 2 točke, 3 točke ili Ttr; automatske osi (sloj AXIS) s produžetkom i središnjim otvorom.");
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        var flyout = new Flyout { Content = panel, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.RightEdgeAlignedBottom };
        button.Click += (_, _) =>
        {
            flyout.Hide();
            CadViewer.RunCommandByName("CIRCLEP");
        };
        panel.Children.Add(button);
        panel.Children.Add(MakeFlyoutTool(
            flyout, "CENTERAXES",
            "CENTERAXES (CAX) — osi na postojećoj kružnici/luku: klik na objekt, pa pomak pokazivača određuje duljinu (sloj AXIS).",
            "<Path Data=\"M1,10 H19 M10,1 V19\" Stroke=\"#C040C0\" StrokeThickness=\"1.1\" StrokeDashArray=\"4 2\" />"
            + "<Ellipse Width=\"8\" Height=\"8\" Canvas.Left=\"6\" Canvas.Top=\"6\" Stroke=\"{ThemeResource TextFillColorPrimaryBrush}\" StrokeThickness=\"1.2\" />"));
        panel.Children.Add(MakeFlyoutTool(
            flyout, "CENTERMARK",
            "CENTERMARK (CMK) — mali križić u središtu kružnice/luka; veličina = veličina točke iz Opcija (sloj AXIS).",
            "<Path Data=\"M6,10 H14 M10,6 V14\" Stroke=\"#C040C0\" StrokeThickness=\"1.4\" />"
            + "<Ellipse Width=\"15\" Height=\"15\" Canvas.Left=\"2.5\" Canvas.Top=\"2.5\" Stroke=\"{ThemeResource TextFillColorPrimaryBrush}\" StrokeThickness=\"1.2\" />"));
        panel.Children.Add(MakeFlyoutTool(
            flyout, "DONUT",
            "DONUT — prsten: unutarnji i vanjski promjer, pa središta.",
            "<Ellipse Width=\"15\" Height=\"15\" Canvas.Left=\"2.5\" Canvas.Top=\"2.5\" Stroke=\"#F28C28\" StrokeThickness=\"4.5\" />"));
        CadCircleMoreButton.Flyout = flyout;
    }

    /// <summary>Gumb unutar flyouta trokutića: ikona (Canvas 20×20) koja pokreće naredbu i zatvara flyout.</summary>
    private Button MakeFlyoutTool(Flyout flyout, string command, string tooltip, string canvasContent)
    {
        var xaml = "<Viewbox xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" Width=\"20\" Height=\"20\"><Canvas Width=\"20\" Height=\"20\">"
            + canvasContent + "</Canvas></Viewbox>";
        var button = new Button
        {
            Content = (UIElement)Microsoft.UI.Xaml.Markup.XamlReader.Load(xaml),
            Width = 38,
            Height = 34,
            Padding = new Thickness(0),
            MinHeight = 0,
            MinWidth = 0,
            IsTabStop = false,
        };
        ToolTipService.SetToolTip(button, tooltip);
        button.Click += (_, _) =>
        {
            flyout.Hide();
            StartCadTool(command);
        };
        return button;
    }

    /// <summary>Izbornik trokutića uz LINE: MECH_ZIGZAG (linija prekida).</summary>
    private void BuildLinePlusFlyout()
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        var flyout = new Flyout { Content = panel, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.RightEdgeAlignedBottom };
        panel.Children.Add(MakeFlyoutTool(
            flyout, "MECH_ZIGZAG",
            "MECH_ZIGZAG (ZZ) — linija prekida: dvije točke, cik-cak ili val na sredini, produžetak s obje strane. Opcije: Type, Size, Extension.",
            "<Path Data=\"M1,10 H6 L8,4 L12,16 L14,10 H19\" Stroke=\"{ThemeResource TextFillColorPrimaryBrush}\" StrokeThickness=\"1.4\" StrokeLineJoin=\"Round\" />"));
        CadLineMoreButton.Flyout = flyout;
    }

    /// <summary>CIRCLE+ (CIRCLEP): prozor s načinom zadavanja i postavkama osi; „U redu” pokreće naredbu.</summary>
    private async void OpenCirclePlusDialog()
    {
        try
        {
            await Controls.CirclePlusDialog.ShowAsync(((FrameworkElement)Content).XamlRoot, CadViewer);
            if (CadViewer.IsToolActive)
            {
                CadCommandInput.Focus(FocusState.Programmatic);
            }
            else
            {
                ReturnFocusToCadCommand();
            }
        }
        catch (Exception ex)
        {
            await ShowDialogFailureAsync("CIRCLEP", ex);
        }
    }

    /// <summary>TEMPLATE: katalog oblika (isti kao u JOB-u), parametri, pa postavljanje klikom kao čista CAD geometrija.</summary>
    private async void OpenTemplateDialog()
    {
        try
        {
            // Novi katalog: oblik + mjere (shema s kotama) ILI vlastiti crtež iz „Mojih predložaka" (fiksna geometrija).
            var pick = await App.Services.GetRequiredService<Inostvor.Core.Abstractions.IShapeCatalogPicker>().PickAsync();
            if (pick is null)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(pick.DrawingPath))
            {
                var imported = App.Services.GetRequiredService<Inostvor.Core.Abstractions.IDxfImporter>().Import(pick.DrawingPath);
                if (!imported.Success || imported.Entities.Count == 0)
                {
                    return;
                }

                CadViewer.StartTemplate(imported.Entities, pick.Name ?? "Predložak");
                CadCommandInput.Focus(FocusState.Programmatic);
                return;
            }

            var template = pick.TemplateId is null
                ? null
                : App.Services.GetRequiredService<Inostvor.Core.Abstractions.IShapeTemplateCatalog>().Find(pick.TemplateId);
            if (template is null)
            {
                return;
            }

            var values = pick.Values is { } v
                ? new Inostvor.Core.Abstractions.ShapeParameterSet(v)
                : Inostvor.Core.Abstractions.ShapeParameterSet.FromDefaults(template.Parameters);
            CadViewer.StartTemplate(template.Generate(values), pick.Name ?? template.DisplayName);
            CadCommandInput.Focus(FocusState.Programmatic);
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
        }
    }

    /// <summary>ALIGNGROUP: prozor s poravnanjima; odabir pokreće naredbu s unaprijed zadanim poravnanjem.</summary>
    private async void OpenAlignGroupDialog()
    {
        try
        {
            await Controls.AlignGroupDialog.ShowAsync(((FrameworkElement)Content).XamlRoot, CadViewer);
            if (CadViewer.IsToolActive)
            {
                CadCommandInput.Focus(FocusState.Programmatic);
            }
            else
            {
                ReturnFocusToCadCommand();
            }
        }
        catch (Exception ex)
        {
            await ShowDialogFailureAsync("ALIGNGROUP", ex);
        }
    }

    /// <summary>Oznaka „Lim 1 / x" dvaput zatreperi (podebljano ↔ normalno) kad se otvori serija od više limova.</summary>
    private void BlinkSheetPositionLabel()
    {
        var label = SheetPositionLabelText;
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(170);
        var step = 0;
        timer.Tick += (t, _) =>
        {
            step++;
            if (step > 4)
            {
                label.FontWeight = Microsoft.UI.Text.FontWeights.Normal;
                t.Stop();
                return;
            }

            label.FontWeight = step % 2 == 1 ? Microsoft.UI.Text.FontWeights.ExtraBold : Microsoft.UI.Text.FontWeights.Normal;
        };
        timer.Start();
    }

    /// <summary>Flyout trokutića uz ALG: sva poravnanja s ikonama, zadnje birano na vrhu; klik odmah pokreće naredbu.</summary>
    private void BuildAlignGroupFlyout()
    {
        var panel = new StackPanel { Spacing = 2 };
        var flyout = new Flyout { Content = panel, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.RightEdgeAlignedBottom };
        flyout.Opening += (_, _) =>
        {
            panel.Children.Clear();
            var ordered = Controls.AlignGroupDialog.AllModes.OrderBy(m => m.Mode == CadViewer.LastAlignMode ? 0 : 1).ToList();
            foreach (var (mode, label) in ordered)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                row.Children.Add(Controls.AlignGroupDialog.IconOf(mode));
                row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
                var button = new Button { Content = row, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
                var captured = mode;
                button.Click += (_, _) =>
                {
                    flyout.Hide();
                    CadViewer.StartAlignGroup(captured);
                };
                panel.Children.Add(button);
            }
        };
        CadSpAlignMore.Flyout = flyout;
    }

    /// <summary>RECT+ (RECTP): prozor s dimenzijama, obradom kutova, osima i hvatištem; „U redu” pokreće naredbu umetanja.</summary>
    private async void OpenRectPlusDialog()
    {
        try
        {
            await Controls.RectPlusDialog.ShowAsync(((FrameworkElement)Content).XamlRoot, CadViewer);
            if (CadViewer.IsToolActive)
            {
                CadCommandInput.Focus(FocusState.Programmatic);
            }
            else
            {
                ReturnFocusToCadCommand();
            }
        }
        catch (Exception ex)
        {
            await ShowDialogFailureAsync("RECTP", ex);
        }
    }

    /// <summary>Greška pri otvaranju dijaloga naredbe: prikazuje se stvarna poruka (ne smije se utišati kao „oporavak”).</summary>
    private async Task ShowDialogFailureAsync(string command, Exception ex)
    {
        try
        {
            var text = new TextBox
            {
                Text = ex.ToString(),
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                AcceptsReturn = true,
                Height = 300,
                MinWidth = 560,
            };
            var dialog = new ContentDialog
            {
                Title = command + ": dijalog se nije mogao otvoriti",
                Content = text,
                CloseButtonText = "Zatvori",
                XamlRoot = ((FrameworkElement)Content).XamlRoot,
            };
            await dialog.ShowAsync();
        }
        catch (Exception)
        {
            ViewModel.ReportRecoveryFailure(ex); // zadnja crta: barem zapisnik
        }
    }

    /// <summary>HATCH: prozor s postavkama šrafure; „Odaberi točku/objekte” pokreće naredbu, a Odustani ne mijenja ništa.</summary>
    private async void OpenHatchDialog()
    {
        try
        {
            await Controls.HatchDialog.ShowAsync(((FrameworkElement)Content).XamlRoot, CadViewer);
            ReturnFocusToCadCommand();
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
        }
    }

    /// <summary>DIMSTYLE: upravitelj stilova kotiranja; nakon zatvaranja fokus se vraća u naredbeni redak.</summary>
    private async void OpenDimStyleManager()
    {
        try
        {
            await Controls.DimStyleDialog.ShowAsync(((FrameworkElement)Content).XamlRoot, CadViewer);
            ReturnFocusToCadCommand();
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
        }
    }

    private bool _plotSettingsLoaded;

    private async void OpenPlotDialog()
    {
        try
        {
            if (!_plotSettingsLoaded)
            {
                _plotSettingsLoaded = true;
                Inostvor.Rendering.Plot.PlotSettingsStore.Load(CadViewer.PlotSettings, new Inostvor.Rendering.Plot.PlotStyleLibrary(Inostvor.Rendering.Plot.PlotStyleLibrary.DefaultDirectory));
            }

            if (CadViewer.BuildPlotSource() is { } source
                && await Controls.PlotDialog.ShowAsync(((FrameworkElement)Content).XamlRoot, source, CadViewer.PlotSettings, WinRT.Interop.WindowNative.GetWindowHandle(this)))
            {
                _ = CadViewer.StartPlotWindowPick(); // korisnik označava prozor klikom na crtežu; po drugom kutu se dijalog sam otvara
            }

            Inostvor.Rendering.Plot.PlotSettingsStore.Save(CadViewer.PlotSettings);
            ReturnFocusToCadCommand();
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
        }
    }

    // BLOCK / INSERT / WBLOCK / QSELECT: dijalozi u stilu AutoCAD-a. Odabir točke i objekata ide na crtežu pa se dijalog ponovno
    // otvara sa zadržanim stanjem (kao kod PLOT-a).
    private XamlRoot DialogRoot => ((FrameworkElement)Content).XamlRoot;

    private async void OpenBlockDialog()
    {
        try
        {
            var state = CadViewer.BlockDialog;
            var action = await Controls.CadBlockDialogs.ShowBlockAsync(DialogRoot, CadViewer);
            switch (action)
            {
                case Controls.CadDialogAction.PickPoint:
                    _ = CadViewer.StartDialogPointPick("BLOCK", "BLOCK Odredite baznu točku:", (x, y) =>
                    {
                        state.BaseX = x;
                        state.BaseY = y;
                        OpenBlockDialog();
                    });
                    break;
                case Controls.CadDialogAction.PickObjects:
                    _ = CadViewer.StartDialogObjectPick("BLOCK", ids =>
                    {
                        state.ObjectIds = ids;
                        OpenBlockDialog();
                    });
                    break;
                case Controls.CadDialogAction.QuickSelect:
                    OpenQuickSelectDialog(() =>
                    {
                        state.ObjectIds = CadViewer.SelectedIdList();
                        OpenBlockDialog();
                    });
                    break;
                default:
                    ReturnFocusToCadCommand();
                    break;
            }
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
        }
    }

    private async void OpenInsertDialog()
    {
        try
        {
            var state = CadViewer.InsertDialog;
            var action = await Controls.CadBlockDialogs.ShowInsertAsync(DialogRoot, CadViewer, WinRT.Interop.WindowNative.GetWindowHandle(this));
            if (action == Controls.CadDialogAction.Ok && state.SpecifyOnScreen)
            {
                _ = CadViewer.StartDialogPointPick("INSERT", "INSERT Odredite točku umetanja:", (x, y) =>
                {
                    if (CadViewer.InsertBlock(state, x, y, state.RotationDegrees) is not null)
                    {
                        OpenInsertDialog(); // neispravno mjerilo ili blok: natrag u dijalog
                    }
                });
                return;
            }

            ReturnFocusToCadCommand();
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
        }
    }

    private async void OpenWblockDialog()
    {
        try
        {
            var state = CadViewer.WblockDialog;
            var action = await Controls.CadBlockDialogs.ShowWblockAsync(DialogRoot, CadViewer, WinRT.Interop.WindowNative.GetWindowHandle(this));
            switch (action)
            {
                case Controls.CadDialogAction.PickPoint:
                    _ = CadViewer.StartDialogPointPick("WBLOCK", "WBLOCK Odredite baznu točku:", (x, y) =>
                    {
                        state.BaseX = x;
                        state.BaseY = y;
                        OpenWblockDialog();
                    });
                    break;
                case Controls.CadDialogAction.PickObjects:
                    _ = CadViewer.StartDialogObjectPick("WBLOCK", ids =>
                    {
                        state.ObjectIds = ids;
                        OpenWblockDialog();
                    });
                    break;
                case Controls.CadDialogAction.QuickSelect:
                    OpenQuickSelectDialog(() =>
                    {
                        state.ObjectIds = CadViewer.SelectedIdList();
                        OpenWblockDialog();
                    });
                    break;
                default:
                    ReturnFocusToCadCommand();
                    break;
            }
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
        }
    }

    private async void OpenPartExportDialog()
    {
        try
        {
            var state = CadViewer.PartExportDialog;
            var action = await Controls.CadBlockDialogs.ShowPartExportAsync(DialogRoot, CadViewer, WinRT.Interop.WindowNative.GetWindowHandle(this));
            switch (action)
            {
                case Controls.CadDialogAction.PickObjects:
                    _ = CadViewer.StartDialogObjectPick("WBLOCKP", ids =>
                    {
                        state.ObjectIds = ids;
                        OpenPartExportDialog();
                    });
                    break;
                case Controls.CadDialogAction.QuickSelect:
                    OpenQuickSelectDialog(() =>
                    {
                        state.ObjectIds = CadViewer.SelectedIdList();
                        OpenPartExportDialog();
                    });
                    break;
                default:
                    ReturnFocusToCadCommand();
                    break;
            }
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
        }
    }

    private async void OpenArrayDialog()
    {
        try
        {
            var state = CadViewer.ArrayDialog;
            var action = await Controls.CadBlockDialogs.ShowArrayAsync(DialogRoot, CadViewer);
            switch (action)
            {
                case Controls.CadDialogAction.ArrayPick:
                    if (!CadViewer.StartArrayPick(state, OpenArrayDialog))
                    {
                        OpenArrayDialog();
                    }

                    break;
                case Controls.CadDialogAction.PickObjects:
                    _ = CadViewer.StartDialogObjectPick("ARRAY", ids =>
                    {
                        state.ObjectIds = ids;
                        state.OffsetsSet = false; // razmaci se predlažu iz novog odabira
                        OpenArrayDialog();
                    });
                    break;
                case Controls.CadDialogAction.QuickSelect:
                    OpenQuickSelectDialog(() =>
                    {
                        state.ObjectIds = CadViewer.SelectedIdList();
                        state.OffsetsSet = false;
                        OpenArrayDialog();
                    });
                    break;
                case Controls.CadDialogAction.Preview:
                    if (CadViewer.StartArrayPreview(state, OpenArrayDialog) is { } problem)
                    {
                        ViewModel.ReportRecoveryFailure(new InvalidOperationException(problem));
                        OpenArrayDialog();
                    }

                    break;
                default:
                    ReturnFocusToCadCommand();
                    break;
            }
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
        }
    }

    private async void OpenQuickSelectDialog(Action? then)
    {
        try
        {
            _ = await Controls.CadBlockDialogs.ShowQuickSelectAsync(DialogRoot, CadViewer);
            if (then is not null)
            {
                then();
            }
            else
            {
                ReturnFocusToCadCommand();
            }
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
        }
    }

    private void ReturnFocusToCadCommand()
    {
        if (ViewModel.IsCadMode && CadViewer.CanInquire)
        {
            CadCommandInput.Focus(FocusState.Programmatic);
        }
    }

    private void OnSelectionLayerComboDropDownClosed(object sender, object e) => ReturnFocusToCadCommand();

    private void OpenLayerManager() => Controls.LayerManagerWindow.ShowFor(CadViewer, this, () =>
    {
        Activate();
        ReturnFocusToCadCommandLine();
    });

    private void OnJobOptionsClick(object sender, RoutedEventArgs e) => OpenOptions(Controls.OptionsMode.Job);

    /// <summary>JOB &gt; Predlošci: isti put kao ikona uz „Pozicije" (dodaj oblik iz kataloga).</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance", "CA1822:Mark members as static",
        Justification = "XAML obrađivač događaja mora biti instancni.")]
    private void OnJobMenuTemplatesClick(object sender, RoutedEventArgs e)
        => App.Services.GetRequiredService<Inostvor.ViewModels.ProjectExplorerViewModel>().AddShapeCommand?.Execute(null);

    private readonly Inostvor.App.Services.RecentProjectsStore _recentProjects = new();

    /// <summary>Gradi stavke „Nedavno" (do 5, najnoviji prvi). Datoteke se NE provjeravaju ovdje — to radi tek klik.</summary>
    private void RebuildRecentMenu()
    {
        RecentMenu.Items.Clear();
        if (_recentProjects.Items.Count == 0)
        {
            RecentMenu.Items.Add(new MenuFlyoutItem { Text = "(nema nedavnih projekata)", IsEnabled = false });
            return;
        }

        foreach (var path in _recentProjects.Items)
        {
            var item = new MenuFlyoutItem { Text = System.IO.Path.GetFileName(path), Tag = path };
            ToolTipService.SetToolTip(item, path);
            item.Click += async (_, _) => await OpenRecentAsync(path);
            RecentMenu.Items.Add(item);
        }
    }

    private async Task OpenRecentAsync(string path)
    {
        var available = await ViewModel.OpenRecentProjectAsync(path);
        if (!available)
        {
            _recentProjects.Remove(path); // nedostupan projekt (npr. izvađen stick) više se ne nudi
            RebuildRecentMenu();
        }
    }

    private async void OpenOptions(Controls.OptionsMode mode)
    {
        try
        {
            await Controls.OptionsDialog.ShowAsync(((FrameworkElement)Content).XamlRoot, CadViewer, mode, OpenLayerManager);
            if (mode == Controls.OptionsMode.Cad)
            {
                // Zatvaranje ContentDialoga vraća fokus tek nakon ovog retka, a promjene iz Opcija pokreću osvježavanja koja ga mogu
                // preuzeti: ponavljani zahtjev (kao kod kartica i otvaranja datoteke) ga drži u naredbenom retku.
                FocusCadCommandLineDeferred();
            }
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
        }
    }

    /// <summary>Desni klik na praznu površinu alatne trake: izbornik s „Opcije…". Klik na gumb, polje ili klizač ne otvara izbornik.</summary>
    private void OnToolbarRightTapped(object sender, Microsoft.UI.Xaml.Input.RightTappedRoutedEventArgs e, Controls.OptionsMode mode)
    {
        var node = e.OriginalSource as DependencyObject;
        while (node is not null && !ReferenceEquals(node, sender))
        {
            if (node is ButtonBase or TextBox or ComboBox or ScrollBar)
            {
                return;
            }

            node = VisualTreeHelper.GetParent(node);
        }

        var item = new MenuFlyoutItem { Text = "Opcije…" };
        item.Click += (_, _) => OpenOptions(mode);
        var menu = new MenuFlyout();
        menu.Items.Add(item);
        menu.ShowAt((UIElement)sender, e.GetPosition((UIElement)sender));
        e.Handled = true;
    }

    private void ApplyCadNoDocumentState()
    {
        var has = CadViewer.HasDocument;
        for (var i = 1; i < CadMenuBar.Items.Count; i++)
        {
            // „Alati" ostaje dostupan bez crteža (Opcije); njegove stavke koje trebaju crtež gase se same (CanInquire).
            if (CadMenuBar.Items[i].Items.Count > 0)
            {
                CadMenuBar.Items[i].IsEnabled = has || string.Equals(CadMenuBar.Items[i].Title, "Alati", StringComparison.Ordinal);
            }
        }

        ButtonBase[] gated =
        [
            CadSnapENDButton, CadSnapMIDButton, CadSnapCENButton, CadSnapQUAButton, CadSnapINTButton, CadSnapAPPButton,
            CadSnapEXTButton, CadSnapPERButton, CadSnapTANButton, CadSnapPARButton, CadSnapNEAButton, CadSnapNODButton,
            CadGridStatusButton, CadOrthoStatusButton, CadOsnapStatusButton, CadOtrackStatusButton, CadLwtStatusButton, CadFillStatusButton,
        ];
        foreach (var b in gated)
        {
            b.IsEnabled = has;
        }

        SetPaletteEnabled(CadGroupStrip, has);
        SetPaletteEnabled(CadGroupColumns, has);
        CadEmptyHint.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SetPaletteEnabled(UIElement root, bool enabled)
    {
        switch (root)
        {
            case ButtonBase b:
                if (!ReferenceEquals(b, CadDeleteButton))
                {
                    b.IsEnabled = enabled;
                }

                break;
            case Panel p:
                foreach (var c in p.Children)
                {
                    SetPaletteEnabled(c, enabled);
                }

                break;
            case Border { Child: { } child }:
                SetPaletteEnabled(child, enabled);
                break;
            case ScrollViewer { Content: UIElement content }:
                SetPaletteEnabled(content, enabled);
                break;
        }
    }

    /// <summary>
    /// Favoriti/Stencil fontovi: popis se čita iz <c>%AppData%\Inostvor\favorites.txt</c> (jedan font po retku) i dopunjuje fontovima iz mape
    /// <c>%AppData%\Inostvor\Fonts</c>; svaka promjena zvjezdice sprema se natrag.
    /// </summary>
    private void InitializeVectorTextFavorites()
    {
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Inostvor", "favorites.txt");
        IEnumerable<string> saved = [];
        try
        {
            if (File.Exists(file))
            {
                saved = File.ReadAllLines(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nečitljiva datoteka: počinje se bez spremljenih favorita.
        }

        var folder = (Inostvor.Cad.CadGlyphs.Source as SkiaGlyphSource)?.FolderFamilies ?? [];
        CadViewer.VectorText.SetFavorites(saved.Concat(folder));
        CadViewer.VectorText.FavoritesChanged += (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllLines(file, CadViewer.VectorText.Favorites.Order(StringComparer.OrdinalIgnoreCase));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Spremanje nije uspjelo: favoriti vrijede do kraja rada.
            }
        };
    }

    /// <summary>
    /// Popis fontova u kartici Vector Text: svaki naziv se ispisuje svojim stilom (pregled). Predložak se ponovno koristi pri pomicanju popisa,
    /// pa se font mijenja i kad se promijeni tekst stavke.
    /// </summary>
    private void OnVectorTextFontItemLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBlock block)
        {
            return;
        }

        void Apply()
        {
            try
            {
                block.FontFamily = new FontFamily(block.Text);
            }
            catch (ArgumentException)
            {
                // Font se ne može prikazati: ostaje zadani.
            }
        }

        Apply();
        block.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => Apply());
        HookVectorTextFontPreview(block);
    }

    // ---- Živi preview fonta u VTEXT popisu: strelice pomiču plavu crtu → uzorak se mijenja; Enter/klik potvrđuje, Esc vraća ----
    private ComboBox? _vtOpenFontCombo;
    private string _vtFontOriginal = "";
    private bool _vtFontConfirmed;
    private DispatcherQueueTimer? _vtFontTimer;
    private string? _vtFontPending;

    private void HookVectorTextFontPreview(TextBlock block)
    {
        DependencyObject? node = block;
        ComboBoxItem? item = null;
        while (node is not null)
        {
            if (node is ComboBoxItem found)
            {
                item = found;
                break;
            }

            node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node);
        }

        if (item is null)
        {
            return;
        }

        item.GotFocus += (_, _) =>
        {
            if (_vtOpenFontCombo is not null && block.Text is { Length: > 0 } name)
            {
                QueueVectorTextFontPreview(name);
            }
        };
        item.AddHandler(UIElement.PointerReleasedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => _vtFontConfirmed = true), true);
        item.AddHandler(
            UIElement.KeyDownEvent,
            new Microsoft.UI.Xaml.Input.KeyEventHandler((_, e) =>
            {
                if (e.Key is Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.Space)
                {
                    _vtFontConfirmed = true;
                }
            }),
            true);
    }

    private void QueueVectorTextFontPreview(string family)
    {
        _vtFontPending = family;
        _vtFontTimer ??= CreateVectorTextFontTimer();
        _vtFontTimer.Stop();
        _vtFontTimer.Start(); // prigušivanje: pregled se računa tek kad se crta zaustavi (stotinjak fontova, držanje strelice)
    }

    private DispatcherQueueTimer CreateVectorTextFontTimer()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(120);
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            if (_vtFontPending is { } family && _vtOpenFontCombo is not null)
            {
                CadViewer.VectorText.Family = family;
            }
        };
        return timer;
    }

    private void OnVectorTextFontDropDownOpened(object sender, object e)
    {
        _vtOpenFontCombo = sender as ComboBox;
        _vtFontOriginal = CadViewer.VectorText.Family ?? "";
        _vtFontConfirmed = false;
    }

    private void OnVectorTextFontDropDownClosed(object sender, object e)
    {
        _vtFontTimer?.Stop();
        _vtFontPending = null;
        _vtOpenFontCombo = null;
        if (!_vtFontConfirmed && !string.Equals(CadViewer.VectorText.Family, _vtFontOriginal, StringComparison.Ordinal))
        {
            CadViewer.VectorText.Family = _vtFontOriginal; // Esc / klik izvan: vrati stari font
        }
    }

    private void RenderCadCommandLog()
    {
        var lines = CadViewer.CommandLineText.Split('\n');
        var dim = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 150, 150, 150));
        var bright = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 255, 255));
        var name = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 159, 28));
        CadCommandLog.Inlines.Clear();
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var last = i == lines.Length - 1;
            var space = line.IndexOf(' ', StringComparison.Ordinal);
            var token = space > 1 ? line[..space] : string.Empty;
            var isName = token.Length > 1 && token.All(ch => ch is >= 'A' and <= 'Z');
            if (i > 0)
            {
                CadCommandLog.Inlines.Add(new Microsoft.UI.Xaml.Documents.LineBreak());
            }

            if (isName)
            {
                CadCommandLog.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = token, Foreground = name, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
                CadCommandLog.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = line[space..], Foreground = last ? bright : dim });
            }
            else
            {
                CadCommandLog.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = line, Foreground = last ? bright : dim });
            }
        }
    }

    private void ReportLayerProblem(string? problem)
    {
        CadBarMessage.Text = problem ?? string.Empty;
    }

    /// <summary>DIST: uključuje naredbu i prebacuje fokus u polje za unos točke (može se i kliknuti na crtežu).</summary>
    private void StartCadDistance()
    {
        CadViewer.ToggleDistance();
        if (CadViewer.IsDistanceActive)
        {
            CadCommandInput.Focus(FocusState.Programmatic);
        }
    }

    /// <summary>Pokreće naredbu crtanja/izmjene i prebacuje fokus u naredbeni redak (točke se mogu i tipkati).</summary>
    private void StartCadTool(string name)
    {
        CadViewer.StartTool(name);
        if (CadViewer.IsToolActive)
        {
            CadCommandInput.Focus(FocusState.Programmatic);
        }
    }

    private void SyncCadToolButtons(ToggleButton[] buttons)
    {
        foreach (var button in buttons)
        {
            button.IsChecked = string.Equals(CadViewer.ActiveToolName, (string)button.Tag, StringComparison.Ordinal);
        }
    }

    private void OnCadNewClick(object sender, RoutedEventArgs e)
    {
        try
        {
            CadViewer.NewDrawingInNewTab(); // nova kartica; aktivni crtež ostaje otvoren sa svim stanjem
            FocusCadCommandLine();
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
        }
    }

    /// <summary>Postavke object snapa: OSNAP/OTRACK i vrste snapa u jednom dijalogu (Shift + desni klik → Postavke…).</summary>
    private async void OnCadSnapSettings()
    {
        await OnCadSnapSettingsCoreAsync();
        FocusCadCommandLineDeferred(); // dijalog je zatvoren: tipkovnica se vraća u naredbeni redak
    }

    private async Task OnCadSnapSettingsCoreAsync()
    {
        try
        {
            var osnap = new CheckBox { Content = "Uključi object snap (F3)", IsChecked = CadViewer.IsOsnapOn };
            var otrack = new CheckBox { Content = "Uključi praćenje object snapa (F11)", IsChecked = CadViewer.IsOtrackOn };
            var panel = new StackPanel { Spacing = 2 };
            panel.Children.Add(osnap);
            panel.Children.Add(otrack);
            panel.Children.Add(new TextBlock { Text = "Vrste object snapa", Margin = new Thickness(0, 8, 0, 2), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });

            (string Name, Inostvor.Cad.CadSnapKinds? Kind, string? Reason)[] rows =
            [
                ("Završna točka (END)", Inostvor.Cad.CadSnapKinds.Endpoint, null),
                ("Sredina (MID)", Inostvor.Cad.CadSnapKinds.Midpoint, null),
                ("Središte (CEN)", Inostvor.Cad.CadSnapKinds.Center, null),
                ("Geometrijsko središte (GEO)", Inostvor.Cad.CadSnapKinds.GeometricCenter, null),
                ("Čvor (NOD)", Inostvor.Cad.CadSnapKinds.Node, null),
                ("Kvadrant (QUA)", Inostvor.Cad.CadSnapKinds.Quadrant, null),
                ("Sjecište (INT)", Inostvor.Cad.CadSnapKinds.Intersection, null),
                ("Produžetak (EXT)", Inostvor.Cad.CadSnapKinds.Extension, null),
                ("Umetanje (INS)", null, "Nije podržano: crtež nema INSERT (blokove)."),
                ("Okomito (PER)", Inostvor.Cad.CadSnapKinds.Perpendicular, null),
                ("Tangenta (TAN)", Inostvor.Cad.CadSnapKinds.Tangent, null),
                ("Najbliže (NEA)", Inostvor.Cad.CadSnapKinds.Nearest, null),
                ("Prividno sjecište (APP)", Inostvor.Cad.CadSnapKinds.ApparentIntersection, null),
                ("Paralelno (PAR)", Inostvor.Cad.CadSnapKinds.Parallel, null),
            ];
            var boxes = new List<(CheckBox Box, Inostvor.Cad.CadSnapKinds Kind)>();
            foreach (var (name, kind, reason) in rows)
            {
                var box = new CheckBox
                {
                    Content = SnapIcons.Label(name, reason is null ? name : name + " — nije podržano"),
                    IsEnabled = kind is not null,
                    IsChecked = kind is { } k && CadViewer.IsSnapKindOn(k),
                };
                if (reason is not null)
                {
                    ToolTipService.SetToolTip(box, reason);
                }

                if (kind is { } kk)
                {
                    boxes.Add((box, kk));
                }

                panel.Children.Add(box);
            }

            var dialog = new ContentDialog
            {
                Title = "Postavke object snapa",
                Content = new ScrollViewer { Content = panel, MaxHeight = 520 },
                PrimaryButtonText = "Primijeni",
                CloseButtonText = "Odustani",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = ((FrameworkElement)Content).XamlRoot,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }

            var kinds = Inostvor.Cad.CadSnapKinds.None;
            foreach (var (box, kind) in boxes)
            {
                if (box.IsChecked == true)
                {
                    kinds |= kind;
                }
            }

            CadViewer.ApplySnapSettings(osnap.IsChecked == true, otrack.IsChecked == true, kinds);
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
        }
    }

    /// <summary>Postavke SELECTSIMILAR: koja svojstva moraju biti ista kao na odabranom objektu (vrsta objekta se podudara uvijek).</summary>
    private async void OnSelectSimilarSettings()
    {
        await OnSelectSimilarSettingsCoreAsync();
        FocusCadCommandLineDeferred();
    }

    private async Task OnSelectSimilarSettingsCoreAsync()
    {
        try
        {
            var current = CadViewer.SelectSimilarSettings;
            (string Name, Inostvor.ViewModels.Cad.CadSelectSimilarProperties Flag)[] rows =
            [
                ("Boja", Inostvor.ViewModels.Cad.CadSelectSimilarProperties.Color),
                ("Sloj", Inostvor.ViewModels.Cad.CadSelectSimilarProperties.Layer),
                ("Vrsta linije", Inostvor.ViewModels.Cad.CadSelectSimilarProperties.Linetype),
                ("Debljina linije", Inostvor.ViewModels.Cad.CadSelectSimilarProperties.Lineweight),
            ];
            var panel = new StackPanel { Spacing = 2 };
            panel.Children.Add(new TextBlock { Text = "Vrsta objekta mora se podudarati uvijek. Označena svojstva moraju biti ista kao na odabranom objektu.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
            var boxes = new List<(CheckBox Box, Inostvor.ViewModels.Cad.CadSelectSimilarProperties Flag)>();
            foreach (var (name, flag) in rows)
            {
                var box = new CheckBox { Content = name, IsChecked = current.HasFlag(flag) };
                boxes.Add((box, flag));
                panel.Children.Add(box);
            }

            var dialog = new ContentDialog
            {
                Title = "Postavke SELECTSIMILAR",
                Content = panel,
                PrimaryButtonText = "Primijeni",
                CloseButtonText = "Odustani",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = ((FrameworkElement)Content).XamlRoot,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }

            var next = Inostvor.ViewModels.Cad.CadSelectSimilarProperties.None;
            foreach (var (box, flag) in boxes)
            {
                if (box.IsChecked == true)
                {
                    next |= flag;
                }
            }

            CadViewer.SelectSimilarSettings = next;
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
        }
    }

    private static readonly char[] AngleSeparators = [';', ' '];

    /// <summary>Drafting Settings (DSETTINGS, desni klik na SNAP/GRID/ORTHO/POLAR): razmaci, kutovi i uključenost pomagala u jednom dijalogu.</summary>
    private async void OnCadDraftingSettings()
    {
        await OnCadDraftingSettingsCoreAsync();
        FocusCadCommandLineDeferred();
    }

    private async Task OnCadDraftingSettingsCoreAsync()
    {
        try
        {
            var s = CadViewer.DraftingSettings;
            var inv = System.Globalization.CultureInfo.InvariantCulture;

            static TextBox Box(double value) => new()
            {
                Text = value.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture),
                Width = 90,
            };

            static StackPanel Row(string label, params FrameworkElement[] items)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                row.Children.Add(new TextBlock { Text = label, Width = 170, VerticalAlignment = VerticalAlignment.Center });
                foreach (var item in items)
                {
                    row.Children.Add(item);
                }

                return row;
            }

            static TextBlock Header(string text) => new()
            {
                Text = text,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Margin = new Thickness(0, 10, 0, 2),
            };

            var snapOn = new CheckBox { Content = "Snap uključen (F9)", IsChecked = s.SnapOn };
            var snapX = Box(s.SnapX);
            var snapY = Box(s.SnapY);
            var snapAngle = Box(s.SnapAngleDegrees);
            var baseX = Box(s.SnapBaseX);
            var baseY = Box(s.SnapBaseY);
            var snapGrid = new RadioButton { Content = "Snap na rešetku (Grid snap)", GroupName = "snapType", IsChecked = !s.PolarSnapType };
            var snapPolar = new RadioButton { Content = "Polarni snap (razmak X duž polarnog kuta)", GroupName = "snapType", IsChecked = s.PolarSnapType };
            var gridOn = new CheckBox { Content = "Mreža uključena (F7)", IsChecked = s.GridOn };
            var gridStep = Box(s.GridStep);
            var polarOn = new CheckBox { Content = "Polarno praćenje uključeno (F10)", IsChecked = s.PolarOn };
            var increment = Box(s.PolarIncrementDegrees);
            var additional = new TextBox
            {
                Text = string.Join("; ", s.PolarAdditionalAngles.Select(a => a.ToString("0.######", inv))),
                Width = 220,
                PlaceholderText = "npr. 15; 37.5 (najviše 10)",
            };
            var orthoOn = new CheckBox { Content = "Ortho uključen (F8) — isključuje polarno praćenje", IsChecked = s.OrthoOn };
            var error = new TextBlock { Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.OrangeRed), TextWrapping = TextWrapping.Wrap };

            var panel = new StackPanel { Spacing = 4, Width = 460 };
            panel.Children.Add(Header("Snap"));
            panel.Children.Add(snapOn);
            panel.Children.Add(Row("Razmak snapa X / Y:", snapX, snapY));
            panel.Children.Add(Row("Kut rešetke (°):", snapAngle));
            panel.Children.Add(Row("Bazna točka X / Y:", baseX, baseY));
            panel.Children.Add(snapGrid);
            panel.Children.Add(snapPolar);
            panel.Children.Add(Header("Mreža (Grid)"));
            panel.Children.Add(gridOn);
            panel.Children.Add(Row("Razmak mreže:", gridStep));
            panel.Children.Add(Header("Polarno praćenje"));
            panel.Children.Add(polarOn);
            panel.Children.Add(Row("Polarni prirast (°):", increment));
            panel.Children.Add(Row("Dodatni kutovi (°):", additional));
            panel.Children.Add(orthoOn);
            panel.Children.Add(error);

            var dialog = new ContentDialog
            {
                Title = "Postavke crtanja (Drafting Settings)",
                Content = new ScrollViewer { Content = panel, MaxHeight = 560 },
                PrimaryButtonText = "Primijeni",
                CloseButtonText = "Odustani",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = ((FrameworkElement)Content).XamlRoot,
            };

            static bool TryNumber(TextBox box, out double value)
                => double.TryParse(box.Text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

            dialog.PrimaryButtonClick += (_, args) =>
            {
                if (!TryNumber(snapX, out var sx) || !TryNumber(snapY, out var sy) || !TryNumber(snapAngle, out var sa)
                    || !TryNumber(baseX, out var bx) || !TryNumber(baseY, out var by) || !TryNumber(gridStep, out var gs)
                    || !TryNumber(increment, out var inc))
                {
                    error.Text = "Svi brojčani unosi moraju biti brojevi.";
                    args.Cancel = true;
                    return;
                }

                var angles = new List<double>();
                foreach (var part in additional.Text.Split(AngleSeparators, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!double.TryParse(part.Replace(',', '.'), System.Globalization.NumberStyles.Float, inv, out var angle) || !double.IsFinite(angle))
                    {
                        error.Text = "Dodatni kutovi: brojevi odvojeni znakom „;\".";
                        args.Cancel = true;
                        return;
                    }

                    angles.Add(angle);
                }

                var next = new Inostvor.ViewModels.Cad.CadDraftingSettings
                {
                    SnapOn = snapOn.IsChecked == true,
                    SnapX = sx,
                    SnapY = sy,
                    SnapAngleDegrees = sa,
                    SnapBaseX = bx,
                    SnapBaseY = by,
                    PolarSnapType = snapPolar.IsChecked == true,
                    GridOn = gridOn.IsChecked == true,
                    GridStep = gs,
                    PolarOn = polarOn.IsChecked == true,
                    PolarIncrementDegrees = inc,
                    PolarAdditionalAngles = angles,
                    OrthoOn = orthoOn.IsChecked == true,
                };
                if (!CadViewer.ApplyDraftingSettings(next))
                {
                    error.Text = "Neka vrijednost nije valjana: razmaci > 0, prirast 0,01–180°, najviše 10 dodatnih kutova.";
                    args.Cancel = true;
                    return;
                }

                CadSnapStatusButton.IsChecked = CadViewer.IsSnapOn;
                CadGridStatusButton.IsChecked = CadViewer.IsGridOn;
                CadPolarStatusButton.IsChecked = CadViewer.IsPolarOn;
                CadOrthoStatusButton.IsChecked = CadViewer.IsOrthoOn;
            };

            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            ViewModel.ReportRecoveryFailure(ex);
        }
    }

    /// <summary>Potvrda upisanog teksta (Enter ili desni klik): polje se briše samo kad je unos ispravan.</summary>
    private void SubmitCadCommandInput()
    {
        if (CadViewer.EnterCoordinates(CadCommandInput.Text))
        {
            CadCommandInput.Text = string.Empty;
        }
        else
        {
            CadCommandInput.SelectAll();
        }
    }

    /// <summary>Enter = potvrdi upisano (polje se briše samo kad je unos ispravan; prazan Enter završava naredbu); Esc = prekini naredbu.</summary>
    private void OnCadCommandInputKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            SubmitCadCommandInput();
            e.Handled = true;
        }
        else if (e.Key == Windows.System.VirtualKey.Escape)
        {
            CadCommandInput.Text = string.Empty;
            if (Controls.CadBlockDialogs.CloseActive())
            {
                e.Handled = true;
                return;
            }

            CadViewer.CancelGesture();
            if (CadViewer.IsDistanceActive)
            {
                CadViewer.ToggleDistance(); // Esc u AutoCAD-u završava naredbu
            }

            e.Handled = true;
        }
    }

    /// <summary>Sloj odabranih objekata: samo korisnikov izbor (izbornik otvoren ili fokusiran) premješta objekte; programsko osvježavanje ne.</summary>
    /// <summary>Ctrl+A u praznom naredbenom retku (naredba traži odabir): odabire sve objekte umjesto da označi tekst polja.</summary>
    private void OnCadCommandPreviewKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        // Delete u praznom retku briše odabir. Mora na tunelirajućem događaju: TextBox sam troši Delete prije korijenskog rukovatelja.
        if (e.Key == Windows.System.VirtualKey.Delete && CadCommandInput.Text.Length == 0 && CadViewer.CanDelete)
        {
            CadViewer.DeleteRequested();
            e.Handled = true;
            return;
        }

        if (e.Key == Windows.System.VirtualKey.A && IsControlDown() && CadCommandInput.Text.Length == 0 && CadViewer.IsToolActive)
        {
            CadViewer.SelectAll();
            e.Handled = true;
            return;
        }

        // Ctrl+C / Ctrl+V u praznom retku: CAD objekti (COPYCLIP / PASTECLIP), ne tekst iz Windowsovog međuspremnika.
        if (e.Key is Windows.System.VirtualKey.C or Windows.System.VirtualKey.V && IsControlDown() && !IsShiftDown()
            && CadCommandInput.Text.Length == 0)
        {
            CadViewer.RunCommandByName(e.Key == Windows.System.VirtualKey.C ? "COPYCLIP" : "PASTECLIP");
            e.Handled = true;
        }
    }

    private bool _selectionLayerBusy;

    /// <summary>Properties: stil odabranih kota; izbor u izborniku mijenja stil svim odabranim kotama (jedan Undo).</summary>
    private void OnSelectionDimStyleComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_selectionLayerBusy || sender is not ComboBox combo || (!combo.IsDropDownOpen && combo.FocusState == FocusState.Unfocused))
        {
            return;
        }

        _selectionLayerBusy = true;
        try
        {
            if (combo.SelectedItem is string name)
            {
                CadViewer.SelectionDimStyleName = name;
            }
        }
        finally
        {
            _selectionLayerBusy = false;
        }
    }

    private void OnSelectionLayerComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_selectionLayerBusy || sender is not ComboBox combo || (!combo.IsDropDownOpen && combo.FocusState == FocusState.Unfocused))
        {
            return;
        }

        _selectionLayerBusy = true;
        try
        {
            if (combo.SelectedValue is string name)
            {
                CadViewer.ChangeSelectionLayer(name);
            }
        }
        finally
        {
            _selectionLayerBusy = false;
        }
    }

    /// <summary>Ikone Poništi/Ponovi/Spremi su crteži (ne font), pa zasivljen gumb stišavamo ručno.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance", "CA1822:Mark members as static",
        Justification = "XAML obrađivač događaja mora biti instancni.")]
    private void OnIconButtonEnabledChanged(object sender, object e)
    {
        if (sender is Button button)
        {
            button.Opacity = button.IsEnabled ? 1.0 : 0.45;
        }
    }

    private void OnRootKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape && NestingSheetHost.IsPickingRemnant)
        {
            NestingSheetHost.FinishRemnantLinePick();   // ESC = kraj unosa linije ostatka
            e.Handled = true;
            return;
        }

        if (e.Key == Windows.System.VirtualKey.F2 && ViewModel.IsCadMode)
        {
            // CAD ima vlastiti naredbeni redak (ne JOB konzolu): F2 pokazuje više linija povijesti ili ih vraća na tri.
            CadViewer.CommandLineExpanded = !CadViewer.CommandLineExpanded;
            e.Handled = true;
            return;
        }

        if (e.Key == Windows.System.VirtualKey.F2)
        {
            _consoleExpanded = !_consoleExpanded;
            ConsoleRow.Height = _consoleExpanded
                ? new GridLength(3, GridUnitType.Star)
                : new GridLength(90, GridUnitType.Pixel);
            e.Handled = true;
            return;
        }

        // F3/F11 rade i dok se tipka u polju za točku (kao u AutoCAD-u: osnap se mijenja usred unosa).
        if (ViewModel.IsCadMode && e.Key is Windows.System.VirtualKey.F3 or Windows.System.VirtualKey.F7 or Windows.System.VirtualKey.F8 or Windows.System.VirtualKey.F9 or Windows.System.VirtualKey.F10 or Windows.System.VirtualKey.F11 && IsTextInputFocused())
        {
            if (e.Key == Windows.System.VirtualKey.F3)
            {
                CadViewer.ToggleOsnap();
            }
            else if (e.Key == Windows.System.VirtualKey.F9)
            {
                CadViewer.ToggleSnap();
            }
            else if (e.Key == Windows.System.VirtualKey.F10)
            {
                CadViewer.TogglePolar();
            }
            else if (e.Key == Windows.System.VirtualKey.F8)
            {
                CadViewer.ToggleOrtho();
            }
            else if (e.Key == Windows.System.VirtualKey.F7)
            {
                CadViewer.ToggleGrid();
            }
            else
            {
                CadViewer.ToggleOtrack();
            }

            e.Handled = true;
            return;
        }

        // C1 izrez 5: CAD pregled — Esc otkazuje okvir u tijeku (odabir se vraca na stanje prije), Ctrl+A odabire sve
        // odabirljivo. Esc bez aktivne geste ne radi nista (ne ponistava odabir). Samo u CAD modu, nikad u tekstualnom polju.
        // Delete kad fokus drži PRAZAN naredbeni redak (nakon naredbe/Entera fokus ide tamo): briše odabir kao ERASE.
        // Ako u retku ima teksta, Delete ostaje običan unos.
        if (ViewModel.IsCadMode
            && e.Key == Windows.System.VirtualKey.Delete
            && CadCommandInput.FocusState != FocusState.Unfocused
            && string.IsNullOrEmpty(CadCommandInput.Text)
            && CadViewer.CanDelete)
        {
            CadViewer.DeleteRequested();
            e.Handled = true;
            return;
        }

        // Ctrl+C / Ctrl+V kad fokus drži PRAZAN naredbeni redak (nakon naredbe fokus ide tamo): kopira/lijepi CAD objekte, a ne tekst iz
        // Windowsovog međuspremnika. Ako u retku ima teksta, ostaje obično kopiranje/lijepljenje teksta.
        if (ViewModel.IsCadMode
            && e.Key is Windows.System.VirtualKey.C or Windows.System.VirtualKey.V
            && IsControlDown()
            && !IsShiftDown()
            && CadCommandInput.FocusState != FocusState.Unfocused
            && string.IsNullOrEmpty(CadCommandInput.Text))
        {
            CadViewer.RunCommandByName(e.Key == Windows.System.VirtualKey.C ? "COPYCLIP" : "PASTECLIP");
            e.Handled = true;
            return;
        }

        if (ViewModel.IsCadMode && !IsTextInputFocused())
        {
            // F3 = OSNAP, F11 = praćenje osnapa (OTRACK) — kao u AutoCAD-u; stanje je vidljivo na statusnoj traci.
            if (e.Key == Windows.System.VirtualKey.F3)
            {
                CadViewer.ToggleOsnap();
                e.Handled = true;
                return;
            }

            if (e.Key == Windows.System.VirtualKey.F8)
            {
                CadViewer.ToggleOrtho();
                e.Handled = true;
                return;
            }

            if (e.Key == Windows.System.VirtualKey.F9)
            {
                CadViewer.ToggleSnap();
                e.Handled = true;
                return;
            }

            if (e.Key == Windows.System.VirtualKey.F10)
            {
                CadViewer.TogglePolar();
                e.Handled = true;
                return;
            }

            if (e.Key == Windows.System.VirtualKey.F7)
            {
                CadViewer.ToggleGrid();
                e.Handled = true;
                return;
            }

            if (e.Key == Windows.System.VirtualKey.F11)
            {
                CadViewer.ToggleOtrack();
                e.Handled = true;
                return;
            }

            if (e.Key == Windows.System.VirtualKey.Enter && (CadViewer.FinishTool() || CadViewer.RepeatLastTool()))
            {
                // Enter u naredbi potvrđuje/završava; bez naredbe ponavlja zadnju (kao u AutoCAD-u).
                if (CadViewer.IsToolActive)
                {
                    CadCommandInput.Focus(FocusState.Programmatic);
                }

                e.Handled = true;
                return;
            }

            if (e.Key == Windows.System.VirtualKey.Escape && (Controls.CadBlockDialogs.CloseActive() || CadViewer.CancelGesture()))
            {
                e.Handled = true;
                return;
            }

            if (e.Key == Windows.System.VirtualKey.A && IsControlDown())
            {
                CadViewer.SelectAll();
                e.Handled = true;
                return;
            }

            // Ctrl+C / Ctrl+V: kopiranje i lijepljenje CAD objekata među crtežima (kad fokus nije u tekstualnom polju).
            if (e.Key is Windows.System.VirtualKey.C or Windows.System.VirtualKey.V && IsControlDown() && !IsShiftDown())
            {
                CadViewer.RunCommandByName(e.Key == Windows.System.VirtualKey.C ? "COPYCLIP" : "PASTECLIP");
                e.Handled = true;
                return;
            }

            // Delete brise odabrane CAD entitete. Uvjet je STANJE aplikacije (CAD mod, nije tekstualno polje), ne fokus canvasa —
            // isti obrazac kao Delete u Nestingu. Blok VRACA prije Job/Nesting grana ispod, pa Delete u CAD modu nikad ne dira JOB.
            if (e.Key == Windows.System.VirtualKey.Delete && CadViewer.CanDelete)
            {
                CadViewer.DeleteRequested();
                e.Handled = true;
                return;
            }

            // Ctrl+Z = Poništi, Ctrl+Y = Ponovi (samo CAD povijest; tipka NIKAD ne dolazi do JOB-a). Ctrl+Shift+Z nije prečac za
            // Ponovi: guta se bez radnje. VM sam odlučuje je li radnja moguća (gesta, spremanje, odluka).
            if (e.Key is Windows.System.VirtualKey.Z or Windows.System.VirtualKey.Y && IsControlDown())
            {
                if (!IsShiftDown())
                {
                    RunCadHistory(undo: e.Key == Windows.System.VirtualKey.Z);
                }

                e.Handled = true;
                return;
            }
        }

        // N2b-2: Delete uklanja odabrani komad s lima. Obrađuje se na KORIJENU prozora, ne na canvasu —
        // `SkiaCanvas` nije obična kontrola i fokus mu nije zajamčen, pa je tipka ovisila o tome je li ga
        // slučajno dobio. Uvjet je stanje aplikacije (otvoren lim + odabran komad), ne fokus.
        //
        // IsTextInputFocused: bez toga bi Delete u polju za unos brisao komad s lima umjesto znaka.
        if (e.Key == Windows.System.VirtualKey.Delete
            && ViewModel.IsNestingMode
            && ViewModel.Nesting.HasSelectedPlacement
            && !IsTextInputFocused())
        {
            ViewModel.Nesting.RemoveSelectedPlacement();
            e.Handled = true;
            return;
        }

        // Delete nad DIJELOM: job mod i popis grupa u nestingu (lim nije otvoren). Isti put kao „Obriši" iz
        // kontekstnog izbornika (potvrda, višestruka selekcija) — komandu izvršava Project Explorer.
        if (e.Key == Windows.System.VirtualKey.Delete
            && (ViewModel.IsJobMode || (ViewModel.IsNestingMode && !ViewModel.Nesting.HasOpenSheet))
            && !IsTextInputFocused()
            && App.Services.GetRequiredService<ProjectExplorerViewModel>().DeleteCurrentPart() is not null)
        {
            e.Handled = true;
            return;
        }

        // N3: PageUp/PageDown mijenjaju redoslijed rezanja odabranih komada. Isti obrazac kao Delete —
        // uvjet je STANJE aplikacije, ne fokus, jer `SkiaCanvas` fokus nema zajamčen. Komande same znaju
        // smiju li se izvršiti (granice), pa se ovdje ne ponavlja provjera.
        if (e.Key is Windows.System.VirtualKey.PageUp or Windows.System.VirtualKey.PageDown
            && ViewModel.IsNestingMode
            && ViewModel.Nesting.HasOpenSheet
            && !IsTextInputFocused())
        {
            // USKLAĐENO S GUMBIMA (odluka Ivana): gore = KASNIJE (veći redni broj). Gumb i tipka su ista
            // naredba i operater ih ne bira po mentalnom modelu nego po tome što mu je bliže ruci — pa ne
            // smiju raditi suprotno. Prvotno je PageUp išao „prema početku popisa"; strelica na canvasu
            // neizbježno asocira na smjer po limu, i ta je slika pobijedila.
            var order = e.Key == Windows.System.VirtualKey.PageUp
                ? ViewModel.Nesting.MoveSelectionBackwardCommand
                : ViewModel.Nesting.MoveSelectionForwardCommand;

            if (order.CanExecute(null))
            {
                order.Execute(null);
            }

            e.Handled = true;   // i kad je na granici: tipka pripada limu, ne skrolanju ispod njega
            return;
        }

        if (e.Key is not (Windows.System.VirtualKey.Z or Windows.System.VirtualKey.Y) || !IsControlDown())
        {
            return;
        }

        // Kad je fokus u polju za unos, Ctrl+Z mora poništiti TEKST, ne dokument. Bez ovoga bi ispravljanje
        // upisanog kuta u Single Partu poništavalo projektne izmjene.
        if (IsTextInputFocused())
        {
            return;
        }

        // C1 izrez 2: u CAD pregledu Ctrl+Z/Y NE smiju doci do JOB-a (CanExecute je takodjer false).
        if (ViewModel.IsCadMode)
        {
            e.Handled = true;
            return;
        }

        var command = e.Key == Windows.System.VirtualKey.Z ? ViewModel.UndoCommand : ViewModel.RedoCommand;
        if (command.CanExecute(null))
        {
            command.Execute(null);
        }

        e.Handled = true;
    }

    /// <summary>
    /// NumberBox prihvaća vrijednost tek na Enter/gubitak fokusa; ovdje se unutarnji TextBox prati dok se tipka pa pregled teksta ide uživo.
    /// Neispravan ili premali unos se ignorira (vrijednost ostaje zadnja valjana).
    /// </summary>
    private static void LiveNumber(NumberBox box, Action<double> apply, double minimumExclusiveOrEqual)
    {
        box.Loaded += (_, _) =>
        {
            var inner = FindInputBox(box);
            if (inner is null)
            {
                return;
            }

            inner.TextChanged += (_, _) =>
            {
                if (double.TryParse(inner.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out var v)
                    && double.IsFinite(v) && v >= minimumExclusiveOrEqual && (minimumExclusiveOrEqual > 0 ? v >= minimumExclusiveOrEqual : v >= 0))
                {
                    apply(v);
                }
            };
        };
    }

    private static TextBox? FindInputBox(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is TextBox tb)
            {
                return tb;
            }

            if (FindInputBox(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// Ctrl je pritisnut, ali NE kao dio AltGr: Windows AltGr (hrvatska tipkovnica: AltGr+V = @, AltGr+B = {...) javlja kao Ctrl+Alt,
    /// pa bi Ctrl+V pokrenuo lijepljenje umjesto upisa znaka.
    /// </summary>
    private static bool IsControlDown()
        => Microsoft.UI.Input.InputKeyboardSource
            .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down)
        && !Microsoft.UI.Input.InputKeyboardSource
            .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Menu)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private static bool IsShiftDown()
        => Microsoft.UI.Input.InputKeyboardSource
            .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    /// <summary>Poništi/Ponovi CAD brisanja. VM prikazuje poruku o neuspjehu; ovdje nema ničeg za uhvatiti.</summary>
    private async void RunCadHistory(bool undo)
    {
        await (undo ? CadViewer.UndoRequestedAsync() : CadViewer.RedoRequestedAsync()).ConfigureAwait(true);
        if (ViewModel.IsCadMode && CadViewer.CanInquire)
        {
            CadCommandInput.Focus(FocusState.Programmatic); // ikona/izbornik ne smiju oteti fokus naredbenom retku
        }
    }

    private static void DisableFocusOnButtons(DependencyObject parent)
    {
        var count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase button)
            {
                button.AllowFocusOnInteraction = false; // klik ne uzima fokus; tipkanje ostaje u naredbenom retku
            }

            DisableFocusOnButtons(child);
        }
    }

    /// <summary>Zoom Extents ne smije oteti fokus naredbenom retku (tipkanje nastavlja bez ponovnog klika).</summary>
    private void FitAndRestoreFocus()
    {
        CadViewer.FitByUser();
        if (ViewModel.IsCadMode && CadViewer.CanInquire)
        {
            CadCommandInput.Focus(FocusState.Programmatic);
        }
    }

    /// <summary>Rotira POGLED lima za 90° (samo prikaz, G-kod i raspored se ne mijenjaju) i uklopi lim u ekran.</summary>
    private void OnRotateViewClick(object sender, RoutedEventArgs e)
    {
        var viewport = NestingSheetHost.Viewport;
        // Samo uspravno ↔ ležeće: 180° pravokutnog lima izgleda isto kao 0°, pa bi svaki drugi klik djelovao kao da ništa ne radi.
        viewport.Camera.SetQuarterTurns(viewport.Camera.QuarterTurns == 0 ? 3 : 0);   // 3 = 90° U SMJERU kazaljke na satu (kamera broji suprotno)
        viewport.ZoomExtents();
    }

    private bool IsTextInputFocused()
        => Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(Content.XamlRoot) is TextBox or NumberBox;
}
