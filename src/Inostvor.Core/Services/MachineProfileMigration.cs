using Inostvor.Core.Model.Machines;

namespace Inostvor.Core.Services;

/// <summary>
/// E1 — POBOLJŠANJA UGRAĐENIH PROFILA DOSTIŽU I POSTOJEĆE INSTALACIJE.
///
/// <para><b>Nalaz (Ivan):</b> program za plazmu s plutajućom glavom izlazio je bez <c>M31</c> touch-offa.
/// Postprocesor je bio ispravan — <c>GCodePostBase.EmitPierceSequence</c> emitira <c>ProbeMacro</c> otkad
/// postoji. Nedostajao je u SAMOM PROFILU: biblioteka strojeva puni se ugrađenim profilima SAMO na prvom
/// pokretanju (<c>if (machines.GetAll().Count == 0)</c>), pa instalacija nosi snimku od dana instalacije.
/// Ugrađeni profil je otad dobio <c>ProbeMacro</c>, ali do korisnika to nikad nije stiglo.</para>
///
/// <para>M31 je bio samo simptom; problem je bio MIGRACIJA PODATAKA između verzija.</para>
///
/// <para><b>Pravilo: dopunjuje se, nikad ne prepisuje.</b> Korisnikova vrijednost je odluka i nadjačava
/// ugrađenu — i kad se razlikuju. Migracija je idempotentna: drugi prolaz nad već dopunjenim profilom ne
/// mijenja ništa.</para>
///
/// <para><b>Zašto SAMO <c>ProbeMacro</c>, a ne „sva prazna svojstva":</b> dopuna traži da se „nepostavljeno"
/// može razlikovati od „namjerno postavljeno". To vrijedi za prazan niz, ali ne i za brojeve — <c>SafeZ</c>
/// nema stanje „nije zadano", a <c>SafeZ = 0</c> nije prazno nego opasno. Zato se numerička polja NE diraju;
/// korisnikov <c>SafeZ = 30</c> ostaje 30 i kad ugrađeni profil danas nosi 10.</para>
/// </summary>
public static class MachineProfileMigration
{
    /// <summary>
    /// Dopuni profil iz odgovarajućeg ugrađenog predloška. Vraća ISTI zapis kad nema što dopuniti, pa
    /// pozivatelj po referenci vidi je li se išta promijenilo i sprema samo stvarno izmijenjene.
    /// </summary>
    /// <param name="existing">Profil iz korisnikove biblioteke.</param>
    /// <param name="builtIns">Današnji ugrađeni profili.</param>
    public static MachineProfile Fill(MachineProfile existing, IReadOnlyList<MachineProfile> builtIns)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(builtIns);

        if (existing.ProbeMacro.Length > 0)
        {
            return existing;   // korisnik je rekao svoje — i „M31" i „MOJ_PROBE" su njegova odluka
        }

        // SPAJANJE IDE PO SPOSOBNOSTIMA, NE PO IMENU. Ime je korisnik mogao promijeniti, a `Id` ugrađenog
        // profila se generira pri svakom pokretanju procesa, pa ni on ne veže zapis u bazi s današnjim
        // predloškom. Sposobnost je jedino što opisuje STROJ, a ne njegov zapis — i ujedno je točno ono
        // zbog čega touch-off uopće treba: plutajuća glava mora izmjeriti lim.
        var template = builtIns.FirstOrDefault(b =>
            b.ProbeMacro.Length > 0
            && string.Equals(b.PostProcessorId, existing.PostProcessorId, StringComparison.Ordinal)
            && b.Process == existing.Process
            && existing.Capabilities.Count > 0
            && b.Capabilities.All(existing.Has));

        return template is null ? existing : existing with { ProbeMacro = template.ProbeMacro };
    }

    /// <summary>
    /// Dopuni cijelu biblioteku i vrati SAMO izmijenjene zapise — pozivatelj sprema njih, a ne sve.
    /// </summary>
    public static IReadOnlyList<MachineProfile> FillAll(
        IReadOnlyList<MachineProfile> profiles, IReadOnlyList<MachineProfile> builtIns)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(builtIns);

        var changed = new List<MachineProfile>();
        foreach (var profile in profiles)
        {
            var filled = Fill(profile, builtIns);
            if (!ReferenceEquals(filled, profile))
            {
                changed.Add(filled);
            }
        }

        return changed;
    }
}
