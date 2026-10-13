# E1 — istraživanje `Ellipse.StartAngle` (ADR-047 §9)

**Status:** ISTRAŽIVANJE ZAVRŠENO — vlasnik 2026-10-12: GO za istraživanje, ne za izmjenu koda.
Nema produkcijskih izmjena ni promjene R0 baze. Nalazi su izvedeni iz izvornog koda netDxf-a i iz zapisa R0 baze.
Odluka o ispravku čeka vlasnika.

## 1. Sažetak

**Sumnja je potvrđena.** netDxf u `Ellipse.StartAngle`/`EndAngle` drži **polarni kut** krajnje točke (stupnjevi, lokalni okvir elipse), a ne **parametar** elipse iz DXF-a (kodovi 41/42, radijani). Naš kod (prije R1 u `NetDxfImporter`, sada doslovno u `CadConversion.SampleEllipse`) taj kut koristi **kao parametar**.

Posljedica: krajevi **eliptičnih lukova** su na pogrešnom mjestu. U dvije stvarne proizvodne datoteke iz R0 skupa (`ByVendor/sub_93x51.dxf`, `ByVendor/LUBANJA_sub_200x190.dxf`) to su pomaci **do 2,87 mm**, zbog kojih u svakoj nastaje **16 otvorenih kontura**. S ispravnom semantikom krajevi padaju **točno** (0,00000 mm) na susjednu geometriju.

Pune elipse i lukovi kojima su parametri na osima (0, π/2, π, 3π/2) nisu pogođeni, jer se tamo kut i parametar podudaraju. Zato C0.2 (`ellipse_arc`: 0 → π) to nije otkrio.

## 2. Što `StartAngle` u netDxf-u stvarno predstavlja (izvor: `netDxf/Entities/Ellipse.cs`, master)

- XML dokumentacija svojstva kaže „Gets or sets the ellipse start angle in degrees", ne parametar.
- **netDxf ga sam tretira kao polarni kut.** `PolygonalVertexes` ga pretvara u parametar prije uzorkovanja:
  ```
  startPoint = PolarCoordinateRelativeToCenter(startAngle)   // točka na elipsi pod tim kutom
  start = Atan2(startPoint.Y / b, startPoint.X / a)          // → parametar t
  ```
- `PolarCoordinateRelativeToCenter(θ)` računa polumjer elipse u smjeru θ, a `TransformBy` sprema `StartAngle = Vector2.Angle(točka)`. Oboje je polarni kut.

**Odnos kuta i parametra** (lokalni okvir, `a` i `b` su poluosi):
- iz parametra u kut: θ = atan2(b·sin t, a·cos t);
- iz kuta u parametar: t = atan2(a·sin θ, b·cos θ).

Podudaraju se samo kad su sin t ili cos t jednaki 0 (osi) ili kad je a = b (kružnica).

**Napomena:** čitač DXF-a (`DxfReader`) nisam mogao pročitati do kraja (web dohvat je odrezan na ~2900 redaka, a entiteti su dalje). Pretvorbu parametar → kut zato **nisam vidio u kodu**, nego sam je **izmjerio** (§4). Rezultat se poklapa na 1,9·10⁻¹⁴, što ne ostavlja sumnju. Test T-E1 (§5) to potvrđuje izravno nad netDxf-om.

## 3. Kako postojeći kod pretvara elipsu u segmente (`CadConversion.SampleEllipse`)

| Korak | Kod | Problem |
|---|---|---|
| poluosi | `a = MajorAxis/2`, `b = MinorAxis/2` | ispravno |
| početak | `startParam = DegToRad(StartAngle)` | **pogrešno** — polarni kut korišten kao parametar |
| raspon | `range = NormalizeAngle(DegToRad(EndAngle) − startParam)`; puna elipsa → 2π | **pogrešno** za lukove (razlika kutova ≠ razlika parametara) |
| točke | `(a·cos t, b·sin t)`, rotacija `Rotation`, pomak `Center`; `t = start + range·i/steps` | formula je ispravna za parametar |
| smjer | rastući t, CCW u OCS-u; OCS −Z zrcali nakon toga | ispravno (DXF elipsa je uvijek CCW od 41 do 42) |
| broj koraka | iz `b²/a` i tolerancije 0,01 mm, 8 … `MaxChordsPerArc` | ispravno, ali se računa nad pogrešnim rasponom |

- **Početna točka luka:** pogrešna (osim na osima).
- **Krajnja točka:** pogrešna.
- **Duljina luka:** pogrešna.
- **Puna elipsa:** oblik je ispravan; početna točka je pogrešna samo ako je `StartAngle` ≠ 0 (u R0 skupu takve nema).

## 4. Dokaz na stvarnim datotekama (R0 skup, samo čitanje)

**Elipse u R0 skupu (153 datoteke, sirovi DXF):**
- 26 entiteta ELLIPSE;
- 9 punih elipsa i 1 luk s parametrima na osima → nepogođeni;
- **16 lukova s parametrima izvan osi**: po 8 u `sub_93x51.dxf` i `LUBANJA_sub_200x190.dxf`, omjer osi 0,46–0,49.

**Mjerenje na tim lukovima:**

| Provjera | sub_93x51 | LUBANJA_sub |
|---|---|---|
| R0 početna točka luka u odnosu na hipotezu „kut korišten kao parametar" | podudara se na 3 decimale (sve 4 provjerene) | max 1,87·10⁻¹⁴ mm |
| pomak R0 kraja od ispravnog (parametar iz DXF-a) | 1,23 – 2,87 mm | 1,23 – 2,87 mm |
| ispravni krajevi → najbliža susjedna geometrija | **0,00000 mm** | **0,00000 mm** |
| sadašnji krajevi → najbliža susjedna geometrija | do **2,870 mm** | do **2,870 mm** |
| R0 L2: otvorene konture / nalaz `OPEN_CONTOUR` | **16 / 16** | **16 / 16** |

Zaključak: crtež je zatvoren, a otvaramo ga mi. Ovo je stvarna proizvodna greška, a ne teorijska.

**Za DWG (R3):** ACadSharp daje `StartParameter`/`EndParameter`, koje je spike ispravno koristio kao parametar. Bez ispravka bi isti crtež kao DXF i kao DWG dao **različitu** geometriju. C0.2 to nije vidio jer `ellipse_arc` ide od 0 do π.

## 5. Testovi koji bi nedvosmisleno potvrdili zaključak (predloženo, nije napisano)

| # | Test | Gdje | Dokazuje |
|---|---|---|---|
| T-E1 | Učitati `sub_93x51.dxf` kroz netDxf. Za svaku ELLIPSE usporediti `StartAngle`/`EndAngle` s θ = atan2(b·sin t, a·cos t) iz sirovih kodova 41/42 (tolerancija 1e-9°) i potvrditi da **nisu** jednaki t u stupnjevima | `Import.NetDxf.Tests` | što netDxf stvarno sprema (zatvara jedinu točku koju nisam vidio u kodu) |
| T-E2 | Karakterizacija **sadašnjeg** ponašanja: krajevi uvezenog luka = točka na parametru θ (pogrešna); pomak od ispravnog > 1 mm | `Import.NetDxf.Tests` | da je greška u našoj pretvorbi, ne u netDxf-u (već je implicitno u R0) |
| T-E3 | Proročanstvo ispravne semantike: krajevi na parametru t iz DXF-a padaju na susjedne LINE/ARC krajeve unutar 1e-6 mm | `Integration.Tests` (sirovi DXF + R0 L1) | da ispravak zatvara konture |
| T-E4 | Sintetski `CadEllipse` (a = 20, b = 8, kut 45°): prva točka = (a·cos t, b·sin t) uz t = atan2(a·sin 45°, b·cos 45°) | `Import.Common.Tests` | pravilo pretvorbe u zajedničkoj pretvorbi |
| T-E5 | (R3) isti crtež kao DXF i DWG s parametrima izvan osi → iste konture | budući DWG testovi | DXF i DWG se ne razilaze |

Uz to treba **novi par crteža za C0.2/R3**: eliptični luk s parametrima izvan osi (npr. 0,5 → 2,0 rad).

## 6. Utjecaj eventualnog ispravka

| Što | Posljedica |
|---|---|
| `ImportedEntity` | mijenja se za lukove elipse s parametrima izvan osi (u R0: 16 lukova u 2 datoteke) |
| `CadConversionRules.Version` i `ConversionRulesVersion` | **1 → 2** (oba; zaštitni test para mijenja se namjerno) |
| identitet uvoza | `import=DXF:netDxf@r2+3.0.1` → **jedan preračun svih DXF dijelova** i **nevaljane G7 potvrde na svim DXF dijelovima** (identitet je po importeru, ne po entitetu — politika iz F0) |
| `PipelineVersion` | ostaje 11 (promjena je prije `ImportedEntity`) |
| R0 | **selektivni ponovni blagoslov**: očekuje se promjena zapisa L1 i L2 **samo** za `sub_93x51.dxf` i `LUBANJA_sub_200x190.dxf` + njihova 2 retka u sažetku + redak commita u zaglavlju. Bilo koja druga razlika = STOP. Očekivano u L2: 16 → 0 otvorenih kontura u obje datoteke (provjeriti, ne pretpostaviti). |
| bilješke izdanja | ispravak geometrije eliptičnih lukova; jednokratni preračun; ponovna G7 potvrda |

## 7. Odluke za vlasnika

| # | Pitanje | Preporuka |
|---|---|---|
| E-1 | Ispraviti prije R2 ili uz R2? | **Prije R2, kao zasebna mala faza.** R0 razlika tada ima jedan uzrok (2 datoteke), a R2 kasnije ima vlastiti, čist bump (2 → 3). |
| E-2 | Gdje živi pretvorba kut → parametar | **U zajedničkoj pretvorbi.** `CadEllipse` dobiva izričitu semantiku kutova (polarni kut u stupnjevima ili parametar u radijanima); netDxf adapter predaje polarni kut kakav jest, ACadSharp (R3) parametar. Adapter ostaje bez aritmetike (granica iz R1). |
| E-3 | Testovi T-E1 do T-E4 | napisati **prvo** (crveni T-E3/T-E4 dokazuju grešku), zatim ispravak |
| E-4 | R0 | selektivni ponovni blagoslov uz unaprijed zadan popis od 2 datoteke; skripta s `-ExpectedCommit` novog polaznog commita |
