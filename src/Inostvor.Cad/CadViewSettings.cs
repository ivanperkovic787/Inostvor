namespace Inostvor.Cad;

/// <summary>
/// Postavke crtanja koje korisnik mijenja tijekom rada (OSNAP, OTRACK, ORTHO, GRID, LWT i vrste snapa). Promjena se zapisuje u povijest
/// crteža (Undo/Redo) kao korak koji NE mijenja sadržaj pa ni oznaku „izmijenjeno“ (kao sistemske varijable u AutoCAD-u).
/// </summary>
public sealed record CadViewSettings(bool Osnap, bool Otrack, bool Ortho, bool Grid, bool Lwt, CadSnapKinds SnapKinds);
