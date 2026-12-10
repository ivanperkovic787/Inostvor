using System.Globalization;
using Microsoft.UI.Xaml;

namespace Inostvor.App.Controls;

/// <summary>
/// N2a: kako se lim iz zalihe piše u panelu „LIMOVI".
///
/// Prije je ondje stajao materijal i gola debljina („Čelik" / „5"), što ne kaže koji je to lim — dva lima
/// istog materijala i debljine, a različitih dimenzija, izgledala su identično. Sada redak nosi sve što
/// lim identificira: materijal, debljinu, dimenzije i količinu.
///
/// Statičke funkcije umjesto <c>IValueConverter</c>: <c>x:Bind</c> ih zove izravno, bez registracije
/// resursa, a format ostaje na jednom mjestu. Brojevi idu INVARIANT kulturom, dosljedno s ostatkom sučelja.
/// </summary>
public static class SheetFormat
{
    /// <summary>„Čelik · 5 mm"</summary>
    public static string Title(string material, double thicknessMm)
        => string.Create(CultureInfo.InvariantCulture, $"{material} · {thicknessMm:0.#} mm");

    /// <summary>„2000 × 1000 mm (2 kom)", ili neograničena zaliha.</summary>
    public static string Detail(double width, double height, int quantity, bool isRemnant = false)
    {
        var size = string.Create(CultureInfo.InvariantCulture, $"{(isRemnant ? "Ostatak " : "")}{width:0.#} × {height:0.#} mm");

        return quantity <= 0
            ? string.Create(CultureInfo.InvariantCulture, $"{size} (neograničeno)")
            : string.Create(CultureInfo.InvariantCulture, $"{size} ({quantity} kom)");
    }

    /// <summary>Vidljivo kad je uvjet ispunjen (N2b-1: canvas lima).</summary>
    public static Visibility When(bool condition)
        => condition ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Vidljivo kad uvjet NIJE ispunjen (N2b-1: popis grupa dok lim nije otvoren).</summary>
    public static Visibility Unless(bool condition)
        => condition ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Vidljivo kad tekst nije prazan (skočni status rasporeda).</summary>
    public static Visibility WhenText(string? text)
        => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
}
