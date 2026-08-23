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
    private Windows.Foundation.Point _lastPointerPosition;
    private double _dpiScale = 1.0; // Skia crta u fizičkim pikselima, pointer eventi su u DIP-ovima
    private bool _fitPending;        // uklopi scenu na sljedećem crtanju (kad canvas ima STVARNU veličinu)

    public CanvasView()
    {
        InitializeComponent();

        // Ticker reprodukcije: aktivan ISKLJUČIVO dok simulacija igra (bez praznog hoda).
        _simulationTicker = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _simulationTicker.Tick += (_, _) => Context?.Simulation.Advance(0.033);

        Unloaded += (_, _) =>
        {
            _simulationTicker.Stop();
            Detach(Context);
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
    /// Zatraži uklapanje scene (Zoom Extents) na SLJEDEĆEM crtanju. Koristi Single Part kad postaje
    /// vidljiv iz skrivenog stanja (scena je postavljena dok je canvas bio 0×0, pa fit treba pri prvoj
    /// stvarnoj veličini). Job to ne treba (canvas je uvijek vidljiv).
    /// </summary>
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
            viewport.Camera.ZoomExtents(viewport.Scene.Bounds);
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
            _lastPointerPosition = point.Position;
            Canvas.CapturePointer(e.Pointer);
            e.Handled = true;
        }
    }

    private void OnCanvasPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isPanning || Context is not { } host)
        {
            return;
        }

        var position = e.GetCurrentPoint(Canvas).Position;
        host.Viewport.Pan(
            (position.X - _lastPointerPosition.X) * _dpiScale,
            (position.Y - _lastPointerPosition.Y) * _dpiScale);
        _lastPointerPosition = position;
        e.Handled = true;
    }

    private void OnCanvasPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_isPanning)
        {
            _isPanning = false;
            Canvas.ReleasePointerCapture(e.Pointer);
            e.Handled = true;
        }
    }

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
