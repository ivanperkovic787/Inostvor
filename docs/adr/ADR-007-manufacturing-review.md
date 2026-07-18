# ADR-007 — Manufacturing Review (dijagnostika izradivosti)

## Status

Prihvaćen (RC1). Opseg RC1 = dijagnostika i objašnjenje; V2 = interaktivna primjena popravaka.

## Kontekst

Kerf kompenzacija može PROMIJENITI TOPOLOGIJU geometrije: uski prolaz rupe raspada
se na dva ili više otoka (dva pierca, a dio proreza između njih ostaje NEIZREZAN —
na dijelu ostaje most materijala kojeg u DXF-u nema), rupa uža od kerfa potpuno
nestaje (tiho se nikad ne reže), sitni detalji ispadaju. Rezultat rezanja tada NIJE
ekvivalentan originalnom DXF-u, a operater to bez pomoći otkrije tek na limu.
Slučaj otkriven na stvarnom dijelu (LUBANJA_VW_200x190.dxf: 21 kontura → 22
sekvence; uska suzasta rupa razdvojena na 2 reza).

Postojeća validacija (M3, `IValidationRule`) radi BEZ tehnologije — kerf u tom
trenutku nije poznat, pa ova klasa problema tamo ne može živjeti.

## Odluka

1. **Novi Core koncept:** `IManufacturingReviewer` — analiza (konture, tehnologija)
   → `ManufacturingFinding` nalazi. Odvojen od `IValidationRule` jer zahtijeva
   `TechnologySettings`; pokreće se nakon klasifikacije, čim je tehnologija poznata.
2. **Nalaz nosi prijedloge popravka:** `GeometryRepairSuggestion` (Kind + opis).
   U RC1 prijedlozi se ISKLJUČIVO PRIKAZUJU. U V2 svaki prijedlog dobiva "Apply"
   kao `IUndoableCommand` (pravilo #5) — model je projektiran za to od početka,
   zato je `RepairKind` enum, a ne slobodan tekst.
3. **Implementacija u Cam modulu:** `KerfTopologyReviewer` (internal, registriran
   kroz `AddInostvorCam`) — koristi ISTI `IKerfOffsetService` kao generator
   putanje, pa je nalaz uvijek konzistentan sa stvarnim rezom. Detekcija RC1:
   broj offset prstenova po zatvorenoj konturi (0 = nestaje, ≥2 = raspad).
4. **Prikaz kroz postojeću infrastrukturu:** nalazi se pretvaraju u
   `ValidationIssue` (stabilan kod, ContourId, lokacija) i ulaze u VALIDACIJA
   panel — klik radi postojeći ZoomToIssue (centriranje + isticanje + marker).
   Properties panel prikazuje objašnjenje i prijedloge odabranog nalaza.
5. **Težina:** RC1 nalazi su Warning (ne blokiraju putanju — operater odlučuje).

## Stabilni kodovi nalaza

- `KERF_SPLITS_CONTOUR` — offset konture raspada se na N ≥ 2 otoka.
- `KERF_REMOVES_CONTOUR` — offset konture potpuno nestaje.

Detekcije koje NISU u RC1 opsegu (V2, zahtijevaju usporedbu oblika, ne samo broja
prstenova): vanjski utor uži od kerfa koji se offsetom "zatvori", lokalna
odstupanja oblika unutar istog broja prstenova.

## RepairKind (V2 će implementirati Apply)

`BridgeIslands` (jedan pierce, rez kroz kanal — kanal postaje širine kerfa),
`MergeIslands`, `WidenChannelToKerf`, `RemoveTinyHole`, `ReplaceWithSingleSlot`.

## Posljedice

- Operater vidi problem, lokaciju i moguća rješenja PRIJE stroja; ništa se ne
  popravlja automatski.
- Regresijski DXF-ovi po tipu topološke promjene u `tests/TestData/Regression/`.
- `PipelineVersion` se NE povećava: review ne mijenja izlaz putanje.
