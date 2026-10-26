using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels;

/// <summary>
/// E2: opcionalni dodatak uz <see cref="ICanvasHost"/> — host koji prati položaj pokazivača NAD canvasom (bez pritisnute tipke) u
/// koordinatama prikaza. Isti obrazac kao <see cref="ICanvasPointerHandler"/>: tko ga ne implementira (Job, Single Part, Nesting)
/// ponaša se točno kao dosad. Samo informacija — ne smije mijenjati dokument, odabir ni scenu.
/// </summary>
public interface ICanvasHoverHandler
{
    /// <summary>Pokazivač je nad canvasom na ovoj točki; <c>null</c> kad je pokazivač napustio canvas.</summary>
    void PointerHovered(Point2? world);
}
