using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Model.Simulation;

/// <summary>Faza u kojoj se stroj (planirano ili stvarno) nalazi.</summary>
public enum MachinePhase
{
    Idle = 0,
    Rapid = 1,
    Piercing = 2,
    Cutting = 3,
    Completed = 4,
}

/// <summary>Razdvojena vremena — temelj za analizu posla.</summary>
/// <param name="Cut">Proteklo vrijeme rezanja. [s]</param>
/// <param name="Rapid">Proteklo vrijeme brzih pomaka. [s]</param>
/// <param name="Pierce">Proteklo vrijeme probijanja. [s]</param>
public sealed record TimeBreakdown(double Cut, double Rapid, double Pierce)
{
    public double Total => Cut + Rapid + Pierce;
}

/// <summary>
/// ČISTI MODEL STANJA — bez ikakve ovisnosti o rendereru, SkiaSharpu ili WinUI-ju.
/// Isti oblik stanja opisuje planiranu simulaciju (SimulationEngine u Cam) i, u
/// budućnosti, STVARNI stroj (Live Monitor / Digital Twin): pozicija, gori li luk,
/// faza, aktivni potez. Živi u Core (a ne Cam) da renderer i ViewModeli ovise samo
/// o domenskom modelu, ne o CAM assemblyju (ADR — arhitektonski pregled RC1).
/// </summary>
/// <param name="Time">Vrijeme od početka. [s]</param>
/// <param name="Position">Trenutna pozicija torcha. [mm]</param>
/// <param name="TorchOn">Gori li luk (pierce ili rezanje).</param>
/// <param name="Phase">Faza stroja.</param>
/// <param name="SequenceIndex">Indeks aktivne CutSequence; -1 izvan sekvence.</param>
/// <param name="MoveIndex">Indeks aktivnog CutMove unutar sekvence; -1 ako nije rezanje.</param>
/// <param name="MoveProgress">Napredak aktivnog poteza t ∈ [0,1].</param>
/// <param name="Elapsed">Razdvojena protekla vremena.</param>
public sealed record SimulationState(
    double Time,
    Point2 Position,
    bool TorchOn,
    MachinePhase Phase,
    int SequenceIndex,
    int MoveIndex,
    double MoveProgress,
    TimeBreakdown Elapsed);

/// <summary>Checkpoint sesije — dovoljan za spremanje i nastavak BEZ ponovnog izračuna programa.</summary>
/// <param name="TimeSeconds">Pozicija na vremenskoj crti. [s]</param>
/// <param name="SpeedMultiplier">Brzina reprodukcije.</param>
public sealed record SimulationCheckpoint(double TimeSeconds, double SpeedMultiplier);
