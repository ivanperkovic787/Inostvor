using System.Collections.ObjectModel;

namespace Inostvor.Core.Abstractions;

/// <summary>
/// N5.10 (dizajn, još nije produkcijski put): IZVOR NFP-ova za pretragu. Pretraga traži par i ne zna kako se
/// pribavlja — iz potpunog pripremljenog skupa (<see cref="PreparedNfpSet"/>, N5.4) ili na zahtjev
/// (<c>LazyNfpProvider</c>, N5.10).
///
/// <para><b>Granica N5.4 ostaje:</b> pretraga ne vidi <see cref="INestingCollisionService"/>, keš ni Clipper —
/// samo ovaj ugovor.</para>
///
/// <para><b>Sinkrono, s tokenom.</b> Token naredbe putuje <c>Arrange → provider → izračun</c>; točka prekida je
/// prije izračuna para (jedan <c>GetForbiddenTranslations</c> je nedjeljiv). Pripremljeni skup token ignorira
/// jer ništa ne računa.</para>
///
/// <para><b>Nije dretveno siguran:</b> jedan pozivatelj (jedan <c>Arrange</c>) po instanci.</para>
/// </summary>
internal interface INfpProvider
{
    /// <summary>Razmak iz kojega su obrisi izvedeni. [mm]</summary>
    double SpacingMm { get; }

    /// <summary>Kanonski kutovi prisutni u varijantama, uzlazno.</summary>
    ReadOnlyCollection<double> Rotations { get; }

    /// <summary>Varijante u determinističkom poretku: <c>PartId</c>, pa kut.</summary>
    ReadOnlyCollection<NfpVariantKey> Variants { get; }

    /// <summary>
    /// Zabranjene translacije pomične varijante oko nepomične. Poredak argumenata je zaključan kao u
    /// <see cref="INestingCollisionService"/>. Varijanta koje nema u izvoru = greška ugovora.
    /// </summary>
    NfpRegion Get(NfpVariantKey stationary, NfpVariantKey moving, CancellationToken cancellationToken);
}
