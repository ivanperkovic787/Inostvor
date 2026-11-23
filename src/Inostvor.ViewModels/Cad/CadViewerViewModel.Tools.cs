using System.Globalization;
using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// Naredbe crtanja (LINE, PLINE, CIRCLE, ARC, RECT, ELLIPSE) i izmjene (MOVE, COPY, ROTATE, MIRROR, OFFSET, TRIM) CAD pregledača.
/// Naredba je stroj stanja (<see cref="CadTool"/>) koji ne dira dokument: dovršenu izmjenu vraća ovom sloju, a on je upisuje
/// jednim korakom povijesti (<see cref="CadDocument.ApplyEdit"/>). Dok naredba nije potvrđena (ili je prekinuta Esc-om) u dokumentu
/// nema NIKAKVE promjene; pregled (cijan crtkano) je samo prikaz na sceni.
/// </summary>
public sealed partial class CadViewerViewModel
{
    private const int CircleSamples = 96;
    private const int EllipseSamples = 128;

    /// <summary>Naredba koju izvodi sučelje (dijalog): OSNAP (postavke magneta), LAYER (upravitelj slojeva), OPTIONS (opcije).</summary>
    public event EventHandler<string>? UiCommandRequested;

    private CadTool? _tool;
    private string? _lastToolName;
    private int[] _previousSelection = [];
    private Point2? _lastHover;
    private List<ScenePreviewPath> _previewPaths = [];
    private Point2? _lastPoint;
    private CadDocument? _toolDocument;

    /// <summary>Izvor obrisa fontova za VTEXT (testovi ga zamjenjuju); zadano <see cref="CadGlyphs.Source"/>.</summary>
    internal ICadGlyphSource? GlyphSource { get; set; }

    /// <summary>Izvor za Vector Text: sistemski i korisnički fontovi plus ugrađeni jednolinijski (Hershey) fontovi.</summary>
    internal ICadGlyphSource VectorTextGlyphs() => new CadHersheyGlyphSource(GlyphSource ?? CadGlyphs.Source);

    private readonly CadVectorTextSettings _vectorText = new();
    private bool _vectorTextHooked;

    /// <summary>Postavke kartice „Vector Text” (dijele ih kartica i naredba VTEXT; pamte se između poziva).</summary>
    public CadVectorTextSettings VectorText
    {
        get
        {
            HookVectorText();
            return _vectorText;
        }
    }

    /// <summary>Naredba VTEXT je aktivna: kartica „Vector Text” je prikazana.</summary>
    public bool IsVectorTextActive => _tool is CadVectorTextTool || _vectorTextEdit is not null;

    /// <summary>Kartica „Vector Text” (ravni tekst i okvir) je prikazana.</summary>
    public bool IsVectorTextMainCardVisible => IsVectorTextActive && !_vectorText.IsCurve;

    /// <summary>Zaseban prozor „Tekst na krivulji” je prikazan.</summary>
    public bool IsVectorTextCurveCardVisible => IsVectorTextActive && _vectorText.IsCurve;

    /// <summary>Gumb „Odaberi krivulju”: traži novi odabir krivulje na crtežu.</summary>
    public bool PickVectorTextCurve()
    {
        if (_vectorTextEdit is not null)
        {
            // Uređivanje: krivulja se mijenja samo ako korisnik to zatraži; sljedeći klik na crtežu odabire novu.
            _vectorTextEditPicking = true;
            _vectorText.Hint = "VTEXT Kliknite novu krivulju na crtežu (Esc odustaje).";
            return true;
        }

        if (_tool is not CadVectorTextTool tool)
        {
            return false;
        }

        tool.RepickCurve();
        _vectorText.Hint = tool.Prompt;
        InquiryText = tool.Prompt;
        RefreshHover();
        return true;
    }

    /// <summary>Gumb „Stvori” u prozoru „Tekst na krivulji”: stvara tekst na odabranoj krivulji. <c>false</c> dok krivulja nije odabrana.</summary>
    public bool CreateVectorTextOnCurve()
    {
        if (_tool is not CadVectorTextTool { CanCreateOnCurve: true })
        {
            Log("VTEXT: najprije odaberite krivulju na crtežu.");
            return false;
        }

        return FinishTool();
    }

    /// <summary>Klik na „U redu” u kartici „Vector Text”: tekst je zadan pa naredba traži položaj na crtežu. <c>false</c> ako naredba nije aktivna ili je tekst prazan.</summary>
    public bool ConfirmVectorText()
    {
        if (_vectorTextEdit is not null)
        {
            return ConfirmVectorTextEdit();
        }

        if (_tool is not CadVectorTextTool tool)
        {
            return false;
        }

        if (!tool.Confirm())
        {
            Log("VTEXT: upišite tekst u kartici.");
            return false;
        }

        _vectorText.Hint = tool.Prompt;
        InquiryText = tool.Prompt;
        RefreshHover();
        return true;
    }

    private CadVectorTextTool NewVectorTextTool()
    {
        HookVectorText();
        _vectorText.CurveSelected = false;
        if (_vectorText.ModeIndex == (int)CadVectorTextMode.Curve)
        {
            _vectorText.ModeIndex = (int)CadVectorTextMode.Straight; // naredba uvijek počinje osnovnom karticom; tekst na krivulji je opcija unutar nje
        }

        _vectorText.Text = string.Empty; // kartica ne pamti zadnji tekst; font, visina i ostale opcije se pamte
        var families = VectorTextGlyphs().Families;
        _vectorText.SingleLineProbe = VectorTextGlyphs().IsSingleLine;
        _vectorText.Families = families;
        if (string.IsNullOrEmpty(_vectorText.Family) && families.Count > 0)
        {
            _vectorText.Family = families.FirstOrDefault(f => f.Equals("Arial", StringComparison.OrdinalIgnoreCase)) ?? families[0];
        }

        var tool = new CadVectorTextTool(VectorTextGlyphs, _vectorText);
        tool.SettingsChanged(); // bez „U redu”: odmah korak prema odabranom modu
        return tool;
    }

    private void HookVectorText()
    {
        if (_vectorTextHooked)
        {
            return;
        }

        _vectorTextHooked = true;
        _vectorText.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(CadVectorTextSettings.ModeIndex) or nameof(CadVectorTextSettings.IsCurve))
            {
                Raise(nameof(IsVectorTextMainCardVisible));
                Raise(nameof(IsVectorTextCurveCardVisible));
            }

            if (e.PropertyName is nameof(CadVectorTextSettings.Hint) or nameof(CadVectorTextSettings.Families)
                or nameof(CadVectorTextSettings.Problem) or nameof(CadVectorTextSettings.HasProblem))
            {
                return;
            }

            if (_vectorTextEdit is not null)
            {
                UpdateVectorTextEditPreview(); // uređivanje postavljenog teksta: pregled uživo za svaki parametar
                return;
            }

            if (_tool is not CadVectorTextTool tool)
            {
                return;
            }

            tool.SettingsChanged();
            _vectorText.Hint = tool.Prompt;
            InquiryText = tool.Prompt;
            RefreshHover(); // pregled teksta prati promjene iz kartice
        };
    }
    private readonly CadCornerSettings _cornerSettings = new();
    /// <summary>DDEDIT: sučelje otvara polje za uređivanje teksta na samom crtežu.</summary>
    public event EventHandler<CadTextEditRequest>? TextEditRequested;

    private bool BeginInPlaceTextEdit(CadText text, Action finished)
    {
        if (TextEditRequested is not { } handler)
        {
            return false;
        }

        // Okvir uređivača je uvijek vodoravan (veličine teksta bez zakreta) i centriran na tekstu, pa je isti za svaku orijentaciju.
        var shown = text.Bounds;
        var level = text.RotationDegrees == 0.0 ? shown : (text with { RotationDegrees = 0.0 }).Bounds;
        var cx = (shown.MinX + shown.MaxX) / 2.0;
        var cy = (shown.MinY + shown.MaxY) / 2.0;
        var halfW = level.Width / 2.0;
        var halfH = level.Height / 2.0;
        var editorBounds = new CadBounds(cx - halfW, cy - halfH, cx + halfW, cy + halfH);
        var request = new CadTextEditRequest(editorBounds, text.Height, text.Content, text.Family, text.IsMulti, newContent =>
        {
            finished();
            if (newContent is not null && !string.IsNullOrWhiteSpace(newContent) && !string.Equals(newContent, text.Content, StringComparison.Ordinal) && _document is not null)
            {
                _ = CommitToolEdit(new CadToolEdit([], [], [text with { Content = newContent }], "DDEDIT: " + text.TypeName), selectAdded: false);
            }
            else
            {
                PushScene(keepView: true); // makne crtkano isticanje
            }
        });
        handler(this, request);
        return true;
    }

    /// <summary>
    /// WBLOCK: zapisuje odabrane objekte kao samostalan crtež (ishodište = bazna točka) kroz isto spremanje kao „Izvezi kopiju".
    /// Vraća poruku greške ili <c>null</c> kad je zapisano.
    /// </summary>
    private string? WriteBlockFile(string path, CadPoint basePoint, IReadOnlyList<CadEntity> chosen)
    {
        if (_saver is null || _document is null)
        {
            return "spremanje nije dostupno.";
        }

        var export = new CadDocument();
        foreach (var layer in _document.Layers)
        {
            if (export.FindLayer(layer.Name) is null)
            {
                export.AddLayer(layer);
            }
            else
            {
                export.UpdateLayer(layer);
            }
        }

        var skipped = 0;
        foreach (var entity in chosen)
        {
            if (CadTransforms.Move(entity with { Id = 0 }, -basePoint.X, -basePoint.Y) is { } moved)
            {
                _ = export.Add(moved);
            }
            else
            {
                skipped++;
            }
        }

        if (export.Entities.Count == 0)
        {
            return "nijedan odabrani objekt se ne može zapisati.";
        }

        try
        {
            var result = _saver.Save(export, path, new CadSaveRequest(CadSaveMode.ExportCopy, AcknowledgeLoss: true));
            if (!result.Success)
            {
                return result.Error ?? "zapis nije uspio.";
            }
        }
        catch (IOException ex)
        {
            return ex.Message;
        }
        catch (UnauthorizedAccessException ex)
        {
            return ex.Message;
        }

        if (skipped > 0)
        {
            Log(FormattableString.Invariant($"  WBLOCK: preskočeno {skipped} objekata koji se ne mogu pomaknuti."));
        }

        return null;
    }

    private CadTextStyle _defaultTextStyle = CadTextStyle.Default;

    /// <summary>Zadani stil teksta korisnika: dobivaju ga crteži koji nemaju vlastiti stil (novi crtež).</summary>
    public CadTextStyle DefaultTextStyle => _defaultTextStyle;

    /// <summary>Stil teksta otvorenog crteža (sprema se s crtežom); bez vlastitog stila vrijedi korisnikov zadani.</summary>
    public CadTextStyle TextStyle => _document?.TextStyle ?? _defaultTextStyle;

    /// <summary>Postavlja korisnikov zadani stil teksta (pri pokretanju iz postavki); neispravan se ignorira.</summary>
    public void UseDefaultTextStyle(CadTextStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        if (style.IsValid)
        {
            _defaultTextStyle = style;
        }
    }

    /// <summary>
    /// Opcije → Stil teksta: stil vrijedi za otvoreni crtež (sprema se s njim) i postaje zadani za nove crteže.
    /// Vraća <c>false</c> ako je stil neispravan.
    /// </summary>
    public bool ApplyTextStyle(CadTextStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        if (!style.IsValid)
        {
            return false;
        }

        _defaultTextStyle = style;
        if (_document is not null)
        {
            _document.ChangeTextStyle(style);
            Raise(nameof(CanSave));
        }

        Raise(nameof(TextStyle));
        return true;
    }

    /// <summary>Nazivi fontova za TEXT/MTEXT: prvo ugrađeni jednolinijski (prazan naziv), zatim instalirani TrueType.</summary>
    public IReadOnlyList<string> TextFontFamilies() => [string.Empty, .. (GlyphSource ?? CadGlyphs.Source)?.Families ?? []];

    private static readonly string[] DrawToolNames =
    [
        "LINE", "PLINE", "CIRCLE", "CIRCLEP", "ARC", "RECT", "RECTP", "POLYGON", "ELLIPSE", "SPLINE", "POINT", "DIVIDE", "MEASURE", "DONUT", "VTEXT", "TEXT", "MTEXT", "HATCH", "XLINE", "RAY",
        "DIMLINEAR", "DIMALIGNED", "DIMCONTINUE", "DIMBASELINE", "DIMRADIUS", "DIMDIAMETER", "DIMCENTER", "DIMANGULAR", "DIMORDINATE", "DIMARC",
        "CENTERAXES", "CENTERMARK", "MECH_ZIGZAG", "MECH_DIM_FIT", "MECH_SURF_TEXT", "MECH_BALLOON", "MECH_BOM",
    ];

    /// <summary>Naziv aktivne naredbe crtanja/izmjene (LINE, MOVE, …) ili <c>null</c>.</summary>
    public string? ActiveToolName => _tool?.Name;

    /// <summary>Naredba crtanja ili izmjene je aktivna.</summary>
    public bool IsToolActive => _tool is not null;

    /// <summary>Aktivan je PAN: sučelje umjesto križa prikazuje ručicu, a lijeva tipka povlači crtež.</summary>
    public bool IsPanMode => _tool is CadPanTool;

    /// <summary>Naredba trenutno traži odabir objekata (klik ili okvir): pokazivač je tada samo mali kvadratić (pickbox), bez križa.</summary>
    public bool IsPickingObjects => _tool is { Wants: CadToolWants.Entity or CadToolWants.Selection };

    /// <summary>Naredbeni redak prima unos: aktivan je DIST ili naredba crtanja/izmjene.</summary>
    public bool IsPointInputActive => _distanceActive || _tool is not null || _gripDrag is not null;

    /// <summary>Zadnje pokrenuta naredba (Enter bez aktivne naredbe je ponavlja) ili <c>null</c>.</summary>
    public string? LastToolName => _lastToolName;

    private bool PointPromptActive => _distanceActive || _tool is { Wants: CadToolWants.Point } || _gripDrag is not null;

    private Point2? SnapBase => _distanceActive ? _distanceFirst : _tool?.BasePoint ?? (_gripDrag is { } g ? g.Start : null);

    private void RaiseToolState()
    {
        Raise(nameof(ActiveToolName));
        Raise(nameof(ObjectBarProperties)); // odabir se mijenja pod naredbom: traka pokazuje zadana svojstva
        Raise(nameof(IsToolActive));
        Raise(nameof(IsVectorTextActive));
        Raise(nameof(IsVectorTextCreating));
        Raise(nameof(IsVectorTextMainCardVisible));
        Raise(nameof(IsVectorTextCurveCardVisible));
        Raise(nameof(IsPointInputActive));
        Raise(nameof(LastToolName));
        Raise(nameof(CanDelete));
        RefreshLayerEditorState();
        RaiseHistoryState();
    }

    /// <summary>
    /// Pokreće naredbu po nazivu (LINE, PLINE, CIRCLE, ARC, RECT, ELLIPSE, MOVE, COPY, ROTATE, MIRROR, OFFSET, TRIM). Ponovni poziv
    /// iste naredbe je prekida. Prethodna naredba (i DIST/AREA/LIST) se prekida bez promjene dokumenta. Naredbe izmjene preuzimaju
    /// već odabrane objekte, inače traže odabir. <c>false</c> = naredba nije pokrenuta (poruka je u naredbenom retku).
    /// </summary>
    public bool StartTool(string name)
    {
        if (_document is null || !CanInquire || _pressed || string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        EndVectorTextEdit(); // nova naredba zatvara karticu za uređivanje postavljenog teksta

        var key = name.Trim().ToUpperInvariant();
        if (_tool is not null && string.Equals(_tool.Name, key, StringComparison.Ordinal))
        {
            ResetInquiry(); // isti gumb ponovno = prekid (kao DIST)
            return true;
        }

        var isDraw = Array.IndexOf(DrawToolNames, key) >= 0;
        var isDim = IsDimCreationTool(key);
        if (key is "POINT" or "DIVIDE" or "MEASURE" && _document.FindLayer(CadPointMark.PointLayerName) is null)
        {
            // Sloj točaka nastaje pri prvoj naredbi POINT (narančast, zadana debljina, Continuous).
            _document.AddLayer(CadPointMark.PointLayer, "Sloj " + CadPointMark.PointLayerName);
            AfterLayerChange();
        }

        if (key is "TEXT" or "MTEXT" && _document.TextStyle is null)
        {
            // Crtež bez vlastitog stila preuzima korisnikov zadani i sprema ga sa sobom.
            _document.SetTextStyle(_defaultTextStyle);
        }

        if (key is "VTEXT" or "TEXT" or "MTEXT" && _document.FindLayer(CadAutoLayers.TextLayerName) is null)
        {
            // Sloj teksta nastaje pri prvom tekstu u crtežu (narančast, ACI 30).
            _document.AddLayer(CadAutoLayers.TextLayer, "Sloj " + CadAutoLayers.TextLayerName);
            AfterLayerChange();
        }

        if (key == "HATCH" && _document.FindLayer(CadAutoLayers.HatchLayerName) is null)
        {
            // Sloj šrafure nastaje pri prvoj naredbi HATCH (siva, ACI 9).
            _document.AddLayer(CadAutoLayers.HatchLayer, "Sloj " + CadAutoLayers.HatchLayerName);
            AfterLayerChange();
        }

        if (isDim || key is "CENTERAXES" or "CENTERMARK")
        {
            // Sloj kota nastaje pri prvoj naredbi kotiranja (cijan, zadana debljina, Continuous).
            var dimLayer = key is "DIMCENTER" or "CENTERAXES" or "CENTERMARK" ? CadDimension.AxisLayer : CadDimension.DimensionLayer;
            if (_document.FindLayer(dimLayer.Name) is null)
            {
                _document.AddLayer(dimLayer, "Sloj " + dimLayer.Name);
                AfterLayerChange();
            }
        }

        if (isDraw && DrawLayerProblem(DimToolLayerName(key) ?? _activeLayerName) is { } problem)
        {
            Log(problem);
            InquiryText = problem;
            return false;
        }

        if (key == "PASTECLIP" && !PrepareClipboardPaste())
        {
            return false;
        }

        ResetInquiry();
        if (key is "TRIM" or "EXTEND" or "FILLET" or "CHAMFER" or "STRETCH" && _selection.Count > 0)
        {
            // Kao u AutoCAD-u: TRIM/EXTEND ne koriste prethodni odabir kao rubove (Enter u fazi rubova = svi objekti), a FILLET, CHAMFER
            // i STRETCH uvijek biraju sami.
            _selection.Clear();
            OnSelectionChanged();
        }

        var preselected = isDraw ? [] : SelectedEntities();
        if (preselected.Length > 0 && key != "ERASE")
        {
            RememberPreviousSelection(); // odabir preuzet iz PICKFIRST-a vrijedi kao „prethodni”
        }

        if (key == "ERASE" && preselected.Length > 0)
        {
            // Kao u AutoCAD-u (PICKFIRST): već odabrani objekti se brišu odmah, bez traženja odabira.
            _lastToolName = key;
            DeleteRequested();
            return true;
        }

        if (key == "EXPLODE" && preselected.Length > 0)
        {
            // Kao ERASE (PICKFIRST): već odabrani objekti se razbijaju odmah.
            _lastToolName = key;
            var outcome = CadExplodeTool.Explode(preselected, _activeLayerName ?? CadDocument.DefaultLayerName);
            if (outcome.Edit is { } explodeEdit)
            {
                CommitToolEdit(explodeEdit, selectAdded: true);
                Log("Naredba: EXPLODE");
                Log(outcome.Message ?? string.Empty);
            }
            else
            {
                Log(outcome.Message ?? "EXPLODE: ništa za razbiti.");
                InquiryText = outcome.Message ?? string.Empty;
            }

            return outcome.Edit is not null;
        }

        if (key == "JOIN" && preselected.Length >= 2)
        {
            // Kao EXPLODE (PICKFIRST): već odabrani objekti se spajaju odmah. Bez izmjene ostaje samo poruka s razlogom.
            _lastToolName = key;
            var outcome = CadJoinTool.Run(preselected);
            Log("Naredba: JOIN");
            if (outcome.Edit is { } joinEdit)
            {
                CommitToolEdit(joinEdit, selectAdded: false);
                _selection.Clear();
                OnSelectionChanged();
            }

            foreach (var line in (outcome.Message ?? string.Empty).Split('\n'))
            {
                Log(line);
            }

            InquiryText = (outcome.Message ?? string.Empty).Split('\n')[^1].Trim();
            RaiseToolState();
            return outcome.Edit is not null;
        }

        CadTool? tool = key switch
        {
            "EXPLODE" => new CadExplodeTool(),
            "PEDIT" => new CadPeditTool(preselected.Length == 1 ? preselected[0] : null),
            "JOIN" => new CadJoinTool(),
            "TEXT" => new CadTextTool(multi: false, () => TextStyle),
            "MTEXT" => new CadTextTool(multi: true, () => TextStyle),
            "XLINE" => new CadConstructionLineTool(isRay: false),
            "RAY" => new CadConstructionLineTool(isRay: true),
            "BREAK" => new CadBreakTool(),
            "DDEDIT" => new CadTextEditTool { InPlaceEditor = BeginInPlaceTextEdit },
            "BLOCK" => new CadBlockTool(preselected),
            "INSERT" => new CadInsertTool(),
            "WBLOCK" => new CadWblockTool(preselected, WriteBlockFile),
            "LENGTHEN" => new CadLengthenTool(),
            "ARRAY" => new CadArrayTool(preselected),
            "ALIGN" => new CadAlignTool(preselected),
            "DIVIDE" => new CadDivideMeasureTool(measure: false),
            "MEASURE" => new CadDivideMeasureTool(measure: true),
            "DONUT" => new CadDonutTool(),
            "VTEXT" => NewVectorTextTool(),
            "HATCH" => new CadHatchTool(_hatchSettings),
            "HATCHEDIT" => new CadHatchEditTool(HatchPickedForEdit, SelectedHatches(), _hatchSettings),
            "COPYCLIP" => new CadCopyClipTool(preselected, StoreClipboard),
            "PASTECLIP" => new CadPasteTool(_clipboard!),
            "SNAP" or "GRID" or "ORTHO" or "POLAR" or "POLARANG" or "POLARADDANG" => new CadDrawingAidsTool(key, this),
            "ZOOM" => NewZoomTool(),
            "PAN" => new CadPanTool(PanWorld),
            "PLOTWINDOW" => new CadPlotWindowTool(PlotWindowPicked),
            "LINE" => new CadLineTool(),
            "PLINE" => new CadPolylineTool(),
            "CIRCLE" => new CadCircleTool(),
            "CIRCLEP" => new CadCircleTool(_circlePlusSettings),
            "ARC" => new CadArcTool(),
            "RECT" => new CadRectTool(),
            "RECTP" => new CadRectPlusTool(_rectPlusSettings),
            "POLYGON" => new CadPolygonTool(_cornerSettings),
            "ELLIPSE" => new CadEllipseTool(),
            "SPLINE" => new CadSplineTool(),
            "POINT" => new CadPointTool(),
            "MOVE" => new CadMoveTool(preselected),
            "COPY" => new CadCopyTool(preselected),
            "ROTATE" => new CadRotateTool(preselected),
            "SCALE" => new CadScaleTool(preselected),
            "MIRROR" => new CadMirrorTool(preselected),
            "ERASE" => new CadEraseTool(),
            "OFFSET" => new CadOffsetTool(),
            "TRIM" => new CadTrimTool(),
            "EXTEND" => new CadTrimTool(extendMode: true),
            "FILLET" => new CadCornerTool(chamfer: false, _cornerSettings),
            "CHAMFER" => new CadCornerTool(chamfer: true, _cornerSettings),
            "STRETCH" => new CadStretchTool(),
            "DIMLINEAR" => new CadDimLinearTool(aligned: false),
            "DIMALIGNED" => new CadDimLinearTool(aligned: true),
            "DIMCONTINUE" => new CadDimChainTool(baseline: false, _document),
            "DIMBASELINE" => new CadDimChainTool(baseline: true, _document),
            "DIMRADIUS" => new CadDimRadialTool(diameter: false),
            "DIMDIAMETER" => new CadDimRadialTool(diameter: true),
            "DIMCENTER" => new CadDimCenterTool(),
            "CENTERAXES" => new CadCenterAxesTool(),
            "CENTERMARK" => new CadCenterMarkTool(() => PointStyle.Size),
            "MECH_ZIGZAG" => new CadZigzagTool(_zigzagSettings),
            "MECH_DIM_FIT" => new CadDimFitTool(),
            "MECH_SURF_TEXT" => new CadSurfaceTextTool(),
            "MECH_BALLOON" => new CadBalloonTool(),
            "MECH_BOM" => new CadBomTool(),
            "DIMANGULAR" => new CadDimAngularTool(),
            "DIMARC" => new CadDimArcTool(),
            "DIMORDINATE" => new CadDimOrdinateTool(),
            "DIMBREAK" => new CadDimBreakTool(),
            "MATCHPROP" => new CadMatchPropTool(),
            "DIMUPDATE" => new CadDimUpdateTool(() => ApplyDimStyleToSelection(ActiveDimStyleName), ActiveDimStyleName),
            "DIMSCALE" => new CadDimVarTool("DIMSCALE", () => ActiveDimStyle.OverallScale, v => SetDimVariable("DIMSCALE", v)),
            "OVERKILL" => new CadParamActionTool("OVERKILL", preselected, true, [("Tolerancija", CadOverkill.DefaultTolerance)], (items, v) => OverkillOutcome(items, v[0])),
            "CORRECTOR" => new CadParamActionTool(
                "CORRECTOR", preselected, true,
                [("Najveći razmak krpanja", _correctorSettings.GapTolerance), ("Najveća omča (opseg)", _correctorSettings.LoopTolerance), ("Najveći prelazak/produženje", _correctorSettings.TrimTolerance)],
                CorrectorOutcome),
            "BRIDGEAUTO" => new CadParamActionTool(
                "BRIDGEAUTO", preselected, true,
                [("Širina mostića", _bridgeSettings.Width), ("Broj mostića po rupi", _bridgeSettings.Count)],
                BridgeAutoOutcome),
            "ALIGNGROUP" => new CadAlignGroupTool(preselected, Groups.Snapshot, TakeAlignPreset()),
            "BOUNDARY" => new CadBoundaryTool(),
            "BRIDGE" => new CadBridgeTool(() => _bridgeSettings.Width),
            "DIMLFAC" => new CadDimVarTool("DIMLFAC", () => ActiveDimStyle.LinearScale, v => SetDimVariable("DIMLFAC", v)),
            _ => null,
        };
        if (tool is null)
        {
            Log("Nepoznata naredba: " + key);
            return false;
        }

        _tool = tool;
        _toolDocument = _document;
        _lastToolName = key;
        Log("Naredba: " + key);
        if (preselected.Length > 0)
        {
            Log(string.Create(CultureInfo.InvariantCulture, $"  Odabrano: {preselected.Length}"));
        }

        Announce(tool);
        RaiseToolState();
        return true;
    }

    /// <summary>Aliasi naredbenog retka (zadani acad.pgp + korisnička datoteka).</summary>
    public CadAliasTable Aliases { get; private set; } = CadAliasTable.Defaults;

    /// <summary>Postavlja aliase učitane iz korisničke datoteke; problemi u datoteci idu u naredbeni redak (ostali aliasi vrijede).</summary>
    public void UseAliases(CadAliasTable aliases, IEnumerable<string>? problems = null)
    {
        ArgumentNullException.ThrowIfNull(aliases);
        Aliases = aliases;
        foreach (var problem in problems ?? [])
        {
            Log("Postavke: " + problem);
        }
    }

    /// <summary>
    /// Tekst upisan u naredbeni redak dok nema aktivne naredbe: naziv naredbe ili alias (npr. L, PL, C); prazan unos ponavlja zadnju
    /// naredbu. <c>false</c> = nepoznata naredba ili naredba nije pokrenuta (poruka je u naredbenom retku).
    /// </summary>
    private bool RunTypedCommand(string input)
    {
        if (input.Length == 0)
        {
            return RepeatLastTool();
        }

        Log("> " + input);
        var command = Aliases.Resolve(input);
        if (command is null)
        {
            Log("Nepoznata naredba: " + input.ToUpperInvariant());
            return false;
        }

        return RunCommand(command);
    }

    /// <summary>Izvodi naredbu po kanonskom nazivu; zapamćena je kao zadnja pa je prazan Enter ponavlja (i UNDO, kao u AutoCAD-u).</summary>
    private bool RunCommand(string command)
    {
        switch (command)
        {
            case "DIST":
                _lastToolName = command;
                if (!_distanceActive)
                {
                    ToggleDistance();
                }

                return _distanceActive;
            case "AREA":
                _lastToolName = command;
                AreaSelected();
                return true;
            case "LIST":
                _lastToolName = command;
                ListSelected();
                return true;
            case "MASSPROP":
                _lastToolName = command;
                MassPropsSelected();
                return true;
            case "UNDO":
                _lastToolName = command;
                if (!CanUndo)
                {
                    Log("Nema ničega za poništiti.");
                    return false;
                }

                _ = UndoRequestedAsync();
                return true;
            case "DIMREGEN":
                _lastToolName = command;
                ResetInquiry();
                return RegenerateDimensions();
            case "DIMSTYLE":
                _lastToolName = command;
                RequestDimStyleManager();
                return true;
            case "PLOT":
                _lastToolName = command;
                return RequestPlot();
            case "BLOCK":
                return RequestBlockDialog(command, BlockDialogRequested);
            case "INSERT":
                return RequestBlockDialog(command, InsertDialogRequested);
            case "WBLOCK":
                return RequestBlockDialog(command, WblockDialogRequested);
            case "WBLOCKP":
                return RequestPartExportDialog();
            case "QSELECT":
                return RequestBlockDialog(command, QuickSelectRequested);
            case "ARRAY":
                return RequestArrayDialog();
            case "-BLOCK" or "-INSERT" or "-WBLOCK" or "-ARRAY":
                // Varijanta bez dijaloga (naredbeni redak), kao u AutoCAD-u.
                return StartTool(command[1..]);
            case "PROPERTIES":
                _lastToolName = command;
                ShowProperties();
                return true;
            case "OSNAP" or "LAYER" or "OPTIONS" or "ALIASEDIT" or "DSETTINGS" or "SSSETTINGS" or "LINETYPE" or "UNITS" or "RECTP" or "CIRCLEP" or "ALIGNGROUP" or "TEMPLATE" or "HATCH" when command != "HATCH" || SelectedHatches().Length == 0:
                _lastToolName = command;
                ResetInquiry();
                UiCommandRequested?.Invoke(this, command);
                return true;
            case "HATCH" when SelectedHatches().Length > 0:
            case "HATCHEDIT":
                // S već odabranom šrafurom odmah se otvara prozor za izmjenu (uz živi pregled), inače se traži klik na šrafuru.
                if (SelectedHatches() is { Length: > 0 } selectedHatches)
                {
                    _hatchSettings = selectedHatches[0].Hatch!.Settings with { PickPoint = true };
                }

                if (!StartTool("HATCHEDIT"))
                {
                    return false;
                }

                if (_tool is CadHatchEditTool { IsEditing: true })
                {
                    UiCommandRequested?.Invoke(this, "HATCHPANEL");
                }

                return true;
            case "DIMUPDATE":
                _lastToolName = command;
                ResetInquiry();
                return SelectedDimensionCount > 0
                    ? UpdateSelectedDimensions() // odabrane kote (PICKFIRST): odmah
                    : StartTool("DIMUPDATE"); // inače: odabir kota (klik, okvir, ALL, P), pa Enter
            case "REDO":
                _lastToolName = command;
                if (!CanRedo)
                {
                    Log("Nema ničega za ponoviti.");
                    return false;
                }

                _ = RedoRequestedAsync();
                return true;
            case "GROUP" or "UNGROUP" or "UNGROUPALL" or "REGION" or "FLATTEN" or "PURGE" or "SELECTSIMILAR":
                return RunSpecialCommand(command);
            default:
                return StartTool(command);
        }
    }

    /// <summary>Enter bez aktivne naredbe: ponavlja zadnju naredbu.</summary>
    public bool RepeatLastTool() => _tool is null && _lastToolName is { } last && RunCommand(last);

    /// <summary>Enter (ili desni klik) u naredbi: potvrđuje ili završava. <c>false</c> kad nema aktivne naredbe.</summary>
    public bool FinishTool()
    {
        if (_vectorTextEdit is not null && _tool is null)
        {
            return ConfirmVectorTextEdit(); // Enter potvrđuje uređivanje teksta (dvoklik), kao „Primijeni izmjene”
        }

        if (_tool is not { } tool || _document is null)
        {
            return false;
        }

        if (tool.Wants == CadToolWants.Selection && tool.SupportsPreviousSelection)
        {
            RememberPreviousSelection(); // odabir potvrđen Enterom: postaje „prethodni” za sljedeću naredbu
        }

        ApplyOutcome(tool, tool.Finish(ToolEnv()));
        return true;
    }

    private static bool IsDimCreationTool(string? name)
        => name is "DIMLINEAR" or "DIMALIGNED" or "DIMCONTINUE" or "DIMBASELINE" or "DIMRADIUS" or "DIMDIAMETER" or "DIMCENTER" or "DIMANGULAR" or "DIMORDINATE" or "DIMARC";

    // Sloj za nove objekte aktivne naredbe: kote idu na sloj DIMENSION, osni križići (DIMCENTER) na AXIS, ostalo na aktivni sloj.
    private string ToolLayerName()
        => DimToolLayerName(_tool?.Name) ?? _activeLayerName ?? CadDocument.DefaultLayerName;

    private static string? DimToolLayerName(string? name)
        => name is "VTEXT" or "TEXT" or "MTEXT" ? CadAutoLayers.TextLayerName : name == "HATCH" ? CadAutoLayers.HatchLayerName : name is "DIMCENTER" or "CENTERAXES" or "CENTERMARK" ? CadDimension.AxisLayerName : name is "POINT" or "DIVIDE" or "MEASURE" ? CadPointMark.PointLayerName : IsDimCreationTool(name) ? CadDimension.DimensionLayerName : null;

    private string? DrawLayerProblem(string? layerName)
    {
        var layer = layerName is null ? null : _document?.FindLayer(layerName);
        if (layer is null)
        {
            return "Crtanje nije moguće: nema aktivnog sloja.";
        }

        if (!layer.Visible || layer.Frozen || layer.Locked)
        {
            return "Crtanje nije moguće: aktivni sloj '" + layer.Name + "' je isključen, zamrznut ili zaključan. Odaberite drugi sloj.";
        }

        return null;
    }

    private CadEntity[] SelectedEntities()
        => _document is null
            ? []
            : [.. _selection.Ids.OrderBy(id => id).Select(_document.FindEntity).OfType<CadEntity>()];

    private CadToolEnv ToolEnv()
        => new(_document!, ToolLayerName(), SelectedEntities, _lastPoint, ActiveDimStyle);

    private void Announce(CadTool tool)
    {
        Log(tool.Prompt);
        InquiryText = tool.Prompt;
        if (tool is CadVectorTextTool)
        {
            _vectorText.Hint = tool.Prompt;
        }
    }

    /// <summary>Prekida aktivnu naredbu: ništa se ne upisuje u dokument, pregled i snap stanje nestaju.</summary>
    private bool AbortTool()
    {
        if (_tool is null)
        {
            return false;
        }

        var tool = _tool!;
        var toolLayer = ToolLayerName();
        _tool = null;
        if (_document is { } document && ReferenceEquals(document, _toolDocument)
            && tool.Cancel(new CadToolEnv(document, toolLayer, SelectedEntities, _lastPoint, ActiveDimStyle)) is { Edit: { } edit })
        {
            CommitToolEdit(edit, selectAdded: false);
        }

        _toolDocument = null;
        Log("*Prekinuto*");
        ConsumeOneShotSnap();
        ClearAcquired();
        ClearToolPreview();
        if (tool.ClearsSelectionOnAbort && _selection.Count > 0)
        {
            _selection.Clear();
            OnSelectionChanged();
        }

        RaiseToolState();
        return true;
    }

    private void EndTool()
    {
        var ended = _tool;
        _tool = null;
        if (ended is { ClearsSelectionOnEnd: true } && _selection.Count > 0)
        {
            _selection.Clear();
            OnSelectionChanged();
        }

        ConsumeOneShotSnap();
        ClearAcquired();
        ClearToolPreview();
        RaiseToolState();
    }

    private void ClearToolPreview()
    {
        if (_previewPaths.Count > 0)
        {
            _previewPaths = [];
            PushScene(keepView: true);
        }
    }

    private void ApplyOutcome(CadTool tool, CadToolOutcome outcome)
    {
        var committed = true;
        if (outcome.UndoLast && _document is { CanUndo: true } undoable)
        {
            try
            {
                undoable.Undo();
            }
            catch (InvalidOperationException ex)
            {
                committed = ReportEditFailure(ex);
            }
            finally
            {
                SynchronizeAfterModelChange(undoable);
            }
        }

        if (outcome.Edit is { } edit)
        {
            committed = CommitToolEdit(WithObjectDefaults(tool, edit), selectAdded: outcome.End && !edit.ContinueGroup && Array.IndexOf(DrawToolNames, tool.Name) < 0, tool);
        }

        if (outcome.Message is { Length: > 0 } message)
        {
            foreach (var line in message.Split('\n'))
            {
                Log(line);
            }

            InquiryText = message.Split('\n')[^1].Trim();
        }

        if (outcome.End || !committed)
        {
            EndTool();
            return;
        }

        ConsumeOneShotSnap();
        ClearAcquired();
        if (outcome.Message is null)
        {
            Announce(tool);
        }
        else
        {
            Log(tool.Prompt);
        }

        RaiseToolState();
        RefreshHover();
    }

    /// <summary>Jedan korak povijesti: ukloni, zamijeni, dodaj. Neuspjeh ne mijenja model (provjere su prije izmjene).</summary>
    private bool CommitToolEdit(CadToolEdit edit, bool selectAdded, CadTool? tool = null)
    {
        var document = _document!;
        if (EnsureLayersExist(edit.Add.Concat(edit.Replace)))
        {
            AfterLayerChange();
        }

        try
        {
            var added = document.ApplyEdit(edit.Remove, edit.Add, edit.Replace, edit.Description, edit.ContinueGroup);
            tool?.Committed(added);
            if (selectAdded && added.Count > 0 && edit.Replace.Count == 0)
            {
                _selection.Set(added.Select(e => e.Id));
            }

            return true;
        }
        catch (ArgumentException ex)
        {
            return ReportEditFailure(ex);
        }
        catch (InvalidOperationException ex)
        {
            return ReportEditFailure(ex);
        }
        catch (OverflowException ex)
        {
            return ReportEditFailure(ex);
        }
        finally
        {
            SynchronizeAfterModelChange(document);
        }
    }

    private bool ReportEditFailure(Exception ex)
    {
        var text = "Izmjena nije primijenjena: " + ex.Message;
        Log(text);
        InquiryText = text;
        return false;
    }

    // ---------------------------------------------------------------- ulaz: klik, tipkanje

    private bool ToolPointerPressed(CadTool tool, Point2 world, bool shift = false)
    {
        if (!double.IsFinite(world.X) || !double.IsFinite(world.Y))
        {
            return true;
        }

        if (tool.Wants == CadToolWants.Point)
        {
            var pick = ResolveSnap(world);
            var point = pick?.Point ?? ConstrainPoint(world);
            ConsumeOneShotSnap();
            ClearAcquired();
            LogPoint(point);
            _lastPoint = point;
            tool.NoteSnap(ToolEnv(), pick?.Geometric ?? CadSnapKinds.None, pick?.EntityId ?? 0);
            tool.ShiftDown = shift;
            ApplyOutcome(tool, tool.Point(ToolEnv(), point));
            tool.ShiftDown = false;
            return true;
        }

        // Entity: klik na crtež bira cilj naredbe (OFFSET, TRIM); odabir se ne mijenja.
        var scale = Viewport.Camera.Scale;
        var tolerance = scale > 0 ? PickRadiusPixels / scale : 1.0;
        var hit = CadHitTester.Pick(_document!, new CadPoint(world.X, world.Y), tolerance);
        if (hit is null)
        {
            tool.ShiftDown = shift;
            ApplyOutcome(tool, tool.PickEmpty(ToolEnv(), world));
            tool.ShiftDown = false;
            return true;
        }

        tool.ShiftDown = shift;
        ApplyOutcome(tool, tool.Pick(ToolEnv(), hit, world));
        tool.ShiftDown = false;
        return true;
    }

    private void LogPoint(Point2 point)
    {
        if (_document is { } document)
        {
            Log(string.Create(CultureInfo.InvariantCulture, $"  {CadEntityDescription.Cursor(point.X, point.Y, UnitLabel(document))}"));
        }
    }

    private void SelectPrevious()
    {
        if (_document is null)
        {
            return;
        }

        var selectable = CadHitTester.PickAll(_document).Select(e => e.Id).ToHashSet();
        var restored = _previousSelection.Where(selectable.Contains).ToArray();
        if (restored.Length == 0)
        {
            Log("  Nema prethodnog odabira.");
            InquiryText = "Nema prethodnog odabira.";
            return;
        }

        _selection.Set(_selection.Ids.Union(restored));
        OnSelectionChanged();
        Log(string.Create(CultureInfo.InvariantCulture, $"  Odabrano: {_selection.Count}"));
        ApplySelectionTool(); // MATCHPROP: P odmah prenosi svojstva
        RaiseToolState();
    }

    private void RememberPreviousSelection()
    {
        if (_selection.Count > 0)
        {
            _previousSelection = [.. _selection.Ids];
        }
    }

    /// <summary>Unos u naredbenom retku za aktivnu naredbu: prazno = Enter; točka (X,Y · @dX,dY · @r&lt;kut); broj; ključna riječ (C, U).</summary>
    private bool ToolText(CadTool tool, string input)
    {
        if (input.Length == 0)
        {
            return FinishTool();
        }

        Log("> " + input);
        var env = ToolEnv();
        if (tool.AcceptsFreeText)
        {
            ApplyOutcome(tool, tool.Text(env, input)); // tekst kote: neizmijenjen (velika/mala slova, razmaci, simboli)
            return true;
        }

        if (TryDirectDistance(tool, input, out var directed))
        {
            ConsumeOneShotSnap();
            ClearAcquired();
            _lastPoint = directed;
            ApplyOutcome(tool, tool.Point(env, directed));
            return true;
        }

        if (tool.Wants == CadToolWants.Point && CadInquiry.TryParsePoint(input, tool.BasePoint, out var point))
        {
            ConsumeOneShotSnap();
            ClearAcquired();
            _lastPoint = point;
            ApplyOutcome(tool, tool.Point(env, point)); // upisana točka je točna: bez snapa
            return true;
        }

        if (tool.AcceptsNumber && CadInquiry.TryParseNumber(input, out var number))
        {
            ApplyOutcome(tool, tool.Number(env, number));
            return true;
        }

        if (tool.Wants == CadToolWants.Selection && string.Equals(input, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            SelectAll(); // ključna riječ ALL u odabiru objekata: svi odabirljivi objekti
            Log(string.Create(CultureInfo.InvariantCulture, $"  Odabrano: {_selection.Count}"));
            ApplySelectionTool(); // MATCHPROP: ALL odmah prenosi svojstva
            RaiseToolState();
            return true;
        }

        if (tool.SupportsPreviousSelection && (string.Equals(input, "P", StringComparison.OrdinalIgnoreCase) || string.Equals(input, "PREVIOUS", StringComparison.OrdinalIgnoreCase)))
        {
            SelectPrevious(); // ključna riječ P: objekti zadnje naredbe izmjene (koji još postoje i odabirljivi su)
            return true;
        }

        if (input == "?" && tool.HelpText is { } help)
        {
            foreach (var line in help.Split('\n'))
            {
                Log(line);
            }

            InquiryText = tool.Name + ": " + help.Replace('\n', ' ');
            return true;
        }

        if (input.All(char.IsLetterOrDigit) && input.Any(char.IsLetter))
        {
            ApplyOutcome(tool, tool.Text(env, input.ToUpperInvariant()));
            return true;
        }

        const string error = "Neispravan unos. Točka: X,Y · @dX,dY · @duljina<kut; broj gdje se traži; opcije u uglatim zagradama (npr. C, U, 3P, D).";
        Log(error);
        InquiryText = tool.Name + ": " + error;
        return false;
    }

    /// <summary>
    /// Izravan unos udaljenosti (kao AutoCAD): kad je zadana bazna točka, upisani broj je udaljenost od nje u smjeru pokazivača
    /// (uz ORTHO samo vodoravno ili okomito). Vrijedi za izmjene (MOVE, COPY...) te LINE i PLINE; negativan broj obrće smjer.
    /// </summary>
    private bool TryDirectDistance(CadTool tool, string input, out Point2 point)
    {
        point = default;
        if (tool.Wants != CadToolWants.Point || tool.AcceptsNumber || tool.BasePoint is not { } origin
            || tool is not (CadSelectTool or CadLineTool or CadPolylineTool)
            || !CadInquiry.TryParseNumber(input, out var distance) || Math.Abs(distance) < 1e-12
            || _lastHover is not { } cursor)
        {
            return false;
        }

        var aim = ConstrainPoint(cursor);
        var dx = aim.X - origin.X;
        var dy = aim.Y - origin.Y;
        var length = Math.Sqrt((dx * dx) + (dy * dy));
        if (!double.IsFinite(length) || length < 1e-9)
        {
            InquiryText = tool.Name + ": pomaknite pokazivač u željenom smjeru, pa upišite udaljenost.";
            return false;
        }

        point = new Point2(origin.X + (dx / length * distance), origin.Y + (dy / length * distance));
        return true;
    }

    // ---------------------------------------------------------------- pregled

    /// <summary>Ponovno izračuna snap i pregled za zadnji položaj pokazivača (npr. nakon F3/F11 usred naredbe).</summary>
    public void RefreshHover()
    {
        if (_lastHover is { } hover)
        {
            PointerHovered(hover);
        }
    }

    private void UpdateToolPreview(Point2? effective)
    {
        if (_tool is not { } tool || _document is null)
        {
            return;
        }

        List<ScenePreviewPath> paths = [];
        foreach (var entity in tool.Emphasized)
        {
            if (entity.Id != 0 && _document.FindEntity(entity.Id) is null)
            {
                continue; // rub je u međuvremenu skraćen/zamijenjen
            }

            List<ScenePreviewPath> own = [];
            SamplePreview(entity, own);
            var rgb = tool.EmphasisRgb ?? (_document.FindLayer(entity.Layer) is { } layer ? CadAci.ToRgb(layer.ColorIndex) : 0xFFFFFFu);
            // Istaknuti objekt zadržava svoj tip linije (npr. izvor MATCHPROP-a na sloju AXIS ostaje isprekidan).
            var linetype = tool.EmphasisLinetype ?? CadEntityStyle.CanonicalLinetype(entity.Linetype) ?? CadEntityStyle.CanonicalLinetype(_document.FindLayer(entity.Layer)?.Linetype);
            var ltScale = entity.LinetypeScale > 0 ? entity.LinetypeScale : 1.0;
            paths.AddRange(own.Select(p => p with { Rgb = rgb, Linetype = linetype, LinetypeScale = ltScale }));
        }

        // Alati čiji pregled ne ovisi o pokazivaču (HATCH) zadržavaju pregled i kad je miš nad panelom.
        if (effective is null && !tool.PreviewNeedsCursor)
        {
            effective = new Point2(0, 0);
        }

        if (effective is { } p && double.IsFinite(p.X) && double.IsFinite(p.Y))
        {
            // Pomoćna linija (gumica) od bazne točke do pokazivača za izmjene: vidi se smjer pomaka.
            if (tool is CadSelectTool && tool.Wants == CadToolWants.Point && tool.BasePoint is { } origin
                && (Math.Abs(p.X - origin.X) > 1e-9 || Math.Abs(p.Y - origin.Y) > 1e-9))
            {
                paths.Add(new ScenePreviewPath([origin, p]) with { Rgb = 0x9AA0A6u });
            }

            foreach (var entity in tool.Preview(ToolEnv(), p))
            {
                SamplePreview(entity, paths);
            }
        }

        if (paths.Count == 0 && _previewPaths.Count == 0)
        {
            return;
        }

        _previewPaths = paths;
        PushScene(keepView: true);
    }

    /// <summary>Doseg pregleda beskonačne linije (jedinice crteža); dovoljan da pregled pređe cijeli zaslon pri uobičajenim mjerilima.</summary>
    private const double GuidePreviewReach = 1e5;

    private static void SamplePreview(CadEntity entity, List<ScenePreviewPath> paths)
    {
        switch (entity)
        {
            case CadLine line:
                paths.Add(new ScenePreviewPath([new Point2(line.Start.X, line.Start.Y), new Point2(line.End.X, line.End.Y)]));
                break;
            case CadCircle circle:
                paths.Add(new ScenePreviewPath(ArcPoints(circle.Center, circle.Radius, 0, 2 * Math.PI, CircleSamples)));
                break;
            case CadArc arc:
            {
                var start = arc.StartAngle * Math.PI / 180.0;
                var steps = Math.Max(8, (int)Math.Ceiling(CircleSamples * arc.SweepRadians / (2 * Math.PI)));
                paths.Add(new ScenePreviewPath(ArcPoints(arc.Center, arc.Radius, start, arc.SweepRadians, steps)));
                break;
            }

            case CadEllipse ellipse:
            {
                var points = new List<Point2>(EllipseSamples + 1);
                for (var i = 0; i <= EllipseSamples; i++)
                {
                    var q = ellipse.PointAt(ellipse.StartParameter + (ellipse.SweepRadians * i / EllipseSamples));
                    points.Add(new Point2(q.X, q.Y));
                }

                paths.Add(new ScenePreviewPath(points));
                break;
            }

            case CadPolyline polyline:
                paths.Add(new ScenePreviewPath(PolylinePoints(polyline)));
                break;
            case CadSpline spline when spline.Approximation.Count >= 2:
            {
                var curve = new List<Point2>(spline.Approximation.Count + 1);
                curve.AddRange(spline.Approximation.Select(q => new Point2(q.X, q.Y)));
                if (spline.Closed && (Math.Abs(spline.Approximation[0].X - spline.Approximation[^1].X) > 1e-9
                    || Math.Abs(spline.Approximation[0].Y - spline.Approximation[^1].Y) > 1e-9))
                {
                    curve.Add(curve[0]);
                }

                paths.Add(new ScenePreviewPath(curve));
                break;
            }

            case CadConstructionLine guide:
            {
                var (ga, gb) = guide.Extent(GuidePreviewReach);
                paths.Add(new ScenePreviewPath([new Point2(ga.X, ga.Y), new Point2(gb.X, gb.Y)]));
                break;
            }

            case CadText previewText:
                foreach (var textStroke in previewText.Strokes)
                {
                    if (textStroke.Points.Count >= 2)
                    {
                        var textPoints = textStroke.Points.Select(p => new Point2(p.X, p.Y)).ToList();
                        if (textStroke.Closed)
                        {
                            textPoints.Add(textPoints[0]);
                        }

                        paths.Add(new ScenePreviewPath(textPoints));
                    }
                }

                break;
            case CadInsert insert:
                // Blok se u pregledu crta kao svoj sadržaj (razbijeno samo za prikaz; ugniježđeni blokovi rekurzivno).
                foreach (var part in insert.Explode())
                {
                    SamplePreview(part, paths);
                }

                break;
            case CadBlock block:
                foreach (var stroke in block.Strokes)
                {
                    if (stroke.Count >= 2)
                    {
                        paths.Add(new ScenePreviewPath([.. stroke.Select(p => new Point2(p.X, p.Y))]));
                    }
                }

                break;
            case CadVectorTextObject vectorText:
                foreach (var contour in vectorText.Contours)
                {
                    if (contour.Count >= vectorText.MinContourPoints)
                    {
                        var pts = contour.Select(p => new Point2(p.X, p.Y));
                        paths.Add(new ScenePreviewPath(vectorText.ContoursClosed ? [.. pts, new Point2(contour[0].X, contour[0].Y)] : [.. pts]));
                    }
                }

                break;
            case CadDimension dimension:
            {
                var graphic = CadDimGeometry.Build(dimension);
                foreach (var poly in graphic.Lines.Concat(graphic.TextStrokes))
                {
                    if (poly.Count >= 2)
                    {
                        paths.Add(new ScenePreviewPath([.. poly.Select(p => new Point2(p.X, p.Y))]));
                    }
                }

                foreach (var arc in graphic.Arcs)
                {
                    var steps = Math.Max(8, (int)Math.Ceiling(CircleSamples * arc.SweepRadians / (2 * Math.PI)));
                    paths.Add(new ScenePreviewPath(ArcPoints(arc.Center, arc.Radius, arc.StartRadians, arc.SweepRadians, steps)));
                }

                break;
            }

            default:
                break;
        }
    }

    private static List<Point2> ArcPoints(CadPoint center, double radius, double startRadians, double sweepRadians, int steps)
    {
        var points = new List<Point2>(steps + 1);
        for (var i = 0; i <= steps; i++)
        {
            var a = startRadians + (sweepRadians * i / steps);
            points.Add(new Point2(center.X + (radius * Math.Cos(a)), center.Y + (radius * Math.Sin(a))));
        }

        return points;
    }

    private static List<Point2> PolylinePoints(CadPolyline polyline)
    {
        var v = polyline.Vertices;
        var points = new List<Point2>(v.Count * 2);
        var segments = polyline.Closed ? v.Count : v.Count - 1;
        for (var i = 0; i < segments; i++)
        {
            var a = v[i];
            var b = v[(i + 1) % v.Count];
            if (i == 0)
            {
                points.Add(new Point2(a.X, a.Y));
            }

            if (Math.Abs(a.Bulge) > 1e-12)
            {
                var theta = 4 * Math.Atan(a.Bulge);
                var cx = b.X - a.X;
                var cy = b.Y - a.Y;
                var length = Math.Sqrt((cx * cx) + (cy * cy));
                if (length > 1e-12)
                {
                    var d = length / 2 / Math.Tan(theta / 2);
                    var centerX = ((a.X + b.X) / 2) + (-cy / length * d);
                    var centerY = ((a.Y + b.Y) / 2) + (cx / length * d);
                    var radius = Math.Sqrt(((a.X - centerX) * (a.X - centerX)) + ((a.Y - centerY) * (a.Y - centerY)));
                    var start = Math.Atan2(a.Y - centerY, a.X - centerX);
                    var steps = Math.Max(4, (int)Math.Ceiling(Math.Abs(theta) / (2 * Math.PI) * CircleSamples));
                    for (var k = 1; k < steps; k++)
                    {
                        var ang = start + (theta * k / steps);
                        points.Add(new Point2(centerX + (radius * Math.Cos(ang)), centerY + (radius * Math.Sin(ang))));
                    }
                }
            }

            points.Add(new Point2(b.X, b.Y));
        }

        return points;
    }

    // ---------------------------------------------------------------- novi crtež

    /// <summary>
    /// Novi prazan crtež (bez datoteke) za crtanje od nule. Zamjenjuje otvoreni dokument BEZ pitanja o nespremljenim izmjenama —
    /// pozivatelj to rješava prije (<see cref="NewDrawingGuardedAsync"/>).
    /// </summary>
    public void NewDrawing()
    {
        if (_isLoading || _isSaving)
        {
            return;
        }

        _openVersion++;
        _selection.Clear();
        ResetGesture();
        var document = new CadDocument();
        Document = document;
        BindDocumentToActiveTab(document);
        Error = null;
        UnsupportedNotice = string.Empty;
        _built = CadSceneBuilder.Build(document);
        WarningsText = string.Empty;
        HudName = "Novi crtež";
        HudStage = "CAD crtanje";
        HudFootprint = string.Empty;
        CursorText = string.Empty;
        Log("Novi crtež");
        UpdateSelectionText();
        RaiseSelectionState();
        Viewport.Camera.CenterOn(new Point2(100, 75), 4.0);
        PushScene(keepView: true);
        UpdateHudScale();
    }

    /// <summary>Novi crtež tek nakon što zaštita nespremljenih izmjena dopusti odbacivanje trenutnog.</summary>
    public async Task<bool> NewDrawingGuardedAsync()
    {
        if (!await ConfirmDiscardActiveAsync().ConfigureAwait(true))
        {
            return false;
        }

        NewDrawing();
        return true;
    }
}
