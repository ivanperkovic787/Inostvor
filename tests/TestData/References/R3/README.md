# R3 — fiksne reference za periodične SPLINE uzorke (P-B0)

Plan: `docs/design/R3-DWG-PLAN.md` §12.5, §12.8. Uzorci: `tests/TestData/ByVendor/dwg dopuna/S1_Closed`, `S2_rational`,
`S3_periodic_deg2` (AutoCAD LT 2013, AC1027) i `S1_Coincident_open` (samo karakterizacija).

| Datoteka | Izvor | Kako se ponavlja |
|---|---|---|
| `periodic-refs.json` | `tools/r3-reference/periodic_refs.py` — **neovisni** evaluator (ezdxf), iz **sirovih DXF** podataka (provjereno prema izravnom čitanju DXF teksta); AutoCAD `LIST` reference upisane ručno (vlasnik) | `python3 tools/r3-reference/periodic_refs.py "tests/TestData/ByVendor/dwg dopuna" tests/TestData/References/R3/periodic-refs.json` (bilježi verzije pythona, ezdxf-a i numpyja te SHA-256 ulaza) |
| `periodic-dwg-raw.json` | `spikes/R3PA-PeriodicAlignment --json=…` — sirovi DWG periodični nizovi kako ih vraća ACadSharp 3.8.0 (bez ikakve obrade) | `dotnet run --project spikes\R3PA-PeriodicAlignment -c Release -- "<mapa uzoraka>" S1_Closed S2_rational S3_periodic_deg2 --json=tests\TestData\References\R3\periodic-dwg-raw.json` |
| `dxf-characterization.json` | `R3PeriodicCharacterizationTests` — snimka **današnjeg** DXF izlaza (nije tvrdnja o ispravnosti) | varijabla `INOSTVOR_R3_CHAR_RECORD=1` (test zapiše i namjerno padne), zatim bez varijable |

Python i ezdxf nisu ovisnosti INOSTVOR-a; .NET testovi čitaju samo JSON. Promjena uzorka mijenja SHA-256 i ruši
test cjelovitosti (`R3PB0_Reference_IzIstihUzoraka`).

## Zapis generiranja (P-B0, 2026-10-14)

- `periodic-refs.json`: Python 3.10.12, **ezdxf 1.4.4**, numpy 2.2.6. Generator je determinističan (dva pokretanja daju
  bajt-identičan izlaz). Sirovi podaci ezdxf-a provjereni su prema izravnom čitanju DXF teksta (`verifiedAgainstDxfText`).
  Formule (u JSON-u, `formulas`): površina = ½∮(x·y′ − y·x′)du, duljina = ∫|C′|du — Gauss–Legendre 20 točaka × 50
  podintervala po rasponu čvorova; gabarit iz 262 145 jednoliko raspoređenih u; točke na 257 u; tangente na krajevima domene.
- `periodic-dwg-raw.json`: ACadSharp 3.8.0, sirovi nizovi bez obrade.
- `dxf-characterization.json`: današnji izlaz `NetDxfImporter` (pravila 4 / `r4`). S1 je odbijen (`DEGENERATE_ENTITY`);
  S1_Coincident, S2 i S3 su uvezeni (256 segmenata).

Ulazni SHA-256:

| Uzorak | DXF | DWG |
|---|---|---|
| S1_Closed | `E59BAE8919F6290720302BECA598FE9A2817299F611EC2F586427AA03376D4B5` | `26DE04DA031A5C421BFEECD2BF3650413AD195A59CBF9BF88E15044DCC4FF879` |
| S2_rational | `5F4EB6B66916106C8AF37A2C379EF73355F7FAA74A110CCE74E377F76EF6EFAE` | `20CEDA47789162073FBA22B7F4108B543900426FD15BD8EC4F480E6CA99DC14E` |
| S3_periodic_deg2 | `97F93ADA3EC1F7CA45C5A4D197BE5E6717E605259DAFED6F9923DA8DA80FE55A` | `5DE8317EEF1BACE5E16695DD41F909D510EB6C20E3CDC4E897206AFC94107C54` |
| S1_Coincident_open (samo karakterizacija) | `A577672A8C7E7211E30E3D0604404E33DBE48657B9A0AD5E3252E63205FF10F1` | — |

## P-B: `knotPoints` (2026-10-15)

- `periodic-refs.json` dobiva polje `samples.<uzorak>.knotPoints` (S1: 19, S2: 28, S3: 22 točke; t_k − δ, t_k, t_k + δ,
  δ = 1e-6 · T, plus krajevi domene) i `parameters.knotDeltaRelative`. Isti generator, isti alati.
- Postojeća polja **nepromijenjena**: `tools/r3-reference/compare_refs.py` prema verziji iz `7f7f9a5` → „razlika u
  postojećim poljima: 0".
- Novi SHA-256 datoteke: `88D9B4EB78E16EB29D3CF4C78AC36D76B0F4A732B19B33B5AEB92011F8833CF7` (namjerna promjena, tip C).
