using Inostvor.Kernel.Primitives;

namespace Inostvor.Rendering.Scene;

/// <summary>
/// ADR-035 (2·C-3b1b): opcionalni OVERRIDE viewport reference (ADR-020) — koje granice (footprint) i
/// koju nul-točku crtati, neovisno o granicama cijele scene. Kad je <c>null</c>, renderer koristi
/// postojeće ponašanje (<see cref="RenderScene.Bounds"/> + svjetska (0,0)); kad je zadan, koristi njega.
/// Bez posebnog Job/Single-Part slučaja u rendereru — samo „override ili default".
///
/// <para>Single Part: <see cref="Bounds"/> = <c>placement.BoundingBox</c> (AABB rotiranog DIJELA na limu,
/// ne lim), <see cref="Origin"/> = <c>placement.Position</c> (kamo part-(0,0) padne na lim — pivot rotacije).</para>
/// </summary>
public sealed record ReferenceFrame(Aabb Bounds, Point2 Origin, int RotationDegrees = 0);
