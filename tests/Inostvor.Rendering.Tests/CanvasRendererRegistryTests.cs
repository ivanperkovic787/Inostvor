using Inostvor.Rendering.Skia;
using Inostvor.Rendering.Viewport;
using Shouldly;
using SkiaSharp;
using Xunit;

namespace Inostvor.Rendering.Tests;

/// <summary>
/// CanvasRendererRegistry (ADR-013 §11.3): bira renderer po payloadu (prvi koji CanRender),
/// bez switcha po tipu. Novi tip = novi renderer, bez izmjene registra.
/// </summary>
public sealed class CanvasRendererRegistryTests
{
    private sealed class TypeRenderer<T> : ICanvasRenderer
    {
        public bool CanRender(object payload) => payload is T;

        public void Render(SKCanvas canvas, Camera2D camera, object payload)
        {
            // Read-only seam; crtanje se testira uz canvas-integraciju, ne ovdje.
        }
    }

    [Fact]
    public void Find_VracaPrviKojiMozeRenderirati()
    {
        var registry = new CanvasRendererRegistry([new TypeRenderer<string>(), new TypeRenderer<int>()]);

        registry.Find("x").ShouldBeOfType<TypeRenderer<string>>();
        registry.Find(42).ShouldBeOfType<TypeRenderer<int>>();
    }

    [Fact]
    public void Find_Null_KadNemaRenderera()
    {
        var registry = new CanvasRendererRegistry([new TypeRenderer<string>()]);

        registry.Find(42).ShouldBeNull();
    }

    [Fact]
    public void Find_NullPayload_Baca()
    {
        var registry = new CanvasRendererRegistry([]);

        Should.Throw<ArgumentNullException>(() => registry.Find(null!));
    }
}
