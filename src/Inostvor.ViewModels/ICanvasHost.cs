using System.ComponentModel;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Rendering.Scene;

namespace Inostvor.ViewModels;

/// <summary>
/// Ugovor koji <c>CanvasView</c> (ADR-035 Inc 2·B) KONZUMIRA — dijeljeno stanje viewporta,
/// simulacije, toolpatha i HUD-a. Canvas je novi POGLED na postojeće stanje, nikad njegov vlasnik;
/// host (Job = <see cref="MainViewModel"/>, kasnije Single Part) drži i mijenja stanje, canvas ga
/// samo prikazuje i piše kameru (pan/zoom) kroz <see cref="Viewport"/>.
///
/// Nasljeđuje <see cref="INotifyPropertyChanged"/> da OneWay x:Bind (HUD naziv/footprint/faza/mjerilo,
/// LastToolpath) prati promjene. Scale-bar izračun OSTAJE u hostu (ADR-035 Inc 2·B odluka); canvas
/// dobiva gotove <see cref="HudScale"/>/<see cref="HudScaleBarPixels"/>.
/// </summary>
public interface ICanvasHost : INotifyPropertyChanged
{
    ViewportViewModel Viewport { get; }

    SimulationViewModel Simulation { get; }

    ToolpathProgram? LastToolpath { get; }

    bool HasHud { get; }

    string HudName { get; }

    string HudFootprint { get; }

    string HudStage { get; }

    string HudScale { get; }

    double HudScaleBarPixels { get; }

    /// <summary>
    /// ADR-035 (2·C-3b1b): opcionalni OVERRIDE viewport reference (footprint + nul-točka). <c>null</c> =
    /// postojeće ponašanje (granice scene + svjetska (0,0)); zadan = crtaj njegov Bounds/Origin. Single Part
    /// ga postavlja na placement dijela (bbox + nul-točka na limu); Job vraća <c>null</c> (nepromijenjeno).
    /// </summary>
    ReferenceFrame? Reference { get; }

    /// <summary>
    /// ADR-040 A-6: legenda Path Rules preview-a — po jedna već-formatirana stavka po STVARNO pogođenom
    /// pravilu u <see cref="LastToolpath"/> (dedup po Kind+Threshold+Factor+RuleSetName). Prazna kad nema
    /// pogođenih poteza. HUD je prikazuje ispod faze; NE odražava aktivna pravila u biblioteci, samo rezultat.
    /// </summary>
    IReadOnlyList<string> RuleLegend { get; }

    /// <summary>ADR-040 A-6: ima li legenda barem jednu stavku (za vidljivost HUD sekcije).</summary>
    bool HasRuleLegend { get; }
}
