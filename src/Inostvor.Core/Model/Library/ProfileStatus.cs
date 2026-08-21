namespace Inostvor.Core.Model.Library;

/// <summary>
/// Status tehnološkog profila (ADR-031). Redoslijed deklaracije = prioritet u lookupu:
/// <see cref="Tested"/> je preferirani default, <see cref="Experimental"/> najmanje.
/// </summary>
public enum ProfileStatus
{
    /// <summary>Vrijednosti provjerene stvarnim rezom (npr. Test Cut uzorak) — preferirani default.</summary>
    Tested = 0,

    /// <summary>Razuman default (npr. proizvođačeva tablica), nije lokalno potvrđen.</summary>
    Recommended = 1,

    /// <summary>Neprovjeren — koristi uz oprez; pri primjeni se prikazuje upozorenje.</summary>
    Experimental = 2,
}
