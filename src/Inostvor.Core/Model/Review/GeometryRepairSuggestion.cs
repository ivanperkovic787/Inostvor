namespace Inostvor.Core.Model.Review;

/// <summary>
/// Vrsta mogućeg popravka geometrije. Enum (ne slobodan tekst) jer u V2 svaki
/// Kind dobiva "Apply" implementaciju kao IUndoableCommand (ADR-007) — RC1
/// prijedloge isključivo prikazuje.
/// </summary>
public enum RepairKind
{
    /// <summary>Spoji otoke jednim rezom kroz kanal — jedan pierce, kanal postaje širine kerfa.</summary>
    BridgeIslands = 0,

    /// <summary>Geometrijski sjedini otoke u jednu konturu.</summary>
    MergeIslands = 1,

    /// <summary>Proširi uski kanal/detalj na najmanje širinu kerfa.</summary>
    WidenChannelToKerf = 2,

    /// <summary>Ukloni rupu koja je premala da bi se izrezala.</summary>
    RemoveTinyHole = 3,

    /// <summary>Zamijeni detalj jednim ravnim prorezom (slot) širine kerfa.</summary>
    ReplaceWithSingleSlot = 4,

    /// <summary>
    /// Isključi konturu iz reza (pomoćne linije: savijanje, oznake, konstrukcija).
    /// V2: per-contour override kao IUndoableCommand; RC1: samo prijedlog.
    /// </summary>
    ExcludeFromCutting = 5,
}

/// <summary>
/// Opis mogućeg rješenja nalaza Manufacturing Reviewa (ADR-007). U RC1 se samo
/// prikazuje operateru; nikakva se izmjena geometrije ne primjenjuje.
/// </summary>
/// <param name="Kind">Vrsta popravka (stabilna za V2 Apply implementacije).</param>
/// <param name="Description">Objašnjenje operateru (hrvatski, s konkretnim brojkama).</param>
public sealed record GeometryRepairSuggestion(RepairKind Kind, string Description);
