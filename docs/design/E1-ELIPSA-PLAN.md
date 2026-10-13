# E1 — ispravak semantike granica eliptičnog luka (inventura i mini-plan)

**Status:** PLAN — vlasnik 2026-10-12: GO samo za inventuru i planiranje. **Nema** GO-a za kod, promjenu verzija ni izmjenu R0.
**Odnos:**
- `E1-ELIPSA-STARTANGLE-ISTRAZIVANJE.md` (nalaz);
- R0 (`R0-ZLATNA-BAZA-PLAN.md`);
- R1 (`R1-ZAJEDNICKA-PRETVORBA-PLAN.md`);
- F0 (identitet uvoza);
- ADR-047 §9.

Prihvaćene odluke: E-1 (prije R2), E-2 (pretvorba u Common, adapteri prenose vrijednost i semantiku), E-3 (testovi prvo), E-4 (selektivni R0).

## 1. Cilj i granice

**Cilj:** granice eliptičnog luka (početak/kraj) tumače se prema svojoj **izričitoj** semantici. netDxf daje polarni kut u stupnjevima, a pretvorba ga pretvara u parametar t = atan2(a·sin θ, b·cos θ).

**Nepromjenjivo:**
- formula točaka na elipsi i smjer (CCW, rastući t);
- broj koraka (`b²/a`, 0,01 mm, 8 … `MaxChordsPerArc`);
- `PipelineVersion` 11;
- **sve** ostale entitete i datoteke R0.

**Izvan opsega:**
- R2 (teselacija, evaluator splinea);
- R3 i T-E5 (ACadSharp, usporedba DXF/DWG);
- popravci drugih uočenih grešaka;
- obrezivanje cachea.

## 2. Inventura (pregledano, bez izmjena)

### 2.1 Produkcijski kod koji se dira

| Datoteka | Danas | Promjena |
|---|---|---|
| `src/Inostvor.Import.Common/CadModel.cs` | `CadEllipse(…, StartAngleDeg, EndAngleDeg, IsFull)` — naziv sugerira kut, semantika nedefinirana | novo `enum CadEllipseBounds { PolarAngleDegrees, ParameterRadians }`; `CadEllipse(…, CadEllipseBounds Bounds, double Start, double End, bool IsFull)` |
| `src/Inostvor.Import.Common/CadConversion.cs` → `SampleEllipse` | `startParam = DegToRad(StartAngleDeg)`, `endParam = DegToRad(EndAngleDeg)` | `ToParameter(bound)`: za `PolarAngleDegrees` θ = DegToRad(v), t = atan2(a·sin θ, b·cos θ); za `ParameterRadians` t = v. Ostatak funkcije ostaje doslovno isti. |
| `src/Inostvor.Import.Common/CadConversion.cs` → `CadConversionRules.Version` | 1 | **2** (+ komentar povijesti: „v2: E1 — granice elipse po izričitoj semantici") |
| `src/Inostvor.Import.NetDxf/NetDxfCadReader.cs` | prenosi `ellipse.StartAngle`/`EndAngle` | prenosi iste vrijednosti **bez aritmetike** uz `Bounds = PolarAngleDegrees` (semantika netDxf-a, potvrđena testom T-E1) |
| `src/Inostvor.Import.NetDxf/NetDxfImporter.cs` → `ConversionRulesVersion` | 1 | **2** |

**Bez uvjetne grane po vrijednosti kuta i bez posebne grane „ako je netDxf".** Pretvorba odlučuje isključivo po `Bounds`. Budući ACadSharp adapter (R3) predaje `ParameterRadians` iz `StartParameter`/`EndParameter`.

Identitet se mijenja **sam**: `NetDxfImportIdentityProvider` čita `ConversionRulesVersion`, pa nastaje `import=DXF:netDxf@r2+3.0.1`.
- `PipelineVersion` se ne dira. Inventura nije našla ovisnost o elipsi nakon `ImportedEntity`.
- Core, Kernel, Geometry, Cam, ViewModels, App i Data se ne mijenjaju.

### 2.2 Postojeći testovi pogođeni namjerno (izričito deklarirano)

| Test | Vrsta | Promjena |
|---|---|---|
| `Import.Common.Tests/ArchitectureTests.Verzija_ParFiksiran` | **B** | očekivano (1, 1, `r1`) → (2, 2, `r2`) — par se diže usklađeno |
| R0 infrastruktura (`R0Baseline`, `R0BaselineTests.Blagoslov…`, `tools/bless-r0.ps1`) | **C** | dodaje se selektivni blagoslov (§4); usporedbe i postojeća očekivanja se ne mijenjaju |
| `Core.Tests/F0ImportIdentityTests` (`r1` u sintetskom identitetu) | — | ne mijenja se (sintetski identitet, ne netDxf) |
| `Import.NetDxf.Tests/NetDxfImportIdentityProviderTests` | — | ne mijenja se (uspoređuje s konstantom, ne s literalom) |

### 2.3 Testovi koji koriste pogođene datoteke (rizik)

- `LUBANJA_sub_200x190.dxf` izvan R0 ne koristi nijedan test.
- `sub_93x51.dxf` koristi 17 Integration datoteka, uglavnom za nesting. U svakodnevnom gateu (bez `Mjerenje`) su:
  - `NestingRotationIdentityTests` (5);
  - `NestingTransformIdentityTests` (3);
  - dijelovi ostalih bez oznake mjerenja.
- Ispravak može zatvoriti 16 otvorenih kontura u nove rupe. To može promijeniti nesting (obrise ili NFP s rupama).
- **Pravilo:** svaki pad testa izvan unaprijed predviđenog popisa (§5, gate B1) = STOP i analiza. Promjena očekivanja samo uz zasebnu odluku vlasnika (B).
- Mjerni testovi (`Mjerenje`, izvan gatea) pokreću se jednom nakon ispravka, samo radi informacije.

## 3. Testovi (prvo reproduciraju grešku)

| # | Datoteka | Sadržaj | Prije ispravka | Nakon ispravka |
|---|---|---|---|---|
| **T-E1** | `tests/Inostvor.Import.NetDxf.Tests/EllipseSemanticsTests.cs` (novo) | `DxfDocument.Load(sub_93x51.dxf)`; za svaku `Ellipse` iz modelskog prostora usporediti `StartAngle`/`EndAngle` **objekta netDxf** s θ = atan2(b·sin t, a·cos t)·180/π, gdje su t (kodovi 41/42), a, b i rotacija pročitani iz **sirovog** DXF teksta prema handleu (tolerancija 1e-9°). Uz to potvrditi da se **razlikuju** od t·180/π za lukove izvan osi. | zeleno (dokazuje semantiku netDxf-a) | zeleno |
| **T-E2** | `tests/Inostvor.Integration.Tests/E1/E1EllipseTests.cs` (novo) | **Prije:** karakterizacija — krajevi uvezenih lukova u `sub_93x51` = točke na „kutu kao parametru" (stara formula, < 1e-9 mm), a od ispravnih udaljeni > 1 mm. **Nakon (namjerna inverzija, B):** čuvar — krajevi su **> 1 mm od stare pogrešne formule** i ≤ 1e-9 mm od ispravne. Pogrešna geometrija ostaje zapisana samo kao ono što se **ne smije** vratiti. | zeleno (karakterizacija) | zeleno (čuvar) |
| **T-E3** | isto | `sub_93x51.dxf`: (a) krajevi svakog luka = parametar t iz DXF-a (≤ 1e-9 mm, u `ImportedEntity`); (b) svaki kraj luka pada na kraj susjedne LINE/ARC (≤ 1e-6 mm); (c) **broj otvorenih kontura izmjeriti i zapisati** (hipoteza 16 → 0 se ne zadaje unaprijed — test traži samo da nijedan kraj luka ne ostane slobodan) | **crveno** | zeleno |
| **T-E3b** | isto | isto kao T-E3 za `LUBANJA_sub_200x190.dxf` — **obvezni zaseban slučaj** | **crveno** | zeleno |
| **T-E4** | `tests/Inostvor.Import.Common.Tests/CadEllipseTests.cs` (novo) | sintetska elipsa a = 20, b = 8, rotacija 30°, luk izvan osi: (a) polarni kut 45° → 112,5°: prva i zadnja točka = (a·cos t, b·sin t) uz t iz formule; (b) isti luk zadan kao **parametar** → iste točke; (c) kontrola: na osima (0 → 180°) obje semantike daju iste točke; (d) puna elipsa: oblik nepromijenjen | **ne prevodi se** dok nema `Bounds` → u koraku A piše se nad postojećim modelom (polje se tumači kao kut) i pada | zeleno; prilagodba na novi konstruktor je mehanička (**C**) |

Svi testovi učitavaju podatke kroz postojeće lokatore (`TestDataLocator`, `IntegrationChain`). Ništa se ne kopira u `tests/TestData` i ništa se ne mijenja na ulazima.

## 4. Selektivni blagoslov R0 (proširenje infrastrukture, C)

- **Popis dopuštenih datoteka zadaje se unaprijed, izvan koda testa:**
  - `tools/bless-r0.ps1 -Only "ByVendor/sub_93x51.dxf;ByVendor/LUBANJA_sub_200x190.dxf"`;
  - skripta postavlja `INOSTVOR_R0_BLESS_ONLY`.
- **Blagoslov u selektivnom načinu:**
  1. izračuna **sve** 153 datoteke;
  2. ako se **ijedna datoteka izvan popisa** razlikuje od reference (ulaz, L1, L2 ili redak sažetka) → **pada bez ikakvog zapisivanja** i ispisuje razliku po polju (postojeći diff alat);
  3. inače zapisuje **samo** zapise s popisa i njihove retke. Ostali retci sažetka moraju biti bajt-isti;
  4. zaglavlje: `commit` = HEAD + „radne izmjene E1", `ConversionRulesVersion` 2;
  5. za svaku dopuštenu datoteku ispisuje sažetak razlike: broj promijenjenih zapisa po vrsti, otvorene/vanjske/rupe prije → poslije (**izmjereno**), nova upozorenja ako ih ima.
- **Opći blagoslov** (bez `-Only`) u ovoj fazi skripta **odbija**: provjera da HEAD nije `7d2a841` uz neprazan `src/` traži `-Only`.
- **Provjera nakon blagoslova:**
  - `git diff --stat -- tests/Inostvor.Integration.Tests/Golden` mora pokazati **točno**: 4 zapisa (`*.L1.txt.gz` i `*.L2.txt.gz` za 2 datoteke) i `baseline.tsv`;
  - `git diff -- baseline.tsv` smije pokazati samo 2 retka podataka i retke zaglavlja (`commit`, `ConversionRulesVersion`).
  
  Sve drugo = STOP.

## 5. Redoslijed i gateovi (svaki uz zaseban GO za kod)

**Korak A — samo testovi (necommitano, dokaz greške):**
1. T-E1, T-E2 (karakterizacija), T-E3, T-E3b, T-E4 nad postojećim modelom.
2. **Gate A:** build 0; puni test očekivano **crven samo** na T-E3, T-E3b i T-E4; R0 i svi ostali testovi zeleni; T-E1 i T-E2 zeleni. Šaljem ispis neuspjelih testova kao dokaz.

**Korak B — ispravak:**
1. `CadEllipseBounds`, `ToParameter`, adapter, obje verzije → 2, inverzija T-E2 (B), `Verzija_ParFiksiran` (B), T-E4 na novi konstruktor (C).
2. **Gate B1 (prije blagoslova):** build 0; puni test smije biti crven **samo** na:
   - `R0BaselineTests.Datoteka_IdenticnaBazi` za dvije dopuštene datoteke (dijagnostika `diff.L1/L2` se pregledava);
   - testovima nestinga koji koriste `sub_93x51.dxf` — **svaki takav pad se popisuje i analizira**; očekivanje se ne mijenja bez odluke vlasnika.
   
   Svaki drugi pad = STOP.

**Korak C — selektivni blagoslov:**
1. `tools\bless-r0.ps1 -ExpectedCommit <R1 commit> -Only "ByVendor/sub_93x51.dxf;ByVendor/LUBANJA_sub_200x190.dxf"`.
2. Pregled sažetka i provjera diffa iz §4.

**Korak D — završni gate:**
1. Puni gate **dva puta**: build 0, test 0, puni izlazi spremljeni, izlazni kodovi provjereni.
2. `git diff --stat`: promjene samo u datotekama iz §2.1, §3, §4, `CHANGELOG.md`, `docs/`.
3. Mjerni testovi jednom, samo radi informacije.

**Commit:** jedan commit E1 (kod + testovi + selektivna baza + dokumentacija).

## 6. Kriteriji prihvaćanja
1. T-E1 dokazuje semantiku netDxf-a na samom objektu netDxf. T-E3/T-E3b/T-E4 su bili crveni prije ispravka (gate A), a zeleni su nakon njega.
2. Za obje proizvodne datoteke: nijedan kraj eliptičnog luka nije slobodan. Broj otvorenih kontura prije → poslije je izmjeren i zapisan.
3. R0: razlike samo u dvije dopuštene datoteke; ostalih 151 bajt-identične; opći blagoslov nije korišten.
4. `CadConversionRules.Version = 2`, `ConversionRulesVersion = 2`, identitet `import=DXF:netDxf@r2+3.0.1`, `PipelineVersion = 11`.
5. Adapter bez aritmetike (arhitekturni testovi i dalje zeleni). Odluka o semantici je isključivo po `CadEllipseBounds`.
6. `CHANGELOG.md`: ispravak eliptičnih lukova; jednokratni preračun svih DXF dijelova; G7 potvrde na DXF dijelovima ponovno potrebne.
7. ADR-047 §9: sumnja zatvorena, uz upućivanje na E1.

## 7. Rezultat gatea A (2026-10-12, necommitano)
- Build 0. Test 1 (očekivano): **točno 3 neuspjela** — `T_E4a_LukIzvanOsi…`, `T_E3_Sub93x51…`, `T_E3b_LubanjaSub…`.
- Zeleni:
  - T-E1 (`Import.NetDxf.Tests` 42/42) — netDxf sprema polarni kut;
  - T-E2 (karakterizacija);
  - T-E4c, T-E4d;
  - **svih 153 R0**;
  - svi ostali projekti nepromijenjeni po broju (Kernel 142, Core 751, Data 97, Cam 218, Post 100, Geometry 80, Rendering 45, ViewModels 1013).
- T-E3/T-E3b odstupanja po handleu:
  - krajevi luka od ispravnog parametra **1,227 / 1,438 / 2,626 / 2,870 mm**;
  - udaljenost od najbližeg susjeda 0,865 – 2,870 mm.
  
  Isti uzorak u obje datoteke.
- `git diff --stat` prazan (nijedna postojeća datoteka nije izmijenjena). Nove su samo 3 testne datoteke i 2 dokumenta.
- **Dokaz uzroka i greške je potpun.** Korak B čeka zaseban GO.

## 8. Rezultat gatea B1 (2026-10-12, necommitano, prije blagoslova)
- Build 0. Test 1 (očekivano): **točno 2 neuspjela**, `R0BaselineTests.Datoteka_IdenticnaBazi` za
  `ByVendor/sub_93x51.dxf` i `ByVendor/LUBANJA_sub_200x190.dxf`.
- Ostalih 151 R0 datoteka: identične bazi.
- **Nijedan nesting test nije pao.**
- Zeleni:
  - T-E1;
  - T-E2 (čuvar);
  - T-E3, T-E3b;
  - T-E4a/b/c/c'/d;
  - Import.Common 24/24, NetDxf 42/42;
  - svi ostali projekti s istim brojem testova kao prije.
- **L1, obje datoteke:**
  - samo 124 retka `seg`, sva u 8 entiteta `ELLIPSE` (x1/y1/x2/y2);
  - isti broj redaka (1906, odnosno 2082) i isti broj segmenata po entitetu;
  - nijedna razlika u upozorenjima, entitetima, slojevima ni jedinicama.
  
  Provjereno čitanjem `expected/actual.L1`.
- **L2, izmjereno:**

  | Datoteka | Prije | Poslije |
  |---|---|---|
  | `sub_93x51.dxf` | 1 vanjska, 3 rupe, **16 otvorenih**, 16× `OPEN_CONTOUR` | 1 vanjska, **7 rupa**, **0 otvorenih**, 0 nalaza |
  | `LUBANJA_sub_200x190.dxf` | 2 vanjske, **16 otvorenih**, 16× `OPEN_CONTOUR` | **6 vanjskih**, 0 rupa, **0 otvorenih**, 0 nalaza |

- **Napomena za LUBANJA_sub:**
  - ista 4 oblika koja su u `sub_93x51` rupe ovdje postaju **samostalne vanjske konture**;
  - crtež nema ploču koja bi ih obuhvatila: nijedan postojeći obris ne sadrži njihove okvire (x ±41,7, y −73,2 … −32,2).
  
  Ovo je posljedica sadržaja crteža, a ne klasifikacije.
- Verzije: `CadConversionRules.Version` 2, `ConversionRulesVersion` 2, identitet `import=DXF:netDxf@r2+3.0.1`, `PipelineVersion` 11.
- `git diff --stat`: 4 produkcijske datoteke (+52/−14) i `ArchitectureTests.cs`; nove testne datoteke i dokumenti.
  `Golden/` nije diran.

## 9. Provjera namjere — `LUBANJA_sub_200x190.dxf` (2026-10-12, čeka odluku vlasnika)

**Namjera crteža (vlasnik, CAD snimka):**
- puni dizajn je lubanja s maskom: dva filtra s prorezima, donji dio maske i logo sa zvjezdicama unutar eliptičnog prstena;
- četiri komada prstena su **prorezi unutar maske** (rupe s mostićima), a ne samostalni dijelovi;
- mala kružnica unutar elipse je vjerojatno artefakt crteža.

**Nalaz (samo čitanje sirovog DXF-a):**
- sekcija `ENTITIES` sadrži **14 entiteta `REGION`**, uz 949 LINE, 18 ARC, 8 ELLIPSE i 1 CIRCLE;
- netDxf `REGION` ne učitava, pa ga naš uvoz ne vidi;
- u L1 nema nijednog upozorenja `UNSUPPORTED_ENTITY` → **tihi gubitak**, protivno ADR-047 D5;
- vjerojatno su upravo ti REGION-i maska, filtri i logo — dio dizajna koji nedostaje u uvozu (nije geometrijski provjereno: REGION je ACIS tijelo);
- u cijelom R0 skupu REGION, 3DSOLID ili BODY ima samo ova datoteka.

**Posljedica:**
- E1 je za ovu datoteku geometrijski ispravan: prsten se zatvara točno na susjednu geometriju;
- **proizvodni rezultat ipak nije namjeravan**: bez maske prsten nema u što biti rupa, pa postaje 4 samostalna dijela;
- uzrok je **zasebna, postojeća greška** (tihi gubitak REGION-a), a ne E1. Prije E1 ta 4 komada se uopće nisu rezala, zbog greške elipse.

**Potvrda vlasnika (AutoCAD, 2026-10-12):**
- `LUBANJA_sub_200x190.dxf` u AutoCAD-u izgleda kao poslana snimka: lubanja, maska, filtri s prorezima i logo sa zvjezdicama unutar prstena;
- prsten je dio maske;
- mala kružnica (kontura 4) je višak geometrije, greška crteža.

Time je potvrđeno da u našem uvozu nedostaju maska, filtri i logo, što je u skladu s nalazom o 14 REGION entiteta.
E1 ostaje geometrijski ispravan za entitete koje vidimo. Odluka (a)/(b) iz §9 je još otvorena.

**Potvrda vlasnika:** dijelovi koji nedostaju (maska, filtri, logo) su **REGION-i**.
- Uzrok proizvodno pogrešnog rezultata `LUBANJA_sub` je tihi gubitak REGION-a, a ne E1.
- Zaobilazno rješenje u CAD-u: REGION-e razložiti (EXPLODE) u LINE/ARC/SPLINE i spremiti kao novi DXF.

## 10. Korak C — selektivni blagoslov (vlasnik 2026-10-12: GO, opcija (a))

**Infrastruktura, izmjena tipa C:**
- **`R0BaselineTests.Blagoslov_ZapisujeBazuIPada`:**
  - kad baza postoji, opći blagoslov je **blokiran**;
  - selektivni način (`INOSTVOR_R0_BLESS_ONLY`) računa **svih 153** datoteka;
  - **prije ikakvog zapisivanja** pada ako se izvan popisa razlikuje ulaz, L1, L2 ili redak sažetka;
  - zatim zapisuje samo zapise s popisa i ispisuje razliku po vrsti polja te konture prije → poslije.
- **`R0Baseline`:** dodano čitanje popisa.
- **`tools/bless-r0.ps1`:**
  - `-ExpectedCommit` je obavezan;
  - `-Only` mora biti **točno** 2 odobrene datoteke (`$ApprovedOnly`), inače STOP;
  - `tests/TestData/` mora biti čist (izvan isključenih mapa);
  - manifest mora ostati identičan;
  - prikazuje se samo sažetak nastao u tom pokretanju.

REGION upozorenja, parser i druge promjene uvoza **nisu** dio ovog koraka.
Nove datoteke `ByVendor/dwg dopuna/LUBANJA_sub_200x190_no_regions.{dxf,dwg}` su u isključenoj mapi i ne ulaze u R0; rezervirane su za RG.

**Rezultat koraka C (2026-10-13):**
- 153 provjerene datoteke, 151 identična izvan popisa; zapisane samo 2 dopuštene.
- L1 obje datoteke: samo 124 × 4 koordinate segmenata `ELLIPSE`; entiteti, segmenti i upozorenja nepromijenjeni.
- L2 (identifikatori kontura su prenumerirani):
  - `sub_93x51` 1/3/16 → 1/7/0;
  - `LUBANJA_sub` 2/0/16 → 6/0/0.
- `git diff` u `Golden/`: točno 4 `.gz` zapisa i `baseline.tsv` (2 retka podataka i zaglavlje: commit, `ConversionRulesVersion` 2, redak selektivnog blagoslova).
- Veličina zapisa 14,67 MB.

## 11. Korak D
CHANGELOG (ispravak, jednokratni preračun, G7, poznato ograničenje REGION), ADR-047 (§ napomena o elipsi zatvorena). Slijede dva puna gatea i commit.
