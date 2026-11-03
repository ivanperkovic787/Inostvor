using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Plot;

namespace Inostvor.ViewModels.Cad;

/// <summary>PLOT: CAD nudi zajedničkom plot dijalogu scenu i područja (Display, Extents, Limits = zadnje spremljeni pogled).</summary>
public sealed partial class CadViewerViewModel
{
    /// <summary>Zatražen je dijalog ispisa (naredba PLOT); sučelje ga otvara s izvorom ispisa.</summary>
    public event EventHandler? PlotRequested;

    /// <summary>Postavke ispisa pamte se između poziva (po sesiji).</summary>
    public PlotSettings PlotSettings { get; } = new();

    /// <summary>Izvor ispisa aktivnog crteža; <c>null</c> bez crteža.</summary>
    public PlotSource? BuildPlotSource()
    {
        if (_document is null || _built is null)
        {
            return null;
        }

        var scene = _built.Scene;
        var camera = Viewport.Camera;
        Aabb? limits = null;
        if (_document.SavedView is { IsValid: true } saved)
        {
            var aspect = camera.ViewportWidth / Math.Max(camera.ViewportHeight, 1.0);
            var half = saved.Height / 2.0;
            limits = new Aabb(saved.CenterX - (half * aspect), saved.CenterY - half, saved.CenterX + (half * aspect), saved.CenterY + half);
        }

        return new PlotSource
        {
            Scene = scene,
            Title = string.IsNullOrEmpty(_document.FilePath) ? "Crtez" : Path.GetFileNameWithoutExtension(_document.FilePath),
            Extents = scene.Contours.Count > 0 ? scene.Bounds : null,
            Display = camera.VisibleWorldBounds(),
            Limits = limits,
            NonPlotLayers = [.. _document.Layers.Where(l => !l.Plot).Select(l => l.Name)],
            SupportsLineweights = true,
        };
    }

    /// <summary>PLOT → Window: korisnik označava područje klikom na crtežu; po drugom kutu se dijalog ispisa ponovno otvara.</summary>
    public bool StartPlotWindowPick()
    {
        var started = StartTool("PLOTWINDOW");
        if (started)
        {
            _lastToolName = "PLOT"; // Enter ponavlja PLOT (dijalog), ne odabir prozora
        }

        return started;
    }

    private void PlotWindowPicked(Point2 a, Point2 b)
    {
        PlotSettings.Area = PlotArea.Window;
        PlotSettings.HasWindow = true;
        PlotSettings.WindowMinX = Math.Min(a.X, b.X);
        PlotSettings.WindowMinY = Math.Min(a.Y, b.Y);
        PlotSettings.WindowMaxX = Math.Max(a.X, b.X);
        PlotSettings.WindowMaxY = Math.Max(a.Y, b.Y);
        PlotRequested?.Invoke(this, EventArgs.Empty);
    }

    private bool RequestPlot()
    {
        if (_document is null)
        {
            Log("PLOT: nema otvorenog crteža.");
            return false;
        }

        Log("PLOT: dijalog ispisa");
        PlotRequested?.Invoke(this, EventArgs.Empty);
        return true;
    }
}
