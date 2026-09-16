using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels;

/// <summary>
/// N2b-2: opcionalni dodatak uz <see cref="ICanvasHost"/> — host koji prima geste LIJEVE tipke u SVJETSKIM
/// koordinatama (mm). Canvas i dalje ne zna ništa o nestingu: pretvori piksele u milimetre i proslijedi.
///
/// Zašto zaseban interface, a ne proširenje <c>ICanvasHost</c>: Job i Single Part ovo ne trebaju i ne smiju
/// dobiti prazne metode koje netko kasnije „popuni". Tko ne implementira, ponaša se točno kao dosad.
///
/// Lijeva tipka je slobodna — pan je na srednjoj i desnoj — pa nema arbitraže između pomicanja pozicije i
/// pomicanja pogleda.
/// </summary>
public interface ICanvasPointerHandler
{
    /// <summary>
    /// Pritisak lijeve tipke. Vrati <c>true</c> ako je gesta PREUZETA (pogođena je pozicija) — canvas tada
    /// hvata pointer i šalje <see cref="PointerMoved"/>/<see cref="PointerReleased"/>.
    /// </summary>
    bool PointerPressed(Point2 world);

    void PointerMoved(Point2 world);

    void PointerReleased(Point2 world);

    /// <summary>Tipka Delete nad canvasom.</summary>
    void DeleteRequested();
}
