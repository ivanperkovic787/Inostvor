namespace Inostvor.ViewModels;

/// <summary>
/// Zajednička selekcija (ADR-013 rev.2, načelo #10) — neutralni sloj između Explorera i Canvasa.
/// Drži GOLE payloade (backend modeli: Part/Sheet/…), nikad čvorove ni ViewModele. Od početka
/// podržava KOLEKCIJU (<see cref="SelectedItems"/>); RC1 puni samo jednu (<see cref="Current"/> =
/// primarna). Explorer poziva <see cref="Select"/>, Canvas se pretplaćuje na <see cref="Changed"/>
/// i renderira <see cref="Current"/> kroz ICanvasRenderer.
/// </summary>
public interface ISelectionService
{
    /// <summary>Primarna selekcija (prva stavka) ili null.</summary>
    object? Current { get; }

    /// <summary>Cijela selekcija (RC1: 0 ili 1 stavka; kasnije više).</summary>
    IReadOnlyList<object> SelectedItems { get; }

    /// <summary>Javlja se nakon svake promjene selekcije.</summary>
    event EventHandler? Changed;

    /// <summary>Postavlja jednu (primarnu) selekciju; null je čisti.</summary>
    void SelectItem(object? payload);

    /// <summary>Postavlja višestruku selekciju (načelo #10).</summary>
    void SetSelection(IReadOnlyList<object> payloads);

    /// <summary>
    /// ADR-037 O2: postavlja Active/Current (na čemu se trenutno radi) BEZ mijenjanja
    /// <see cref="SelectedItems"/>. Right-click na Part → Current=taj Part, Selection nepromijenjen.
    /// „Selection={A,B}, Current=C" je valjano stanje: Properties uređuje A+B, Single Part/CAD rade na C.
    /// </summary>
    void SetActive(object? payload);

    /// <summary>Čisti selekciju.</summary>
    void Clear();
}

/// <summary>Zadana implementacija selekcije — u memoriji, bez ovisnosti o WinUI/Skia (testabilno).</summary>
public sealed class SelectionService : ISelectionService
{
    private readonly List<object> _items = [];

    // ADR-037: Active/Current je EKSPLICITAN (ne više _items[0]) — može biti izvan SelectedItems.
    // SelectItem/SetSelection ga postavljaju na primarni (očuvano ponašanje); SetActive ga mijenja samostalno.
    private object? _active;

    public object? Current => _active;

    public IReadOnlyList<object> SelectedItems => _items;

    public event EventHandler? Changed;

    public void SelectItem(object? payload)
    {
        _items.Clear();
        if (payload is not null)
        {
            _items.Add(payload);
        }

        _active = payload;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetSelection(IReadOnlyList<object> payloads)
    {
        ArgumentNullException.ThrowIfNull(payloads);
        _items.Clear();
        foreach (var payload in payloads)
        {
            if (payload is not null)
            {
                _items.Add(payload);
            }
        }

        _active = _items.Count > 0 ? _items[0] : null;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetActive(object? payload)
    {
        if (Equals(_active, payload))
        {
            return;
        }

        _active = payload; // ADR-037 O2: mijenja SAMO Current; SelectedItems ostaju
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear() => SelectItem(null);
}
