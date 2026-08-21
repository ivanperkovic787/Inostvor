# ADR-031 — Technology Profile Library (recept vs snapshot)

**Status:** PRIHVAĆENO (ACCEPTED) — Product ADR; slijedi iz PRODUCT WORKFLOW v1.0. Implementacija tek nakon ovog prihvaćanja.
**Datum:** 2026-08-09
**Kontekst:** Inostvoru treba „baza znanja" plazma rezanja (kao Lantek), ali bez Lantekove složenosti: za
odabrani lim (stroj+materijal+debljina) program **sam predloži** provjeren recept, operater **potvrdi**, i
nastane **snapshot** na poziciji. Odluka Profile≠Settings iz PRODUCT WORKFLOW v1.0 §6 je temelj.

Ovaj ADR odgovara na 12 pitanja i definira MODEL + LOOKUP logiku. NE opisuje implementaciju.

---

## 1. Što je `TechnologyProfile`?

**Recept u biblioteci:** „kako OVAJ stroj najbolje reže OVAJ materijal OVE debljine." Živ, uređiv, verzioniran.
NIJE ono što je primijenjeno na posao (to je `TechnologySettings` snapshot). Biblioteka predlaže — ne pregazi.

## 2. Parametri (polja profila)

**Identitet/klasifikacija:** `Id`, `Name` (auto-prijedlog, npr. „S235JR 2 mm — standard"), `MachineId`,
`Material`, `ThicknessMm`, `Status`, `Source` (proizvođač/napomena), `Version`.

**Rez-parametri (= sadržaj koji se kopira u `TechnologySettings`):** feed rate, **kerf** (za tu debljinu),
pierce time/delay, cut height, pierce height, plunge rate, **THC** (mode + referentni napon, gejtano),
lead-in/out (stil luk/linija, duljina, kut), pauza na kraju reza. (Sve već postoji u `TechnologySettings`.)

**Napomena:** parametri redoslijeda/toplinskog batchanja probijanja i „min promjer rupe za plazmu" NISU u
ADR-031 (parkirano) — profil ostaje „recept jednog reza", ne strategija posla.

**Machine/Postprocessor-ovisni parametri (korekcija 4):** `TechnologyProfile` smije sadržavati SAMO parametre
koje podržava odabrani Machine/Postprocessor; neprimjenjivi parametri (npr. THC na stroju bez visinske
kontrole) NISU obavezni za svaki profil. Time izbjegavamo generički „Lantek monster" model s 80 praznih polja.

## 3. Kako se identificira?

Stabilni `Id` (GUID) + **prirodni ključ za pretragu** `(MachineId, Material, ThicknessMm)`. Više profila smije
dijeliti isti prirodni ključ (varijante — §5).

## 4. Kako se traži profil (lookup)?

Ulaz: `(MachineId, Material, ThicknessMm)` odabranog dijela/grupe. Postupak:
1. Egzaktno poklapanje ključa (materijal identičan; debljina jednaka unutar male tolerancije).
2. Ako 1+ rezultat → poredaj po (Status: Tested > Recommended > Experimental), pa po `Version` (najnovija), pa `Name`.
3. Vrati **listu** kandidata; **default** = prvi (najviši status/najnovija). Operater može odabrati drugoga.
4. Nema poklapanja → §11 (bez izmišljanja).

Lookup je **deterministički** i bez „fuzzy" pogađanja debljine/materijala (osim eksplicitne tolerancije debljine).

## 5. Više profila za isti Machine/Material/Thickness?

**Dozvoljeno i poželjno** — varijante iste kombinacije: „standard", „brzo", „fini rub". Lookup vraća sve,
default po statusu/verziji, operater bira. (Ne prisiljavamo jedan profil po ključu.)

## 6. `Tested / Recommended / Experimental`?

- **Tested** — vrijednosti provjerene stvarnim rezom (npr. kroz Test Cut uzorak). Preferirani default.
- **Recommended** — razuman default (npr. proizvođačeva tablica), nije lokalno potvrđen.
- **Experimental** — neprovjeren; koristi uz oprez. Pri Apply → vidljivo upozorenje „⚠ eksperimentalni profil".

Status utječe na: default u lookupu + upozorenje pri primjeni. Ne mijenja sadržaj parametara.

## 7. Verzioniranje?

Svaki profil ima monotoni `Version` (raste svakim uređivanjem). Snapshot bilježi `Version` primijenjen na posao.
Time se detektira „biblioteka je novija od snapshota" (§10) bez mijenjanja starog posla.

## 8. Kako se radi `Apply`?

**Apply na Manufacturing Group je BATCH-operacija (korekcija 1):** grupa samo *pokrene* radnju — kopira ISTI
`TechnologySettings` snapshot u **svaki član grupe**. **Grupa NIJE autoritet za tehnologiju; autoritet ostaje
Part** (u skladu s PRODUCT WORKFLOW v1.0). Nakon batcha svaki dio nosi vlastiti snapshot (per-part override moguć).

Apply je **eksplicitna radnja** — auto-prijedlog sam po sebi NE stvara snapshot.

## 9. Kako nastaje snapshot u Partu?

`Part.Technology = TechnologySettings` (kopija parametara) **+** proveniencija
`{ SourceProfileId, ProfileNameAtApply, SourceProfileVersion, StatusAtApply, AppliedAtUtc }`.
Nepromjenjiv unutar posla dok se ponovno ne primijeni. Toolpath/G-kod čitaju SAMO ovo, nikad biblioteku.

**`ProfileNameAtApply` (korekcija 3):** naziv se povijesno zapisuje radi čitljivosti starog posla — za dvije
godine „Čelik 2 mm — standard · Profile v3 · Tested · Applied 2026-08-09" je korisno; goli `Id`+`Version` nije.
`Id` ostaje pravi identifikator; naziv je zapis stanja u trenutku primjene.

## 10. Što ako je biblioteka kasnije promijenjena?

**Ništa se ne događa poslu.** Snapshot ostaje. Ako `library.Version > snapshot.Version` za isti `ProfileId` →
**SOFT** signal „ⓘ novija verzija profila dostupna" (nikad auto-primjena). Operater po želji ponovno primijeni
(→ novi snapshot → toolpath/G-kod postaju dirty, §7 workflowa). Reproducibilnost starog posla zajamčena.

## 11. Što ako NEMA profila? (posebno bitno)

**Inostvor NE izmišlja tehnologiju.** Jasno stanje:
```
⚠ Nema profila za  Parkside / INOX / 3.0 mm
   [ Kreiraj profil ]   [ Odaberi drugi postojeći profil ]
```
Dio ostaje bez `TechnologySettings` → **gate G2 blokira G-kod** za tu grupu. Sigurnije od lažne automatizacije.

**Profil izvan ključa = SAMO eksplicitni override + upozorenje (korekcija 2).** Profil koji ne odgovara ključu
trenutne grupe **NE smije se pojaviti kao normalan rezultat lookupa** (§4). Smije se ponuditi samo kao svjestan
ručni override, s jasnim upozorenjem da profil nije namijenjen toj kombinaciji, i operater ga mora svjesno primijeniti:
```
⚠ Nema profila za  INOX / 3.0 mm
   Možeš ručno primijeniti profil:
     INOX 2 mm — Tested      ⚠ profil NIJE namijenjen za odabranu debljinu
   [ Primijeni svejedno ]    [ Kreiraj profil ]
```

## 12. Što korisnik vidi i koliko klikova do G-koda?

**Primarni prikaz je KOMPAKTAN** (ne cijeli profil — to razlikuje Inostvor od Lanteka; „hauba" ne smije biti
osnovni način rada):
```
Parkside · S235JR · 2 mm
Čelik 2 mm — standard   ✓ Tested
1800 mm/min · kerf 1.50 · pierce 0.35 s
[ PRIMIJENI ]     [ Uredi ]  ← puna tehnologija
```
[Uredi] otvara „haubu" (sva polja). **Single Part (A):** DXF → (auto-prijedlog) → **Primijeni** → putanja →
G-code. Cilj **2-3 klika**.

---

## Ključne arhitektonske odluke (ZAKLJUČANO — ACCEPTED)

1. **Profile ≠ Settings.** Biblioteka = recept; Part = snapshot kopija + proveniencija. Nikad živa referenca.
2. **Lookup deterministički** po `(Machine, Material, Thickness)`, default po Status→Version, ali operater bira.
3. **Nema profila → nema izmišljanja** (G2 blokira G-kod); ponudi Kreiraj / Odaberi drugi.
4. **Biblioteka živa, posao zamrznut.** Novija verzija = SOFT info, nikad auto.
5. **Opseg:** ADR-031 = biblioteka + lookup + Apply/snapshot + „nema profila". Redoslijed probijanja, toplinsko
   batchanje, detekcija premalih rupa — parkirano (nije u profilu).

**Četiri pojašnjenja pri prihvaćanju:**
6. **Apply na grupu = batch-copy u Part-ove; grupa NIJE autoritet** (autoritet ostaje Part). (§8)
7. **Profil izvan ključa = samo eksplicitni override + upozorenje**, nikad kao normalan lookup rezultat. (§11)
8. **Snapshot čuva i `ProfileNameAtApply`** (čitljivost starog posla). (§9)
9. **Parametri profila mogu biti Machine/Postprocessor-ovisni; nisu svi univerzalno obavezni** (bez „Lantek monstera"). (§2)

## Sljedeći korak (NE nesting engine)

Nakon implementacije ADR-031, sljedeće je **ADR-032 — Single Part tok** kao prvi stvarno upotrebljiv proizvodni
put „DXF → G-code u 2-3 klika". Tek kad taj tok bude čist, širimo na nesting.

## Otvoreno za ADR-032 (ne ovdje)

Fingerprint-formule po fazi, popis hard-gate-ova u kodu, Single/Nesting stanja, G-code naming, dirty-badge UI.

---

## Mapiranje na postojeći kod (kad dođe implementacija — NE sada)

`TechnologySettings` (primijenjeno) — **ostaje netaknut**. `TechnologyEntry` (ravna biblioteka, ADR-025) →
proširiti u `TechnologyProfile` (+ MachineId, Material, ThicknessMm ključ, Status, Source, Version). Persistencija
(SQLite) + editor UI (postoji Technology Library panel, V2-F1d) → dodati ključ/status/lookup. Provenienc. na snapshotu.
