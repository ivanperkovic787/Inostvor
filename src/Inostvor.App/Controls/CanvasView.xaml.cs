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
    private readonly SceneRenderer _renderer = new() { DeferDynamicOverlays = true };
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

    /// <summary>Korisničke boje elemenata prikaza (GRID, okviri odabira, pregled, gripovi) i križića. CAD mode ih postavlja iz Opcija.</summary>
    public void ApplyElementColors(Inostvor.Rendering.Skia.SceneElementColors? colors, Windows.UI.Color? crosshair)
    {
        _renderer.ElementColors = colors;
        var brush = new Microsoft.UI.Xaml.Media.SolidColorBrush(crosshair ?? Windows.UI.Color.FromArgb(255, 0xEB, 0xEB, 0xEB));
        CrossH.Stroke = brush;
        CrossV.Stroke = brush;
        PickBox.Stroke = brush;
        Canvas.Invalidate();
    }

    /// <summary>JOB prikaz: pozadina platna te ispuna i rub lima (0xRRGGBB).</summary>
    public void ApplyJobColors(int background, int sheetFill, int sheetEdge)
    {
        BackgroundRgb = background;
        _renderer.SetSheetColors(sheetFill, sheetEdge);
        Canvas.Invalidate();
    }

    /// <summary>Boja podloge kao 0xRRGGBB; negativno = zadana podloga aplikacije. CAD mode ju postavlja iz Opcija (zadano crna).</summary>
    public int BackgroundRgb
    {
        get => (int)GetValue(BackgroundRgbProperty);
        set => SetValue(BackgroundRgbProperty, value);
    }

    public static readonly DependencyProperty BackgroundRgbProperty = DependencyProperty.Register(
        nameof(BackgroundRgb), typeof(int), typeof(CanvasView),
        new PropertyMetadata(-1, (d, e) =>
        {
            var view = (CanvasView)d;
            var rgb = (int)e.NewValue;
            view._renderer.BackgroundOverride = rgb < 0
                ? null
                : new SkiaSharp.SKColor((byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF));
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

    private Inostvor.ViewModels.Cad.CadTextEditRequest? _textEdit;

    /// <summary>Uređivanje teksta završeno (potvrda ili odustajanje); domaćin vraća tipkovnicu u naredbeni redak.</summary>
    public event EventHandler? TextEditClosed;

    /// <summary>DDEDIT: polje za unos postavlja preko teksta (u okviru njegovih granica); klik u polje postavlja kursor na slovo.</summary>
    public void BeginTextEdit(Inostvor.ViewModels.Cad.CadTextEditRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Context is not { } host)
        {
            request.Complete(null);
            return;
        }

        FinishTextEdit(commit: true);
        var camera = host.Viewport.Camera;
        var a = camera.WorldToScreen(new Point2(request.Bounds.MinX, request.Bounds.MaxY));
        var b = camera.WorldToScreen(new Point2(request.Bounds.MaxX, request.Bounds.MinY));
        var left = Math.Min(a.X, b.X) / _dpiScale;
        var top = Math.Min(a.Y, b.Y) / _dpiScale;
        var width = Math.Abs(b.X - a.X) / _dpiScale;
        var height = Math.Abs(b.Y - a.Y) / _dpiScale;
        _textEdit = request;
        TextEditBox.AcceptsReturn = request.Multiline;
        TextEditBox.TextWrapping = request.Multiline ? TextWrapping.Wrap : TextWrapping.NoWrap;
        // Prijelomi redaka se normaliziraju (\r\n i \r → \n) prije pretvorbe u \r, inače \r\n daje prazan red između svakog retka.
        TextEditBox.Text = request.Content.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace("\n", "\r", StringComparison.Ordinal);
        TextEditBox.FontFamily = request.Family.Length > 0 ? new Microsoft.UI.Xaml.Media.FontFamily(request.Family) : new Microsoft.UI.Xaml.Media.FontFamily("Segoe UI");
        TextEditBox.FontSize = 32; // stalna veličina slova, ne ovisi o zumu
        // Veličina polja ne prati zoom i prilagođena je sadržaju: širina 320–700, visina prema broju redaka (najviše 420), bez rezanja.
        var lineCount = Math.Max(1, TextEditBox.Text.Split('\r').Length);
        var lineHeight = (TextEditBox.FontSize * 1.45) + 2;
        var longest = TextEditBox.Text.Split('\r').Max(l => l.Length);
        var boxWidth = Math.Clamp((longest * TextEditBox.FontSize * 0.65) + 60, 760, 1300); // širina prema najdužem retku, ne prema zumu
        var boxMinHeight = Math.Clamp((lineCount * lineHeight) + 28, 90, 700);
        TextEditBox.Width = boxWidth;
        TextEditBox.MinHeight = boxMinHeight;
        TextEditBox.MaxHeight = 700;
        var centerX = left + (width / 2.0);
        var centerY = top + (height / 2.0);
        var maxLeft = Math.Max(0, (ActualWidth > 0 ? ActualWidth : 1000) - boxWidth - 4);
        var maxTop = Math.Max(0, (ActualHeight > 0 ? ActualHeight : 800) - boxMinHeight - 24);
        Microsoft.UI.Xaml.Controls.Canvas.SetLeft(TextEditFrame, Math.Clamp(centerX - (boxWidth / 2.0), 0, maxLeft));
        Microsoft.UI.Xaml.Controls.Canvas.SetTop(TextEditFrame, Math.Clamp(centerY - (boxMinHeight / 2.0), 0, maxTop));
        TextEditFrame.Visibility = Visibility.Visible;
        _textEditShown = Environment.TickCount64;

        // Fokus se traži odgođeno (nakon što završi obrada klika na crtežu), inače ga preuzme naredbeni redak i polje odmah nestane.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (_textEdit is not null)
            {
                _ = TextEditBox.Focus(FocusState.Programmatic);
                TextEditBox.SelectionStart = TextEditBox.Text.Length; // kursor na kraj; klik u polje ga postavlja na željeno slovo
            }
        });
    }

    /// <summary>Polje za uređivanje teksta na crtežu je otvoreno (naredbeni redak tada ne smije preuzeti fokus).</summary>
    public bool IsTextEditing => _textEdit is not null;

    /// <summary>Događaj potječe iz polja za uređivanje teksta (klik u polje ne smije oteti fokus).</summary>
    public bool IsTextEditorSource(object? source)
    {
        for (var node = source as DependencyObject; node is not null; node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node))
        {
            if (ReferenceEquals(node, TextEditFrame))
            {
                return true;
            }
        }

        return false;
    }

    private long _textEditShown;

    private void FinishTextEdit(bool commit)
    {
        if (_textEdit is not { } request)
        {
            return;
        }

        _textEdit = null;
        var text = TextEditBox.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        TextEditFrame.Visibility = Visibility.Collapsed;
        request.Complete(commit ? text : null);
        TextEditClosed?.Invoke(this, EventArgs.Empty);
    }

    // Polje za uređivanje teksta može se pomaknuti: Ctrl + povlačenje mišem ili Alt + strelice (korak 24 px).
    private bool _textEditDragging;
    private Windows.Foundation.Point _textEditDragStart;
    private double _textEditDragLeft;
    private double _textEditDragTop;

    private static bool IsDown(Windows.System.VirtualKey key)
        => Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void OnTextEditGripPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        _textEditDragging = true;
        _textEditDragStart = e.GetCurrentPoint(TextEditLayer).Position;
        _textEditDragLeft = Microsoft.UI.Xaml.Controls.Canvas.GetLeft(TextEditFrame);
        _textEditDragTop = Microsoft.UI.Xaml.Controls.Canvas.GetTop(TextEditFrame);
        _ = TextEditGrip.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnTextEditGripMoved(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (!_textEditDragging)
        {
            return;
        }

        var p = e.GetCurrentPoint(TextEditLayer).Position;
        Microsoft.UI.Xaml.Controls.Canvas.SetLeft(TextEditFrame, _textEditDragLeft + (p.X - _textEditDragStart.X));
        Microsoft.UI.Xaml.Controls.Canvas.SetTop(TextEditFrame, _textEditDragTop + (p.Y - _textEditDragStart.Y));
        e.Handled = true;
    }

    private void OnTextEditGripReleased(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (!_textEditDragging)
        {
            return;
        }

        _textEditDragging = false;
        TextEditGrip.ReleasePointerCapture(e.Pointer);
        _ = TextEditBox.Focus(FocusState.Programmatic);
        e.Handled = true;
    }

    private bool NudgeTextEdit(Windows.System.VirtualKey key)
    {
        const double step = 24;
        var dx = key == Windows.System.VirtualKey.Left ? -step : key == Windows.System.VirtualKey.Right ? step : 0.0;
        var dy = key == Windows.System.VirtualKey.Up ? -step : key == Windows.System.VirtualKey.Down ? step : 0.0;
        if (dx == 0.0 && dy == 0.0)
        {
            return false;
        }

        Microsoft.UI.Xaml.Controls.Canvas.SetLeft(TextEditFrame, Microsoft.UI.Xaml.Controls.Canvas.GetLeft(TextEditFrame) + dx);
        Microsoft.UI.Xaml.Controls.Canvas.SetTop(TextEditFrame, Microsoft.UI.Xaml.Controls.Canvas.GetTop(TextEditFrame) + dy);
        return true;
    }

    private void OnTextEditKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (IsDown(Windows.System.VirtualKey.Menu) && NudgeTextEdit(e.Key))
        {
            e.Handled = true;
            return;
        }

        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            FinishTextEdit(commit: false);
            e.Handled = true;
        }
        else if (e.Key == Windows.System.VirtualKey.Enter)
        {
            var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            if (_textEdit is { Multiline: false } || ctrl)
            {
                FinishTextEdit(commit: true);
                e.Handled = true;
            }
        }
    }

    private void OnTextEditLostFocus(object sender, RoutedEventArgs e)
    {
        if (_textEdit is null || _textEditDragging)
        {
            return;
        }

        // Fokus izgubljen odmah nakon otvaranja (klik na crtežu još traje) nije odluka korisnika: polje ga ponovno traži.
        if (Environment.TickCount64 - _textEditShown < 500)
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (_textEdit is not null)
                {
                    _ = TextEditBox.Focus(FocusState.Programmatic);
                }
            });
            return;
        }

        FinishTextEdit(commit: true);
    }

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

            // Prekidač putanje postoji samo uz Nesting lim.
            if (host is NestingSheetHost nesting)
            {
                nesting.Nesting.PropertyChanged += OnNestingPathPropertyChanged;
            }

            SyncPathToggle(host);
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
        if (host is NestingSheetHost nesting)
        {
            nesting.Nesting.PropertyChanged -= OnNestingPathPropertyChanged;
        }

        PathToggle.Visibility = Visibility.Collapsed;
        CreatePathButton.Visibility = Visibility.Collapsed;
        UnplacedBanner.Visibility = Visibility.Collapsed;
    }

    // Single Part: oko samo skriva crtanje putanje (simulacija i G-kod ostaju netaknuti). Statično kao i Kerf.
    private static bool s_singlePartPathShown = true;

    private static Inostvor.Core.Model.Toolpath.ToolpathProgram? PathOf(ICanvasHost host)
        => host is SinglePartHost && !s_singlePartPathShown ? null : host.LastToolpath;

    private void OnSelectedClick(object sender, RoutedEventArgs e)
    {
        if (Context is SinglePartHost singlePart)
        {
            singlePart.ArmZoomWindowIfNoSelection();
        }
    }

    private void OnCreatePathClick(object sender, RoutedEventArgs e)
    {
        if (Context is not NestingSheetHost nesting || !nesting.Nesting.CreatePathCommand.CanExecute(null))
        {
            return;
        }

        // „Kojom metodom?" — tri ikone iste kao u grupi Rezanje; izbor primijeni redoslijed pa izradi putanju.
        var vm = nesting.Nesting;
        var flyout = new Flyout();
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = "Kojom metodom?", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        (string Id, string Tip, string IconXaml)[] methods =
        [
            ("row-by-row", "Red po red", CutOrderIconRows),
            ("zig-zag", "Cik-cak", CutOrderIconZigZag),
            ("nearest-neighbor", "Najbliža pozicija", CutOrderIconNearest),
        ];
        foreach (var (id, tip, iconXaml) in methods)
        {
            var button = new Button
            {
                Width = 44,
                Height = 40,
                Padding = new Thickness(0),
                Content = (UIElement)Microsoft.UI.Xaml.Markup.XamlReader.Load(iconXaml),
            };
            ToolTipService.SetToolTip(button, tip);
            var captured = id;
            button.Click += (_, _) =>
            {
                flyout.Hide();
                vm.CreatePathWith(captured);
            };
            row.Children.Add(button);
        }

        panel.Children.Add(row);
        flyout.Content = panel;
        flyout.ShowAt(CreatePathButton);
    }

    private const string CutOrderIconNs = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"";

    private const string CutOrderIconRows =
        "<Viewbox " + CutOrderIconNs + " Width=\"20\" Height=\"20\"><Canvas Width=\"16\" Height=\"16\">"
        + "<Path Data=\"M2,3 H13 M2,8 H13 M2,13 H13\" Stroke=\"{ThemeResource TextFillColorPrimaryBrush}\" StrokeThickness=\"1.3\" StrokeStartLineCap=\"Round\" />"
        + "<Path Data=\"M11,1.2 L13.2,3 L11,4.8 M11,6.2 L13.2,8 L11,9.8 M11,11.2 L13.2,13 L11,14.8\" Stroke=\"#FFA73B\" StrokeThickness=\"1.5\" StrokeLineJoin=\"Round\" />"
        + "</Canvas></Viewbox>";

    private const string CutOrderIconZigZag =
        "<Viewbox " + CutOrderIconNs + " Width=\"20\" Height=\"20\"><Canvas Width=\"16\" Height=\"16\">"
        + "<Path Data=\"M2,13 H13 L2,8 H13 L2,3 H12\" Stroke=\"{ThemeResource TextFillColorPrimaryBrush}\" StrokeThickness=\"1.3\" StrokeLineJoin=\"Round\" />"
        + "<Path Data=\"M10.6,1.2 L13,3 L10.6,4.8\" Stroke=\"#FFA73B\" StrokeThickness=\"1.6\" StrokeLineJoin=\"Round\" />"
        + "</Canvas></Viewbox>";

    private const string CutOrderIconNearest =
        "<Viewbox " + CutOrderIconNs + " Width=\"20\" Height=\"20\"><Canvas Width=\"16\" Height=\"16\">"
        + "<Path Data=\"M3.4,12 L8,4.8 L12.6,10\" Stroke=\"{ThemeResource TextFillColorPrimaryBrush}\" StrokeThickness=\"1.2\" StrokeDashArray=\"2 1.2\" />"
        + "<Ellipse Canvas.Left=\"1.4\" Canvas.Top=\"10\" Width=\"4\" Height=\"4\" Fill=\"#FFA73B\" />"
        + "<Ellipse Canvas.Left=\"6\" Canvas.Top=\"2.8\" Width=\"4\" Height=\"4\" Fill=\"#FFA73B\" />"
        + "<Ellipse Canvas.Left=\"10.6\" Canvas.Top=\"8\" Width=\"4\" Height=\"4\" Fill=\"#FFA73B\" />"
        + "</Canvas></Viewbox>";

    private void OnNestingPathPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(NestingViewModel.IsPathVisible) or nameof(NestingViewModel.CanTogglePath)
            or nameof(NestingViewModel.PathToggleReason) or nameof(NestingViewModel.UnplacedWarning) && Context is { } host)
        {
            SyncPathToggle(host);
        }
    }

    private void SyncPathToggle(ICanvasHost host)
    {
        UnplacedBanner.Visibility = Visibility.Collapsed;
        if (host is SinglePartHost)
        {
            CreatePathButton.Visibility = Visibility.Collapsed;
            PathToggle.Visibility = Visibility.Visible;
            PathToggle.IsEnabled = true;
            PathToggle.IsChecked = s_singlePartPathShown;
            ToolTipService.SetToolTip(PathToggle, "Prikaži/sakrij putanju reza");
            return;
        }

        if (host is not NestingSheetHost nesting)
        {
            PathToggle.Visibility = Visibility.Collapsed;
            CreatePathButton.Visibility = Visibility.Collapsed;
            return;
        }

        var vm = nesting.Nesting;
        if (vm.UnplacedWarning.Length > 0)
        {
            UnplacedBanner.Visibility = Visibility.Visible;
            UnplacedText.Text = vm.UnplacedWarning;
            ToolTipService.SetToolTip(UnplacedBanner, vm.UnplacedDetails);
        }

        CreatePathButton.Visibility = Visibility.Visible;
        CreatePathButton.IsEnabled = vm.CanTogglePath;
        ToolTipService.SetToolTip(CreatePathButton, vm.CanTogglePath ? "Izradi putanju reza lima i prikaži je" : vm.PathToggleReason);
        PathToggle.Visibility = Visibility.Visible;
        PathToggle.IsChecked = vm.IsPathVisible && vm.CanTogglePath;
        PathToggle.IsEnabled = vm.CanTogglePath;
        ToolTipService.SetToolTip(PathToggle, vm.CanTogglePath ? "Prikaži/sakrij putanju reza na limu" : vm.PathToggleReason);
    }

    private void OnPathToggleClick(object sender, RoutedEventArgs e)
    {
        if (Context is SinglePartHost)
        {
            s_singlePartPathShown = PathToggle.IsChecked == true;
            Canvas.Invalidate();
            return;
        }

        if (Context is NestingSheetHost nesting && nesting.Nesting.CanTogglePath)
        {
            nesting.Nesting.IsPathVisible = PathToggle.IsChecked == true;
        }
    }

    // Stanje zadnjeg punog crtanja podloge: ako se pri novom zahtjevu promijenilo samo prolazno (gumena linija, osnap, gripovi…),
    // ponovno se crta samo preklop iznad predmemorirane scene (puno crtanje velikog crteža traje desetke ms po pomaku miša).
    private Inostvor.Rendering.Scene.RenderScene? _paintedScene;
    private Inostvor.Kernel.Primitives.Point2 _paintedCenter;
    private double _paintedScale;
    private int _paintedQuarterTurns;
    private double _paintedWidth;
    private double _paintedHeight;
    private int _paintedHighlight;
    private Point2? _paintedIssue;
    private object? _paintedToolpath;
    private object? _paintedSimulation;

    private void OnHostRedrawRequested(object? sender, EventArgs e)
    {
        if (Context is { } host && _paintedScene is not null)
        {
            var viewport = host.Viewport;
            var camera = viewport.Camera;
            if (viewport.Scene.SameBaseAs(_paintedScene)
                && camera.Center.Equals(_paintedCenter)
                && camera.Scale == _paintedScale
                && camera.QuarterTurns == _paintedQuarterTurns
                && camera.ViewportWidth == _paintedWidth
                && camera.ViewportHeight == _paintedHeight
                && viewport.HighlightedContourId == _paintedHighlight
                && Nullable.Equals(viewport.IssueMarker, _paintedIssue)
                && ReferenceEquals(PathOf(host), _paintedToolpath)
                && Equals(host.Simulation.CurrentState, _paintedSimulation)
                && !_fitPending)
            {
                Canvas.InvalidateOverlay();
                return;
            }
        }

        Canvas.Invalidate();
    }

    private void OnPaintOverlay(object sender, SkiaPaintEventArgs e)
    {
        if (Context is not { } host)
        {
            return;
        }

        _renderer.DrawDynamicOverlays(e.Canvas, host.Viewport.Camera, host.Viewport.Scene);
    }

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
            PathOf(host), host.Simulation.CurrentState);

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

        _paintedScene = viewport.Scene;
        _paintedCenter = viewport.Camera.Center;
        _paintedScale = viewport.Camera.Scale;
        _paintedQuarterTurns = viewport.Camera.QuarterTurns;
        _paintedWidth = viewport.Camera.ViewportWidth;
        _paintedHeight = viewport.Camera.ViewportHeight;
        _paintedHighlight = viewport.HighlightedContourId;
        _paintedIssue = viewport.IssueMarker;
        _paintedToolpath = PathOf(host);
        _paintedSimulation = host.Simulation.CurrentState;

        PlaceCrosshair(); // stanje odabira objekata moglo se promijeniti bez pomaka miša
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

    private bool IsCadHost => Context is ICanvasPointerHandler;

    private void HideSystemCursor()
    {
        if (!IsCadHost)
        {
            return;
        }

        // ShowCursor je brojač po niti i netko drugi (fokus, kartica, dijalog) ga može pomaknuti: pri svakom pomaku miša brojač se
        // normalizira na točno „sakriven” (-1), pa se strelica ne pojavi uz križ.
        _cursorHidden = true;
        CursorBlanker.Engage();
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
            PlaceCrosshair();
        }
    }

    private void RestoreSystemCursor()
    {
        CursorBlanker.Release();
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

    /// <summary>
    /// Postavlja XAML sloj križa: dva ukrižena pravca (~15 mm) s pickboxom u sredini; pri odabiru objekata samo pickbox. Pomak miša samo pomiče oblike,
    /// pa se slika scene ne crta i ne prenosi iznova (brzina ne ovisi o složenosti crteža).
    /// </summary>
    private void PlaceCrosshair()
    {
        if (!IsCadHost || _crosshair is not { } pos)
        {
            CrosshairLayer.Visibility = Visibility.Collapsed;
            return;
        }

        var x = Math.Floor(pos.X) + 0.5; // pola piksela: oštra linija debljine 1
        var y = Math.Floor(pos.Y) + 0.5;
        const double Half = 5.0;
        var picking = Context is Inostvor.ViewModels.Cad.CadViewerViewModel { IsPickingObjects: true };

        if (Context is Inostvor.ViewModels.Cad.CadViewerViewModel { IsPanMode: true })
        {
            CrossH.Visibility = Visibility.Collapsed;
            CrossV.Visibility = Visibility.Collapsed;
            PickBox.Visibility = Visibility.Collapsed;
            ShowHandIcon(x, y, _isPanning);
            CrosshairLayer.Visibility = Visibility.Visible;
            return;
        }

        if (_handIcon is not null)
        {
            _handIcon.Visibility = Visibility.Collapsed;
        }

        PickBox.Visibility = Visibility.Visible;
        var lines = picking ? Visibility.Collapsed : Visibility.Visible;
        CrossH.Visibility = lines;
        CrossV.Visibility = lines;
        CrossH.X1 = x - CrosshairArmDip;
        CrossH.X2 = x + CrosshairArmDip;
        CrossH.Y1 = y;
        CrossH.Y2 = y;
        CrossV.X1 = x;
        CrossV.X2 = x;
        CrossV.Y1 = y - CrosshairArmDip;
        CrossV.Y2 = y + CrosshairArmDip;
        Microsoft.UI.Xaml.Controls.Canvas.SetLeft(PickBox, x - Half);
        Microsoft.UI.Xaml.Controls.Canvas.SetTop(PickBox, y - Half);
        CrosshairLayer.Visibility = Visibility.Visible;
    }

    private void UpdateCrosshair(PointerRoutedEventArgs e)
    {
        if (!IsCadHost)
        {
            return;
        }

        _crosshair = e.GetCurrentPoint(Canvas).Position;
        HideSystemCursor();
        PlaceCrosshair();
    }

    // PAN: vlastiti pokazivač — otvorena šaka (dlan), a dok se povlači zatvorena. Crta se u istom sloju kao križ.
    private Microsoft.UI.Xaml.Shapes.Path? _handIcon;

    /// <summary>Zaobljeni pravokutnik (WinUI RectangleGeometry nema polumjer): luk u svakom kutu.</summary>
    private static Microsoft.UI.Xaml.Media.PathGeometry HandRect(double x, double y, double w, double h, double r, double angle = 0)
    {
        r = Math.Min(r, Math.Min(w, h) / 2);
        var size = new Windows.Foundation.Size(r, r);
        var figure = new Microsoft.UI.Xaml.Media.PathFigure { StartPoint = new Windows.Foundation.Point(x + r, y), IsClosed = true };

        void Line(double px, double py)
            => figure.Segments.Add(new Microsoft.UI.Xaml.Media.LineSegment { Point = new Windows.Foundation.Point(px, py) });

        void Arc(double px, double py)
            => figure.Segments.Add(new Microsoft.UI.Xaml.Media.ArcSegment
            {
                Point = new Windows.Foundation.Point(px, py),
                Size = size,
                SweepDirection = Microsoft.UI.Xaml.Media.SweepDirection.Clockwise,
            });

        Line(x + w - r, y);
        Arc(x + w, y + r);
        Line(x + w, y + h - r);
        Arc(x + w - r, y + h);
        Line(x + r, y + h);
        Arc(x, y + h - r);
        Line(x, y + r);
        Arc(x + r, y);

        var geometry = new Microsoft.UI.Xaml.Media.PathGeometry();
        geometry.Figures.Add(figure);
        if (angle != 0)
        {
            geometry.Transform = new Microsoft.UI.Xaml.Media.RotateTransform { Angle = angle, CenterX = x + (w / 2), CenterY = y + (h / 2) };
        }

        return geometry;
    }

    private Microsoft.UI.Xaml.Shapes.Path EnsureHandIcon()
    {
        if (_handIcon is not null)
        {
            return _handIcon;
        }

        _handIcon = new Microsoft.UI.Xaml.Shapes.Path
        {
            Stroke = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Black),
            StrokeThickness = 1.2,
            Fill = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
        };
        CrosshairLayer.Children.Add(_handIcon);
        return _handIcon;
    }

    private void ShowHandIcon(double x, double y, bool closed)
    {
        var hand = EnsureHandIcon();
        var g = new Microsoft.UI.Xaml.Media.GeometryGroup { FillRule = Microsoft.UI.Xaml.Media.FillRule.Nonzero };
        if (closed)
        {
            // Zatvorena šaka: dlan, četiri zgloba i palac preko prstiju.
            g.Children.Add(HandRect(5, 9, 14, 11, 4));
            g.Children.Add(HandRect(5, 6, 3.6, 6, 1.8));
            g.Children.Add(HandRect(8.8, 5, 3.6, 7, 1.8));
            g.Children.Add(HandRect(12.6, 5, 3.6, 7, 1.8));
            g.Children.Add(HandRect(16.4, 6, 3.6, 6, 1.8));
            g.Children.Add(HandRect(4, 13, 9, 3.6, 1.8));
        }
        else
        {
            // Otvorena šaka: dlan, četiri prsta i palac.
            g.Children.Add(HandRect(6, 11, 12, 10, 3.5));
            g.Children.Add(HandRect(6, 4, 3.2, 10, 1.6));
            g.Children.Add(HandRect(9.5, 1.5, 3.2, 12, 1.6));
            g.Children.Add(HandRect(13, 2.5, 3.2, 11, 1.6));
            g.Children.Add(HandRect(16.5, 5.5, 3.2, 9, 1.6));
            g.Children.Add(HandRect(1.5, 13, 3.4, 8, 1.7, -35));
        }

        hand.Data = g;
        Microsoft.UI.Xaml.Controls.Canvas.SetLeft(hand, x - 12);
        Microsoft.UI.Xaml.Controls.Canvas.SetTop(hand, y - 12);
        hand.Visibility = Visibility.Visible;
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
        var panWithLeft = point.Properties.IsLeftButtonPressed
            && Context is Inostvor.ViewModels.Cad.CadViewerViewModel { IsPanMode: true };
        if (point.Properties.IsMiddleButtonPressed || point.Properties.IsRightButtonPressed || panWithLeft)
        {
            _isPanning = true;
            _panWasRight = point.Properties.IsRightButtonPressed;
            _panStart = point.Position;
            _lastPointerPosition = point.Position;
            Canvas.CapturePointer(e.Pointer);
            e.Handled = true;
            PlaceCrosshair(); // zatvorena šaka dok se povlači (PAN)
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
        var probe = PerfProbe.Begin();
        PerfProbe.InHover = true;
        try
        {
            OnCanvasPointerMovedCore(e);
        }
        finally
        {
            PerfProbe.InHover = false;
            PerfProbe.End(probe, 0);
        }
    }

    private void OnCanvasPointerMovedCore(PointerRoutedEventArgs e)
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

            var modelProbe = PerfProbe.Begin();
            hover.PointerHovered(ToWorld(hoverHost, e.GetCurrentPoint(Canvas).Position));
            PerfProbe.End(modelProbe, 3);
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
        PlaceCrosshair();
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
            PlaceCrosshair(); // otvorena šaka (PAN)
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
