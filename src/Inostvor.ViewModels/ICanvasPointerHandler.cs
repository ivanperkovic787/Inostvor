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

    /// <summary>
    /// Pritisak lijeve tipke uz stanje tipke Ctrl (višestruki odabir). Zadana implementacija zanemaruje Ctrl i zove
    /// <see cref="PointerPressed(Point2)"/> — host koji ga ne treba (Nesting) ponaša se točno kao dosad.
    /// </summary>
    bool PointerPressed(Point2 world, bool ctrl) => PointerPressed(world);

    /// <summary>
    /// Pritisak lijeve tipke uz stanje Ctrl i Shift (C1 izrez 2: Shift+klik = cijela kontura u CAD pregledu). Zadana
    /// implementacija zanemaruje Shift i zove <see cref="PointerPressed(Point2, bool)"/> — svi dosadasnji hostovi
    /// (Single Part, Nesting) ponasaju se TOCNO kao prije.
    /// </summary>
    bool PointerPressed(Point2 world, bool ctrl, bool shift) => PointerPressed(world, ctrl);

    void PointerMoved(Point2 world);

    void PointerReleased(Point2 world);

    /// <summary>Tipka Delete nad canvasom.</summary>
    void DeleteRequested();
}
