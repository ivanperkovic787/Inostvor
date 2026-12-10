using System.Collections.ObjectModel;

namespace Inostvor.Core.Abstractions;

/// <summary>
/// N5.10: IZVOR NFP-ova za pretragu. Pretraga traži par i ne zna kako se pribavlja — na zahtjev
/// (<c>PreparedNfpSetBuilder.CreateProvider</c>, produkcijski put) ili iz potpunog pripremljenog skupa
/// (<see cref="PreparedNfpSet"/>, eager izvor iz N5.4, zadržan tijekom migracije).
///
/// <para><b>Granica N5.4 ostaje:</b> pretraga ne vidi <see cref="INestingCollisionService"/>, keš ni Clipper —
/// samo ovaj ugovor.</para>
///
/// <para><b>Sinkrono, s tokenom.</b> Token naredbe putuje <c>Arrange → provider → izračun</c>; točka prekida je
/// prije izračuna para (jedan <c>GetForbiddenTranslations</c> je nedjeljiv). Pripremljeni skup token ignorira
/// jer ništa ne računa.</para>
///
/// <para><b>Nije dretveno siguran:</b> jedan pozivatelj (jedan <c>Arrange</c>) po instanci. Izvor na zahtjev SMIJE
/// interno računati više parova paralelno (skupni dohvat) — pozivatelj to ne vidi.</para>
/// </summary>
public interface INfpProvider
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
    NfpRegion GetForbiddenTranslations(NfpVariantKey stationary, NfpVariantKey moving, CancellationToken cancellationToken);

    /// <summary>
    /// Skupni dohvat (hladni preslagivanje): zabranjene translacije pomične varijante oko SVAKE nepomične, u ISTOM
    /// poretku kao <paramref name="stationary"/>. Rezultat je element po element jednak pojedinačnim pozivima
    /// <see cref="GetForbiddenTranslations(NfpVariantKey, NfpVariantKey, CancellationToken)"/>.
    ///
    /// <para><b>Prekid:</b> token se provjerava prije izračuna nedostajućih parova; parovi čiji je izračun počeo se
    /// dovrše (izvor na zahtjev ih može računati paralelno, pa ih istodobno može biti više).</para>
    /// </summary>
    IReadOnlyList<NfpRegion> GetForbiddenTranslations(
        IReadOnlyList<NfpVariantKey> stationary, NfpVariantKey moving, CancellationToken cancellationToken);

    /// <summary>
    /// Ostatak lima: zabranjene translacije pomične varijante oko NEPOMIČNIH prepreka (rupe prije izrezanih komada,
    /// prazno područje izvan stepeničastog obrisa). Prepreke su poligoni u koordinatama lima (već napuhani za pola razmaka);
    /// regija svake je u istom koordinatnom sustavu translacije kao i kod komada, bez pomaka. Zadano: nema prepreka.
    /// </summary>
    IReadOnlyList<NfpRegion> GetObstacleForbiddenTranslations(
        NfpVariantKey moving, IReadOnlyList<NestingPolygon> obstacles, CancellationToken cancellationToken)
        => [];
}
