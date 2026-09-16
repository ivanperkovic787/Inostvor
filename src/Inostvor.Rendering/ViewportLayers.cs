namespace Inostvor.Rendering;

/// <summary>
/// VIDLJIVOST slojeva viewporta (ADR-023) — čista zastavica, BEZ semantike redoslijeda. Redoslijed
/// crtanja je fiksan u <c>SceneRenderer</c>. Display Options (Faza C) samo prebacuju ove bitove.
/// </summary>
[System.Flags]
public enum ViewportLayers
{
    None = 0,

    /// <summary>Ispuna zatvorenih kontura (ADR-016).</summary>
    Fill = 1 << 0,

    /// <summary>Obrisi kontura (Outer/Hole/Open).</summary>
    Geometry = 1 << 1,

    /// <summary>Rez + rapids (putanja).</summary>
    Toolpath = 1 << 2,

    /// <summary>Lead-in/out — zasebno od <see cref="Toolpath"/> (namjerno, ADR-023).</summary>
    Leads = 1 << 3,

    /// <summary>Preview markeri (pierce/start/smjer) — Faza B.</summary>
    Markers = 1 << 4,

    /// <summary>Footprint + origin + dimenzije (ADR-020/022).</summary>
    Reference = 1 << 5,

    /// <summary>Istaknuta kontura — UI-owned overlay (NIJE projekcija PartResult-a, ADR-023).</summary>
    Selection = 1 << 6,

    /// <summary>REZERVIRANO (ADR-023): dijagnostika (otvorene konture, self-intersection, hole
    /// containment, warning highlight) iz Validation/Review — budući sloj, ne implementira se sada.</summary>
    Diagnostics = 1 << 7,

    /// <summary>ADR-040 A-6: diskretan naglasak reznih segmenata pogođenih Path Rule-om (feed override).
    /// Čita <see cref="Core.Model.Toolpath.CutMove.Rule"/> — NIKAD ne rekalkulira pravilo. Default uključen.</summary>
    Rules = 1 << 8,

    /// <summary>
    /// Nesting N2b-1: ploha LIMA — ispunjeni pravokutnik, nijansu svjetliji od podloge, nacrtan ISPOD svega.
    /// Crta se samo kad scena nosi lim (<c>RenderScene.Sheet</c>), pa je uključen po zadanom bezopasan:
    /// scene bez lima izgledaju točno kao prije.
    ///
    /// Lim NIJE kontura. U Single Partu je dosad bio pravokutna kontura ubačena u scenu, pa se iscrtavao
    /// linijom kao i geometrija dijela — a lim je podloga, ne rez. Zato zaseban sloj.
    /// </summary>
    Sheet = 1 << 9,
}
