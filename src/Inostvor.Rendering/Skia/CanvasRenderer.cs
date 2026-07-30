using Inostvor.Rendering.Viewport;
using SkiaSharp;

namespace Inostvor.Rendering.Skia;

/// <summary>
/// Crtač JEDNOG tipa payloada na canvas (ADR-013 rev.2, načela #3/#9). READ-ONLY: prima goli
/// backend model i kameru te SAMO crta — NIKAD ne mijenja domenski model. Otvoren skup
/// registriran preko DI; Canvas ne grana po tipu (`switch`/`if`), nego traži renderer koji
/// <see cref="CanRender"/>. Novi tip objekta na platnu = novi renderer, bez izmjene jezgre.
/// </summary>
public interface ICanvasRenderer
{
    /// <summary>Zna li ovaj renderer nacrtati zadani payload.</summary>
    bool CanRender(object payload);

    /// <summary>Crta payload (read-only) na canvas u koordinatama kamere.</summary>
    void Render(SKCanvas canvas, Camera2D camera, object payload);
}

/// <summary>Rezolucija renderera po payloadu (prvi koji <see cref="ICanvasRenderer.CanRender"/>).</summary>
public interface ICanvasRendererRegistry
{
    ICanvasRenderer? Find(object payload);
}

/// <summary>Zadani registar — skuplja sve <see cref="ICanvasRenderer"/> iz DI i bira po payloadu.</summary>
public sealed class CanvasRendererRegistry : ICanvasRendererRegistry
{
    private readonly IReadOnlyList<ICanvasRenderer> _renderers;

    public CanvasRendererRegistry(IEnumerable<ICanvasRenderer> renderers)
    {
        ArgumentNullException.ThrowIfNull(renderers);
        _renderers = renderers.ToList();
    }

    public ICanvasRenderer? Find(object payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        foreach (var renderer in _renderers)
        {
            if (renderer.CanRender(payload))
            {
                return renderer;
            }
        }

        return null;
    }
}
