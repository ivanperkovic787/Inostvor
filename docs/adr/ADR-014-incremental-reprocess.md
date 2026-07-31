# ADR-014 — Inkrementalni reprocess (fingerprint-cache dijela)

**Status:** PRIHVAĆENO (odluka vlasnika projekta, 2026-07-30)
**Kontekst:** Nakon ADR-010/011/012/013. Svaka izmjena u Properties panelu danas pokreće puni
`Part → Geometry → CAM → Review → Report` za SVE dijelove — i kad se promijeni samo količina/
materijal/naziv (bez utjecaja na putanju). Sporo na većim projektima.

## Odluka

Uvodi se **inkrementalni reprocess** kroz deterministički **otisak ulaza za CAM obradu** po
dijelu, umjesto „scope" enuma ili odlučivanja u UI-u/ProjectSessionu.

Odbačeno (uz obrazloženje): `PropertyChangedScope` enum je skrivena `switch`-tablica (netko
proizvodi scope, netko ga troši) i stavlja orkestraciju u ProjectSession (koji mora ostati
lagan). Fingerprint **izvodi** što se promijenilo iz samih ulaza — nema tablice odluka, nema
znanja u UI-u, i daje **per-part** granularnost (jači dobitak od metadata/geometrija podjele).

## 1. `PartProcessingFingerprint` (ulazi, ne identitet)

Vrijednosni tip (`readonly record struct`, `Core.Abstractions`) — deterministički otisak ULAZA
koji određuju `PartResult`:

- **Source**: DXF → `DxfSourceId` + **Sha256 sadržaja** (ADR-006); Shape → `ShapeTemplateId` +
  kanonski (sortirani) `ShapeParameters`.
- **Technology**: kanonska reprezentacija CAM-relevantnih polja (dijeli je s `CacheKey`
  preko izloženog `CacheKey.CanonicalTechnology` — JEDNO mjesto istine).
- **ThicknessMm**: uključen (odluka vlasnika — priprema za „debljina bira tehnologiju").

NE ulaze: `Quantity`, `Material`, `Name`, `Color`, `TechnologyId` (labela). Naziv je namjeran:
predstavlja **ulaze za obradu**, ne identitet objekta (to je `Part.Id`).

## 2. `IPartFingerprintService`

`PartProcessingFingerprint Compute(Part part, IReadOnlyList<ProjectDxfSource> dxfSources)`.
Servis (ne helper), `Core.Abstractions` kontrakt + `Core.Services` implementacija (SHA-256 nad
kanonskim tekstom). Jedino mjesto koje definira „što je CAM-ulaz".

## 3. `CachingPartProcessor : IPartProcessor` (dekorator)

Omotava pravi `PartProcessor`. Cache **indeksiran po fingerprintu** (ne po PartId-u — odluka
vlasnika): `Dictionary<PartProcessingFingerprint, PartResult>`.

```
Process(part, dxfSources):
  fp = fingerprint.Compute(part, dxfSources)
  if cache[fp] exists:
      return cached.PartId == part.Id ? cached : cached with { PartId = part.Id }
  result = inner.Process(part, dxfSources); cache[fp] = result; return result
```

Content-addressed: **dva identična dijela (ista geometrija+tehnologija) računaju se jednom**;
vraćeni `PartResult` se re-bind-a na `part.Id` (record `with`) — derivirani podaci (konture,
toolpath) su lokalni i identični, samo identitet se veže na traženi dio.

## 4. Posljedice (bez ijedne izmjene UI/VM sloja)

`JobViewModel.Reprocess` (nepromijenjen) poziva `IJobProcessor.Process` → `JobProcessor`
(nepromijenjen) poziva `IPartProcessor` po dijelu → sad dekorator:

- Promjena **Quantity/Material/Name/Color** → svi fingerprinti nepromijenjeni → cache pogodak
  za sve → **nema Geometry/CAM/Review** → `ManufacturingReportBuilder` se svejedno pokrene
  (jeftino; množi po novoj količini). Editiranje trenutno.
- Promjena **geometrije/tehnologije/debljine** na jednom dijelu → mijenja se SAMO njegov
  fingerprint → reprocesira se **samo taj dio** → report.

„Odluka" ne postoji kao `if` — posljedica je toga koji su se ulazi promijenili.

## 5. Ne dira se

`Canvas`, `Explorer`, `SelectionService`, `Properties`, XAML, `ProjectSession`, `JobViewModel`,
`JobProcessor`. Isključivo backend (`Core.Abstractions` + `Core.Services`) + DI registracija.

## 6. Skrivene zamke (riješene)

- DXF ovisi o SADRŽAJU → fingerprint uključuje `Sha256` (dekorator ima `dxfSources`).
- `ShapeParameters` (dict) → kanonski sortirano po ključu (determinizam).
- Report iz postojećih rezultata: `JobSummaryContributor` množi po `Quantity` nad `JobResult`
  — količina traži samo `ReportBuilder.Build`, ne reprocess.
- Rast cachea: ograničen brojem viđenih konfiguracija; ključ je fingerprint. LRU-evikcija je
  buduća sitnica, ne za RC.
- Thread: poziva se samo iz `JobProcessor` na UI threadu (jednodretveno).

## 7. Budućnost

Isti obrazac (caching po fingerprintu izvedenih podataka) skalira na nesting/remnants/common-line
(npr. `CachingNestingService` po hashu part-footprinta + limova + profila), bez izmjene arhitekture.

## 8. Redoslijed implementacije

1. Izložiti `CacheKey.CanonicalTechnology`.
2. `PartProcessingFingerprint` + `IPartFingerprintService` (Abstractions) + `PartFingerprintService`
   (Services) + testovi determinizma.
3. `CachingPartProcessor` + testovi (Quantity/Material/Name → cache pogodak/nema geometrije;
   Technology/Shape/Thickness/Sha256 → reprocess; PartId re-bind).
4. DI: `IPartProcessor` → `CachingPartProcessor` omotava `PartProcessor`.
5. Build-gate + ručni retest (velik DXF → editiranje metapodataka trenutno).
