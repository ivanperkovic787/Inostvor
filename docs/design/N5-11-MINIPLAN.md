# N5.11 — MINI-PLAN: Rasporedi sve · Rasporedi odabrano · Presloži lim

Status: **MINI-PLAN, čeka GO po inkrementu.** Datum: 2026-10-02. Podloga: `N5-11-INVENTAR-RASPOREDI-SVE.md`.

## Zaključana semantika (odluke korisnika)

| operacija | kandidati | fiksni | redoslijed rezanja |
|---|---|---|---|
| **Rasporedi sve** (revidirano, odluka b) | postojeći NEzaključani + preostale količine (`Required − Placed` po grupi) kao NOVI placementi — novi postoje samo u ulazu, upis tek uz uspjeh | zaključani | postojeći nepromijenjen, novi na kraj |
| **Rasporedi odabrano** | odabrani ∩ nezaključani | svi ostali (neodabrani + zaključani) | nepromijenjen |
| **Presloži lim** (današnji „Rasporedi") | svi nezaključani | zaključani | nepromijenjen |

- Neuspjeh (`CannotArrangeAll`, `PieceDoesNotFit`): **sve ili ništa** — lim nepromijenjen, preostalo ostaje u traci.
- `LockedByUser` = trajno svojstvo; ograničava **samo** automatske raspoređivače (ručno povlačenje dopušteno);
  zaključavanje ima prednost pred odabirom.
- `Placement.Id` i mjesto u listi kandidata se preslagivanjem NE mijenjaju; mijenja se samo položaj i kut.
- Fiksni komad izvan lima ili u stvarnom metalnom preklopu (H3, uključujući dodir) s drugim fiksnim → **greška
  ulaza**, bez promjene rasporeda. Fiksni komad u pojasu margine NIJE greška.
- Bez zaključanih komada „Presloži lim" mora dati **identičan** rezultat kao danas (regresijski gate).

## Nalaz koji traži odluku prije M2

Ručno okretanje (`RotateSelectionLeft/Right/HalfTurn`) i zrcaljenje (`MirrorSelectionHorizontal/Vertical`) postoje,
pa fiksni komad može biti pod **bilo kojim višekratnikom 90°** i **zrcaljen**. NFP varijanta danas je
`NfpVariantKey(PartId, kut)` iz `AllowedRotationsDegrees`, bez zrcaljenja (`FromContours`: „Zrcaljenje nije podržano").
Za fiksni komad pod kutom izvan dopuštenih ili zrcaljen NFP nema varijantu.

Prijedlog (**odluka M2**): fiksni komadi dobivaju vlastite varijante u svojoj STVARNOJ orijentaciji — obris iz kontura
transformiranih njihovim kutom i zrcaljenjem (bez pomaka), jednom po različitoj orijentaciji. Ključ varijante proširuje
se zrcaljenjem (`NfpVariantKey` + `Mirror`, zadano `None` — postojeći ključevi kandidata se ne mijenjaju). Parove
(fiksni × kandidat) računa izvor na zahtjev kao i sve ostale. Alternativa: prvo izdanje odbija takve fiksne komade
kao grešku ulaza (jednostavnije, ali blokira čest slučaj).

## Inkrementi

### M1 — Core: kandidati i fiksni u ulazu raspoređivača

- `SheetArrangeInput.Fixed` (`IReadOnlyList<Placement>`, zadano prazno; javni API). `Placements` ostaju kandidati.
- Rezultat raspoređivača sadrži samo kandidate, u ulaznom poretku (kao danas); fiksni se ne vraćaju.
- **NFP:** fiksni ulaze u početni skup postavljenih (varijanta + položaj) prije prvog kandidata; FFD samo nad
  kandidatima; `EnsureValid` provjerava i varijante fiksnih. U M1 samo fiksni pod dopuštenim kutom bez zrcaljenja.
- **Row:** fiksni okviri ulaze u početni skup postavljenih; generiranje kandidata se proširuje tako da u tekućem
  redu **preskoči zauzeto udesno** (isto pravilo kao `ManualPlacement.NextFreeCorner`), a novi red otvara iznad
  komada koji sijeku tekući red, ne iznad svega na limu. Sudar ostaje isti (`Sudara`). Kvaliteta oko prepreka je
  „ispravno, ne optimalno" — kvalitetni put je NFP.
- Testovi:
  - **C/regresija:** svi postojeći Row/NFP testovi uz `Fixed = []` nepromijenjeni; P4d i dalje identičan;
  - **novi:** fiksni se ne miču; kandidati se ne preklapaju s fiksnim (gabarit za Row, metal za NFP); nijedan
    kandidat izvan plohe; redoslijed kandidata nepromijenjen; `CannotArrangeAll` kad oko fiksnih nema mjesta.

### M2 — Varijante fiksnih komada u stvarnoj orijentaciji (po odluci iznad)

- `ResolveVariants` dobiva i orijentacije fiksnih komada (kut + zrcaljenje); proširenje ključa; testovi: fiksni pod
  180° i zrcaljen kao prepreka u NFP-u.

### M3 — Zaključavanje + „Presloži lim"

- VM naredba „Zaključaj / Otključaj" (kontekstni izbornik i traka) nad odabirom; vizualna oznaka zaključanog komada na
  limu (prijedlog: ikona lokota uz redni broj — odluka UI-ja u ovom koraku).
- Postojeća naredba „Rasporedi" postaje **„Presloži lim"**: kandidati = nezaključani, fiksni = zaključani.
- Provjera fiksnih prije raspoređivača: izvan lima (`IsOutsideSheet`) ili metalni preklop fiksni × fiksni
  (`PlacedMetal.Overlaps`) → novi ishod `SheetArrangeOperationOutcome.InvalidFixedPlacement` + poruka koji komad.
- Undo: zaključavanje je jedan korak povijesti; preslagivanje jedan korak (kao danas).
- Testovi: bez zaključanih = današnji testovi nepromijenjeni (C); zaključani ostaje na mjestu; zaključani se može
  povući; neispravan fiksni → ishod bez promjene; Undo/Redo zaključavanja.
- **Izvedeno (čeka gate i smoke):** `NfpPreparationInput.FixedVariants` → `AdditionalVariants` (fiksni u stvarnoj
  orijentaciji + zrcaljeni kandidati pod svakim dopuštenim kutom — odluka a); ključ kandidata u pretrazi i ugovoru nosi
  `Mirror`; napredak broji samo kandidate (nalaz: s fiksnima je k prelazio N); `InvalidFixedPlacement = 9`; provjera
  fiksnih u `PripremiRaspored` (kut nije višekratnik 90° / izvan lima / preklop ili dodir) prije raspoređivača; commit
  spaja po Id-u u poretku lima; naredbe `LockSelection`/`UnlockSelection` (omogućene uz odabir); lokot uz redni broj
  (`SceneFillGroup.Locked`); gumb „Presloži lim". Spremanje `LockedByUser` već pokriva
  `RoundTrip_NestingLayout_PersistiranKaoOdluka` (Data).

### M4 — „Rasporedi odabrano"

- Naredba omogućena kad je odabran barem jedan nezaključan komad. Kandidati = odabrani ∩ nezaključani, fiksni = ostali.
- Commit: samo položaj/kut kandidata; lista i `Placement.Id` nepromijenjeni; odabir ostaje na istim komadima.
- Testovi: neodabrani se ne miču; zaključani odabrani se ne miče (3b); redoslijed nepromijenjen; neuspjeh bez
  promjene.
- **Izvedeno (čeka gate i smoke):** opseg operacije (`Lim` / `Odabrano`) određuje samo tko je kandidat — priprema,
  provjera fiksnih prije mutacije, sve ili ništa i commit po Id-u su isti put kao M3. Neodabrani su fiksni: izvan lima
  ili u preklopu → `InvalidFixedPlacement` („Neodabrani komad N…", „Komadi a i b, koji ostaju na mjestu…").
  Naredba „Rasporedi odabrano" u paleti komada; jedan „Prekini" u skočnom statusu za obje operacije; dok jedna radi,
  druga nije dostupna. Undo opis „Raspored odabranih".

### M5 — „Rasporedi sve"

- **Odluka b (korisnik):** sve što nije zaključano smije se presložiti. Kandidati = postojeći NEzaključani +
  novi `Placement` zapisi za preostale količine (po pozicijama trake, `Required − Placed` po grupi), privremeni
  položaj; fiksni = zaključani. Postojeći zadržavaju `Placement.Id` i mjesto u listi; novi idu na kraj; sve ili ništa.
- **Izvedeno (čeka gate i smoke):** opseg `Sve` u istom putu kao M3/M4. Manjak = `Required − Placed` iz trake u trenutku
  pokretanja; novi komadi nastaju samo u ulazu (privremeni položaj daleko izvan lima, da rezultat nikad ne padne u
  „NoChange"). Prije upisa se manjak provjerava ponovno — ako je u međuvremenu smanjen, rezultat je `Stale`. Upis:
  postojeći po Id-u na svom mjestu, novi na kraj, `countsChanged` → traka u istom koraku povijesti („Rasporedi sve").
  Gumb u traci uz „Presloži lim"; „Prekini" u skočnom statusu pokriva sve tri operacije.
- Invarijanta identiteta u VM-u: rezultat = točno skup novih kandidata. Commit: postojeći + novi na kraj, JEDAN
  korak povijesti. `CannotArrangeAll` → ništa, traka nepromijenjena.
- Naredba onemogućena kad nema preostalih količina. Napredak „komad k / N" (N = broj kandidata).
- Testovi: količine (ne prelazi `Required`); postojeći se ne miču; novi na kraj; neuspjeh bez promjene i bez
  koraka povijesti; Undo vraća traku.

## Gate i smoke

- Svaki inkrement: build 0 upozorenja, regularni gate zelen uz izričito navedene A/B/C promjene.
- Smoke na kraju (M3–M5 u aplikaciji): katalog 800 × 800 „Presloži lim" bez zaključanih → **785 × 412** isti;
  zaključaj 2 komada → ne miču se; „Rasporedi odabrano" 3 komada; prazan lim + „Rasporedi sve" za 52 DXF-a;
  djelomično pun lim + „Rasporedi sve" (preostalo oko postojećih); „ne stane sve" → lim nepromijenjen.

## Izvan opsega

Djelomični rezultat i više limova; optimizacija redoslijeda rezanja; S1 (povreda razmaka); brisanje `PreparedNfpSet`.
