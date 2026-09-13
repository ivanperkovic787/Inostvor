using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Inostvor.App.Controls;

/// <summary>
/// Nalaz 10.3 — vidljiv signal da sadržaj panela nastavlja ispod donjeg ruba.
///
/// ZAŠTO OVAKO, a ne diranjem scrollbara: u zadanom WinUI <see cref="ScrollViewer"/> stilu
/// <c>VerticalScrollBarVisibility</c> je VEĆ <c>Visible</c>, pa ga nema smisla postavljati. Skrivanje radi
/// grupa vizualnih stanja <c>ScrollingIndicatorStates</c>, koja traci na izlazak miša postavi
/// <c>IndicatorMode = None</c> — traka postoji cijelo vrijeme, samo se ne iscrtava. Jedini podržani prekidač
/// je Windows postavka „Always show scrollbars" (Microsoftov vlastiti odgovor na isto pitanje), a korisnik ju
/// je namjerno isključio. Nadjačavanje bi značilo retemplate ScrollViewera/ScrollBara — velika i verzijski
/// osjetljiva površina s poznatim artefaktom (pomaknut thumb). Zato ne diramo traku uopće.
///
/// Umjesto toga čitamo JAVNA svojstva ScrollViewera. Da su javna, dokazuje sam zadani ControlTemplate, koji
/// ih veže preko <c>TemplateBinding</c> (<c>ScrollableHeight</c>, <c>VerticalOffset</c>, <c>ViewportHeight</c>) —
/// a TemplateBinding radi isključivo nad javnim dependency propertyjima templatirane kontrole.
///
/// KLJUČNO: promatraju se OBA svojstva. Korisnikovo skrolanje mijenja <c>VerticalOffset</c>, ali promjena
/// SADRŽAJA (Properties mijenja uređivač preko DataTemplateSelectora) mijenja <c>ScrollableHeight</c> BEZ
/// ijednog skrola. Da slušamo samo skrolanje, indikator bi zaostao za stvarnošću — isti obrazac
/// „izvedeno stanje mora biti vidljivo kad se promijeni" iz ARCHITECTURE.md.
/// </summary>
internal static class ScrollOverflowIndicator
{
    /// <summary>
    /// Tolerancija u pikselima. Zaokruživanje layouta zna ostaviti djelić piksela, pa bi bez nje indikator
    /// ostao vidljiv i kad je korisnik stvarno na dnu. Vrijednost NIJE dokazana — smoke odlučuje treba li.
    /// </summary>
    private const double Epsilon = 1.0;

    /// <summary>
    /// Veže vidljivost <paramref name="indicator"/> uz stvarni prelijev <paramref name="scroller"/>.
    /// Nema overflowa → skriven. Ima sadržaja ispod → vidljiv. Korisnik na dnu → skriven.
    /// </summary>
    public static void Attach(ScrollViewer scroller, UIElement indicator)
    {
        ArgumentNullException.ThrowIfNull(scroller);
        ArgumentNullException.ThrowIfNull(indicator);

        void Update()
        {
            var hasOverflow = scroller.ScrollableHeight > Epsilon;
            var aboveBottom = scroller.VerticalOffset < scroller.ScrollableHeight - Epsilon;
            indicator.Visibility = hasOverflow && aboveBottom ? Visibility.Visible : Visibility.Collapsed;
        }

        // Promjena sadržaja (novi uređivač, drugi dio) — mijenja se koliko IMA za skrolati.
        scroller.RegisterPropertyChangedCallback(ScrollViewer.ScrollableHeightProperty, (_, _) => Update());

        // Korisnikovo skrolanje — mijenja se GDJE smo.
        scroller.RegisterPropertyChangedCallback(ScrollViewer.VerticalOffsetProperty, (_, _) => Update());

        // Promjena visine prozora/dijaloga: isti sadržaj, drugi viewport.
        scroller.SizeChanged += (_, _) => Update();

        // ScrollableHeight je u prvom layout prolazu često 0 i popuni se tek kasnije.
        scroller.Loaded += (_, _) => Update();

        Update();
    }
}
