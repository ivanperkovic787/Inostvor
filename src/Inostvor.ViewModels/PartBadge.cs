using Inostvor.Core.Abstractions;

namespace Inostvor.ViewModels;

/// <summary>
/// Primarni identitet vizualnog statusa dijela (ADR-022). Glif/boja su TRENUTAČNA vizualizacija;
/// <see cref="BadgeKind"/> je stabilan identitet (galerija/HUD mogu crtati vlastito bez diranja VM-a).
/// </summary>
public enum BadgeKind
{
    /// <summary>Samo geometrija (bez tehnologije/putanje).</summary>
    Geometry = 0,

    /// <summary>Ima geometriju, čeka tehnologiju/putanju.</summary>
    AwaitingToolpath = 1,

    /// <summary>Spremno za rez (toolpath postoji, bez upozorenja/grešaka).</summary>
    Ready = 2,

    /// <summary>Proizvodna upozorenja — operater odlučuje.</summary>
    Warning = 3,

    /// <summary>Geometrijska greška — rez blokiran.</summary>
    Error = 4,
}

/// <summary>
/// Izvedeni badge dijela (ADR-022) — JEDAN izvor istine za stablo i galeriju. Glif UVIJEK nosi
/// informaciju (distinktni oblici), boja je DODATNA (ne jedini nositelj — čitljivo neovisno o temi).
/// <see cref="ColorHex"/> je string da VM ostane WinUI-neovisan (App mapira hex → Brush).
/// </summary>
public readonly record struct PartBadge(BadgeKind Kind, string Glyph, string ColorHex, string Tooltip)
{
    /// <summary>Izvodi badge iz backend stanja (ADR-016): Error &gt; Warning &gt; faza.</summary>
    public static PartBadge From(PartStage stage, PartStatus status) => status switch
    {
        PartStatus.Error => new(BadgeKind.Error, "✖", "#F44747", "Greška — rez blokiran"),
        PartStatus.Warning => new(BadgeKind.Warning, "⚠", "#DAA520", "Upozorenje"),
        _ => stage switch
        {
            PartStage.ToolpathReady => new(BadgeKind.Ready, "◉", "#4EC94E", "Spremno za rez"),
            PartStage.AwaitingToolpath => new(BadgeKind.AwaitingToolpath, "◎", "#569CD6", "Čeka putanju"),
            _ => new(BadgeKind.Geometry, "○", "#909090", "Geometrija"),
        },
    };
}
