using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Markup;
using Inostvor.ViewModels;

// ImplicitUsings uvlači System.IO, pa je „Path" dvoznačan (CS0104) — i ovdje idemo na nekolidirajući alias.
using XamlPath = Microsoft.UI.Xaml.Shapes.Path;

// Alias pod NEKOLIDIRAJUĆIM imenom. Ime „Geometry" se ovdje ne može koristiti: klasa je u Inostvor.App.Controls,
// pa C# pri razrješavanju najprije nađe NAMESPACE Inostvor.Geometry (CS0118). Kod file-scoped namespacea using
// direktive stoje ISPRED deklaracije, dakle na globalnoj razini, pa ih ni alias istog imena ne bi pretekao.
using XamlGeometry = Microsoft.UI.Xaml.Media.Geometry;

namespace Inostvor.App.Controls;

/// <summary>
/// ADR-045 A-8.3.6b: <see cref="RuleGlyph"/> (stabilan ključ iz VM-a) → <see cref="Geometry"/>.
/// JEDINO mjesto gdje se ključ prevodi u sliku; ViewModel i Core ostaju bez ijednog UI tipa.
///
/// Geometrije žive kao path mini-jezik OVDJE, a ne kao <c>PathGeometry</c> resursi u App.xaml: WinUI XamlCompiler
/// odbija mini-jezik u svojstvu <c>Figures</c> (WMC0055) — konverter postoji samo na <c>Path.Data</c>. Zato se
/// niz parsira kroz <see cref="XamlReader"/> nad minimalnim <c>&lt;Path Data="…"/&gt;</c> i kešira.
///
/// Koordinatni prostor je 24×24; crta se STROKE-om (bez ispune) pa ikone prate temu.
/// <see cref="RuleGlyph.None"/> daje <c>null</c> → <c>Path</c> ne iscrtava ništa.
/// </summary>
public sealed partial class RuleGlyphToGeometryConverter : IValueConverter
{
    private static readonly Dictionary<RuleGlyph, string> PathData = new()
    {
        // Ploča s rupom (dvije podputanje).
        [RuleGlyph.Hole] = "M3,5 H21 V19 H3 Z M12,12 m-3.5,0 a3.5,3.5 0 1,0 7,0 a3.5,3.5 0 1,0 -7,0",
        [RuleGlyph.Outer] = "M3,5 H21 V19 H3 Z",
        [RuleGlyph.OpenPath] = "M3,17 L9,7 L15,15 L21,6",
        [RuleGlyph.Circular] = "M4,12 a8,8 0 1,0 16,0 a8,8 0 1,0 -16,0",
        [RuleGlyph.Polygonal] = "M12,3 L21,10 L17,20 L7,20 L3,10 Z",
        [RuleGlyph.OpenShape] = "M4,18 A9,9 0 0,1 20,9",
        // Šiljasti vrh + lučić koji označava mjereni kut.
        [RuleGlyph.Corner] = "M4,20 L12,5 L20,20 M8.5,14 A7,7 0 0,0 15.5,14",
        // Pravokutnik s okomitom kotom (kraća stranica).
        [RuleGlyph.MinDimension] = "M7,6 H21 V18 H7 Z M4,6 V18 M2.5,8 L4,6 L5.5,8 M2.5,16 L4,18 L5.5,16",
        // Pravokutnik s vodoravnom kotom (dulja stranica).
        [RuleGlyph.MaxDimension] = "M4,5 H20 V15 H4 Z M4,19 H20 M6,17.5 L4,19 L6,20.5 M18,17.5 L20,19 L18,20.5",
    };

    /// <summary>
    /// Dohvat geometrije po ključu; koriste je i binding i code-behind (izbornik preseta) — bez druge kopije podataka.
    ///
    /// NAMJERNO BEZ KEŠIRANJA instance. <see cref="XamlGeometry"/> je <c>DependencyObject</c>, a WinUI (za razliku od
    /// WPF-a i njegovih Freezable objekata) NE dopušta da isti objekt bude pridružen dvama roditeljima: drugi
    /// <c>Path.Data = ista instanca</c> baca <c>ArgumentException: Value does not fall within the expected range</c>.
    /// Ista se ikona pojavljuje u više kartica pravila i u svakom ComboBoxu, pa svaki poziv mora dati SVJEŽU instancu.
    /// Keširamo samo nizove (<see cref="PathData"/>), što je i jedini stvarni izvor istine.
    /// </summary>
    public static XamlGeometry? Lookup(RuleGlyph glyph)
    {
        if (!PathData.TryGetValue(glyph, out var data))
        {
            return null; // RuleGlyph.None i nepoznat ključ → Path ne iscrtava ništa
        }

        var xaml = $"<Path xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Data='{data}'/>";
        var parsed = (XamlPath)XamlReader.Load(xaml);

        // KLJUČNO: geometrija je pridružena privremenom Path-u iz XamlReadera. Ostavimo li je tako, stvarni Path
        // postaje DRUGI roditelj i WinUI baca „Value does not fall within the expected range". Zato je odspajamo.
        var geometry = parsed.Data;
        parsed.Data = null;
        return geometry;
    }

    public object? Convert(object value, Type targetType, object parameter, string language)
        => value is RuleGlyph glyph ? Lookup(glyph) : null;

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException("Ikona pravila je izvedena (RuleGlyphs.For) — ne postoji povratni smjer.");
}
