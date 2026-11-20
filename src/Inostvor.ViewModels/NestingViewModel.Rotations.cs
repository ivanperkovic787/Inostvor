namespace Inostvor.ViewModels;

/// <summary>
/// Dopuštene rotacije rasporeda (profil posla, <c>NestingProfile.AllowedRotations</c>). Prekidači 0°/90°/180°/270°;
/// barem jedna rotacija uvijek ostaje uključena. Svaka promjena je vlastiti korak povijesti.
/// </summary>
public sealed partial class NestingViewModel
{
    private static readonly int[] AllRotations = [0, 90, 180, 270];

    /// <summary>Rotacija 0° dopuštena.</summary>
    public bool Rotation0
    {
        get => IsRotationAllowed(0);
        set => SetRotationAllowed(0, value, nameof(Rotation0));
    }

    /// <summary>Rotacija 90° dopuštena.</summary>
    public bool Rotation90
    {
        get => IsRotationAllowed(90);
        set => SetRotationAllowed(90, value, nameof(Rotation90));
    }

    /// <summary>Rotacija 180° dopuštena (npr. slaganje trokuta u parove).</summary>
    public bool Rotation180
    {
        get => IsRotationAllowed(180);
        set => SetRotationAllowed(180, value, nameof(Rotation180));
    }

    /// <summary>Rotacija 270° dopuštena.</summary>
    public bool Rotation270
    {
        get => IsRotationAllowed(270);
        set => SetRotationAllowed(270, value, nameof(Rotation270));
    }

    private bool IsRotationAllowed(int degrees)
        => _job.NestingProfile.AllowedRotations.Any(r => (((r % 360) + 360) % 360) == degrees);

    private void SetRotationAllowed(int degrees, bool allowed, string propertyName)
    {
        var current = AllRotations.Where(IsRotationAllowed).ToList();
        if (allowed == current.Contains(degrees))
        {
            return;
        }

        if (allowed)
        {
            current.Add(degrees);
            current.Sort();
        }
        else
        {
            current.Remove(degrees);
            if (current.Count == 0)
            {
                // Barem jedna rotacija mora ostati: prekidač se vraća pritisnut.
                OnPropertyChanged(propertyName);
                return;
            }
        }

        _job.SetNestingProfile(
            _job.NestingProfile with { AllowedRotations = current },
            "Rotacije rasporeda");
        RaiseRotationFlags();
    }

    private void RaiseRotationFlags()
    {
        OnPropertyChanged(nameof(Rotation0));
        OnPropertyChanged(nameof(Rotation90));
        OnPropertyChanged(nameof(Rotation180));
        OnPropertyChanged(nameof(Rotation270));
    }
}
