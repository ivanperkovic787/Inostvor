namespace Inostvor.ViewModels;

/// <summary>
/// Nalaz 7.1 (M1): smije li se putanja UOPĆE nacrtati, i ako ne — zašto.
///
/// Namjerno odvojeno od <c>SinglePartViewModel.HasToolpath</c>: „izračun postoji" i „smije se prikazati" nisu
/// ista tvrdnja. Prije ovog razdvajanja crtež, legenda i simulacija pokazivali su rez izračunat za staru
/// klasifikaciju, dok su gumb i statistika ispravno govorili da putanje nema.
///
/// „Ne stane na lim" (G4) NIJE stanje ovdje — takva je putanja ispravna i mora ostati vidljiva.
/// </summary>
public enum PlacedToolpathState
{
    /// <summary>Nema izračunate putanje koja bi se mogla prikazati (uklj. dio bez tehnologije).</summary>
    None = 0,

    /// <summary>Odgovara trenutnoj klasifikaciji I trenutnoj geometriji → crta se.</summary>
    Ready = 1,

    /// <summary>Snimka tehnologije više ne odgovara materijalu/debljini dijela (ADR-033/034).</summary>
    Incompatible = 2,

    /// <summary>Dio je promijenjen (geometrija ili rotacija) nakon zadnjeg izračuna.</summary>
    Stale = 3,
}
