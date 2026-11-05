using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>ZOOM naredba: povijest pogleda (Previous) i radnje nad kamerom. Mijenja samo prikaz, nikad dokument.</summary>
public sealed partial class CadViewerViewModel
{
    private const int MaxViewHistory = 20;

    private readonly List<(Point2 Center, double Scale)> _viewHistory = [];

    private CadZoomTool NewZoomTool()
        => new(ZoomAllView, ZoomWindowView, ZoomPreviousView, ZoomFactorView, ZoomCenterView);

    private void PanWorld(double dx, double dy)
    {
        PushView();
        var camera = Viewport.Camera;
        camera.CenterOn(new Point2(camera.Center.X - dx, camera.Center.Y - dy), camera.Scale);
        PushScene(keepView: true);
    }

    private void PushView()
    {
        var camera = Viewport.Camera;
        if (_viewHistory.Count >= MaxViewHistory)
        {
            _viewHistory.RemoveAt(0);
        }

        _viewHistory.Add((camera.Center, camera.Scale));
        MarkViewChanged();
    }

    private void ZoomAllView()
    {
        PushView();
        Viewport.ZoomExtents();
        PushScene(keepView: true);
    }

    private void ZoomWindowView(Point2 a, Point2 b)
    {
        PushView();
        Viewport.Camera.ZoomExtents(Aabb.FromCorners(a, b), 0.0);
        PushScene(keepView: true);
    }

    private bool ZoomPreviousView()
    {
        if (_viewHistory.Count == 0)
        {
            return false;
        }

        var (center, scale) = _viewHistory[^1];
        _viewHistory.RemoveAt(_viewHistory.Count - 1);
        Viewport.Camera.CenterOn(center, scale);
        PushScene(keepView: true);
        MarkViewChanged();
        return true;
    }

    private void ZoomFactorView(double factor)
    {
        PushView();
        var camera = Viewport.Camera;
        camera.CenterOn(camera.Center, camera.Scale * factor);
        PushScene(keepView: true);
    }

    private void ZoomCenterView(Point2 center, double height)
    {
        PushView();
        var camera = Viewport.Camera;
        camera.CenterOn(center, camera.ViewportHeight / height);
        PushScene(keepView: true);
    }
}
