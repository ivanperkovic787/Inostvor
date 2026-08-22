namespace Inostvor.ViewModels;

/// <summary>
/// ADR-035 Inc 2·C: radni način glavnog prozora. <see cref="Job"/> = puni pregled (Explorer/Canvas/
/// Properties/galerija). <see cref="SinglePart"/> = radni prostor jednog dijela (u 2·C-2 placeholder,
/// stvarni Single Part canvas dolazi u 2·C-3). Prijelaz je SAMO promjena moda — Job state se ne dira.
/// </summary>
public enum WorkspaceMode
{
    Job,
    SinglePart,
}
