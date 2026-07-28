namespace Inostvor.Core.Model.Machines;

/// <summary>
/// Sposobnost stroja (hardver/opcija). Deklarativan skup na <see cref="MachineProfile"/> —
/// kod provjerava <see cref="MachineProfile.Has"/>, NIKAD ne grana po TIPU stroja. Otvoren
/// za nove sposobnosti bez izmjene postojećeg koda (budući procesi: marking, drilling, rotary…).
/// </summary>
public enum MachineCapability
{
    /// <summary>Torch height control — automatska regulacija visine gorionika.</summary>
    Thc = 0,

    /// <summary>Plutajuća glava — touch-off dodirom prekidača.</summary>
    FloatingHead = 1,

    /// <summary>Ohmski senzor visine (dodir vrhom mlaznice).</summary>
    Ohmic = 2,

    /// <summary>Alat za obilježavanje (marker / scriber / punch).</summary>
    Marker = 3,

    /// <summary>Bušenje.</summary>
    Drill = 4,

    /// <summary>Rotacijska os (rezanje cijevi/profila).</summary>
    Rotary = 5,
}
