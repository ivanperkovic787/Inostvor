using System.Collections.Generic;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Cam.Rules;

/// <summary>
/// Kontekst za JEDNO pravilo nad jednim <see cref="MoveKind.Cut"/> potezom: sam potez + susjedi u sekvenci
/// (za kutove) + nominalni feed + KLASIFIKACIJA konture kojoj potez pripada (A-7.2, iz postojećeg
/// <c>ContourClassifier</c>-a). Bez G-koda. Pravilo čita geometriju/klasifikaciju, ali ih NIKAD ne mijenja.
/// </summary>
internal readonly record struct PathRuleContext(
    CutMove Move,
    CutMove? Prev,
    CutMove? Next,
    double BaseFeedRate,
    ContourClass Contour);

/// <summary>
/// ADR-040 A-7.1: feed-override na RASPONU poteza po arc-length udaljenosti [FromDistance, ToDistance] (mm od
/// početka poteza), s faktorom (0..1]. Whole-move pravila (A-1) vraćaju jednu zonu [0, Length]; distance-pravila
/// vraćaju parcijalne zone uz kut. <see cref="PathRuleProcessor"/> ih slaže u komadni profil (MIN po poziciji).
/// </summary>
internal readonly record struct FeedZone(double FromDistance, double ToDistance, double Factor);

/// <summary>
/// ADR-040 A-1/A-7.1: pravilo reza kao modifikator IZVEDENOG toolpatha. DOPRINOSI feed-zone(a) za trenutni
/// <see cref="MoveKind.Cut"/> potez (0..N zona) — nikad ne mijenja geometriju. Prazan doprinos = nema mišljenja.
/// Više pravila/zona kombinira se MIN faktorom po poziciji (u procesoru). Radi na CAM/toolpath IR-u (ne zna za G-kod).
/// </summary>
internal interface IPathRule
{
    void Contribute(in PathRuleContext ctx, ICollection<FeedZone> zones);
}
