# N5.5 — ODLUKA: C1 (unija po blokovima) kao produkcijski izračun NFP-a

Status: **PRIHVAĆENO** (GO korisnika uz uvjet zadnjeg mikro-gatea, koji je prošao). Datum: 2026-09-30.
Integracija u `NestingCollisionService` ide zasebnim koracima (inventar → mini-plan → GO).

---

## 1. Odluka

**C1 nije novi NFP matematički model, nego alternativna organizacija iste Minkowski-difference unije, s istim
vanjskim zabranjenim područjem unutar ugovorenih tolerancija.**

- Četverokuti su identični onima koje gradi Clipper2 `Minkowski.Diff(pattern, path, closed)` (pattern = pomični,
  path = nepomični — poredak iz `NestingCollisionService`).
- Razlika je SAMO u redoslijedu unije: umjesto jedne unije svih n·m četverokuta — unija po retku (svi četverokuti
  jednog vrha nepomičnog), zatim stablo parnih unija.
- Ugovor `NestingCollisionService` se ne mijenja: vanjski prsten (najveća |površina|) čita se kao popunjen;
  rupe i ostali prstenovi se zanemaruju; ključ keša i keš ostaju isti.

## 2. Što je dokazano (ne samo rezultat)

| # | tvrdnja | dokaz | artefakt |
|---|---|---|---|
| 1 | Četverokuti C1 = Clipperovi | gate C0: vlastiti četverokuti + jedna unija = produkcijski rezultat (Hausdorff 0, XOR 0) | `N5-5-SPIKE-C.md` |
| 2 | **Containment i pocket rupe su stvarna topologija NFP-a** i postoje i u referentnom NFP-u | ref 0101@0 × 0104@0: džep 908,819 mm² (C1 908,818; Hausdorff rupa 0,0009 mm), istina u rupi *slobodno*; ref 0102@0 × 0104@0: sadržavanje 12 565,478 mm² (C1 12 565,457; 0,001 mm), istina *kolizija* | `N5-5-SPIKE-C-SEK.md` |
| 3 | **Mikro-listići i otoci su artefakti blok-unije** | ref na 20 parova: 0 listića, 0 otoka (C1 na istim parovima: 296 listića, 9 otoka); C1 ukupno 1765 listića, zajedno 0,0102 mm², najveći 0,0007 mm²; stabilni pri pomaku ispod rešetke | `N5-5-SPIKE-C-SEK.md` |
| 4 | **Artefakti ne stvaraju opasno dopuštanje kolizije** | 0 opasnih neslaganja C1 (i ref) prema stvarnom presjeku: 168 100 točaka mreže + 122 538 uz rub (±0,005 / 0,02 / 0,1 mm), svih 100 parova D; sva neslaganja konzervativna i na istim mjestima kao ref | `N5-5-SPIKE-C-SEK.md` |
| 5 | Artefakti ne izlaze izvan vanjskog prstena više od rešetke | najveća udaljenost vrha izvan vanjskog C1: otoci **0,000995 mm**, listići **0,000436 mm** (gate ≤ 0,002 mm) | `N5-5-SPIKE-C-SEK.md` |
| 6 | **Vanjski zabranjeni prsten ostaje unutar ugovorene tolerancije** | prema ref, 20 parova: Hausdorff ≤ 0,0024 mm, XOR ≤ 0,114 mm² | `N5-5-SPIKE-C-SEK.md` |
| 7 | **Ubrzanje reda 300×, kroz cijeli D, ne samo na patološkom self-paru** | svih 100 parova D: 53 s (C1); 25 parova s poznatim ref: 2402 s → 7,5 s (≈ 319×, po paru 10×–1118×); 0103 × 0103: 1228 s → 1,86 s (661×) | `N5-5-SPIKE-C-PRIM.md`, `N5-5-SPIKE-C-SEK.md` |

Uzrok troška je time identificiran: Clipperova **jedna globalna unija n·m četverokuta koji se jako preklapaju**
(najgore kod self-para), a ne broj vrhova ni sama složenost NFP-a.

## 3. Što ova odluka NE tvrdi

- Ne tvrdi novu opću NFP metodu — samo drukčiji redoslijed iste unije.
- Rupe se i dalje NE poštuju: containment rupa je kolizija, pa bi poštovanje rupa bilo pogrešno
  (816 grešaka „C1+rupe" na mreži u C′). Pocket rupa je stvarno slobodna i ostaje konzervativno izgubljena —
  ista obitelj kao poznato ograničenje „dio unutar rupe drugog dijela".
- Mjereno jednom (jedno pokretanje), na skupu D (DXFPAR0101–0105 × [0°, 90°]) i katalogu; gate C0 izmjeren na
  jednom jeftinom paru (skupi parovi uspoređeni izravno s ref i istinom).

## 4. Status ostalih kandidata

| kandidat | status |
|---|---|
| **B** — reducirana konvolucija | **arhivirana alternativa**; nije aktivni spike (C je riješio patološki slučaj) |
| **A** — konveksna dekompozicija | izvan opsega |
| redukcija obrisa (N4, DP + arc) | **ne uvodi se**: prodor prema unutra = Hausdorff (do 0,099 mm) — ulazi u razmak (`N5-5-TROSAK-PRIPREME.md`) |
| deduplikacija zajedničkom rotacijom | zasebna optimizacija NAKON integracije C1; ne miješa se u isti zahvat (`N5-5-DUPLICIRANJE.md`: K 400 → 136, D 100 → 57 na geometrijskoj razini; egzaktno gotovo ništa) |

## 5. Sljedeći korak

Integracija C1 u `NestingCollisionService` iza postojećeg ugovora, ključa i keša — inventar i mini-plan, pa GO.
