# R3 — DWG izvoz iz CAD pregleda (prijedlog za pregled)

**Status: PRIJEDLOG. DWG izvoz je NO-GO za produkcijski kod** dok se ovaj dokument ne pregleda i dok ne stigne zaseban GO.
Dokument ne mijenja kod, projekte, `.sln`, lock datoteke ni `Directory.Packages.props`.

Odvojeno od `docs/design/R3-DWG-PLAN.md` (to je plan DWG **uvoza**, ADR-047). Ovdje se radi o **spremanju CAD dokumenta
(`Inostvor.Cad.CadDocument`) kao DWG** kroz postojeći tok Spremi / Spremi kao.

Oznake statusa u cijelom dokumentu:

- **IZMJERENO** — rezultat pokusa izvan repozitorija (`C:\Dev\R3-DWGW-spike`, `izlaz\run.log`). Pokus ponovno čita datoteku ISTOM bibliotekom
  (ACadSharp), pa dokazuje samo „biblioteka čita ono što je napisala", ne vjernost prema AutoCAD-u.
- **DOKAZANO ČITANJEM KODA** — vidi se u trenutnom kodu repozitorija (navedena datoteka).
- **PRETPOSTAVKA** — nije provjereno; mora se provjeriti prije GO-a.
- **OTVORENO** — odluka ili dokaz koji nedostaje.

Numeracija D1–D6 odgovara nacrtu iz razgovora; sadržaj svake odluke je ovdje zapisan izričito. Ako se neka odluka razlikuje od
onoga što si zapamtio, ispravi je pri pregledu.

---

## Odluke pregleda (Ivan) i njihov status

Ovo su **arhitekturne odluke pregleda plana**. To NIJE GO za implementaciju i NIJE dokaz da je išta od toga ispravno. Stupci su namjerno odvojeni:
„Odlučeno" = što je pregled prihvatio; „Dokazano" = što stvarno stoji na mjerenju ili kodu; „Preostaje" = što mora biti zatvoreno prije razmatranja GO-a.
D1–D6 iz `R3-DWG-PLAN.md` (uvoz) ovim se NE mijenjaju; to su druge odluke.

| Odluka | Odlučeno (pregled) | Dokazano | Preostaje |
|---|---|---|---|
| D1 — projekt | PRIHVAĆENO: novi `Inostvor.Cad.Dwg`. Promjene `.sln` i lock datoteka moraju biti unaprijed navedene u opsegu GO-a. | ništa (arhitekturna odluka) | popis datoteka (G4) |
| D2 — dokument | PRIHVAĆENO: svježi ACadSharp dokument iz našeg modela. | pogreške pri ponovnom zapisu učitanih dokumenata (`ISO-25`/`Standard`) — IZMJERENO; svježi dokument iz ACadSharp entiteta prošao pokus (D) | **vjernost preslikavanja iz NAŠEG modela nije dokazana** (G2) |
| D3 — verzija | PRIHVAĆENO kao opseg: samo AC1018 u v1. To nije tvrdnja da je verzija validirana. | AC1018 napisan i ponovno pročitan istom bibliotekom (IZMJERENO) | neovisna provjera (G2) |
| D4 — entiteti | PRIHVAĆENO: SPLINE odbijen; u v1 samo LINE, CIRCLE, ARC, LWPOLYLINE, ELLIPSE, i to tek nakon testova preslikavanja iz našeg modela. Nepoznati/nepodržani entiteti se ne preskaču tiho. | SPLINE odbijanje postoji u `CadExportPolicy` (kod) | testovi preslikavanja (ARC kutovi, ELLIPSE, bulge, slojevi) |
| D5 — jedinice | UVJETNO PRIHVAĆENO: `Unitless` u v1 uz jasno prikazano ograničenje u korisničkoj dokumentaciji. **Konačno se zaključuje tek nakon provjere što postojeći DXF izvoz radi s jedinicama.** | model nema jedinice (kod) | provjera DXF izvoza; tekst ograničenja (G5) |
| D6 — pisanje/provjera | PRIHVAĆENO: provjera sadržaja (ponovno čitanje temp datoteke) unutar serializera. To je dokaz **samosuglasnosti**, ne neovisno potvrđene valjanosti DWG-a. | pipeline hash-provjera (kod, `094b342`); pisanje u `MemoryStream` (1 uzorak) | put kroz tokove i `.tmp` datoteku, djelomičan/neispravan izlaz (G3) |
| O2 — odredište | PRIHVAĆENO: `ICadSavePathPicker` + `CompositeCadDocumentSaver`. Format se određuje po **konačnoj ekstenziji odredišta**, ne po filteru. `IFileSaveService` se ne mijenja. | `IFileSaveService` zamrznut (PublicAPI.Shipped) | ponašanje `FileSavePicker` pri nepodudaranju ekstenzije i filtera |

### Obvezno prije nego što se uopće razmatra GO za implementaciju

1. **G1 — licence. ZATVORENO** (rezultat u §1): `.nuspec` MIT, tekstovi licenci = LICENSE iz repozitorija, lanac nupkg → lock → DLL dosljedan, `publish-check` OK (exit 0). Preostaje samo provjera obavijesti za `Inostvor.Cad.Dwg.dll` pri GO-u za implementaciju.
2. **G2 — neovisna geometrijska provjera.** Kontrolirani crtež s lukovima preko 0°, rotiranom i punom elipsom i polilinijom s bulge vrijednostima; DWG otvoren u drugom CAD programu; poznate dimenzije i geometrija uspoređene s **unaprijed zapisanim tolerancijama**. **NACRT napisan u §6 (čeka pregled; izvođenje neodobreno, status PLANIRANO / NEDOKAZANO).**
3. **Put serijalizacije.** Dokazati pisanje i ponovno čitanje kroz tokove, ponašanje s privremenom datotekom i obradu djelomičnog ili neispravnog izlaza. Pogreška prije potvrde serijalizacije ne smije dirati postojeće odredište.
4. **Jedinice i picker.** Provjeriti što DXF izvoz danas radi s jedinicama te ponašanje `FileSavePicker` pri nepodudaranju ekstenzije i filtera; tek tada zaključiti D5 i O2.

Redoslijed: kad su G1–G7 dokazani i dokument ažuriran, odobrava se konkretan popis datoteka, a **zasebno** GO za implementaciju. Do tada DWG izvoz ostaje NO-GO.

---

## 0. Polazno stanje (DOKAZANO ČITANJEM KODA)

- Spremanje je format-neutralno: `CadSavePipeline.Execute(document, destinationPath, request, serializeToTemp, committer, markSaved)`
  (`src/Inostvor.Cad/CadSavePipeline.cs`). `serializeToTemp(doc, tempPath)` vraća `null` (uspjeh) ili tekst greške. Procjena izvoza
  (`CadExportPolicy.Assess`) i zaštita izvornika vrijede za svaki format.
- Jedini pisac je `Inostvor.Cad.Dxf` (netDxf). `App.xaml.cs:193` registrira `ICadDocumentSaver` → `DxfCadDocumentSaver` (jedna implementacija).
- `CadViewerViewModel.SaveAsAsync` zove `_fileSave.PickSavePathAsync(naziv, ".dxf")` (redak ~411), pa picker nudi samo DXF.
  `FileSaveService.PickAsync` zna samo tri oznake: `.ino`, `.dxf`, a sve ostalo prikazuje kao „G-kod".
- CAD pregled **učitava** samo DXF (`DxfCadDocumentLoader`, `App.xaml.cs:192`). DWG uvoz (`Inostvor.Import.AcadSharp`) je zaseban tok
  JOB-a i ne puni `CadDocument`. Dakle DWG izvoz bi vrijedio za crtež otvoren iz DXF-a (ili novi crtež), ne za crtež otvoren iz DWG-a —
  to je izvan ovog plana i treba ga navesti korisniku kao ograničenje.
- Model (`Inostvor.Cad`): `CadLine`, `CadArc` (kutovi u **stupnjevima**), `CadCircle`, `CadPolyline` (LWPOLYLINE s bulge), `CadEllipse`
  (središte, vektor velike osi, omjer, parametri u radijanima), `CadSpline` (čuva izvorne podatke: stupanj, čvorove, kontrolne točke,
  težine, `Periodic`, `Closed`, plus izvedenu `Approximation`), slojevi `CadLayer` (boja ACI indeks, vidljiv, zaključan, zamrznut).
- `CadDocument` **nema polje za jedinice crteža**. Pretraga „unit/InsUnits/jedinic" u `src/Inostvor.Cad` i `src/Inostvor.Cad.Dxf` ne nalazi ništa
  osim komentara o „jedinicama crteža" u dokumentaciji tipova. Posljedica: ni učitavanje DXF-a ni postojeći DXF izvoz ne rukuju jedinicama.
- ACadSharp 3.8.0: `Directory.Packages.props:40` (`[3.8.0]`). `PackageReference` postoji samo u `src/Inostvor.Import.AcadSharp` (uvoz);
  `Inostvor.App` ga dobiva kroz `ProjectReference`. **Nijedan dio `src/` ne koristi `DwgWriter`** (grep: `DwgWriter|DwgReader` → samo
  `AcadSharpImporter.cs` i spikes).

---

## 1. Licence i ovisnosti (prema stvarnoj konfiguraciji)

To što je paket naveden u `Directory.Packages.props` ne dokazuje da ga projekt koristi; zato je razdvojeno ovako.

| Pitanje | Nalaz | Status |
|---|---|---|
| Tko izravno referencira ACadSharp | samo `src/Inostvor.Import.AcadSharp` (`PackageReference Include="ACadSharp"`); lock: `Direct`, `requested [3.8.0, 3.8.0]`, `resolved 3.8.0` | DOKAZANO ČITANJEM KODA |
| Tranzitivne NuGet ovisnosti ACadSharpa 3.8.0 | nema. U `packages.lock.json` uvoznog projekta ispod ACadSharpa nema `dependencies`; u spike `project.assets.json` biblioteka ima samo `compile`/`runtime` `lib/net9.0/ACadSharp.dll`, bez ovisnosti | DOKAZANO ČITANJEM KODA / IZMJERENO (spike) |
| CSMath, CSUtilities | **ugrađeni u ACadSharp.dll**, ne zasebni paketi; evidentirani u `THIRD-PARTY-NOTICES.txt` s komit-om `b1f53ee…`, licenca MIT | tvrdnja iz obavijesti projekta; sadržaj paketa nije ponovno otvoren u ovoj sesiji |
| Licenca ACadSharpa | MIT (Copyright (c) 2021 Albert Domenech), puni tekst u `src/Inostvor.App/THIRD-PARTY-NOTICES.txt`; testovi `R3eLicenseNoticesTests` (5/5 prošlo, `artifacts/r3e3/03-licence.txt`) provjeravaju da obavijesti postoje, da se kopiraju u build/publish i da su MIT tekstovi doslovni | tvrdnja iz obavijesti projekta + test obavijesti; **licenca samog nupkg-a nije ponovno provjerena** |
| Plaćeni SDK / obvezne naknade | nijedan nije vidljiv: nema drugog paketa, MIT dopušta komercijalnu uporabu uz zadržavanje obavijesti | zaključak iz gornjeg; vrijedi samo uz točnost redaka iznad |
| Nove ovisnosti zbog izvoza | novi projekt bi ponovno koristio isti ACadSharp 3.8.0 + `Inostvor.Cad`; novi paket se ne dodaje. `Microsoft.Extensions.DependencyInjection.Abstractions` 9.0.0 koristi i uvozni projekt — licenca nije ponovno provjerena ovdje | PRETPOSTAVKA (provjeriti pri GO-u) |
| Spikes / test projekti | `spikes/*` i `tests/*` referenciraju ACadSharp ali se ne distribuiraju | DOKAZANO ČITANJEM KODA (csproj popis) |

### Rezultat G1 (2026-10-24) — status: ZATVORENO uz navedena ograničenja

Provjereno nad stvarnim paketom i izlazima (dokazi izvan repozitorija: `C:\Dev\R3-DWGW-G1\g1.log`, `g1b.log`; u repozitoriju neuključeno
`artifacts/g1/publish-check-run.txt`, `git-before.txt`, `git-after.txt`):

| Nalaz | Dokaz | Status |
|---|---|---|
| Paket `ACadSharp 3.8.0` (3.867.881 B) ima `<license type="expression">MIT</license>`, autor DomCr, repozitorij komit `3a1c66b9932f9e2dbfbbf3f03660c97d52e49b02` (isti kao u obavijestima) | `.nuspec` izvučen iz nupkg-a | DOKAZANO |
| Grupa `net9.0` u `.nuspec`-u nema ovisnosti; ovisnosti `System.Memory` i `System.Text.Encoding.CodePages` postoje samo u net48/netstandard grupama (ne zahvaćaju nas) | `.nuspec` | DOKAZANO |
| U paketu nema LICENSE/NOTICE datoteke (samo `.nuspec`, README, DLL/XML po ciljnim okvirima, potpis) — tekst licence ne dolazi iz paketa | popis sadržaja nupkg-a | DOKAZANO |
| Inline blokovi licenci u `THIRD-PARTY-NOTICES.txt` odgovaraju `LICENSE` iz repozitorija: ACadSharp @ `3a1c66b…` (Copyright 2021), CSUtilities @ `b1f53ee…` (Copyright 2020); usporedba čitanjem, redak po redak | dohvat `raw.githubusercontent.com` | DOKAZANO (vizualno; bajtnu usporedbu radi `publish-check` nad zapisanim SHA) |
| Copyright u `.nuspec`-u je „2026", u LICENSE-u „2021" — nije proturječje (metapodatak paketa naspram licencnog teksta) | gore | utvrđeno |
| CSMath i CSUtilities su ugrađeni u `ACadSharp.dll` (imenski prostori `CSMath.*`, `CSUtilities.*`); u DLL-u nema tragova drugih trećih biblioteka | pregled DLL-a | DOKAZANO |
| `lib/net9.0/ACadSharp.dll` iz NuGet cachea = DLL u publishu = DLL u buildu, SHA-256 `07AA42FC2DE2193C29305F0CFC0E428AD9470CF662FD47CFE3EB532D81070DDF`; isti hash nakon ponovnog builda i publisha | `g1b.log`, `publish-check-run.txt` | DOKAZANO |
| `contentHash` u `.nupkg.metadata` (NuGet) = `contentHash` u obje lock datoteke (`XXyrcCaL…`). SHA-512 cijelog nupkg-a = `.nupkg.sha512` (`UTVXEbBM…`) | `g1b.log` | DOKAZANO (dosljednost) |
| Razlog zašto se `contentHash` razlikuje od SHA-512 cijelog nupkg-a | — | **NEPROVJERENO**; pretpostavka: NuGet ga računa drukčije za potpisane pakete (nije provjereno u dokumentaciji ni u izvornom kodu NuGeta) |
| `tools/publish-check.ps1` (build + self-contained publish, `RestoreLockedMode`): `PUBLISH-CHECK: OK`, exit 0; licencni blokovi imaju očekivane SHA, 23/23 datoteka licenci bajtno jednako izvoru, 49 distribuiranih paketa = 49 u kazalu, svih 548 datoteka pripisano; izvori nepromijenjeni | `artifacts/g1/publish-check-run.txt` | DOKAZANO (stanje: HEAD u trenutku pokretanja) |

Ograničenja i preostalo:

- `$requiredFiles` u `publish-check.ps1` ne navodi `Inostvor.Cad.dll` ni `Inostvor.Cad.Dxf.dll`; provjera bi prošla i da nedostaju. Pri GO-u za implementaciju odlučiti treba li dodati i `Inostvor.Cad.Dwg.dll` (promjena skripte nije dio ovog koraka).
- Obavijesti za novi projekt `Inostvor.Cad.Dwg` ponovno se provjeravaju pri GO-u za implementaciju; novi projekt koristi isti ACadSharp 3.8.0 i ne uvodi novi paket.
- Javna distribucija ostaje NO-GO do R3-D19c bez obzira na ovaj plan i na prolaz `publish-check`.

---

## 2. Odluke D1–D6

### D1 — Gdje živi kod

| Opcija | Posljedice |
|---|---|
| **A. Novi projekt `Inostvor.Cad.Dwg`** (ovisi o `Inostvor.Cad` + ACadSharp) | Čista granica kao `Cad.Dxf`; ACadSharp ostaje izvan `Inostvor.Cad`. Mijenja `.sln` i dodaje lock datoteku → **traži GO**. Novi test projekt ili test klase. |
| B. Unutar `Inostvor.Cad.Dxf` | Miješa dva formata i dva zavisna paketa u jedan projekt; naziv laže. |
| C. Unutar `Inostvor.Import.AcadSharp` | To je UVOZ (`Common` zapisi, rezna geometrija); miješa smjerove. |

Preporuka: **A**. Status: preporuka; ovisi o GO-u za promjenu `.sln`/lockova (OTVORENO, GO).

### D2 — Kako nastaje ACadSharp dokument

| Opcija | Dokazi |
|---|---|
| **A. Svježi `ACadSharp.CadDocument` iz našeg modela** (nove entitete i slojeve gradimo sami) | Pokus odjeljak D (geometrija iz stvarnih crteža u svježi dokument): svi navedeni slučajevi **OK** za AC1018 i AC1032 (IZMJERENO, ponovno čitanje istom bibliotekom). |
| B. Ponovno zapisati dokument koji je biblioteka pročitala | Pokus odjeljak B: dio uzoraka **ne uspijeva pisati**: `KeyNotFoundException: The given key 'ISO-25' / 'Standard' was not present in the dictionary` (IZMJERENO). Ostali uzorci prošli, što pokazuje da ishod ovisi o sadržaju izvora. |

Preporuka: **A**. Time se ne prenose zaglavlje, blokovi, rasporedi, XData i ostalo (to je gubitak koji treba biti izričit, vidi D4/D5).
Napomena: pokus je kopirao entitete iz ACadSharp modela; **preslikavanje iz NAŠEG modela (`CadArc` u stupnjevima → radijani,
`CadEllipse`, `CadPolyline` bulge, `CadLayer`) nije mjereno** (PRETPOSTAVKA dok se ne napišu testovi).

### D3 — Verzija DWG-a

Biblioteka podržava pisanje: AC1015, AC1018, AC1024, AC1027, AC1032. **AC1021 se ne piše** (`CadNotSupportedException: File version not supported: AC1021`)
(IZMJERENO). „Podržava biblioteka" i „stvarno testirano" su različito:

| Verzija | Napisano + ponovno pročitano ACadSharpom (pokus A, 6 slučajeva) | Otvoreno nezavisnim CAD programom |
|---|---|---|
| AC1015 | da | **NIJE provjereno** |
| AC1018 | da (+ odjeljci B/C/D) | **NIJE provjereno** |
| AC1021 | ne piše | — |
| AC1024 | da | **NIJE provjereno** |
| AC1027 | da | **NIJE provjereno** |
| AC1032 | da (+ B/D) | **NIJE provjereno** |

Pokus je napisao `MANUAL_CHECK.txt` s uputom za ručnu provjeru (AutoCAD / DWG TrueView / BricsCAD / LibreCAD); u repozitoriju i u pokusu nema
zapisa da je provedena. Preporuka: početno **samo AC1018**, bez ponude izbora verzije korisniku, uz zapis u dokumentaciji koje verzije su
stvarno provjerene. Ostale verzije se ne nude dok nezavisna provjera nije provedena. Raniji navod iz razgovora da AC1032 otvara AutoCAD s
upozorenjem „nije spremljeno Autodesk aplikacijom" potječe iz prethodnog istraživanja i **nije ponovno provjeren ovdje**.

### D4 — Entiteti, pravila odbijanja, vjernost geometrije

Pokus nije dokaz vjernosti: potvrđuje samo da ACadSharp pročita ono što je napisao (usporedba potpisa na 1e-9). Neovisna provjera mjerenjem
(udaljenost, površina, položaj) u drugom CAD programu **nije napravljena**.

| Entitet | Preslikavanje (plan) | Što je dokazano | Pravilo |
|---|---|---|---|
| LINE | izravno | pokus (D) | izvoz |
| CIRCLE | izravno | pokus (D) | izvoz |
| ARC | `StartAngle/EndAngle` stupnjevi → radijani | pokus je kopirao radijane iz ACadSharp modela; konverzija iz našeg modela nije mjerena | izvoz uz test s poznatim kutovima, uključujući 0°, 90°, kut > 270° i luk preko 0° |
| LWPOLYLINE | vrhovi + bulge + `Closed` | pokus (A, D) | izvoz uz test zatvorene i otvorene s bulge |
| ELLIPSE | središte, `MajorAxisEnd`, `Ratio`, parametri | pokus (A) piše ACadSharp elipse; preslikavanje iz `CadEllipse` nije mjereno. `IsFull` kod nas znači `|kraj−početak| ≥ 2π` — mora se normalizirati na 0..2π prije pisanja | izvoz uz test pune elipse, luka i rotirane elipse |
| **SPLINE** | — | pokus (A) piše splineove iz ACadSharp modela (otvoreni kubni, racionalni kvadratni, periodični); `CadSpline` čuva izvorne podatke pa je izvoz tehnički moguć, ali preslikavanje iz `CadSpline` i vjernost nisu mjereni | **ODBIJA SE izričito**, kao danas (`CadExportPolicy.Assess`: bilo koji SPLINE → izvoz odbijen u cijelosti, ništa se ne izostavlja ni ne pretvara u polilinije). Otključavanje je zaseban GO. |
| Nepodržani (`UnsupportedEntity`: blokovi, tekst, kote, …) | ne pišu se | — | postojeće upozorenje „X × n: neće postojati u izvezenoj datoteci" + obvezna potvrda gubitka |
| Atributi koje model ne čuva (boja/tip linije/debljina entiteta, svojstva slojeva) | ne prenose se | — | postojeći `CadAttributeLossText`, isto uz potvrdu |
| Entitet koji je nepoznat izvozniku | — | — | `NotSupportedException` → izvoz odbijen u cijelosti, ne preskače se |

Konzervativno pravilo za sve neprovjereno: **odbij ili upozori uz potvrdu, nikad tiho izostavi ili zamijeni.** Tvrdnja „vjerno" smije
se napisati tek nakon neovisnog mjerenja (vidi §5, kriterij G2).

### D5 — Jedinice

Činjenice:

1. Model nema jedinica (§0). Zato izvoz **ne može znati** jesu li brojevi u mm, inčima ili nečemu trećem, niti može otkriti da bi neka oznaka
   bila kriva. Uvoz u JOB (`M2-import.md`) pretvara u mm, ali CAD pregled ne skalira — brojevi ostaju „jedinice crteža".
2. ACadSharp novi dokument ima zadano `InsUnits = Unitless` (prethodno istraživanje; pokus je u `NewDoc` izričito postavljao `Millimeters`).
3. Pokus je u odjeljku D prenosio `InsUnits` iz izvornika (`fresh.Header.InsUnits = src.Header.InsUnits`) — to **naš model ne može napraviti**.
4. Što trenutno radi DXF izvoz s jedinicama: kod ne postavlja nikakve jedinice (`CadDxfWriter.Build`), pa vrijedi netDxf zadano. To **nije provjereno**
   (OTVORENO): moguće je da već danas DXF spremanje crteža u inčima briše ili mijenja oznaku jedinica.

Može li se upozorenje uklopiti u `CadExportPolicy` / `CadAttributeLossText`?

- Tehnički `CadExportAssessment.Warnings` je lista tekstova i bilo koji pisac može dodati redak; `RequiresAcknowledgement` je `Warnings.Count > 0`.
- **Semantički ne odgovara.** `CadAttributeLossItem` ima doseg samo `Entity` i `Layer` i broji „zahvaćene entitete/slojeve"; tekst glasi „Atributi
  entiteta koji se NE prenose…". Oznaka jedinica je svojstvo cijelog dokumenta, a ne entiteta ili sloja; i, važnije, gubitak se ne može
  **otkriti** jer model jedinice ne poznaje. Dodavanje trećeg dosega (`Document`) mijenja enum i tekst, a ipak bi upozoravao na nešto što ne znamo.
- Stalno upozorenje „jedinice se ne prenose" na svako DWG spremanje značilo bi obaveznu potvrdu svaki put, što je loš tok i miješa informaciju s gubitkom.

Opcije:

| Opcija | Posljedice |
|---|---|
| **A. Pisati `Unitless` (istinito: „nepoznato") i to dokumentirati; bez upozorenja u v1.** Ne tvrdi se ni mm ni inči. | Ne zahtijeva izmjene modela. Rizik: korisnik DWG otvori u CAD-u koji pretpostavi mm ili inče i dimenzije se mogu krivo protumačiti; nema ugradnje u izvoz. |
| B. Pisati `Millimeters` | Lažna tvrdnja ako je izvor u inčima (4 in linija tiho postaje 4 mm). Odbačeno. |
| C. Proširiti model i DXF učitavanje čuvanjem izvorne jedinice (i `CadDxfWriter` da je piše), pa tek onda upozorenje ili prijenos | Ispravno, ali **širi opseg** (CadDocument, loader, DXF writer, testovi); zaseban korak i GO. |
| D. Odbiti DWG izvoz dok model ne nosi jedinice | Najsigurnije, najrestriktivnije. |

Preporuka: **A za v1** + izričito navesti kao poznato ograničenje; C kao zaseban korak ako se želi prijenos jedinica. Upozorenje kroz
postojeći mehanizam gubitka **nije preporučeno** jer semantički ne odgovara i bilo bi pogrešno opterećenje potvrdom.
**OTVORENO za tvoju odluku:** prihvaćaš li A za v1, ili tražiš C prije DWG izvoza? I: želiš li zasebnu provjeru što DXF izvoz danas radi s jedinicama?

### D6 — Pisanje, provjera i zamjena odredišta

Postojeći `CadSavePipeline` **nije sam po sebi dovoljan** za DWG; ovo je što pokriva, a što ne.

Što pipeline već osigurava (DOKAZANO ČITANJEM KODA, commit `094b342`): procjena + zaštita izvornika, privremena datoteka `.{ime}.{guid}.tmp` u istoj mapi,
hash privremene datoteke, transakcijska zamjena s verificiranom sigurnosnom kopijom, provjera odredišta (SHA-256 mora odgovarati privremenoj), vraćanje
pri neuspjehu, `MarkSavedTo` točno jednom. **Hash provjera dokazuje samo da su bajtovi odredišta jednaki bajtovima privremene datoteke, ne da je DWG valjan.**

Što DWG mora dodati unutar `serializeToTemp` (bez izmjene pipelinea):

1. Pisati u privremenu datoteku **kroz tok**, ne preko putanje. Razlog: `DwgWriter.Write(path)` ostavlja skraćenu datoteku pri grešci (prethodno istraživanje,
   ne provjereno ovdje), a ekstenzija `.tmp` nije testirana kao odredište biblioteke. Pokus odjeljak C je uspješno pisao u `MemoryStream`
   (7785 B, 4 entiteta nakon čitanja; dva zapisa istog dokumenta u istom procesu bitovno jednaka — jedan uzorak, IZMJERENO). Plan: serijalizacija u memoriju,
   zatim zapis bajtova u temp datoteku (ili `FileStream`), pa pipeline preuzima.
2. **Provjera sadržaja prije vraćanja uspjeha:** ponovno čitanje privremene datoteke (preko toka, ne preko ekstenzije) istim čitačem i usporedba
   potpisa entiteta s onim što je napisano (kao u pokusu `Compare`), po tolerancijama. Ako ne uspije → vraća se tekst greške, pipeline briše temp, odredište se ne dira.
   To je provjera **samosuglasnosti**, ne neovisna provjera valjanosti; tako se i mora nazivati u poruci/dokumentaciji.
3. Svaka iznimka biblioteke → tekst greške (pipeline pretpostavlja da serializer ne baca ili da je ulov na granici; `CA1031` je već potisnut u `Cad.Dxf`,
   za novi projekt odluka o istom potiskivanju je dio GO-a).
4. Provjera valjanosti ulaza prije pisanja: NaN/Infinity u koordinatama, nulti radijus, degenerirane konture → odbij s opisom (isto načelo kao D4).

OTVORENO (treba izmjeriti prije implementacije): ponašanje `DwgReader` nad tokom iz temp datoteke; vrijeme/memorija na velikim crtežima;
hoće li dva uzastopna zapisa istog dokumenta u različitim procesima dati iste bajtove (nije bitno za ispravnost, ali bitno za testove koji uspoređuju hash).

---

## 3. Odabir odredišta i formata (odvojeno pitanje O2)

Problem: `IFileSaveService` je zamrznut (`Inostvor.Core/PublicAPI.Shipped.txt`: `PickSavePathAsync(string, string)` i `SaveTextAsync`). Prima jednu ekstenziju
i vraća samo putanju; ne zna nuditi dva formata.

| Opcija | Posljedice | Testabilnost |
|---|---|---|
| **A. Novo malo sučelje `ICadSavePathPicker`** (npr. u `Inostvor.Cad` ili `Inostvor.ViewModels/Cad`): `PickAsync(predloženoIme, dopuštenaProširenja)` → putanja ili `null`. `FileSaveService` (ili zasebna klasa u App) ga implementira s više `FileTypeChoices` (DXF, DWG). `CadViewerViewModel` dobiva ga umjesto/uz `IFileSaveService?`. | `IFileSaveService` ne dira se. Mijenja se konstruktor `CadViewerViewModel` (javni, `PublicAPI.Unshipped.txt` redak ~916, dakle još nije zamrznut) i DI. Format se zaključuje po ekstenziji ZAVRŠNE putanje. | Lako: lažni picker u VM testovima, kao postojeći `FixedSaver`. |
| B. Prosljeđivati `".dwg"` postojećem `PickSavePathAsync` | `PickAsync` bi dobio oznaku „G-kod" i samo jednu ekstenziju; korisnik ne može birati između DXF i DWG u istom dijalogu. Hak. | — |
| C. Dva izbornika/gumba („Spremi kao DXF", „Spremi kao DWG") | Zaobilazi problem izbora, ali udvostručuje UI i pitanje tko je vezana datoteka. | Srednja. |

Preporuka: **A**, a usmjeravanje po ekstenziji u **`CompositeCadDocumentSaver`** (jedan `ICadDocumentSaver` u DI-ju koji prosljeđuje na DXF ili DWG pisca
po ekstenziji odredišta; nepoznata ekstenzija → odbijanje s porukom). Tako `CadViewerViewModel` ostaje isti osim izvora putanje, a `Save` na vezanoj datoteci
automatski ostaje u istom formatu.

OTVORENO (treba provjeriti u aplikaciji): što `FileSavePicker` radi kad korisnik upiše naziv s drugom ekstenzijom od odabranog filtera (npr. „x.dwg" uz odabran
DXF filter) — može li nastati „x.dwg.dxf". Završna ekstenzija se mora provjeravati nakon izbora, ne pretpostavljati iz filtera.

---

## 4. Rizici koji ostaju neovisno o odlukama

- Neovisna provjera u CAD programu nije napravljena ni za jednu verziju (§D3).
- `ExportCopy` način postoji u pipelineu, ali ga CAD pregled danas ne koristi; ne planira se promjena.
- Poruke korisniku o gubitku (nepodržani entiteti, atributi) ostaju na hrvatskom i dijele tekst s DXF-om; zaglavlje, blokovi, rasporedi i XData nisu
  nigdje navedeni kao gubitak jer ih model ne poznaje — to je postojeće svojstvo i za DXF i treba ga navesti u korisničkoj napomeni uz DWG.
- Zadržavanje obavijesti: ako se ACadSharp ikad zamijeni ili nadogradi, obavijesti i lock datoteke se moraju ažurirati (R3-D6).

---

## 5. Sažetak

### Otvorene odluke (stanje nakon pregleda: vidi tablicu „Odluke pregleda"; ovdje ostaje izvorni popis pitanja)

Nakon pregleda otvoreno je samo: konačni zaključak D5 (nakon provjere DXF jedinica) i O2 (nakon provjere pickera). Ostalo je prihvaćeno kao arhitekturna odluka, ne kao dokaz.

1. **D1:** novi projekt `Inostvor.Cad.Dwg` (promjena `.sln` + lock) — da/ne.
2. **D3:** samo AC1018 u v1 — da/ne.
3. **D4:** SPLINE ostaje odbijen u v1 — da/ne; plus popis entiteta koji se izvoze (LINE, ARC, CIRCLE, LWPOLYLINE, ELLIPSE).
4. **D5:** `Unitless` bez upozorenja (A) ili prethodno proširenje modela jedinicama (C)? Te zasebno: provjeriti što DXF izvoz danas radi s jedinicama?
5. **O2:** novo sučelje `ICadSavePathPicker` + `CompositeCadDocumentSaver` po ekstenziji — da/ne.
6. **D6:** potvrda da se provjera sadržaja (ponovno čitanje) radi unutar serializera, bez izmjene `CadSavePipeline`.

### Dokazi koji još nedostaju

- ~~Otvaranje nupkg-a i potvrda licence~~ — ZATVORENO (G1, vidi §1). Ostaje neprovjereno samo zašto se `contentHash` razlikuje od SHA-512 cijelog nupkg-a.
- Neovisno otvaranje DWG-a (AC1018 barem) u CAD programu s mjerenjem poznate dimenzije, slojeva i boja.
- Mjerenja preslikavanja iz NAŠEG modela (ARC kutovi, ELLIPSE, LWPOLYLINE bulge, slojevi) — trenutno samo iz ACadSharp modela.
- Ponašanje `DwgReader`/`DwgWriter` nad tokom i privremenom datotekom s ekstenzijom `.tmp`.
- Ponašanje `FileSavePicker` s dvije ekstenzije.
- Što DXF izvoz danas piše u jedinice.

### Kriteriji za kasniji GO implementacije

- **G1 (licence):** provjera nupkg-a gotova, obavijesti pokrivaju sve distribuirane DLL-ove, `publish-check` prolazi.
- **G2 (vjernost):** neovisno otvoren AC1018 uzorak (min. linije, kružnica, luk, elipsa, polilinija s bulge) i izmjerena poznata dimenzija unutar dogovorene tolerancije; rezultat zapisan. Do tada se u UI-ju i dokumentaciji ne smije tvrditi „vjerno".
- **G3 (tok):** testovi s ubrizganim kvarom za DWG serializer (greška pisanja, neispravan sadržaj temp datoteke, neuspjelo ponovno čitanje) potvrđuju da odredište ostaje netaknuto; `MarkSavedTo` točno jednom; SPLINE i nepoznati entitet odbijeni.
- **G4 (opseg):** popis promjena datoteka odobren unaprijed (novi projekt, `.sln`, lock, DI, sučelje pickera, VM ctor, `PublicAPI.Unshipped`, testovi); `IFileSaveService` i `Core/PublicAPI.Shipped.txt` nepromijenjeni.
- **G5 (jedinice):** odluka D5 donesena i ograničenje zapisano u korisničkoj napomeni.
- **G6 (ručna provjera):** kao kod 0c — ručna provjera u aplikaciji (novo odredište, prepisivanje postojeće, odbijanje izvora) prije commita, neprovedeni slučajevi izričito zabilježeni.
- **G7 (vrata):** puni build + testovi s unaprijed zapisanim očekivanim brojem; TRX po projektu kao izvor istine.

---

## 6. G2 — nacrt plana neovisne provjere geometrijske vjernosti

**Status: NACRT ZA PREGLED. Izvođenje G2 NIJE odobreno** i ne izrađuje se nikakva skripta ni harness dok ne stigne zaseban GO. Ništa u ovom odjeljku
nije izmjereno u neovisnom CAD programu; sve „očekivano" su izračunate vrijednosti, ne rezultati. Do izvođenja svi redovi imaju status **PLANIRANO / NEDOKAZANO**.
Nakon odobrenja nacrta vrijednosti i tolerancije se zamrzavaju (§6.7) i ne mijenjaju se zbog rezultata.

### 6.1 Što G2 dokazuje, a što ne

- Dokazuje se **preslikavanje iz modela INOSTVOR-a** (`Inostvor.Cad`: `CadLine`, `CadCircle`, `CadArc`, `CadEllipse`, `CadPolyline`, `CadLayer`) u DWG: kontrolni
  crtež se gradi kao `Inostvor.Cad.CadDocument` iz parametara u §6.2, pretvara u ACadSharp dokument pravilima iz D2/D4 i zapisuje kao AC1018.
  Mjeri se **zapisana datoteka u neovisnom programu**, ne sposobnost ACadSharpa da pročita vlastiti zapis.
- Ponovno čitanje ACadSharpom (usporedba potpisa) smije se dodati kao **dodatna provjera samosuglasnosti** (S-0); ne ulazi u kriterij prolaza i ne zamjenjuje neovisnu provjeru.
- **Ograničenje (OTVORENO):** produkcijski mapper još ne postoji (DWG je NO-GO). Pri izvođenju G2 pretvorba bi bila prototip izvan repozitorija, pa G2 dokazuje
  **pravila preslikavanja**, a ne buduće produkcijsko ponašanje. Zato se isti kontrolni crtež i ista očekivanja moraju ponoviti kao regresijski dokaz nad produkcijskim
  kodom prije commita (kriterij G6/G2 pri GO-u za implementaciju).
- Jedinice: crtež je bez jedinica (`Unitless`, D5). „jm" u nastavku = **jedinica koordinatnog sustava modela, bez pretpostavke mm ni inča**. Ništa se ne tvrdi o mm ili inčima.
- **Granica dokaza (jedinice i mjerilo).** G2 provjerava **geometriju u koordinatnom sustavu modela INOSTVOR-a**. Prolaz G2 **ne dokazuje** ispravnost jedinica ni mjerila
  izvezenog DWG-a. To je **zasebna provjera u okviru D5**: oznaka jedinica u zaglavlju DWG-a te ponašanje pri umetanju u crtež s definiranim jedinicama. Dok ta provjera nije
  provedena i zapisana, jedinice izvezenog DWG-a ostaju NEDOKAZANE bez obzira na ishod G2.

### 6.2 Kontrolna geometrija (ulazni parametri u terminima modela)

Kutovi lukova u stupnjevima (model); parametri elipse u radijanima; vektor `MajorAxisEnd` je od središta. Ugrađene konstante: `T = Math.Tan(Math.PI/8) = 0,41421356237309503`.
Slojevi: `REZ` (ACI 3), `GRAVURA` (ACI 1), `ZAMRZNUTO` (ACI 5, `Frozen = true`); sloj `0` postoji uvijek.

| ID | Entitet | Sloj | Točni početni parametri | Što pokriva |
|---|---|---|---|---|
| L1 | CadLine | REZ | (0,0) → (120,0) | vodoravna |
| L2 | CadLine | REZ | (0,0) → (0,80) | okomita |
| L3 | CadLine | REZ | (0,0) → (120,80) | kosa |
| F1 | CadLine | ZAMRZNUTO | (0,−50) → (50,−50) | zamrznuti sloj, negativne koordinate |
| C1 | CadCircle | REZ | središte (200,40), r = 25 | kružnica |
| A1 | CadArc | GRAVURA | središte (320,40), r = 30, 30° → 150° | luk bez prelaska preko 0° |
| A2 | CadArc | GRAVURA | središte (420,40), r = 30, **300° → 60°** | **prelazi preko 0°** (kraj < početak) |
| A3 | CadArc | GRAVURA | središte (520,40), r = 50, **350° → 10°** | **prelazi preko 0°**, mali raspon (20°) |
| A4 | CadArc | GRAVURA | središte (620,40), r = 30, **200° → 160°** | **prelazi preko 0°**, raspon 320° (> 180°) |
| E1 | CadEllipse | GRAVURA | središte (100,200), `MajorAxisEnd` (40,0), omjer 0,5, t: 0 → 2π | **puna**, os poravnata |
| E2 | CadEllipse | GRAVURA | središte (250,200), `MajorAxisEnd` (30,30), omjer 0,4, t: 0 → 2π | **puna rotirana** (45°) |
| E3 | CadEllipse | GRAVURA | središte (400,200), `MajorAxisEnd` (0,30), omjer 0,6, t: π/6 → 4π/3 | **eliptični luk rotiran** 90°; parametar ≠ polarni kut (omjer ≠ 1) |
| E4 | CadEllipse | GRAVURA | središte (550,200), `MajorAxisEnd` (25,0), omjer 0,8, t: 1,0 → 1,0 + 2π | puna zadana s |kraj − početak| = 2π (normalizacija, D4) |
| P1 | CadPolyline, **zatvorena** | REZ | (0,300; b 0) (100,300; b **T**) (120,320; b **−0,5**) (120,360; b 0) (0,360; b 0) | pozitivan i negativan bulge, zatvorena |
| P2 | CadPolyline, **otvorena** | GRAVURA | (200,300; b 0,2) (250,330; b 0) (300,300; b **−0,3**) (350,330; b 0) | otvorena s bulgeom; **ne smije se zatvoriti** |
| P3 | CadPolyline, zatvorena | REZ | (400,300) (450,300) (450,330) (400,330), svi b = 0 | zatvorena bez bulgea (zatvarajući segment) |
| P4 | CadPolyline, zatvorena | REZ | (600,300; b 0) (660,300; b 0) (660,360; b 0) (600,360; b **0,5**) | **bulge na zatvarajućem segmentu** |

Ukupno 17 entiteta: LINE × 4, CIRCLE × 1, ARC × 4, ELLIPSE × 4, LWPOLYLINE × 4.
Bulge vrijedi za segment od vrha i do vrha i+1 (zatvorena: zadnji vrh → prvi).

### 6.3 Mjerne točke i očekivane vrijednosti

Izvor očekivanih vrijednosti: **zatvoreni oblik iz definicija**, ne iz ACadSharpa ni iz koda INOSTVOR-a (§6.8). Formule: bulge b → kut luka θ = 4·atan(|b|), tetiva c,
polumjer r = c / (2·sin(θ/2)), strelica s = |b|·c/2; pozitivan bulge = luk suprotno od kazaljke na satu (luk je s desne strane smjera vožnje), negativan s lijeve strane;
elipsa P(t) = središte + cos t · **a** + sin t · **b**, gdje je b = omjer · **a** zakrenut za +90°. Vrijednosti su zaokružene na 6 decimala; granica zaokruživanja ≤ 5e−7 jm.

**Linije i kružnica**

| ID | Mjeri se | Očekivano |
|---|---|---|
| L1 | krajnje točke; duljina | (0,0), (120,0); 120,000000 |
| L2 | krajnje točke; duljina | (0,0), (0,80); 80,000000 |
| L3 | krajnja točka; duljina; kut prema +X | (120,80); 144,222051; 33,690068° |
| F1 | krajnje točke (nakon odmrzavanja sloja u kopiji); duljina | (0,−50), (50,−50); 50,000000 |
| C1 | središte; polumjer; opseg; površina | (200,40); 25,000000; 157,079633; 1963,495408 |

**Lukovi** (kutovi iz CAD-a su u rasponu 0–360°, luk ide suprotno od kazaljke na satu; središnja točka provjerava smjer luka)

| ID | Središte; r | Početni / završni kut | Početna točka | Završna točka | Točka na sredini luka | Duljina luka |
|---|---|---|---|---|---|---|
| A1 | (320,40); 30 | 30° / 150° | (345,980762; 55,000000) | (294,019238; 55,000000) | (320,000000; 70,000000) | 62,831853 |
| A2 | (420,40); 30 | 300° / 60° | (435,000000; 14,019238) | (435,000000; 65,980762) | **(450,000000; 40,000000)** | 62,831853 |
| A3 | (520,40); 50 | 350° / 10° | (569,240388; 31,317591) | (569,240388; 48,682409) | **(570,000000; 40,000000)** | 17,453293 |
| A4 | (620,40); 30 | 200° / 160° | (591,809221; 29,739396) | (591,809221; 50,260604) | **(650,000000; 40,000000)** | 167,551608 |

Ako je smjer ili raspon krivo preslikan, točka na sredini luka pada na suprotnu stranu (npr. A2: (390,40) umjesto (450,40)).

**Elipse**

| ID | Središte; velika os (vektor); omjer | Ostale točke | Duljina (opseg/luk) | Površina |
|---|---|---|---|---|
| E1 | (100,200); (40,0); 0,5 → a = 40, b = 20 | krajevi velike osi (140,200), (60,200); krajevi male osi (100,220), (100,180) | 193,768964 | 2513,274123 |
| E2 | (250,200); (30,30); 0,4 → a = 42,426407, b = 16,970563; kut osi 45° | kraj velike osi (280,230); kraj male osi (238,212) i (262,188) | 195,272736 | 2261,946711 |
| E3 | (400,200); (0,30); 0,6 → a = 30, b = 18; kut osi 90° | početna točka (391,000000; 225,980762); završna (415,588457; 185,000000); točka na sredini luka (t = 3π/4) (387,272078; 178,786797) | 89,502764 (luk) | — (luk; nije zatvoren) |
| E4 | (550,200); (25,0); 0,8 → a = 25, b = 20 | kvadranti (575,200), (550,220), (525,200), (550,180); mora biti **puna** (zatvorena) | 141,808339 | 1570,796327 |

Duljine elipsi izračunate su numeričkom integracijom (mpmath, 30 znamenki); formula zatvorenog oblika ne postoji, pa je to jedini dio očekivanja koji nije izravan izraz.

**Polilinije** (segmenti se broje od 0: segment k ide od vrha k+1 do vrha k+2 po redu iz tablice; zatvarajući segment je zadnji)

| ID | Zatvorena? | Vrhovi (x,y) | Segmenti s lukom | Opseg / duljina | Površina |
|---|---|---|---|---|---|
| P1 | **da** | (0,300), (100,300), (120,320), (120,360), (0,360) | seg 1: središte (100,320), r = 20, raspon 90°, sredina luka (114,142136; 305,857864); seg 2: središte (135,340), r = 25, raspon 106,260205°, sredina luka (110,000000; 340,000000) | 357,780687 | 6834,599754 |
| P2 | **ne** | (200,300), (250,330), (300,300), (350,330) | seg 0: središte (189,375), r = 75,802375, raspon 45,239730°, sredina (228,000000; 310,000000); seg 2: središte (347,750000; 277,083333), r = 52,964480, raspon 66,796977°, sredina (320,500000; 322,500000); seg 1 ravni, duljina 58,309519 | 179,909158 | — (otvorena) |
| P3 | **da** | (400,300), (450,300), (450,330), (400,330) | nema | 160,000000 | 1500,000000 |
| P4 | **da** | (600,300), (660,300), (660,360), (600,360) | zatvarajući seg: središte (622,500000; 330,000000), r = 37,500000, raspon 106,260205°, sredina (585,000000; 330,000000) | 249,547141 | 4229,008900 |

Dodatno (S): **tipovi i brojevi** (LINE 4, CIRCLE 1, ARC 4, ELLIPSE 4, LWPOLYLINE 4; ukupno 17), **slojevi** (REZ ACI 3, GRAVURA ACI 1, ZAMRZNUTO ACI 5 i zamrznut, plus `0`), **pripadnost entiteta slojevima** (§6.2).

### 6.4 Tolerancije (zadane unaprijed; vrijednosti u jedinici koordinatnog sustava modela, bez pretpostavke mm ni inča — skraćeno „jm"; osim ako nije drukčije navedeno)

| Oznaka | Veličina | Vrijednost | Obrazloženje |
|---|---|---|---|
| **TL** | koordinate točaka, duljine ravnih segmenata, osi elipse, pomaci | **1,0·10⁻⁴ jm** (apsolutno) | Zapis je double (≈10⁻¹² relativno); mjerenje ograničava prikaz u CAD-u. S preciznošću prikaza postavljenom na ≥ 6 decimala zaokruživanje je ≤ 5·10⁻⁷; granica je ≥ 100× iznad njega, a ispod svakog razumnog procesnog zahtjeva. |
| **TR** | polumjeri (kružnica, lukovi, lukovi bulgea) | **1,0·10⁻⁴ jm** | Zasebno navedeno radi izvješća; ista logika kao TL. |
| **TA** | kutovi lukova i osi (stupnjevi) | **2,0·10⁻⁴ °** | Ekvivalentno TL na najmanjem polumjeru kontrolnih lukova: 10⁻⁴ / 30 rad ≈ 1,9·10⁻⁴ °. Veća tolerancija bila bi labavija od već zadane tolerancije krajnjih točaka. |
| **TP** | duljine lukova, opsezi, ukupne duljine polilinija | **5,0·10⁻⁴ jm** | Zbroj do 5 segmenata po 10⁻⁴ (najveća polilinija ima 5). |
| **TS** | površine | **2,0·10⁻⁵ relativno** | Propagacija TL: δA ≈ opseg · δl; najgori kontrolni slučaj P3: 160·10⁻⁴ / 1500 ≈ 1,1·10⁻⁵; granica je ≈ 2× iznad. |
| **TC** | zatvorenost kontura | **egzaktno** (Zatvorena = da / ne) **i** opseg unutar TP | Zastavica zatvorenosti je logička (bez tolerancije). Opseg dokazuje da zatvarajući segment (uključujući onaj s bulgeom, P4) postoji, a da otvorena P2 nije zatvorena. |

Pravila:

- Tolerancije se **ne prilagođavaju rezultatima**. Promjena je moguća samo novom revizijom ovog dokumenta, zapisanom **prije** novog izvođenja, uz obrazloženje i uz zadržane rezultate prethodnog izvođenja.
- Ako neovisni program ne može prikazati vrijednost s potrebnom preciznošću (≥ 4 decimale; preporuka 6–8), stavka je **NEPOTPUNA (nedokazana)**, ne prolazi se širenjem tolerancije.
- Usporedba je apsolutna (TL/TR/TP, TA) odnosno relativna (TS), po stavci, a ne u zbroju.

### 6.5 Neovisna provjera

1. **Program.** Mora imati vlastiti čitač DWG-a koji **nije ACadSharp**. Prijedlog pregleda: **AutoCAD ili BricsCAD**, ako je neki dostupan. Konkretan program, inačica i dostupnost:
   **OTVORENO (Ivan)**; nisam provjerio koje točno mjerne naredbe nudi svaki program. **Nijedna alternativa se unaprijed ne smatra valjanom**: ako nijedan od dva nije dostupan, prvo se
   utvrđuje koji neovisni DWG program Ivan može koristiti, pa se tek tada ispunjava tablica mogućnosti (§6.5.1). Provjerava se **stvarni DWG**, ne samo DXF, a geometrija se mjeri
   **mogućnostima samog programa** (ne vanjskim izračunom nad izvezenim podacima). Program koji ne može dati vrijednosti iz §6.3 ne može poslužiti kao neovisna provjera tih stavki.

#### 6.5.1 Tablica mogućnosti neovisnog programa (ispunjava se PRIJE odobrenja izvođenja)

Jedna ispunjena tablica po programu. Trenutno su sva polja **NEPOTVRĐENO**; ništa nije ispunjeno ni pretpostavljeno. Program: ______ Inačica/build: ______ OS: ______ Datum probe: ______

**Probni crtež:** stvarni DWG poznate geometrije izrađen **u samom programu** iz definicija §6.2 (naredbe za crtanje s unosom koordinata) ili uvozom kontrolnog DXF-a i spremanjem kao DWG tim programom, pa ponovno otvoren.
Svrha je dokazati **sposobnost mjerenja**, a ne ispravnost izlaza INOSTVOR-a. Ako se koristi uvoz DXF-a, odstupanje se prvo dijagnosticira (izvor ili postupak) prije zaključka o programu.

| Tip geometrije (stavke §6.3) | Naredba ili postupak mjerenja | Najveća dostupna preciznost | Rezultat probnog crteža (izmjereno / očekivano / unutar tolerancije) | Status dokaza |
|---|---|---|---|---|
| Linija i kružnica (L1–L3, F1, C1): krajnje točke, duljina, kut, središte, polumjer, opseg, površina | ______ | ______ | ______ | NEPOTVRĐENO |
| Luk koji prelazi preko 0° (A2, A3, A4): središte, polumjer, početni/završni kut, krajnje točke, točka na sredini, duljina | ______ | ______ | ______ | NEPOTVRĐENO |
| Luk bez prelaska preko 0° (A1) | ______ | ______ | ______ | NEPOTVRĐENO |
| Puna elipsa, osno poravnata i rotirana (E1, E2, E4): središte, vektor/kraj velike osi, omjer, kvadrantne točke, opseg, površina | ______ | ______ | ______ | NEPOTVRĐENO |
| Djelomična elipsa (E3): početna i završna točka, točka na sredini, duljina luka, smjer | ______ | ______ | ______ | NEPOTVRĐENO |
| Polilinija s bulgeom, otvorena (P2): vrhovi, središte i polumjer svakog luka, sredina luka, ukupna duljina, zastavica „otvorena" | ______ | ______ | ______ | NEPOTVRĐENO |
| Polilinija s bulgeom, zatvorena (P1, P4, uključujući bulge na zatvarajućem segmentu): isto kao gore + opseg | ______ | ______ | ______ | NEPOTVRĐENO |
| Zatvorenost kontura (P1, P3, P4 = zatvorene; P2 = otvorena; E1, E2, E4, C1 = zatvorene krivulje) | ______ | ______ | ______ | NEPOTVRĐENO |
| Površina (C1, E1, E2, E4, P1, P3, P4) | ______ | ______ | ______ | NEPOTVRĐENO |
| Slojevi i boje (REZ, GRAVURA, ZAMRZNUTO; zastavica zamrznutosti) | ______ | ______ | ______ | NEPOTVRĐENO |

Dopuštene vrijednosti statusa: **DOKAZANO** (program izmjerio probni crtež unutar tolerancija iz §6.4 uz traženu preciznost), **NEDOKAZANO** (program ne može pouzdano očitati tu veličinu ili preciznost
je nedovoljna), **NEPOTVRĐENO** (još nije probano). Pravila: stavka §6.3 može se ocjenjivati u G2 samo ako je pripadni red tablice DOKAZANO; ako je red NEDOKAZANO, pripadne stavke G2 ostaju
**NEDOKAZANE** i ne prolaze (kriterij nepotpuno, §6.6). Program se ne bira prema tome što će “proći”: tablica se ispunjava prije izvođenja, a ishod probe ne smije mijenjati tolerancije.
2. **Otvaranje.** Datoteka se otvara kao **kopija** (original ostaje netaknut), bez spremanja natrag. Bilježi se svaka poruka o oporavku/audit/greški pri otvaranju.
3. **Mjerenje.** Preciznost prikaza postavlja se na ≥ 6 decimala (kutovi ≥ 4). Koordinate: očitavanje točke uz hvatanje (krajnja točka, sredina, kvadrant, središte). Svojstva: ispis
   entiteta (središte, polumjer, kutovi, duljina, površina, omjer, zatvorenost). Udaljenosti i površine: mjerne naredbe nad objektom. Točan naziv naredbi ovisi o programu; mjeri se isti skup veličina.
   F1 se mjeri nakon odmrzavanja sloja u kopiji (promjena stanja sloja nije dio provjere vjernosti).
4. **Bilježenje.** Za svaku stavku: izmjerena vrijednost, razlika od očekivane, tolerancija, ishod, snimka zaslona ili tekst ispisa. Rezultati se zapisuju u mapu izvan repozitorija (§6.7).
5. **Dodatni neovisni put (nije zamjena).** Ako je dostupan, pretvorba DWG → DXF neovisnim pretvaračem i čitanje kodova DXF-a neovisnim jednostavnim čitačem (ne ACadSharp, ne netDxf)
   daje drugu, potpuno brojčanu usporedbu. Dostupnost alata: **nepotvrđeno**. Ne zamjenjuje mjerenje u CAD programu.
6. **Kontrolni uzorak (kalibracija postupka).** Isti `CadDocument` zapisan postojećim DXF izvoznikom i izmjeren istim postupkom pokazuje je li greška u očekivanju ili u postupku.
   Ishod ne ulazi u prolaz DWG-a. (Napomena: postojeći DXF izvoz ne pokriva SPLINE i njegova vjernost za elipse nije dokazana.)

**Označeno kao nedokazivo ovim postupkom (ostaje NEDOKAZANO i nakon uspješnog G2):**
valjanost DWG-a prema Autodeskovoj specifikaciji (dokazuje se samo da ga odabrani program otvara i mjeri); ponašanje u drugim programima i verzijama; AC1015/AC1024/AC1027/AC1032;
SPLINE; jedinice; vjernost na velikim crtežima i ekstremnim koordinatama; tiha izmjena vizualnih svojstava (boja/debljina/tip linije entiteta, koji se ionako ne prenose).

### 6.6 Kriteriji prolaza, pada i nepotpunosti (zadani unaprijed)

Stavke su **obvezne (M)**: svi redovi geometrije iz §6.3 (L1–L3, C1, A1–A4, E1–E4, P1–P4), otvaranje bez oporavka (S-1), tipovi/brojevi entiteta (S-2) i slojevi/boje (S-3).
**Dodatne (D):** zamrznutost sloja ZAMRZNUTO i dodatna provjera samosuglasnosti (S-0).

- **PROLAZ (G2):** svi M-redovi izmjereni **neovisno** i unutar svojih tolerancija; datoteka se otvara bez poruke o oporavku/oštećenju; brojevi i tipovi entiteta točno 17 (4/1/4/4/4);
  nijedan M-red nije NEDOKAZAN; svi dokazni artefakti i sljedivost iz §6.7 zapisani. D-redovi ne utječu na prolaz, ali se ishod bilježi.
- **PAD:** bilo koji M-red izvan tolerancije, pogrešna sredina luka (smjer/raspon), elipsa pretvorena u drugi tip ili aproksimaciju, nedostajući ili višak entiteta, polilinija
  pogrešno zatvorena ili otvorena, poruka o oporavku/oštećenju pri otvaranju, ili sloj/boja neodgovarajući. Nakon pada: analiza uzroka, ispravak pravila preslikavanja i **novo cjelovito izvođenje**
  s novim ID-om izvođenja; stari rezultati se čuvaju; tolerancije se ne mijenjaju.
- **NEPOTPUNO:** neovisni program nije dostupan ili ne daje potrebnu preciznost, M-red nije izmjeren, ili nedostaje dio sljedivosti. Nepotpuno **nije** prolaz; G2 ostaje otvoren.
  Ako nedostaje samo D-red, G2 može proći, a pripadno svojstvo (npr. zamrznuti sloj) ne smije se tvrditi kao preneseno i ulazi u upozorenje o gubitku.
- Entitet koji padne u M: njegov tip se u v1 **ne izvozi** (odbija se kao SPLINE) dok se ne ponovi uspješno izvođenje; ostali tipovi se ocjenjuju zasebno u izvješću, ali ukupni G2 ostaje PAD.

### 6.7 Sljedivost

Bilježi se pri izvođenju (ne sada):

- ACadSharp 3.8.0: SHA-512 nupkg-a (`UTVXEbBM…`, `.nupkg.sha512`), SHA-256 `lib/net9.0/ACadSharp.dll` = `07AA42FC2DE2193C29305F0CFC0E428AD9470CF662FD47CFE3EB532D81070DDF` (provjereno u G1).
- Verzija DWG formata: **AC1018**; potvrda iz prvih 6 bajtova datoteke (`41 43 31 30 31 38`), neovisno o CAD programu, plus verzija koju prijavljuje CAD program.
- INOSTVOR: `git rev-parse HEAD` u trenutku izvođenja, SHA-256 `Inostvor.Cad.dll` kojim je građen kontrolni dokument, SHA-256 izvora harnessa (izvan repozitorija).
- Neovisni program: naziv, inačica, build, OS; postavke preciznosti.
- Izvor kontrolnih vrijednosti: ovaj odjeljak, SHA-256 njegovog teksta u trenutku početka izvođenja; zatvoreni oblik iz §6.3; ELLIPSE duljine numerički (mpmath, 30 znamenki).
  Pomoćni izračun kojim su vrijednosti dobivene u ovom nacrtu bio je privremen i nije pohranjen; **preporuka:** prije izvođenja neovisno ponovno izvesti barem E3, P2 i P4 (ručno ili vlastitim alatom).
- Zapis rezultata: mapa `C:\Dev\R3-DWGW-G2\<ID izvođenja>\` (izvan repozitorija) s DWG-om, kopijom očekivanja, CSV-om rezultata (UTF-8), ispisima/snimkama iz CAD programa i popisom SHA-256 svake datoteke.
  Sažetak i ID izvođenja upisuju se u ovaj dokument nakon izvođenja.

### 6.8 Poznate slabosti nacrta

- Očekivane vrijednosti izračunala sam privremenim izračunom, nije ih neovisno ponovio čovjek ili drugi alat; zato se preporučuje ponovna izvedba prije zamrzavanja.
- Kontrolni skup ne pokriva: luk s jednakim početnim i završnim kutom (model ga tretira kao puni krug), elipsu s omjerom 1, nulte i vrlo kratke segmente, polilinije s 2 vrha,
  vrlo velike koordinate, negativne polumjere, 3D normale, jedinice. Takvi ulazi u v1 trebaju konzervativno pravilo (odbijanje ili izričito upozorenje) i **nisu dokazani G2-om**.
- Prototip preslikavanja nije produkcijski kod (§6.1).
- Svi statusi u §6 su **PLANIRANO / NEDOKAZANO** do izvođenja.
