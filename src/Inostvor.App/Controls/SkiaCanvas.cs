using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;

namespace Inostvor.App.Controls;

/// <summary>Argumenti crtanja: Skia platno i njegove dimenzije u FIZIČKIM pikselima.</summary>
public sealed class SkiaPaintEventArgs(SKCanvas canvas, int width, int height) : EventArgs
{
    public SKCanvas Canvas { get; } = canvas;

    public int Width { get; } = width;

    public int Height { get; } = height;
}

/// <summary>
/// SkiaSharp platno za WinUI 3 — VLASTITA implementacija.
///
/// ZAŠTO NE SkiaSharp.Views.WinUI: taj paket je dio UNO ekosustava i povlači
/// uno.winui kao tranzitivnu ovisnost. Uno-ov targets file interferira s Windows
/// App SDK buildom (_FindInvalidWinAppSDKUnoPlatformReference), a
/// SkiaSharp.Views.WinUI.Native.Projection se ne može razriješiti — XAML kompajler
/// pada. Vrijedi i za 2.88.x i za 3.119.x.
///
/// Ova implementacija koristi SAMO Microsoft.UI.Xaml + čisti SkiaSharp: Skia crta u
/// SKBitmap, čiji se pikseli kopiraju u WriteableBitmap koji prikazuje Image kontrol.
/// Za CAD viewport (recrtava se samo na promjenu stanja, ne 60 fps) to je potpuno
/// dovoljno — nema per-frame renderiranja.
/// </summary>
public sealed partial class SkiaCanvas : UserControl, IDisposable
{
    private readonly Image _image = new()
    {
        Stretch = Microsoft.UI.Xaml.Media.Stretch.Fill,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch,
    };

    private WriteableBitmap? _bitmap;
    private SKBitmap? _surface;
    private int _pixelWidth;
    private int _pixelHeight;
    private bool _disposed;

    public SkiaCanvas()
    {
        Content = _image;
        SizeChanged += (_, _) => Invalidate();
        Loaded += (_, _) => Invalidate();
    }

    /// <summary>Crtanje: pretplatnik crta na e.Canvas.</summary>
    public event EventHandler<SkiaPaintEventArgs>? PaintSurface;

    /// <summary>Omjer fizičkih piksela i DIP-ova (DPI-svjesno mapiranje pointera).</summary>
    public double DpiScale { get; private set; } = 1.0;

    private bool _renderPending;

    /// <summary>
    /// Zatraži ponovno crtanje. COALESCED + DEFERRED preko DispatcherQueue: kad se stanje mijenja kroz
    /// sinkroni lanac (npr. rotacija/nul-točka → RebuildLayout → host.Rebuild → SetScene), više Invalidate
    /// poziva se stapa u JEDAN paint na SLJEDEĆEM UI tiku — koji čita FINALNO stanje. Bez toga sinkroni
    /// paint uhvati međustanje i prikaz „kasni jedan klik" (ADR-035 2·C-3b1d bugfix).
    /// </summary>
    public void Invalidate()
    {
        _sceneDirty = true;
        PerfProbe.TraceInvalidate();
        ScheduleRender();
    }

    /// <summary>
    /// Ponovno crtanje SAMO prekrivanja (križ pokazivača): scena se uzima iz predmemorije zadnjeg punog crtanja pa pomak miša
    /// ne iscrtava ponovno tisuće kontura. Svaki <see cref="Invalidate"/> (kamera, scena, stanje) i dalje crta cijelu scenu.
    /// </summary>
    public void InvalidateOverlay() => ScheduleRender();

    /// <summary>Crtanje prekrivanja iznad (predmemorirane) scene.</summary>
    public event EventHandler<SkiaPaintEventArgs>? PaintOverlay;

    private bool _sceneDirty = true;
    private byte[]? _frameBytes;
    private SKBitmap? _sceneCache;

    private void ScheduleRender()
    {
        if (_disposed || _renderPending)
        {
            return;
        }

        _renderPending = true;
        if (!DispatcherQueue.TryEnqueue(Render))
        {
            _renderPending = false;
            Render(); // nema dispatchera (npr. test/headless) → sinkroni fallback
        }
    }

    private void Render()
    {
        _renderPending = false;
        if (_disposed || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        var scale = XamlRoot?.RasterizationScale ?? 1.0;
        DpiScale = scale <= 0 ? 1.0 : scale;

        var width = Math.Max(1, (int)Math.Round(ActualWidth * DpiScale));
        var height = Math.Max(1, (int)Math.Round(ActualHeight * DpiScale));

        if (_bitmap is null || width != _pixelWidth || height != _pixelHeight)
        {
            _pixelWidth = width;
            _pixelHeight = height;

            _surface?.Dispose();
            _surface = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));

            _bitmap = new WriteableBitmap(width, height);
            _image.Source = _bitmap;
        }

        var probe = PerfProbe.Begin();
        var bytes0 = PerfProbe.Bytes();
        var cacheValid = !_sceneDirty && _sceneCache is not null && _sceneCache.Width == width && _sceneCache.Height == height;
        if (cacheValid)
        {
            _sceneCache!.GetPixelSpan().CopyTo(_surface!.GetPixelSpan());
        }
        else
        {
            _sceneDirty = false;
            using (var canvas = new SKCanvas(_surface!))
            {
                PaintSurface?.Invoke(this, new SkiaPaintEventArgs(canvas, width, height));
                canvas.Flush();
            }

            if (_sceneCache is null || _sceneCache.Width != width || _sceneCache.Height != height)
            {
                _sceneCache?.Dispose();
                _sceneCache = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
            }

            _surface!.GetPixelSpan().CopyTo(_sceneCache.GetPixelSpan());
        }

        PerfProbe.AddBytes(0, bytes0);
        var bytes1 = PerfProbe.Bytes();
        using (var overlay = new SKCanvas(_surface!))
        {
            PaintOverlay?.Invoke(this, new SkiaPaintEventArgs(overlay, width, height));
            overlay.Flush();
        }

        PerfProbe.AddBytes(1, bytes1);
        var bytes2 = PerfProbe.Bytes();

        // Skia (BGRA8888 premul) → WriteableBitmap (isti raspored) — izravna kopija.
        // Stream.Write(ReadOnlySpan) na ovom streamu stvara privremeni niz veličine slike (~10 MB) pri SVAKOM crtanju → stalni GC gen2
        // (skokovi od ~30 ms pri pomaku miša). Zato se piksela kopira u jedan trajni niz, a u stream se piše nizom.
        var pixels = _surface!.GetPixelSpan();
        if (_frameBytes is null || _frameBytes.Length != pixels.Length)
        {
            _frameBytes = new byte[pixels.Length];
        }

        pixels.CopyTo(_frameBytes);
        using (var stream = _bitmap!.PixelBuffer.AsStream())
        {
            stream.Write(_frameBytes, 0, _frameBytes.Length);
        }

        _bitmap.Invalidate();
        PerfProbe.AddBytes(2, bytes2);
        PerfProbe.End(probe, cacheValid ? 2 : 1);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _surface?.Dispose();
        _surface = null;
        _sceneCache?.Dispose();
        _sceneCache = null;
    }
}
