# ADR-043 — Lead Policy Separation (odvajanje pravila leada od mehanizma)

**Status:** ACCEPTED — behavior-preserving refaktor (odobrio vlasnik). NIJE CAM feature: ne dodaje nijedan novi tip leada. Nadovezuje se na ADR-028 (lead spatial index) i priprema teren za ADR-040 (path rules) bez otvaranja Lantek-katalog opsega.
**Datum:** 2026-08-24
**Kontekst:** `LeadPlacer` je postao kritičan CAM dio i u njemu su POMIJEŠANI mehanizam (generiranje kandidata, geometrijska evaluacija, prostorni indeks) i POLICY/pravila (anti-tangentni G1 filter, `preferReanchor` proboj na sredinu brida, `NoReanchorBonus` scoring, „V" lead-out izbor). Zato su se nedavni popravci (lead-out smjer, anti-tangentni lead-in) radili DIREKTNO u `LeadPlaceru`. Cilj: pravila u zaseban, imenovan, testabilan sloj da buduća izmjena bude izmjena PRAVILA s vlastitim testom, ne zahvat u orkestraciju.
**Odnos:** Dopunjuje ranije lead ADR-ove (028); ne dira kerf/arc/overcut/cut-order (već iza čistih seamova) ni Core klasifikaciju ni postprocesor.

---

## 1. Odluka

Uvodi se interni, imenovani lead-policy sloj `ILeadPolicy` + `DefaultLeadPolicy` (Inostvor.Cam.Leads). `LeadPlacer` ostaje **mehanizam** (kandidati, evaluacija, indeks) i samo **poziva policy** za odluke koje su pravila:

- `PreferReanchor(ringCount, startIsSmooth)` — treba li proboj re-usidriti na sredinu brida vs originalni start.
- `AcceptLeadIn(decision)` — policy filter POVRH geometrije: odbaci anti-tangentni lead-in (G1 kontinuitet) na jednoprstenastim konturama; NE filtriraj kod kerf-splitanih (>1 prsten).
- `ScoreLeadIn(decision, preferReanchor)` — konačni score (geometrija + `NoReanchorBonus`).
- `LeadOutIsBetter(dist, score, bestDist, bestScore)` — „V" izbor lead-outa (dalje od lead-ina; tie-break po scoreu).

`LeadPlacer` je i dalje interna pretraga u generatoru (NE DI servis, po postojećoj arhitekturi); policy je field generatora/placer parametar, ne DI seam. Determinizam: isti ulaz + ista policy → isti izlaz, bez skrivenog stanja.

## 2. Ograničenja (što ADR-043 NE radi)

Ne dodaje nijedan novi tip leada (line/arc/perpendicular/tangent, per-kontura, per-materijal — SVE ostaje budući ADR-040/Lantek opseg). Ne mijenja nijednu heuristiku — SAMO seli postojeća pravila 1:1. Ne dira PipelineVersion (izlaz identičan). Ne mijenja mehanizam (kandidati/evaluacija/indeks) ni Core/postprocesor.

## 3. Zahtjevi (vlasnik) — ugovor refaktora

1. Zaseban imenovan lead-policy sloj. 2. Preseliti postojeća pravila iz `LeadPlacer` bez promjene semantike. 3. `LeadPlacer` orkestrira geometriju i poziva policy. 4. Nula novih tipova leada. 5. Ne mijenjati heuristike osim ako test pokaže da je refaktor promijenio ponašanje. 6. Postojeći regresijski testovi ostaju zeleni. 7. Dodati testove za policy sloj gdje ima smisla. 8. PipelineVersion ne dirati ako je izlaz identičan.

## 4. Sigurnosna mreža (regresije koje NE smiju puknuti)

- Krug: G1 kontinuitet smjera (LeadIn→Cut dot>0) — `Krug_Putanja_KontinuiranaPoPozicijiISmjeru`.
- Dumbbell (kerf-split): lead sadržan u mostu materijala — `RaspadnutaKontura_LeadNijedneOtokaNijeUMostuMaterijala`.
- Kutni proboj na sredini brida (kvadrati/rebra).

## 5. Testovi policy sloja (novi)

`DefaultLeadPolicy` unit-testira se izravno (bez geometrije): PreferReanchor (1+oštar→true, 1+gladak→false, >1→false); AcceptLeadIn (1-prsten anti-tangent→false, 1-prsten tangent→true, >1 anti-tangent→true); ScoreLeadIn (reanchor match→+bonus); LeadOutIsBetter (dalje→bolje, isti dist bolji score→bolje).

## 6. Buduće (izvan ovog ADR-a)

Novi tipovi leada i selekcija po konturi/kutu/materijalu (Lantek/SheetCAM paritet) sjedaju na OVAJ policy sloj kao dodatna pravila — ADR-040. Nijedno se sada ne implementira.
