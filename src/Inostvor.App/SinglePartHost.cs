using System.ComponentModel;
using System.Runtime.CompilerServices;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;
using Inostvor.ViewModels;
using Inostvor.ViewModels.Workspace;

namespace Inostvor.App;

/// <summary>
/// ADR-035 Inc 2·C-3: prezentacijski <see cref="ICanvasHost"/> za Single Part — prikaz dijela na LIMU
/// (sheet obris + placed konture + placed toolpath) kroz isti reusable CanvasView kao Job. NE
/// reimplementira nesting/toolpath/rotaciju: čita gotovi rezultat iz <see cref="SinglePartViewModel"/>
/// (preko Single Part panela) i slaže <see cref="RenderScene"/>. Vlastiti Viewport/Simulation, odvojeni
/// od Joba (jedan izvor istine po workspaceu). Simulacija (play/stop) dolazi u 2·C-3b.
/// </summary>
public sealed class SinglePartHost : ICanvasHost, ICanvasPointerHandler
{
    private readonly SinglePartPanelViewModel _panel;
    private SinglePartViewModel? _subscribed; // trenutačni Current na koji smo pretplaćeni (za odjavu)

    // Grafički odabir kontura: zadnje nacrtane (postavljene) konture i Id-ovi izostavljenih — scena se iz njih
    // slaže iznova kad se promijeni SAMO odabir/okvir, bez ponovnog računanja dijela.
    private List<Contour> _sceneContours = [];
    private IReadOnlyList<int> _excludedIds = [];
    private IReadOnlyList<int> _keepSheetIds = [];
    private Guid _scenePartId;
    private Aabb? _scenePartBounds;

    // ADR-035 (2·C-3b3): panel VM injektiran DIREKTNO (DI singleton), ne više iz Job Workspace panela.
    // Single Part je zaseban workspace mode; Job „Single Part" tab je uklonjen (nema dvije ulazne točke).
    public SinglePartHost(SinglePartPanelViewModel panel)
    {
        ArgumentNullException.ThrowIfNull(panel);
        _panel = panel;

        // Panel je selection-driven: kad se Current (SinglePartViewModel) promijeni, presloži scenu I
        // pretplati se na NOVI Current (da promjene unutar iste pozicije osvježe canvas — 2·C-3b1).
        _panel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SinglePartPanelViewModel.Current))
            {
                ResubscribeAndRebuild();
            }
        };

        Viewport.RedrawRequested += (_, _) => UpdateHudScale();

        // Promjena odabira/okvira → samo nova scena, BEZ diranja kamere i bez reobrade.
        _panel.ContourSelection.Changed += (_, _) => PushScene(keepView: true);

        ResubscribeAndRebuild();
    }

    // ---- ICanvasPointerHandler: lijeva tipka = odabir kontura (pan ostaje na srednjoj/desnoj) ----

    public bool PointerPressed(Point2 world) => PointerPressed(world, ctrl: false);

    public bool PointerPressed(Point2 world, bool ctrl)
    {
        if (_zoomArmed)
        {
            _zoomStart = world;
            _zoomCurrent = world;
            return true;
        }

        if (_panel.Current is null || _sceneContours.Count == 0)
        {
            return false;
        }

        _panel.ContourSelection.Press(world, ctrl, Viewport.Camera.Scale);
        return true;
    }

    public void PointerMoved(Point2 world)
    {
        if (_zoomStart is not null)
        {
            _zoomCurrent = world;
            PushScene(keepView: true);
            return;
        }

        _panel.ContourSelection.Move(world);
    }

    public void PointerReleased(Point2 world)
    {
        if (_zoomStart is { } start)
        {
            _zoomStart = null;
            _zoomArmed = false;
            var box = Aabb.FromCorners(start, world);

            // Premali pravokutnik (slučajan klik) ne zumira.
            if (box.Width * Viewport.Camera.Scale >= 4 && box.Height * Viewport.Camera.Scale >= 4)
            {
                Viewport.Camera.ZoomExtents(box);
            }

            PushScene(keepView: true);
            return;
        }

        _panel.ContourSelection.Release(world);
    }

    // Zoom window: „Selected" bez odabranih kontura naoružava jedno povlačenje pravokutnika koje zumira na detalj.
    private bool _zoomArmed;
    private Point2? _zoomStart;
    private Point2 _zoomCurrent;

    /// <summary>Poziva se klikom na „Selected": bez odabira sljedeće povlačenje mišem zumira na pravokutnik.</summary>
    public void ArmZoomWindowIfNoSelection()
    {
        if (Viewport.SelectionBounds is null)
        {
            _zoomArmed = true;
        }
    }

    /// <summary>Delete nad Single Part canvasom nema značenja (izostavljanje ide kroz izbornik).</summary>
    public void DeleteRequested()
    {
    }

    /// <summary>Desni klik: priprema odabir za izbornik; <c>true</c> = otvori izbornik (vidi ContourSelection).</summary>
    public bool PrepareContourMenu(Point2 world) => _panel.ContourSelection.PrepareContextMenu(world, Viewport.Camera.Scale);

    /// <summary>Panel VM za Single Part kontrole — DataContext desnog panela u Single Part modu.</summary>
    public SinglePartPanelViewModel Panel => _panel;

    // Prati Current: odjavi stari, pretplati novi na coarse Changed → Rebuild. Tako se canvas osvježi i
    // kad se promijeni odabir (novi Current) i kad se mijenja stanje iste pozicije (Create/rotate/tehnologija).
    private void ResubscribeAndRebuild()
    {
        if (_subscribed is not null)
        {
            _subscribed.Changed -= OnCurrentChanged;
        }

        _subscribed = _panel.Current;
        if (_subscribed is not null)
        {
            _subscribed.Changed += OnCurrentChanged;
        }

        Rebuild();
    }

    private void OnCurrentChanged(object? sender, EventArgs e) => Rebuild();

    public event PropertyChangedEventHandler? PropertyChanged;

    public ViewportViewModel Viewport { get; } = new();

    public SimulationViewModel Simulation { get; } = new(); // 2·C-3: bez programa → transport skriven

    private ToolpathProgram? _lastToolpath;
    public ToolpathProgram? LastToolpath { get => _lastToolpath; private set => Set(ref _lastToolpath, value); }

    // ADR-045 A-8.3.8: sva deklarirana pravila + broj pogođenih kontura u nacrtanom programu (LastToolpath).
    private IReadOnlyList<RuleLegendItem> _ruleLegend = [];
    public IReadOnlyList<RuleLegendItem> RuleLegend
    {
        get => _ruleLegend;
        private set { if (Set(ref _ruleLegend, value)) { Raise(nameof(HasRuleLegend)); } }
    }

    public bool HasRuleLegend => _ruleLegend.Count > 0;

    private string _hudName = string.Empty;
    public string HudName
    {
        get => _hudName;
        private set { if (Set(ref _hudName, value)) { Raise(nameof(HasHud)); } }
    }

    private string _hudFootprint = string.Empty;
    public string HudFootprint { get => _hudFootprint; private set => Set(ref _hudFootprint, value); }

    private string _hudStage = string.Empty;
    public string HudStage { get => _hudStage; private set => Set(ref _hudStage, value); }

    private string _hudScale = string.Empty;
    public string HudScale { get => _hudScale; private set => Set(ref _hudScale, value); }

    private double _hudScaleBarPixels;
    public double HudScaleBarPixels { get => _hudScaleBarPixels; private set => Set(ref _hudScaleBarPixels, value); }

    public bool HasHud => !string.IsNullOrEmpty(HudName);

    // ADR-035 (2·C-3b1b): override reference — bbox DIJELA (ne lim) + nul-točka dijela na njegovoj placed poziciji.
    private ReferenceFrame? _reference;
    public ReferenceFrame? Reference { get => _reference; private set => Set(ref _reference, value); }

    public void Rebuild()
    {
        var vm = _panel.Current;
        if (vm?.Layout is not { Sheets.Count: > 0 } layout || layout.Sheets[0].Placements.Count == 0)
        {
            LastToolpath = null;
            RuleLegend = [];
            Simulation.SetProgram(null); // 2·C-3b2: nema putanje → transport skriven
            Reference = null;
            HudName = string.Empty;
            HudFootprint = string.Empty;
            HudStage = string.Empty;
            _sceneContours = [];
            _excludedIds = [];
            _keepSheetIds = [];
            _scenePartId = Guid.Empty;
            _scenePartBounds = null;
            _panel.ContourSelection.SetContours([]);
            Viewport.SetScene(RenderScene.Empty); // zadnje
            return;
        }

        var sheet = layout.Sheets[0];
        var placement = sheet.Placements[0];
        var transform = new PlacementTransform(placement);

        var contours = new List<Contour>(vm.PartContours.Count + 1);
        Aabb? partAabb = null; // TIJESNI AABB stvarno rotiranih+placed kontura (ispravan za bilo koji kut, ne samo ±90)
        foreach (var contour in vm.PartContours)
        {
            var placed = transform.Apply(contour); // dio na STVARNOM placementu
            contours.Add(placed);
            partAabb = partAabb is null ? placed.Bounds : partAabb.Value.Union(placed.Bounds);
        }

        // Za odabir kontura: SAMO konture dijela (obris lima je Kind=Open i ne smije biti odabirljiv).
        var partContours = new List<Contour>(contours);

        // Okvir se dodaje TEK SAD jer virtualni okvir treba bbox dijela (v. SheetOutline). Insert(0) čuva
        // dosadašnji redoslijed crtanja (okvir prvi, ispod geometrije).
        if (SheetOutline(sheet, vm.Sheet, partAabb, vm.MarginMm) is { } outline)
        {
            contours.Insert(0, outline);
        }

        // VAŽNO (2·C-3b1d): postavi SVE stanje koje paint čita (Reference/HUD/LastToolpath) PRIJE SetScene.
        // SetScene → RequestRedraw može SINKRONO okinuti OnPaintSurface; da paint čita svjež Reference (nul-točka
        // + bbox), inače se prikaz reference vuče jedan klik unatrag.
        // Bbox = tijesni AABB rotirane geometrije (2·C-3b1e); placement.BoundingBox je AABB-rotiranog-AABB-a
        // (pretjeran za kutove ≠ ±90). Fallback na placement.BoundingBox ako nema kontura.
        Reference = new ReferenceFrame(partAabb ?? placement.BoundingBox, placement.Position);

        // 2·C-3b2 INVARIJANTA: PlacedToolpath je getter (može komponirati) → pozovi JEDNOM; JEDNA instanca,
        // TRI reference (LastToolpath = crtani, Simulation = transport, HudStage = status). Nikad base/prethodni.
        var placedProgram = vm.PlacedToolpath; // null → nema putanje; host NE izmišlja/ne pokreće CAM
        LastToolpath = placedProgram;
        // A-8.3.8: SVA deklarirana pravila + broj pogođenih kontura (uklj. ona s nulom). Isti formatter kao Job
        // canvas — ako se prikazi ikad raziđu, uzrok je ovdje, ne u dva različita teksta.
        RuleLegend = PathRuleLegendText.BuildUsage(placedProgram);
        Simulation.SetProgram(placedProgram); // isti program koji je nacrtan → transport (Play/Stop/slider/brzina)

        HudName = vm.PartName;
        var box = partAabb ?? placement.BoundingBox; // dimenzije DIJELA (tijesno), ne lima
        HudFootprint = FormattableString.Invariant($"{box.Width:0.#} × {box.Height:0.#} mm");
        // Nalaz 7.1 (M2): status dolazi iz VM-a (jedini dom teksta), NE iz „je li nešto nacrtano". Prije je HUD
        // zaključivao iz crteža, pa je uz zastarjelu putanju pisalo „Putanja spremna".
        HudStage = vm.ToolpathStatusText;

        // Izostavljanje (i ostale izmjene iste pozicije koje ne mijenjaju njezin gabarit) NE smiju resetirati
        // pogled — operater je možda zumirao na sitne rupe. Nova pozicija ili promijenjen gabarit → uklopi.
        var keepView = vm.PartId == _scenePartId && _scenePartBounds == partAabb;
        _scenePartId = vm.PartId;
        _scenePartBounds = partAabb;
        _sceneContours = contours;
        _excludedIds = vm.ExcludedContourIds;
        _keepSheetIds = vm.KeepSheetContourIds;

        // Odabir zadržava samo Id-ove koji i dalje postoje (reobrada, Undo/Redo).
        _panel.ContourSelection.SetContours(partContours);
        PushScene(keepView); // ZADNJE → paint čita gornje stanje
    }

    /// <summary>
    /// Scena iz zadnjih kontura + izostavljene (iscrtkano, rupa ispunjena metalom) + odabir + okvir. Odabir/okvir
    /// mijenjaju samo overlay, pa kamera ostaje gdje jest.
    /// </summary>
    private void PushScene(bool keepView)
    {
        if (_sceneContours.Count == 0)
        {
            return;
        }

        var selection = _panel.ContourSelection;
        var scene = new RenderScene(_sceneContours, [], _excludedIds)
        {
            KeepSheetContourIds = _keepSheetIds,
            SelectedContourIds = [.. selection.SelectedIds],
            SelectionRect = _zoomStart is { } zs
                ? new SceneSelectionRect(Aabb.FromCorners(zs, _zoomCurrent), false)
                : selection.Band is { } band ? new SceneSelectionRect(band.Bounds, band.IsCrossing) : null,
        };

        // Zoom Selected: odabrane konture; bez odabira Selected naoružava zoom window (vidi ArmZoomWindowIfNoSelection).
        Aabb? selected = null;
        foreach (var contour in _sceneContours)
        {
            if (contour.Id != int.MinValue && scene.SelectedContourIds.Contains(contour.Id))
            {
                selected = selected is null ? contour.Bounds : selected.Value.Union(contour.Bounds);
            }
        }

        Viewport.SelectionBounds = selected;

        if (keepView)
        {
            Viewport.SetSceneKeepingView(scene);
        }
        else
        {
            Viewport.SetScene(scene);
        }
    }

    private void UpdateHudScale()
        => (HudScale, HudScaleBarPixels) = ScaleBar.Compute(Viewport.Camera.Scale);

    /// <summary>
    /// Obris radnog prostora. STVARNI LIM ima fizički položaj — njegov kut JEST nula programa, pa se crta od
    /// (0,0) do (Š,V).
    ///
    /// VIRTUALNI radni okvir nema položaj: <see cref="NestedSheet"/> nosi samo dimenzije, jer do nalaza 7.4
    /// položaj nije ni bio pitanje — placement je dio normalizirao u pozitivni kvadrant, pa ga je okvir od (0,0)
    /// slučajno obuhvaćao. Otkad je nula dijela ujedno nula programa, dio može stajati bilo gdje (nula u sredini
    /// → negativne koordinate), pa se okvir crta OKO DIJELA: bbox + margina. Nula tada nije u kutu okvira — i ne
    /// treba biti, okvir je prikaz radnog prostora, a ne referenca.
    ///
    /// N2c (odluka A1): dva slučaja su razdvojena eksplicitno. STVARNI LIM uzima dimenzije iz ZALIHE
    /// (<paramref name="stock"/>) — nikad iz kopije u <see cref="NestedSheet"/>. VIRTUALNI OKVIR nema zalihe
    /// i nosi vlastite dimenzije. Ako stvarni lim ostane bez zalihe, okvir se NE crta (<c>null</c>): nema
    /// tihog povratka na staru brojku.
    /// </summary>
    private static Contour? SheetOutline(NestedSheet sheet, SheetStock? stock, Aabb? partAabb, double marginMm)
    {
        double minX, minY, maxX, maxY;

        if (sheet.SheetStockId == Guid.Empty)
        {
            // VIRTUALNI OKVIR: oko dijela (bbox + margina), a bez geometrije po dimenzijama iz layouta.
            if (partAabb is { } box)
            {
                var m = double.IsFinite(marginMm) && marginMm >= 0.0 ? marginMm : 0.0;
                (minX, minY) = (box.MinX - m, box.MinY - m);
                (maxX, maxY) = (box.MaxX + m, box.MaxY + m);
            }
            else
            {
                (minX, minY, maxX, maxY) = (0, 0, sheet.Width, sheet.Height);
            }
        }
        else
        {
            if (stock is null)
            {
                return null;
            }

            (minX, minY, maxX, maxY) = (0, 0, stock.Width, stock.Height);
        }

        ISegment[] segments =
        [
            new LineSeg(new Point2(minX, minY), new Point2(maxX, minY)),
            new LineSeg(new Point2(maxX, minY), new Point2(maxX, maxY)),
            new LineSeg(new Point2(maxX, maxY), new Point2(minX, maxY)),
            new LineSeg(new Point2(minX, maxY), new Point2(minX, minY)),
        ];

        // Kind=Open → NIJE ispunjen (DrawFill puni samo Outer/Hole) — crta se kao pravokutni obris lima.
        return new Contour(int.MinValue, new Polyline2(segments), "SHEET", ContourKind.Open, false);
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        Raise(name);
        return true;
    }

    private void Raise(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
