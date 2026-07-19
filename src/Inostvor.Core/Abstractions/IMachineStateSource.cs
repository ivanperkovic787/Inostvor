using Inostvor.Core.Model.Simulation;

namespace Inostvor.Core.Abstractions;

/// <summary>
/// Izvor stanja stroja — apstrakcija preko koje UI promatra i PLANIRANU simulaciju
/// i (budući) STVARNI stroj. Live Monitor / Digital Twin = nova implementacija ovog
/// sučelja hranjena telemetrijom (pozicija, stanje luka, M-kodovi) — bez ijedne
/// promjene u rendereru ili ViewModelima.
/// </summary>
public interface IMachineStateSource
{
    SimulationState Current { get; }

    event EventHandler? StateChanged;
}
