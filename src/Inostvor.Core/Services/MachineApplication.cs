using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;

namespace Inostvor.Core.Services;

/// <summary>
/// E1b-1: odnos SNIMKA stroja u projektu prema profilu u biblioteci.
///
/// <para><b>Zašto tri stanja, a ne zastavica:</b> „nema odgovarajućeg profila" i „profil postoji, ali se
/// razlikuje" traže različit popravak. Prvi se rješava odabirom stroja, drugi primjenom aktualnog profila.
/// Spojiti ih u <c>bool</c> značilo bi ponuditi „Primijeni trenutni profil" ondje gdje trenutnog profila
/// nema — što je semantički lažno.</para>
/// </summary>
public enum MachineProfileState
{
    /// <summary>Snimak u projektu proizvodno odgovara profilu u biblioteci.</summary>
    Current = 0,

    /// <summary>Profil postoji, ali se razlikuje — biblioteka je uređena nakon klasifikacije dijela.</summary>
    Stale = 1,

    /// <summary>Snimak nosi <c>Id</c> kojega u biblioteci više nema. Nema se što primijeniti.</summary>
    Unknown = 2,
}

/// <summary>
/// ADR-031/033: snimak stroja u projektu je AUTORITET za taj projekt i ne mijenja se sam. Ovo ga samo
/// USPOREĐUJE s bibliotekom; promjena je uvijek izričita korisnikova odluka (E1b-4).
///
/// <para><b>Autoritet usporedbe je <see cref="MachineProduction.AreEquivalent"/>, ne verzija profila.</b>
/// Isti razlog kao kod <see cref="TechnologyApplication.IsStale"/>: uspoređuje se ono što odlučuje hoće li
/// se G-kod razlikovati, pa je detekcija točna po definiciji i ne uvodi paralelnu logiku. Konkretno to su
/// <c>Id</c>, <c>SafeZ</c>, <c>PostProcessorId</c>, <c>ProbeMacro</c> i <c>Name</c> — jedina polja profila
/// koja postprocesor čita.</para>
///
/// <para><b>Posljedica koja je namjerna i protuintuitivna:</b> <c>TouchOff</c> NIJE dio te usporedbe
/// (E1b-2), pa promjena samo tog polja u biblioteci NEĆE projekt prijaviti kao zastario. To je ispravno —
/// <c>TouchOff</c> je deklaracija stanja stroja i ne mijenja nijedan redak G-koda — ali se lako pogrešno
/// pročita, pa je zaključano testom.</para>
/// </summary>
public static class MachineApplication
{
    /// <summary>
    /// Stanje snimka prema biblioteci; <c>null</c> ako dio uopće nema stroj (neklasificiran, ADR-033).
    ///
    /// <para>Neklasificiran dio NIJE <see cref="MachineProfileState.Unknown"/>: ondje ne postoji snimak
    /// koji bi se s nečim uspoređivao, pa je to odsutnost stanja, a ne stanje.</para>
    /// </summary>
    public static MachineProfileState? Resolve(Part part, IReadOnlyList<MachineProfile> library)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(library);

        return Resolve(part.Machine, library);
    }

    /// <inheritdoc cref="Resolve(Part, IReadOnlyList{MachineProfile})"/>
    public static MachineProfileState? Resolve(MachineProfile? snapshot, IReadOnlyList<MachineProfile> library)
    {
        ArgumentNullException.ThrowIfNull(library);

        if (snapshot is null)
        {
            return null;
        }

        // Traženje po STABILNOM Id-u (ADR-006), ne po imenu: preimenovanje profila ne smije
        // razriješiti snimak kao nepoznat.
        MachineProfile? profile = null;
        foreach (var candidate in library)
        {
            if (candidate.Id == snapshot.Id)
            {
                profile = candidate;
                break;
            }
        }

        if (profile is null)
        {
            return MachineProfileState.Unknown;
        }

        return MachineProduction.AreEquivalent(snapshot, profile)
            ? MachineProfileState.Current
            : MachineProfileState.Stale;
    }

    /// <summary>
    /// Praktični oblik za mjesta kojima treba samo „treba li ponuditi ponovnu primjenu".
    ///
    /// <para>NAMJERNO <c>false</c> za <see cref="MachineProfileState.Unknown"/>: ondje nema profila koji bi
    /// se primijenio. Tko mora razlikovati ta dva slučaja, koristi <see cref="Resolve(Part, IReadOnlyList{MachineProfile})"/>.</para>
    /// </summary>
    public static bool IsStale(Part part, IReadOnlyList<MachineProfile> library)
        => Resolve(part, library) == MachineProfileState.Stale;
}
