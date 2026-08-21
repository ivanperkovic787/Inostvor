namespace Inostvor.ViewModels;

/// <summary>
/// ADR-027: JEDNA Job-razina operaterska pauza (M0). Isti izvor za Properties podnožak i Single Part
/// panel — bez dva odvojena toggle-a. Implementira <see cref="MainViewModel"/>; paneli ga dijele kao
/// singleton, pa toggle u bilo kojem panelu mijenja istu vrijednost.
/// </summary>
public interface IOperatorPauseState
{
    /// <summary>Je li automatska pauza (M0) uključena. TwoWay iz UI-a.</summary>
    bool PauseEnabled { get; set; }

    /// <summary>Interval između pauza (minute rada stroja). TwoWay — ureduje se u Properties I u Single Partu.</summary>
    double PauseIntervalMinutes { get; set; }
}
