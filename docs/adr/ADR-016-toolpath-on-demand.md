# ADR-016 — Putanja reza na zahtjev (tehnologija kao proizvodna odluka)

**Status:** PRIHVAĆENO (odluka vlasnika projekta, 2026-07-31)
**Kontekst:** Nakon ADR-013 (Explorer/Selection), ADR-014 (fingerprint cache) i ADR-015
(selekcija → canvas). Danas `PartProcessor` u jednom prolazu radi geometriju *i* putanju, pa se
pri svakom odabiru dijela toolpath uvijek izračuna — i to s DEFAULT tehnologijom koju dio dobije
odmah pri uvozu. To je krivo: tehnologija (plazma/laser/router, kerf, leadovi) nije svojstvo DXF-a
nego PROIZVODNA odluka. Isti crtež može ići na više procesa.

## Odluka

Dio se modelira prvo kao geometrija; način proizvodnje (tehnologija) bira se naknadno, i tek tada
nastaje putanja reza.

1. **Novi dio počinje bez tehnologije** — `Part.Technology` postaje nullable, default `null`
   (a ne `TechnologySettings.Default`). Tehnologija je proizvodna odluka, program ne pogađa.
2. **Geometrija i validacija računaju se odmah** nakon uvoza (tehnološki neovisno — obris dijela
   ne ovisi o kerfu).
3. **Toolpath se generira ISKLJUČIVO kad dio dobije ili promijeni tehnologiju** — nikad na odabir
   dijela, otvaranje projekta ni „Generiraj G-kod". Jedini okidač je promjena CAM-ulaza. Fingerprint
   (ADR-014) je jedini mehanizam invalidacije: `Technology=null` daje geometrija-only otisak; dodjela
   tehnologije mijenja otisak → reprocess proizvede putanju (i to trenutačno preko cachea).
4. **Canvas prije tehnologije prikazuje ispunjeni dio** (vanjska kontura ispunjena, rupe izrezane —
   bez kerfa, leadova i putanje), gotovo kao CAD. Čim dio dobije tehnologiju, uz ispunu se prikazuje
   i rezna putanja s leadovima.
5. **Status dijela je IZVEDEN, ne pohranjen.** Servis `IPartStageResolver` iz (`Part`, `PartResult?`)
   deterministički vraća `PartStage`. Nema promjenjivog `Status` polja koje bi se raskoračilo s
   rezultatom — jedan izvor istine.

## 1. `PartStage` (izvedeno stanje životnog ciklusa)

Enum sadrži SAMO trenutno dosežne faze; buduće (`Nested`, `ReadyForGCode`, …) dodaju se tek kad te
domene stvarno postoje (bez mrtvih vrijednosti):

```
Draft              rezultat još nije izračunat (dio tek dodan)
GeometryReady      geometrija OK, Technology == null  → ispunjeno, čeka proizvodnu odluku
AwaitingToolpath   Technology != null, ali putanja još nije spremna (prijelazno / neuspjeh)
ToolpathReady      Technology != null i putanja generirana
Error              geometrija/validacija javlja grešku — rez blokiran
```

Odluka o fazi NE gleda `Toolpaths.Count`, nego **eksplicitno stanje** `PartResult.HasToolpath` —
tako CAM izlaz može poprimiti buduće oblike (više programa, prazni programi) bez refaktora resolvera.

`PartStage` (životni ciklus) i „zdravlje" (Ok/Warning iz `Review`) su dvije osi; Explorer ih spaja
u jednu ikonu. `Error` je zdravstveni ishod koji nadjačava fazu.

## 2. `PartProcessor` (uvjetni CAM)

```
resolve geometrije → geometrijski cjevovod → konture + validacija     (UVIJEK)
  Technology == null → PartResult { Contours, Validation, HasToolpath=false, Toolpaths=[] }
  Technology != null → generiraj putanju + review → PartResult { …, HasToolpath=true, Toolpaths=[…] }
```

Geometrijska validacija (otvorena kontura, sitni detalji) teče uvijek; tehnološki ovisan review
(feature < kerf, lead dijagnostika) tek uz putanju.

## 3. Utjecaj

- **Core:** `Part.Technology` nullable; `PartResult.HasToolpath`; `PartProcessor` grananje;
  `PartFingerprintService` null-tech (geometrija-only otisak); novi `IPartStageResolver` +
  `PartStageResolver`. PublicAPI ažuriranje.
- **Persistencija:** round-trip `Technology=null` (stari projekti s tehnologijom se i dalje učitaju).
- **ViewModels:** dodavanje dijela više ne postavlja default tehnologiju; `PartItemViewModel` izlaže
  izvedenu fazu; Explorer prikazuje „Tehnologija: —".
- **Rendering:** `SceneRenderer` ispuna zatvorene konture (even-odd, rupe transparentne); putanja
  overlay kad postoji.

Ne dira ADR-013/014/015 seam-ove; nema novog izvora istine (status je izveden).

## 5. Preciziranje (2026-09-06, nalaz 7.1 · odluka C1) — „na zahtjev" ≠ „po prikazu"

Prolaz je otkrio da „na zahtjev" nije bilo dovoljno precizno. Single Part je tvrdio da putanje nema
(gumb „Kreiraj putanju", prazan crtež) dok je Job za **isti dio u istom trenutku** pisao „Spremno za rez"
i crtao putanju. Klik na „Kreiraj putanju" u tom je stanju izvodio doslovno isti
`Process (cache-hit) → RebuildLayout → Compose` — dakle **nije proizvodio nijednu novu informaciju**.

Uzrok nije bio dvostruki cache putanja. Job i Single Part čitaju ISTI `PartResult` iz istog
`CachingPartProcessor`-a. Uzrok je bio što se `SinglePartViewModel._toolpathCreated` tretirao kao izvor
istine o postojanju putanje, a on znači samo „kliknuto u OVOJ instanci VM-a" — a instanca se rekreira
na svaki reprocess i svaki rebuild panela.

**Precizirana formulacija odluke 3:**

> Putanja se ne sprema trajno u `.ino`; generira se na zahtjev **i može se preuzeti iz već generiranog,
> kompatibilnog rezultata**. Zahtjev je izražen primjenom tehnologije, ne klikom u pojedinom prikazu.

Iz toga slijedi podjela vlasništva:

| Sloj | Što je | Vlasnik | Kad nastaje |
|---|---|---|---|
| `PartResult` (+ bazna putanja) | izračunato, dijeljeno stanje | Layer 1 (`CachingPartProcessor`) | promjenom CAM-ulaza (fingerprint) |
| `PartToolpathEntry` (plasirani program) | **eksplicitno korisnički spremljen artefakt** | sesija (Layer 2) | samo na „Kreiraj putanju" |
| `_toolpathCreated` | zastavica instance VM-a | — | **više NIJE izvor istine o postojanju putanje** |

**Granica preuzimanja** (zaključana; isti kriterij gejta i prikaz, pa se prikaz i proizvodno stanje ne mogu
razići): isti `Part.Id` · dio ima tehnologiju · `TechnologyCompatibility.IsCompatible` · rezultat nosi rez ·
layout spreman. Svježina se ne provjerava nego **ostvaruje** — komponira se iz trenutnog rezultata i trenutne
rotacije, pa je žig svježine istinit po konstrukciji.

**Preuzimanje je stanje u memoriji.** Layer-2 cache se pri preuzimanju NE puni: punjenje bi označilo projekt
promijenjenim samim ulaskom u Single Part, bez ijedne korisničke izmjene. U cache se piše isključivo na
eksplicitan „Kreiraj putanju". (Zaključano testom `Preuzimanje_NePuniLayer2Cache`.)

**Što se time NE mijenja:** dio bez tehnologije i dalje nema putanju; nekompatibilna i zastarjela putanja se
ne prikazuju (nalaz 7.1 / M1); `.ino` i dalje ne nosi trajno spremljenu putanju kao dio dokumenta.

## 4. Redoslijed (backend-first, test-first)

1. **F1 Domena:** nullable tehnologija + `HasToolpath` + uvjetni `PartProcessor` + null-tech
   fingerprint + `PartStage`/`IPartStageResolver` + testovi.
2. **F2 Persistencija:** round-trip null tehnologije + testovi.
3. **F3 ViewModels:** faza u `PartItemViewModel`; dodavanje bez default tehnologije; Explorer prikaz.
4. **F4 Rendering:** fill zatvorene konture (rupe izrezane) + rendering testovi.
5. **F5 Build-gate + ručni smoke.**
