# ADR-008 — RC1 arhitektonsko čišćenje (Faza 5)

## Status

Prihvaćen (RC1, prije zamrzavanja API-ja). Dopunjuje Baseline v1.1 — bez promjene
slojeva ni smjera ovisnosti; uklanja mrtvu vezu, duplikat i jedan miris slojevitosti.

## Kontekst

Završni pregled prije RC1 zamrzavanja javnog API-ja otkrio je tri stavke. Graf
ovisnosti je inače čist i slojevit, bez kružnih ovisnosti.

## Odluke

1. **Uklonjena mrtva ProjectReference `Inostvor.Cam → Inostvor.Geometry`.**
   Nijedan tip iz Geometry nije se koristio u Cam kodu (samo u .csproj). Cam radi
   nad `Contour` (Core.Model) i sučeljima (Core.Abstractions); Geometry mu ne treba.

2. **Point-in-polygon konsolidiran u Kernel.** Even-odd ray casting bio je
   dupliciran u `ContourClassifier` (Geometry) i `LeadContainment` (Cam). Sada je
   jedan primitiv `MathUtil.PointInPolygon(polygon, point)` (uz `SignedArea`/`IsCcw`);
   oba modula ionako ovise o Kernelu. LeadContainment even-odd preko više prstenova
   = XOR pripadnosti po prstenu (poligon-s-rupama).

3. **Simulacijski PODATKOVNI model premješten iz Cam u Core.**
   `SimulationState`, `MachinePhase`, `TimeBreakdown`, `SimulationCheckpoint` →
   `Inostvor.Core.Model.Simulation`; `IMachineStateSource` → `Inostvor.Core.Abstractions`.
   LOGIKA (`SimulationEngine`, `SimulationSession`) ostaje u `Inostvor.Cam.Simulation`.
   Razlog: `SceneRenderer` je crtao plamen iz `SimulationState`, pa je Rendering
   ovisio o CIJELOM CAM assemblyju zbog jednog podatkovnog tipa — kršenje načela
   "renderer nema CAM ovisnost" (M4). Sada `Rendering → Core` (uklonjena
   `Rendering → Cam`). Model je i logično domenski (opisuje i budući STVARNI stroj /
   Live Monitor, ne samo planiranu simulaciju), pa Core mu je pravi dom.

## Posljedice

- Smjer ovisnosti ostaje acikličan; Rendering više ne poznaje CAM.
- Javni API se ovime mijenja (namespace simulacijskih tipova) — namjerno prije
  RC1 freeze-a, ne poslije.
- `PipelineVersion` se NE mijenja (nema promjene izlaza putanje).
- Zaostala prazna datoteka `src/Inostvor.Cam/Simulation/SimulationState.cs` može
  se obrisati (alat je nije mogao ukloniti automatski).
