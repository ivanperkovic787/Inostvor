using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Skia;
using Inostvor.ViewModels;

namespace Inostvor.App.Controls;

/// <summary>
/// Reusable canvas seam (ADR-035 Inc 2·B): SkiaSharp viewport + pointer/zoom/pan + simulacijski
/// ticker + overlayi (Extents/Selected, Status-HUD, Transport). ČISTI POGLED na host stanje kroz
/// <see cref="ICanvasHost"/> — ne posjeduje Viewport/Simulation/Scene, samo ih prikazuje i piše
/// kameru (pan/zoom). Job (MainWindow) i budući Single Part hostaju istu kontrolu s vlastitim
/// <see cref="Context"/>. Ekstrakcija je behavior-preserving: isti SceneRenderer, isti ulazi.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage(
    "Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "UserControl se ne odlaže kroz IDisposable — _renderer se deterministički Dispose-a na Unloaded.")]
public sealed partial class CanvasView : UserControl
{
    private readonly SceneRenderer _renderer = new();
    private readonly DispatcherTimer _simulationTicker;
    private bool _isPanning;
    // N2d: gesta lijeve tipke traje od pritiska do otpuštanja, a ŠTO je bila (odabir, pomak komada ili okvir
    // selekcije) odlučuje host tek na otpuštanju. Zato se pointer hvata za cijelo trajanje, a ne tek kad se
    // zna da se nešto vuče — bez toga poruke o pomaku ne bi stizale i okvir se ne bi mogao razvući.
    private bool _isCanvasGesture;
    private Windows.Foundation.Point _lastPointerPosition;

    // Desna tipka nosi DVIJE geste: povlačenje = pan (kako je oduvijek bilo), klik bez pomaka = kontekstni
    // izbornik. Razlučuju se tek na otpuštanju, po ukupnom pomaku od točke pritiska — na pritisku se još ne
    // zna koja je gesta, pa pan mora krenuti odmah da se ne izgubi prvi milimetar vuče.
    private bool _panWasRight;
    private Windows.Foundation.Point _panStart;

    /// <summary>Prag klik/povlačenje u DIP-ovima. Ruka na mišu titra par piksela i pri običnom kliku.</summary>
    private const double ClickSlopDip = 4.0;
    private double _dpiScale = 1.0; // Skia crta u fizičkim pikselima, pointer eventi su u DIP-ovima
    private bool _fitPending;        // uklopi scenu na sljedećem crtanju (kad canvas ima STVARNU veličinu)

    /// <summary>
    /// Nalaz 9.2: prikaz kerfa je display opcija PROCESNE razine, ne stanje pojedinog canvasa. `CanvasView`
    /// se instancira po modu (Job i Single Part su dvije instance), pa bi lokalno polje značilo da operater
    /// uključi kerf u Jobu, uđe u Single Part — i ondje ga nema. Korisnikova primjedba doslovno: „morao bi
    /// izaći pa se vratiti". Zato static: jedna postavka, oba moda.
    ///
    /// Ne persistira se između pokretanja — to nije traženo i ne uvodi se bez potrebe.
    /// </summary>
    private static bool _showKerfWidth;

    /// <summary>
    /// Nalaz 9.2 (ispravak): čitanje statika u konstruktoru NIJE dovoljno. Obje `CanvasView` instance nastaju
    /// ODJEDNOM pri pokretanju — u `MainWindow.xaml` su obje u stablu, a mod se mijenja samo `Visibility`.
    /// Prelazak Job ↔ Single Part dakle ništa ne konstruira, pa je druga instanca zauvijek ostajala na
    /// vrijednosti zatečenoj pri startu. Zajedničko stanje je postojalo, ali ga nitko nije javio.
    ///
    /// Isti obrazac koji je u ovoj sesiji bio uzrok šest puta: izvedeno stanje mora biti NOTIFICIRANO, ne samo
    /// pročitano jednom (ARCHITECTURE.md).
    /// </summary>
    private static event EventHandler? KerfWidthChanged;

    public CanvasView()
    {
        InitializeComponent();
        Canvas.PaintOverlay += OnPaintOverlay;
        ApplyKerfWidth();                       // zateci trenutno zajedničko stanje
        KerfWidthChanged += OnKerfWidthChanged;  // i prati ga dalje (odjava u Unloaded)

        // Ticker reprodukcije: aktivan ISKLJUČIVO dok simulacija igra (bez praznog hoda).
        _simulationTicker = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _simulationTicker.Tick += (_, _) => Context?.Simulation.Advance(0.033);

        Unloaded += (_, _) =>
        {
            RestoreSystemCursor();
            _simulationTicker.Stop();
            Detach(Context);
            KerfWidthChanged -= OnKerfWidthChanged; // static event drži referencu — bez odjave curi instanca
            _renderer.Dispose();
        };
    }

    /// <summary>Host koji nosi dijeljeno stanje (Viewport/Simulation/LastToolpath/HUD).</summary>
    public ICanvasHost? Context
    {
        get => (ICanvasHost?)GetValue(ContextProperty);
        set => SetValue(ContextProperty, value);
    }

    public static readonly DependencyProperty ContextProperty = DependencyProperty.Register(
        nameof(Context), typeof(ICanvasHost), typeof(CanvasView),
        new PropertyMetadata(null, OnContextChanged));

    /// <summary>
    /// ADR-020 referenca (footprint/origin/dimenzije) — crta se SAMO ako je true. Job canvas = true;
    /// reusable canvas ne pretpostavlja da se referenca uvijek crta.
    /// </summary>
    public bool ShowReference
    {
        get => (bool)GetValue(ShowReferenceProperty);
        set => SetValue(ShowReferenceProperty, value);
    }

    public static readonly DependencyProperty ShowReferenceProperty = DependencyProperty.Register(
        nameof(ShowReference), typeof(bool), typeof(CanvasView),
        new PropertyMetadata(true, (d, _) => ((CanvasView)d).Canvas.Invalidate()));

    /// <summary>
    /// Samo oznaka ishodišta (0,0) — bez footprinta i dimenzija. Vrijedi kad je <see cref="ShowReference"/> isključen (CAD pregled).
    /// </summary>
    public bool ShowOrigin
    {
        get => (bool)GetValue(ShowOriginProperty);
        set => SetValue(ShowOriginProperty, value);
    }

    public static readonly DependencyProperty ShowOriginProperty = DependencyProperty.Register(
        nameof(ShowOrigin), typeof(bool), typeof(CanvasView),
        new PropertyMetadata(false, (d, _) => ((CanvasView)d).Canvas.Invalidate()));

    /// <summary>
    /// Prikazuje gumbe Extents / Selected / Kerf u gornjem desnom kutu. Zadano true (Job i Single Part); CAD pregled
    /// ih gasi jer ima vlastiti „Uklopi", a Selected/Kerf za njega nemaju značenje. Gasi se SAMO prikaz — kerf stanje
    /// (static) i komande ostaju netaknuti.
    /// </summary>
    public bool ShowViewButtons
    {
        get => (bool)GetValue(ShowViewButtonsProperty);
        set => SetValue(ShowViewButtonsProperty, value);
    }

    public static readonly DependencyProperty ShowViewButtonsProperty = DependencyProperty.Register(
        nameof(ShowViewButtons), typeof(bool), typeof(CanvasView),
        new PropertyMetadata(true, (d, e) =>
            ((CanvasView)d).ViewButtons.Visibility = (bool)e.NewValue ? Visibility.Visible : Visibility.Collapsed));

    /// <summary>
    /// Izrez 7c: prorjeđivanje sub-pixel segmenata Unclassified kontura (gusto tessellirane CAD krivulje). Zadano
    /// ISKLJUČENO; svaka <c>CanvasView</c> instanca ima VLASTITI <c>SceneRenderer</c>, pa postavka vrijedi samo za
    /// pogled na kojem je upaljena (u XAML-u samo CAD pregled). Job, Single Part i Nesting lim je ne diraju.
    /// </summary>
    public bool DecimateSubPixel
    {
        get => (bool)GetValue(DecimateSubPixelProperty);
        set => SetValue(DecimateSubPixelProperty, value);
    }

    public static readonly DependencyProperty DecimateSubPixelProperty = DependencyProperty.Register(
        nameof(DecimateSubPixel), typeof(bool), typeof(CanvasView),
        new PropertyMetadata(false, (d, e) =>
        {
            var view = (CanvasView)d;
            view._renderer.DecimateSubPixel = (bool)e.NewValue;
            view.Canvas.Invalidate();
        }));

    /// <summary>
    /// Zatraži uklapanje scene (Zoom Extents) na SLJEDEĆEM crtanju. Koristi Single Part kad postaje
    /// vidljiv iz skrivenog stanja (scena je postavljena dok je canvas bio 0×0, pa fit treba pri prvoj
    /// stvarnoj veličini). Job to ne treba (canvas je uvijek vidljiv).
    /// </summary>
    /// <summary>
    /// Neobavezni davatelj pogleda za uklapanje: vraća <c>true</c> i središte/visinu (jedinice crteža) kad umjesto Zoom Extents treba
    /// prikazati zadani pogled (CAD: pogled iz datoteke). <c>false</c> = običan Zoom Extents.
    /// </summary>
    public delegate bool FitViewProvider(out double centerX, out double centerY, out double height);

    public FitViewProvider? FitView { get; set; }

    public void RequestFit()
    {
        _fitPending = true;
        Canvas.Invalidate();
    }

    private static void OnContextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var view = (CanvasView)d;
        view.Detach(e.OldValue as ICanvasHost);
        view.Attach(e.NewValue as ICanvasHost);
    }

    private void Attach(ICanvasHost? host)
    {
        if (host is not null)
        {
            // Change-driven invalidacija: canvas se recrtava SAMO kad viewport/simulacija to zatraže.
            host.Viewport.RedrawRequested += OnHostRedrawRequested;
            host.Simulation.RedrawRequested += OnHostRedrawRequested;
            host.Simulation.PropertyChanged += OnSimulationPropertyChanged;
            SyncTicker(host);
        }

        Bindings.Update(); // Context tek pristigao → osvježi x:Bind (komande/HUD/transport)
        Canvas.Invalidate();
    }

    private void Detach(ICanvasHost? host)
    {
        if (host is null)
        {
            return;
        }

        host.Viewport.RedrawRequested -= OnHostRedrawRequested;
        host.Simulation.RedrawRequested -= OnHostRedrawRequested;
        host.Simulation.PropertyChanged -= OnSimulationPropertyChanged;
    }

    private void OnHostRedrawRequested(object? sender, EventArgs e) => Canvas.Invalidate();

    private void OnSimulationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SimulationViewModel.IsPlaying) && Context is { } host)
        {
            SyncTicker(host);
        }
    }

    private void SyncTicker(ICanvasHost host)
    {
        if (host.Simulation.IsPlaying)
        {
            _simulationTicker.Start();
        }
        else
        {
            _simulationTicker.Stop();
        }
    }

    private void OnPaintSurface(object sender, SkiaPaintEventArgs e)
    {
        if (Context is not { } host)
        {
            return;
        }

        _dpiScale = Canvas.DpiScale;

        var viewport = host.Viewport;
        viewport.Camera.SetViewportSize(e.Width, e.Height);

        // ADR-035 2·C-3: fit se traži dok je canvas skriven (0×0). Uklapamo TEK sad — veličina je
        // zajamčeno stvarna (SetViewportSize gore). Direktno na kameri (bez RequestRedraw → bez re-entry).
        if (_fitPending)
        {
            _fitPending = false;
            var cx = 0.0;
            var cy = 0.0;
            var viewHeight = 0.0;
            var useView = FitView is { } provider && provider(out cx, out cy, out viewHeight);
            if (useView)
            {
                viewport.Camera.CenterOn(new Point2(cx, cy), viewport.Camera.ViewportHeight / viewHeight);
            }
            else
            {
                viewport.Camera.ZoomExtents(viewport.Scene.Bounds);
            }

            // BUG (viđeno u N2b-1 smokeu, pogađa i Single Part): kamera je NAMJEŠTENA, ali nitko o tome nije
            // obaviješten — `RedrawRequested` se namjerno ne okida usred paint-a (re-entry), a HUD mjerilo se
            // računa upravo na taj signal. Rezultat: traka je zadržala vrijednost izračunatu dok je canvas bio
            // 0×0, pa je na limu 2000 × 1000 mm pisalo „200 m".
            //
            // Javljamo TEK NAKON paint-a, preko dispatchera: nema re-entry, a `ZoomExtents()` je sada
            // idempotentan (veličina je već stvarna) i usput okida signal koji HUD-u treba.
            // Zadani pogled (CAD: pogled iz datoteke) NE smije se opet uklopiti na cijeli crtež — samo ponovno javi isto stanje kamere.
            if (useView)
            {
                DispatcherQueue.TryEnqueue(() => viewport.SetViewportSize(viewport.Camera.ViewportWidth, viewport.Camera.ViewportHeight));
            }
            else
            {
                DispatcherQueue.TryEnqueue(viewport.ZoomExtents);
            }
        }

        _renderer.Draw(
            e.Canvas, viewport.Camera, viewport.Scene,
            viewport.HighlightedContourId, viewport.IssueMarker,
            host.LastToolpath, host.Simulation.CurrentState);

        // ADR-020: viewport referenca (footprint + origin + dimenzije) — samo kad je uključena.
        // ADR-035 (2·C-3b1b): host.Reference je opcionalni override (Single Part: bbox dijela + nul-točka); null = default.
        if (ShowReference)
        {
            _renderer.DrawReference(e.Canvas, viewport.Camera, viewport.Scene, host.Reference);
        }
        else if (ShowOrigin)
        {
            _renderer.DrawOrigin(e.Canvas, viewport.Camera, new Point2(0.0, 0.0));
        }

    }

    private void OnPaintOverlay(object? sender, SkiaPaintEventArgs e)
    {
        if (Context is { } host)
        {
            DrawCrosshair(e, host);
        }
    }

    // ---------------------------------------------------------------- CAD pokazivač (AutoCAD stil)

    private Windows.Foundation.Point? _crosshair; // položaj pokazivača u DIP-ovima ili null kad je izvan canvasa
    private const double CrosshairArmDip = 28.35; // pola od 15 mm
    private bool _cursorHidden;
    private int _cursorDisplayCount; // zadnji brojač prikaza kursora (rezultat ShowCursor)

#pragma warning disable SYSLIB1054 // LibraryImport traži unsafe blokove u projektu; ovdje je samo jedan jednostavan poziv
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    private static extern int ShowCursor([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)] bool show);
#pragma warning restore SYSLIB1054

    // ShowCursor(false) na ovoj verziji Windowsa/WinUI-ja ne sakriva strelicu iznad XAML sadržaja, pa se dok je križ aktivan
    // sistemska strelica (OCR_NORMAL) zamjenjuje potpuno prozirnim pokazivačem, a pri izlasku/gubitku aktivnosti/zatvaranju
    // vraća iz postavki (SPI_SETCURSORS).
    private bool _systemArrowHidden;

#pragma warning disable SYSLIB1054
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    private static extern IntPtr CreateCursor(IntPtr hInst, int xHot, int yHot, int width, int height, byte[] andPlane, byte[] xorPlane);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SetSystemCursor(IntPtr hcur, uint id);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint param, IntPtr pv, uint winIni);
#pragma warning restore SYSLIB1054

    private void HideSystemArrow()
    {
        if (_systemArrowHidden)
        {
            return;
        }

        const int Size = 32;
        var and = new byte[Size * Size / 8];
        Array.Fill(and, (byte)0xFF); // AND=1, XOR=0 → pozadina ostaje nepromijenjena (prozirno)
        var cursor = CreateCursor(IntPtr.Zero, 0, 0, Size, Size, and, new byte[Size * Size / 8]);
        if (cursor != IntPtr.Zero && SetSystemCursor(cursor, 32512)) // OCR_NORMAL
        {
            _systemArrowHidden = true;
            AppDomain.CurrentDomain.ProcessExit -= OnProcessExitRestoreArrow;
            AppDomain.CurrentDomain.ProcessExit += OnProcessExitRestoreArrow;
        }
    }

    private void RestoreSystemArrow()
    {
        if (_systemArrowHidden)
        {
            _systemArrowHidden = false;
            SystemParametersInfo(0x0057, 0, IntPtr.Zero, 0); // SPI_SETCURSORS: ponovno učitaj korisnikove pokazivače
        }
    }

    private void OnProcessExitRestoreArrow(object? sender, EventArgs e) => RestoreSystemArrow();

    private bool IsCadHost => Context is ICanvasPointerHandler;

    private void HideSystemCursor()
    {
        if (!IsCadHost)
        {
            return;
        }

        HideSystemArrow();

        // ShowCursor je brojač po niti i netko drugi (fokus, kartica, dijalog) ga može pomaknuti: pri svakom pomaku miša brojač se
        // normalizira na točno „sakriven” (-1), pa se strelica ne pojavi uz križ.
        _cursorHidden = true;
        var count = ShowCursor(true);
        while (count < 0)
        {
            count = ShowCursor(true);
        }

        count = ShowCursor(false);
        while (count >= 0)
        {
            count = ShowCursor(false);
        }

        _cursorDisplayCount = count;
    }

    /// <summary>
    /// Vraća sistemsku strelicu i briše križ (prozor je izgubio aktivnost, otvoren je dijalog ili traje spremanje): događaj „pokazivač je izašao”
    /// tada ne stiže pa bi strelica ostala sakrivena. Križ se vraća čim se miš ponovno pomakne iznad crteža.
    /// </summary>
    public void ReleaseSystemCursor()
    {
        RestoreSystemCursor();
        if (_crosshair is not null)
        {
            _crosshair = null;
            Canvas.InvalidateOverlay();
        }
    }

    private void RestoreSystemCursor()
    {
        RestoreSystemArrow();
        if (_cursorHidden)
        {
            _cursorHidden = false;
            var count = ShowCursor(true);
            while (count < 0)
            {
                count = ShowCursor(true);
            }

            _cursorDisplayCount = count;
        }
    }

    /// <summary>Dva ukrižena pravca preko cijelog canvasa s pickboxom u sredini; pri odabiru objekata samo pickbox.</summary>
    private void DrawCrosshair(SkiaPaintEventArgs e, ICanvasHost host)
    {
        if (!IsCadHost || _crosshair is not { } pos)
        {
            return;
        }

        var x = (float)(pos.X * _dpiScale);
        var y = (float)(pos.Y * _dpiScale);
        var half = (float)(5.0 * _dpiScale);
        var picking = host is Inostvor.ViewModels.Cad.CadViewerViewModel { IsPickingObjects: true };
        using var paint = new SkiaSharp.SKPaint
        {
            Color = new SkiaSharp.SKColor(235, 235, 235),
            Style = SkiaSharp.SKPaintStyle.Stroke,
            StrokeWidth = 1f,
            IsAntialias = false,
        };

        if (!picking)
        {
            var arm = (float)(CrosshairArmDip * _dpiScale); // križ je ~15 mm (96 DIP = 25,4 mm), ne preko cijelog canvasa
            e.Canvas.DrawLine(x - arm, y, x + arm, y, paint);
            e.Canvas.DrawLine(x, y - arm, x, y + arm, paint);
        }

        e.Canvas.DrawRect(x - half, y - half, 2 * half, 2 * half, paint);
    }

    private void UpdateCrosshair(PointerRoutedEventArgs e)
    {
        if (!IsCadHost)
        {
            return;
        }

        _crosshair = e.GetCurrentPoint(Canvas).Position;
        HideSystemCursor();
        Canvas.InvalidateOverlay();
    }

    private void OnCanvasPointerEntered(object sender, PointerRoutedEventArgs e) => UpdateCrosshair(e);

    /// <summary>
    /// Nalaz 9.2: toggle širine kerfa. Piše u zajedničko stanje i javlja ga SVIM instancama, pa Job i Single
    /// Part ostaju usklađeni bez obzira na to u kojem je modu prebačen.
    /// </summary>
    private void OnKerfToggle(object sender, RoutedEventArgs e)
    {
        _showKerfWidth = KerfToggle.IsChecked == true;
        KerfWidthChanged?.Invoke(null, EventArgs.Empty); // uključuje i ovu instancu
    }

    private void OnKerfWidthChanged(object? sender, EventArgs e) => ApplyKerfWidth();

    /// <summary>
    /// Preslika zajedničkog stanja u OVU instancu. `IsChecked` se postavlja programatski, što NE okida
    /// <c>Click</c> (za razliku od Checked/Unchecked), pa nema povratne petlje.
    /// </summary>
    private void ApplyKerfWidth()
    {
        KerfToggle.IsChecked = _showKerfWidth;
        _renderer.ShowKerfWidth = _showKerfWidth;
        Canvas.Invalidate();
    }

    private void OnCanvasWheel(object sender, PointerRoutedEventArgs e)
    {
        if (Context is not { } host)
        {
            return;
        }

        var point = e.GetCurrentPoint(Canvas);
        var factor = point.Properties.MouseWheelDelta > 0 ? 1.2 : 1.0 / 1.2;
        host.Viewport.ZoomAt(ToPixels(point.Position), factor);
        e.Handled = true;
    }

    private void OnCanvasPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(Canvas);
        if (point.Properties.IsMiddleButtonPressed || point.Properties.IsRightButtonPressed)
        {
            _isPanning = true;
            _panWasRight = point.Properties.IsRightButtonPressed;
            _panStart = point.Position;
            _lastPointerPosition = point.Position;
            Canvas.CapturePointer(e.Pointer);
            e.Handled = true;
            return;
        }

        // N2b-2: LIJEVA tipka. Pan je na srednjoj i desnoj, pa ovdje nema arbitraže. Gestu dobiva host samo
        // ako je implementirao `ICanvasPointerHandler` — Job i Single Part nisu, pa se za njih ništa ne mijenja.
        if (point.Properties.IsLeftButtonPressed
            && Context is ICanvasPointerHandler handler
            && Context is { } ctx)
        {
            // Ctrl ide hostu za višestruki odabir; host bez potrebe za njim (Nesting) dobiva staru metodu.
            var ctrl = e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Control);
            var shift = e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Shift);
            if (handler.PointerPressed(ToWorld(ctx, point.Position), ctrl, shift))
            {
                _isCanvasGesture = true;
                Canvas.CapturePointer(e.Pointer);
                e.Handled = true;
            }
        }
    }

    /// <summary>Piksel pointera → svjetske koordinate (mm). Pointer je u DIP-ovima, kamera u pikselima.</summary>
    private Point2 ToWorld(ICanvasHost host, Windows.Foundation.Point position)
        => host.Viewport.Camera.ScreenToWorld(ToPixels(position));

    private void OnCanvasPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        UpdateCrosshair(e);

        // E2: koordinate pokazivača samo za hostove koji ih traže (CAD pregled); Job, Single Part i Nesting ne implementiraju
        // ICanvasHoverHandler pa se za njih ništa ne mijenja. Poziva se i tijekom geste, prije svih ostalih grana.
        if (Context is ICanvasHoverHandler hover && Context is { } hoverHost)
        {
            if (Context is Inostvor.ViewModels.Cad.CadViewerViewModel cadHost)
            {
                cadHost.TemporaryOrtho = e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Control); // privremeni ORTHO dok se drži Ctrl
            }

            hover.PointerHovered(ToWorld(hoverHost, e.GetCurrentPoint(Canvas).Position));
        }

        if (_isCanvasGesture && Context is ICanvasPointerHandler dragHandler && Context is { } dragCtx)
        {
            dragHandler.PointerMoved(ToWorld(dragCtx, e.GetCurrentPoint(Canvas).Position));
            e.Handled = true;
            return;
        }

        if (!_isPanning || Context is not { } host)
        {
            return;
        }

        var position = e.GetCurrentPoint(Canvas).Position;
        if (_panWasRight && host is ICanvasPointerHandler)
        {
            return; // CAD: desni miš je samo Enter/izbornik, nikad pan (srednja tipka panira)
        }

        host.Viewport.Pan(
            (position.X - _lastPointerPosition.X) * _dpiScale,
            (position.Y - _lastPointerPosition.Y) * _dpiScale);
        _lastPointerPosition = position;
        e.Handled = true;
    }

    /// <summary>E2: pokazivač je napustio canvas — koordinate se brišu (samo za hostove s <see cref="ICanvasHoverHandler"/>).</summary>
    private void OnCanvasPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _crosshair = null;
        RestoreSystemCursor();
        Canvas.InvalidateOverlay();
        if (Context is ICanvasHoverHandler hover)
        {
            hover.PointerHovered(null);
        }
    }

    private void OnCanvasPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_isCanvasGesture)
        {
            _isCanvasGesture = false;
            if (Context is ICanvasPointerHandler handler && Context is { } ctx)
            {
                handler.PointerReleased(ToWorld(ctx, e.GetCurrentPoint(Canvas).Position));
            }

            Canvas.ReleasePointerCapture(e.Pointer);
            e.Handled = true;
            return;
        }

        if (_isPanning)
        {
            _isPanning = false;
            Canvas.ReleasePointerCapture(e.Pointer);
            e.Handled = true;

            var position = e.GetCurrentPoint(Canvas).Position;
            var dx = position.X - _panStart.X;
            var dy = position.Y - _panStart.Y;
            if (_panWasRight
                && (dx * dx) + (dy * dy) <= ClickSlopDip * ClickSlopDip
                && Context is { } menuCtx)
            {
                ContextMenuRequested?.Invoke(
                    this, new CanvasContextMenuEventArgs(
                        ToWorld(menuCtx, position), position,
                        e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Shift)
                        || e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Control)));
            }

            _panWasRight = false;
        }
    }

    /// <summary>
    /// Desni KLIK (bez povlačenja) na canvasu. Namjerno CLR događaj, a ne metoda na <c>ICanvasPointerHandler</c>:
    /// izbornik je XAML i pripada prozoru koji već drži komande, a <see cref="CanvasView"/> ostaje neutralan —
    /// Job i Single Part se ne pretplaćuju, pa se za njih doslovno ništa ne mijenja.
    /// </summary>
    public event EventHandler<CanvasContextMenuEventArgs>? ContextMenuRequested;

    private void OnSpeedChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Context is { } host)
        {
            host.Simulation.SpeedMultiplier = SpeedBox.SelectedIndex switch
            {
                0 => 0.5, 1 => 1.0, 2 => 2.0, 3 => 5.0, _ => 10.0,
            };
        }
    }

    /// <summary>
    /// x:Bind funkcija: bool → Visibility. WinUI x:Bind ne radi implicitnu konverziju, pa je ovo
    /// najčišći put bez IValueConvertera. NIJE static: x:Bind generira instancni poziv.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance", "CA1822:Mark members as static",
        Justification = "Ne smije biti static — generirani x:Bind kod je zove instancno (this.BoolToVisibility).")]
    public Visibility BoolToVisibility(bool value)
        => value ? Visibility.Visible : Visibility.Collapsed;

    private Point2 ToPixels(Windows.Foundation.Point dip) => new(dip.X * _dpiScale, dip.Y * _dpiScale);
}

/// <summary>
/// Gdje je operater desno kliknuo: u koordinatama modela (mm) za pogađanje komada, i u DIP-ovima canvasa
/// za smještanje izbornika. Oba su potrebna — izbornik se otvara na pikselu, a pogađa se u milimetrima.
/// </summary>
public sealed class CanvasContextMenuEventArgs : EventArgs
{
    public CanvasContextMenuEventArgs(Point2 world, Windows.Foundation.Point position, bool shift = false)
    {
        World = world;
        Position = position;
        Shift = shift;
    }

    /// <summary>Shift ILI Ctrl je bio pritisnut pri desnom kliku (CAD: izbornik object snapa; oba rade isto da se pri crtanju manje griješi).</summary>
    public bool Shift { get; }

    /// <summary>Točka u koordinatama modela [mm].</summary>
    public Point2 World { get; }

    /// <summary>Točka u DIP-ovima, relativno na canvas — za <c>FlyoutShowOptions.Position</c>.</summary>
    public Windows.Foundation.Point Position { get; }
}
