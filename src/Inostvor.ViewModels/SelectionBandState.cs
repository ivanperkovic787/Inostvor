using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels;

/// <summary>
/// Nesting N2d: okvir selekcije (rubber-band) DOK se razvlači. Postoji samo između pritiska i otpuštanja —
/// nije dio rasporeda i nigdje se ne sprema.
///
/// Zaseban VM tip, a ne izravno renderski: prikaz ga prevodi u svoj oblik. Tako se pravilo izbora
/// (Window/Crossing) testira bez ijednog piksela.
/// </summary>
/// <param name="Bounds">Okvir u svjetskim koordinatama [mm], uvijek normaliziran.</param>
/// <param name="IsCrossing">
/// CAD konvencija: povlačenje ULIJEVO je Crossing (hvata i dodirnute), UDESNO je Window (samo cijele unutra).
/// </param>
public sealed record SelectionBandState(Aabb Bounds, bool IsCrossing);
