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

    /// <summary>Čisti selekciju.</summary>
    void Clear();
}

/// <summary>Zadana implementacija selekcije — u memoriji, bez ovisnosti o WinUI/Skia (testabilno).</summary>
public sealed class SelectionService : ISelectionService
{
    private readonly List<object> _items = [];

    public object? Current => _items.Count > 0 ? _items[0] : null;

    public IReadOnlyList<object> SelectedItems => _items;

    public event EventHandler? Changed;

    public void SelectItem(object? payload)
    {
        _items.Clear();
        if (payload is not null)
        {
            _items.Add(payload);
        }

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

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear() => SelectItem(null);
}
