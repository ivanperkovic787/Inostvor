namespace Inostvor.Cad;

/// <summary>
/// Postavke crtanja koje korisnik mijenja tijekom rada (OSNAP, OTRACK, ORTHO, GRID, LWT, vrste snapa te SNAP rešetka i POLAR praćenje). Promjena se
/// zapisuje u povijest crteža (Undo/Redo) kao korak koji NE mijenja sadržaj pa ni oznaku „izmijenjeno“ (kao sistemske varijable u AutoCAD-u).
/// Zadane vrijednosti dodanih članova odgovaraju stanju prije SNAP/POLAR naredbi, pa stariji pozivi ostaju ispravni.
/// </summary>
public sealed record CadViewSettings(
    bool Osnap,
    bool Otrack,
    bool Ortho,
    bool Grid,
    bool Lwt,
    CadSnapKinds SnapKinds,
    bool Snap = false,
    bool Polar = false,
    double SnapX = 10,
    double SnapY = 10,
    double SnapAngle = 0,
    double GridStep = 10,
    double PolarIncrement = 90,
    bool PolarSnap = false,
    double SnapBaseX = 0,
    double SnapBaseY = 0,
    IReadOnlyList<double>? PolarAdditionalAngles = null)
{
    /// <summary>Dodatni polarni kutovi (nikad <c>null</c>).</summary>
    public IReadOnlyList<double> PolarAdditional => PolarAdditionalAngles ?? [];

    public bool Equals(CadViewSettings? other)
        => other is not null
            && Osnap == other.Osnap && Otrack == other.Otrack && Ortho == other.Ortho && Grid == other.Grid && Lwt == other.Lwt
            && SnapKinds == other.SnapKinds && Snap == other.Snap && Polar == other.Polar && SnapX == other.SnapX && SnapY == other.SnapY
            && SnapAngle == other.SnapAngle && GridStep == other.GridStep && PolarIncrement == other.PolarIncrement && PolarSnap == other.PolarSnap
            && SnapBaseX == other.SnapBaseX && SnapBaseY == other.SnapBaseY && PolarAdditional.SequenceEqual(other.PolarAdditional);

    public override int GetHashCode()
    {
        var hash = default(HashCode);
        hash.Add(Osnap);
        hash.Add(Otrack);
        hash.Add(Ortho);
        hash.Add(Grid);
        hash.Add(Lwt);
        hash.Add(SnapKinds);
        hash.Add(Snap);
        hash.Add(Polar);
        hash.Add(SnapX);
        hash.Add(SnapY);
        hash.Add(SnapAngle);
        hash.Add(GridStep);
        hash.Add(PolarIncrement);
        hash.Add(PolarSnap);
        hash.Add(SnapBaseX);
        hash.Add(SnapBaseY);
        foreach (var a in PolarAdditional)
        {
            hash.Add(a);
        }

        return hash.ToHashCode();
    }
}
