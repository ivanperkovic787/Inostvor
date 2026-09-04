using System;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Windows.UI; // Color je u Windows.UI i u WinUI 3 (Microsoft.UI nosi samo Colors/statiku)

namespace Inostvor.App.Controls;

/// <summary>
/// ADR-045 A-8.3.8: boja stavke legende Path Rules prema tome je li pravilo išta pogodilo.
/// Jantarna = ista boja kao halo na crtežu, pa se stavka vizualno veže uz obojane poteze.
/// Siva = pravilo je valjano, ali na ovom dijelu nema odgovarajuće konture — nije greška, pa nema ni simbola
/// upozorenja; razlog je ispisan u tekstu stavke.
/// </summary>
public sealed partial class RuleMatchBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush Matched = new(Color.FromArgb(0xFF, 0xD9, 0xA0, 0x4A));
    private static readonly SolidColorBrush Unmatched = new(Color.FromArgb(0xFF, 0x80, 0x80, 0x80));

    public object Convert(object value, Type targetType, object parameter, string language)
        => value is true ? Matched : Unmatched;

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException("Boja legende je izvedena iz broja pogodaka — nema povratnog smjera.");
}
