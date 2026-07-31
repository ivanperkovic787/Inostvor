using Inostvor.Core.Model.Project;

namespace Inostvor.Core.Abstractions;

/// <summary>
/// Deterministički otisak ULAZA za CAM obradu jednog dijela (ADR-014) — NIJE identitet objekta
/// (to je <see cref="Part.Id"/>). Izvodi se iz geometrije (DXF sadržaj / oblik + parametri),
/// tehnologije rezanja i debljine; NE ovisi o količini/materijalu/nazivu/boji. Isti otisak ⇒ isti
/// <see cref="PartResult"/> (do PartId-a) — ključ za caching inkrementalnog reprocesiranja.
/// </summary>
public readonly record struct PartProcessingFingerprint(string Value);

/// <summary>
/// Računa <see cref="PartProcessingFingerprint"/> — JEDINO mjesto koje definira „što je CAM-ulaz".
/// Novo polje na <see cref="Part"/> automatski je metapodatak dok ga se eksplicitno ne uključi ovdje.
/// </summary>
public interface IPartFingerprintService
{
    PartProcessingFingerprint Compute(Part part, IReadOnlyList<ProjectDxfSource> dxfSources);
}
