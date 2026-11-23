namespace Inostvor.ViewModels.Cad;

/// <summary>
/// Postavke pomagala crtanja (SNAP, GRID, POLAR, ORTHO) kakve prikazuje dijalog „Drafting Settings". Vrijednosti se primjenjuju odjednom
/// kao jedan korak Undo/Redo-a (<see cref="CadViewerViewModel.ApplyDraftingSettings"/>).
/// </summary>
public sealed class CadDraftingSettings
{
    public bool SnapOn { get; init; }

    public double SnapX { get; init; } = 10;

    public double SnapY { get; init; } = 10;

    public double SnapAngleDegrees { get; init; }

    public double SnapBaseX { get; init; }

    public double SnapBaseY { get; init; }

    /// <summary><c>true</c> = polarni snap, <c>false</c> = snap na rešetku.</summary>
    public bool PolarSnapType { get; init; }

    public bool GridOn { get; init; }

    public double GridStep { get; init; } = 10;

    public bool PolarOn { get; init; }

    public double PolarIncrementDegrees { get; init; } = 90;

    public IReadOnlyList<double> PolarAdditionalAngles { get; init; } = [];

    public bool OrthoOn { get; init; }
}
