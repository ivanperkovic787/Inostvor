# C0.1 — ACadSharp DWG read spike: izvještaj

Datum: 2026-10-11 · Status: 📝 **tri pokretanja** — C0.1b (izravna pretvorba, 18 crteža) u **§11**; drugo u §10; prvo — izvor rezultata:
`spikes/C0-1-DwgReadSpike/izlaz/20261011-222028/rezultati.md` (lokalno, izvan gita).
Okruženje pokretanja: ACadSharp **2.3.1-beta** (2.3.1-beta+276dc968…), **.NET 9.0.17**, Windows 10.0.26200.

## 1. Cilj i put koji se mjeri

Može li ACadSharp pročitati DWG dovoljno vjerno za 2D CNC rezanje. Mjeri se **realni put buduće integracije**
(DWG se pretvara u DXF, JOB i dalje drži DXF — O1a):

```
B:  DWG ─ACadSharp DwgReader─► CadDocument ─ACadSharp DxfWriter─► privremeni DXF (izlaz/)
        ─INOSTVOR uvoz (netDxf) + ContourBuilder + ContourClassifier─► konture
A:  referentni DXF istog crteža ─isti INOSTVOR uvoz─► konture
```

Usporedba je **po konturama**, ne po broju entiteta: vrsta (vanjska/rupa/otvorena), zatvorenost, broj linija i
lukova (otkriva neželjeno segmentiranje), duljina, površina, gabarit i **dvosmjerni Hausdorff** između uzorkovanih
kontura (krajevi segmenata + 32 točke po luku). Uparivanje: najbliže središte gabarita + sličnost duljine.

Presuda po crtežu: **PROLAZ** samo ako su sve konture uparene, broj jednak, vrste i zatvorenost iste, broj lukova
isti i Hausdorff ≤ 0,01 mm. Bez referentnog DXF-a → **NEPOTVRĐENO**.

## 2. Okruženje i reprodukcija

- Spike: `spikes/C0-1-DwgReadSpike/` (izvan `Inostvor.sln`, vlastiti `spikes/Directory.Build.props` koji prekida
  nasljeđivanje korijenskih pravila; paketi: ACadSharp 2.3.1-beta, Microsoft.Extensions.DependencyInjection 9.0.0).
- INOSTVOR projekti `Inostvor.Import.NetDxf` i `Inostvor.Geometry` referencirani **samo za čitanje** (nepromijenjeni).
- Pokretanje: `dotnet run --project spikes\C0-1-DwgReadSpike -c Release` → `izlaz/<vrijeme>/rezultati.md`.
- Verzije ACadSharpa i .NET runtimea spike sam upisuje u `rezultati.md`.

## 3. Testne datoteke (provjereno prije pokretanja)

| Datoteka | Putanja | Veličina | Verzija (pročitano iz datoteke) |
|---|---|---|---|
| `fi55.dwg` | `tests/TestData/ByVendor/` | 27 488 B | zaglavlje `AC1015` (AutoCAD 2000) |
| `fi55.dxf` | `tests/TestData/ByVendor/` | 26 288 B | `$ACADVER = AC1015` |

Isto ime i ista verzija **ne dokazuju** isti sadržaj — to se utvrđuje tek usporedbom kontura (§4). Ako se
konture bitno razlikuju, prvo treba provjeriti jesu li datoteke izvezene iz istog crteža, a ne zaključiti da je
ACadSharp pogriješio.

Dodatni nacrti (5–10, različite verzije): **nisu dostupni u repozitoriju.** Postupak je u
`spikes/C0-1-DwgReadSpike/README.md` (mapa `ulaz/`, izvan gita, samo uz odobrenje vlasnika).

## 4. Rezultati po crtežu

| Crtež | Verzija DWG / DXF | Entiteti (ACadSharp DWG / DXF) | Konture A / B | Hausdorff | Δ duljina / površina | Lukovi A/B | Presuda |
|---|---|---|---|---|---|---|---|
| `fi55` | AC1015 / AC1015 | CIRCLE 1 / CIRCLE 1 | 1 / 1 (vanjska, zatvorena) | 0 mm | 0 / 0 | 1/1 (puni krug) | **PROLAZ** |

Detalj `fi55`: krug Ø55 mm sa središtem u ishodištu; gabarit [−27,5, −27,5]–[27,5, 27,5] na obje strane, duljina
172,7876 mm, površina (uzorkovana) 2360,59 mm²; pomak gabarita 0, omjer mjerila 1; jedinice mm (×1) na obje strane.
Krug je ostao **jedan luk punog kruga** (nema segmentiranja). INOSTVOR uvoz bez upozorenja na obje strane.
Izvornici nepromijenjeni (SHA-256 prije = poslije, DWG i DXF).

**Što ovo dokazuje:** cijeli put DWG (AC1015) → ACadSharp → DXF → INOSTVOR uvoz radi bez greške i za ovaj crtež
daje geometriju identičnu izravnom DXF-u.
**Što ne dokazuje:** `fi55` sadrži **samo jedan krug**. Linije, lukovi, polilinije s bulgeom, splineovi, elipse,
blokovi, rupe, više kontura, druge verzije i jedinice nisu ispitani. Uzorak je premalen za bilo kakav zaključak o
vjernosti za CNC.

## 5. Upozorenja i nepodržani objekti

| Izvor | Notifikacija | Utječe na geometriju za rez? |
|---|---|---|
| DwgReader (`fi55.dwg`) | `NotImplemented: Object type not implemented: VP_ENT_HDR_CTRL_OBJ` | Ne (kontrolni objekt viewporta; poznato ograničenje AC1015) |
| DxfReader (referenca) | `NotImplemented: Object not implemented: MLINESTYLE` | Ne (stil multilinije) |
| DxfReader (referenca) | `NotImplemented: Object not implemented: ACDBPLACEHOLDER` | Ne |
| DxfReader (referenca) | `None: Owner 94 not found … DictionaryVariable` (2×) | Ne (rječnik varijabli crteža) |
| DxfWriter (DWG→DXF) | — (0 notifikacija) | — |
| INOSTVOR uvoz A i B | — (bez upozorenja) | — |

## 6. Mogu li upozorenja poslužiti za sigurno odbijanje uvoza?

**Djelomično — nedokazano.** Na ovom uzorku sve notifikacije su o **ne-geometrijskim objektima** (viewport,
stilovi, rječnici). Posljedice:
- Odbijanje uvoza na **svaku** notifikaciju bilo bi neupotrebljivo (i ovaj ispravan crtež bi pao).
- Za sigurno odbijanje treba razlikovati **entitete modelskog prostora** (geometrija) od objekata/tablica.
  Notifikacije su tekstualne (`NotificationType` + poruka), pa bi razvrstavanje ovisilo o tekstu poruke — krhko.
- Pouzdaniji signal, predložen za širi skup: usporediti **broj entiteta modelskog prostora** koje ACadSharp vidi s
  brojem entiteta koje INOSTVOR uvoz prihvati nakon pretvorbe, i označiti svaki nepoznat/preskočen tip entiteta.
- Nije ispitano gubi li ACadSharp neki geometrijski entitet **bez** notifikacije — to može pokazati samo širi skup
  s referentnim DXF-ovima.

## 7. AutoCAD LT 2000/2002

Spike ne piše DWG. Kompatibilnost DWG-a koji bi zapisao ACadSharp **nije dokazana**. Sigurna ručna provjera,
ako se ikad zatraži: zaseban, jednokratan zapis u `izlaz/` i otvaranje u AutoCAD LT kod vlasnika — izvan ovog
spikea, uz zasebno odobrenje.

## 8. Ograničenja uzorka

- Jedan par (`fi55`), jedna verzija (AC1015). Ništa se ne može zaključiti o R14, 2004, 2007 (AC1021 — ACadSharp
  ga ne piše, ali ga čita), 2010+, splineovima, elipsama, blokovima ni proxy objektima dok širi skup nije testiran.
- Usporedba ovisi o INOSTVOR uvozu (netDxf) na obje strane — mjeri cijeli put, ne ACadSharp izoliran.

## 9. Preporuka

Unaprijed postavljen kriterij: GO za istraživanje integracije (F2) samo ako `fi55` prolazi **i** širi skup
(≥ 5 crteža, ≥ 3 verzije) prolazi bez gubitka geometrije bez notifikacije.

- `fi55`: ✅ prolazi — ali je to jedan krug.
- Širi skup: ❌ nije dostupan.

**Preporuka: NO-GO za integraciju u INOSTVOR (za sada). GO za nastavak istraživanja** istim spikeom čim vlasnik
odobri 5–10 crteža s referentnim DXF-ovima (sastav u README-u spikea). Spike je spreman — nove datoteke idu u
`ulaz/` i pokretanje je ista naredba; ne traži promjenu koda.

## 10. Drugo pokretanje — širi skup (2026-10-11, 23:08)

Izvor: `spikes/C0-1-DwgReadSpike/izlaz/20261011-230826/rezultati.md` (lokalno). 18 crteža: `fi55` + 17 iz `ulaz/`
(kopije iz `tests/TestData/ByVendor/examples dwg dxf/`, uparene samo unutar te mape; izvornici: SHA-256 prije =
poslije za svih 18 parova).

### 10.1 Što je stvarno izmjereno

| Crtež | DWG | Ref. DXF | Entiteti ACadSharp: DWG = ref. DXF? | Konture A (ref.) | Put B (DWG→DXF→netDxf) | Presuda |
|---|---|---|---|---|---|---|
| fi55 | AC1015 | AC1015 | ✔ CIRCLE 1 | 1 | ✔ uvezen, identično | **PROLAZ** |
| 4-2 | AC1021 | AC1021 | ✔ LWPOLYLINE 1 | 1 | ✘ netDxf ne parsira ACadSharpov DXF | NEPOTVRĐENO |
| 8-2 | AC1027 | AC1027 | ✔ LWPOLYLINE 3 | 3 (1 vanjska, 2 rupe) | ✘ isto | NEPOTVRĐENO |
| GROBNICA_15 | AC1027 | AC1024 | ✔ LINE 23, LWPOLYLINE 1, SPLINE 18 | 4 (2 otvorene) | ✘ isto | NEPOTVRĐENO |
| DXFPAR10/11, DXFPART1–9, DXFPUNC0/1 (13) | AC1014 | AC1015 | ✔ svih 13 (npr. DXFPUNC1: LINE 136, CIRCLE 23) | 1–46 | ✘ ACadSharp piše **R14 DXF**, netDxf ga odbija („minimalno AutoCad2000") | NEPOTVRĐENO |
| DXFPART0 | AC1014 | **AC1009 (R12)** | — (ref. R12 ne čita ni ACadSharp ni netDxf) | 0 | ✘ | NEPOTVRĐENO ¹ |

¹ Spike je ispisao „PROLAZ" jer su obje strane imale 0 kontura — to je **lažni prolaz** (nedostatak u logici
presude spikea: 0 = 0 se ne smije brojati kao prolaz). Ispravno: NEPOTVRĐENO.

### 10.2 Razvrstavanje u četiri kategorije

1. **Nebitno za rez** — sve notifikacije DwgReadera na 17 DWG-ova: VP_ENT_HDR_CTRL_OBJ (R14/2000), VISUALSTYLE ×24,
   MATERIAL ×3, ACDBDETAILVIEWSTYLE, ACDBSECTIONVIEWSTYLE, MLEADERSTYLE, TABLESTYLE (2007/2013). DxfWriter: 1×
   MultiLeaderStyle (2013). Nijedna se ne odnosi na entitet modelskog prostora.
2. **ACadSharp ne može pročitati (geometrija)** — **nije opaženo**: za svih 16 crteža s čitljivom referencom popis
   entiteta modelskog prostora iz DWG-a jednak je popisu iz referentnog DXF-a (tip i broj), uključujući 18 SPLINE-ova
   i LWPOLYLINE iz 2007/2013. *Dokazuje čitanje entiteta, ne njihovu geometriju (koordinate se ovim ne uspoređuju).*
3. **Pročitano, ali INOSTVOR ne pretvara** — na strani A (izravni DXF): `SPLINE_TESSELLATED` ×18 i 2 otvorene konture
   u GROBNICA_15 (postojeće ponašanje INOSTVOR uvoza, nije vezano uz DWG). Na strani B ne može se procijeniti.
4. **Tiho izgubljena/promijenjena geometrija** — **nije moguće ocijeniti** ni za jedan crtež osim `fi55`: put B je
   pao **glasno** (uvoz neuspio, ne tiho), pa usporedba kontura nije izvedena.

### 10.3 Zaključak ovog pokretanja

- **Dokazano:** ACadSharp 2.3.1-beta čita DWG R14, 2000, 2007 i 2013 bez iznimke i vidi iste entitete modelskog
  prostora (tip i broj) kao u referentnom DXF-u; sve notifikacije su o ne-geometrijskim objektima.
- **Nedokazano:** vjernost **koordinata** (kategorija 4). Mjerni put B ne radi: ACadSharpov `DxfWriter` piše DXF u
  verziji izvornog DWG-a (R14 → netDxf odbija), a za 2007/2013 netDxf ne parsira njegov izlaz. To je **kvar mjernog
  puta**, ne dokaz gubitka geometrije — ali ujedno i nalaz: put „DWG → ACadSharp DXF → postojeći netDxf uvoz" kakav
  je planiran u C0 §5 **ne radi** za 16 od 17 novih crteža.
- Pokrivenost: 4 verzije ✔, linije/lukovi/krugovi/polilinije/splineovi ✔, rupe i više kontura ✔; elipse i blokovi ✘.

### 10.4 Prijedlog nastavka (traži zasebno odobrenje — promjena koda spikea)

C0.1b, samo u `spikes/C0-1-DwgReadSpike/`:
1. **Put B bez netDxf-a:** entiteti iz ACadSharpovog `CadDocument`-a (LINE, ARC, CIRCLE, LWPOLYLINE s bulgeom, SPLINE,
   ELLIPSE, INSERT) pretvaraju se izravno u INOSTVOR `ImportedEntity` → isti `ContourBuilder`/klasifikator → usporedba
   kontura. To mjeri točno čitanje ACadSharpa i odgovara obliku buduće integracije (zaseban importer kroz plugin
   kontrakt), bez ovisnosti o tome što netDxf prihvaća.
2. Kontrolno: postaviti verziju dokumenta na AC1018 prije `DxfWriter`-a i zabilježiti prihvaća li ga netDxf (samo
   informacija o putu iz C0 §5).
3. Ispravak presude: 0 kontura na objema stranama ili neuspio uvoz → NEPOTVRĐENO, nikad PROLAZ.

Preporuka nakon ovog pokretanja: **NO-GO za integraciju ostaje.** GO/NO-GO za C0.1b je odluka vlasnika.

## 11. C0.1b — izravna pretvorba (2026-10-11, 23:23)

Izvor: `spikes/C0-1-DwgReadSpike/izlaz/20261011-232330/rezultati.md` (lokalno). Promjene samo u spikeu:
put **B** = ACadSharp entiteti izravno u INOSTVOR `ImportedEntity` (LINE, ARC, CIRCLE, LWPOLYLINE, SPLINE; ostalo se
broji kao nepodržano) → isti `ContourBuilder` + klasifikator kao **A**; kontrola **C** = ACadSharp DXF AC1018 →
netDxf; ispravljena presuda (prazno / neuspjelo / neusporedivo ≠ PROLAZ). Tolerancije postavljene **prije**
pokretanja: 0,01 mm (lučno-linijske konture), 0,05 mm (konture s teseliranim krivuljama).

### 11.1 Rezultat za svih 18 crteža

| Crtež | DWG | Ref. DXF | Konture A / B | Vrste (A=B) | Smjer | Lukovi A=B | Pomak / mjerilo | Hausdorff max | Δ duljina / površina max | Presuda |
|---|---|---|---|---|---|---|---|---|---|---|
| fi55 | AC1015 | AC1015 | 1 / 1 | ✔ | ✔ | 1 | 0 / 1 | 0 | 0 / 0 | **PROLAZ** |
| 4-2 | AC1021 | AC1021 | 1 / 1 | ✔ | ✔ | 0 (153 linija) | 0 / 1 | 0 | 0 / 0 | **PROLAZ** |
| 8-2 | AC1027 | AC1027 | 3 / 3 (1 vanjska, 2 rupe) | ✔ | ✔ | 0 | 0 / 1 | 0 | 0 / 0 | **PROLAZ** |
| DXFPAR10 | AC1014 | AC1015 | 2 / 2 | ✔ | ✔ | 4 | 0 / 1 | 0 | 0 / 0 | **PROLAZ** |
| DXFPAR11 | AC1014 | AC1015 | 1 / 1 | ✔ | ✔ | 1 | 0 / 1 | 0 | 0 / 0 | **PROLAZ** |
| DXFPART0 | AC1014 | AC1009 (R12) | — / 1 | — | — | — | — | — | — | **NEPOTVRĐENO** (referencu R12 netDxf ne čita) |
| DXFPART1 | AC1014 | AC1015 | 2 / 2 | ✔ | ✔ | 4 + 1 | 0 / 1 | 0 | 0 / 0 | **PROLAZ** |
| DXFPART2 | AC1014 | AC1015 | 2 / 2 | ✔ | ✔ | 5 + 1 | 0 / 1 | 0 | 0 / 0 | **PROLAZ** |
| DXFPART3–9 (7) | AC1014 | AC1015 | 1 / 1 svaki | ✔ | ✔ | 2–8 | 0 / 1 | 0 | 0 / 0 | **PROLAZ** ×7 |
| DXFPUNC0 | AC1014 | AC1015 | 22 / 22 (1 + 21 rupa) | ✔ | ✔ | sve jednako | 0 / 1 | 0 | 0 / 0 | **PROLAZ** |
| DXFPUNC1 | AC1014 | AC1015 | 46 / 46 (1 + 45 rupa) | ✔ | ✔ | sve jednako | 0 / 1 | 0 | 0 / 0 | **PROLAZ** |
| GROBNICA_15 | AC1027 | AC1024 | 4 / 4 (1 vanjska, 1 rupa, 2 otvorene) | ✔ | ✔ | 4 (vanjska) | 0 / 1 | 0 (lučno-linijske); **0,001055 mm** (teselirane) | 0,000068 mm / 0,0034 mm² | **PROLAZ** |

Ukupno 18 crteža: **17 PROLAZ, 1 NEPOTVRĐENO, 0 NE PROLAZI**.
„0" znači ispod prikazane preciznosti (6 decimala). Izvornici: SHA-256 prije = poslije za svih 18 parova.
Jedinice: 17 crteža „Unitless" (×1, isto što pretpostavlja INOSTVOR uvoz), `fi55` „Millimeters".
Nepodržano u B / neuspjele pretvorbe: **ništa** na svih 18.

Napomena o ispisu: stupac „DWG" u sažetku tog pokretanja pokazivao je AC1018 za sve crteže jer je kontrola C
mijenjala verziju dokumenta u memoriji prije ispisa; prave verzije su u tablicama po crtežu (gore). Ispis je
ispravljen u spikeu (verzija se pamti prije kontrole) — rezultati se time ne mijenjaju.

GROBNICA_15 detalj: dvije konture sa splineovima imaju različit broj segmenata (A 325/828, B 330/841) jer netDxf i
spike tesseliraju istu krivulju drugim algoritmom; odstupanje oblika 0,001 mm (prag 0,05). Otvorene konture
(2) postoje jednako na obje strane — svojstvo crteža, ne pretvorbe.

### 11.2 Kontrola C (ACadSharp → DXF 2004 → netDxf) — samo dijagnostika

- AC1021/AC1027 (3 crteža): netDxf **odbija** datoteku.
- AC1014/AC1015 (15 crteža): netDxf je **prihvaća, ali uvozi 0 entiteta** (uz 7–160 upozorenja); jedino `fi55` daje
  1 entitet. Datoteka sadrži entitete (npr. DXFPAR10: 16 u sekciji ENTITIES), ali ih netDxf ne vidi.
- Zaključak: put „ACadSharp piše DXF → postojeći uvoz" **nije upotrebljiv** — a „prihvaćeno, 0 entiteta" bi u
  aplikaciji izgledalo kao prazan dio. Ovaj put se odbacuje; jedini smislen oblik je izravna pretvorba (B).

### 11.3 Četiri kategorije

1. **Nebitno za rez:** sve notifikacije ACadSharpa (viewport, vizualni stilovi, materijali, stilovi tablica/oznaka).
2. **ACadSharp ne može pročitati:** nije opaženo.
3. **Pročitano, ali se ne pretvara u reznu geometriju:** u B ništa (svi tipovi u uzorku podržani); u A i B jednako
   teseliranje splineova (očekivano ponašanje).
4. **Tiho izgubljena / promijenjena geometrija:** **nije opaženo ni na jednom od 17 usporedivih crteža**.

### 11.4 Što je dokazano, a što nije

**Dokazano (za ovaj uzorak):** ACadSharp 2.3.1-beta čita DWG R14, 2000, 2007 i 2013 tako da izravna pretvorba u
INOSTVOR geometriju daje **iste konture** kao izravni DXF istog crteža — broj, vrsta (vanjska/rupa/otvorena), smjer,
broj lukova (bez segmentiranja), koordinate (pomak 0, mjerilo 1), duljine i površine; splineovi unutar 0,001 mm.

**Nije dokazano / nije pokriveno:**
- **Blokovi (INSERT)** i **elipse** — nema ih u uzorku; u B nisu ni implementirani (bili bi „nepodržano").
- DWG **2004, 2010, 2018+** — nema uzorka (2010 samo kao referentni DXF).
- Jedinice osim Unitless/mm; proxy objekti, dinamički blokovi, 3D entiteti, normale −Z (zrcaljenje).
- Pretvorba B je **reimplementacija u spikeu** (pravila preslikana iz NetDxfImporter-a, NURBS računan u spikeu jer ga
  2.3.1-beta ne nudi). Integracija bi tu logiku trebala dijeliti s produkcijskim uvozom, a ne duplicirati je.
- ACadSharp je **beta**; API se razlikuje između izdanja i master grane (već viđeno: DxfWriter.Write, Spline API).
- Rezultat vrijedi za testirani uzorak, ne kao jamstvo za sve DWG datoteke.

### 11.5 Preporuka

- **Integracija u INOSTVOR: i dalje NO-GO** dok vlasnik ne odluči — ali je tehnička prepreka za **čitanje** uklonjena
  na ovom uzorku.
- **Preporučeni sljedeći korak (traži zasebnu odluku):** projektni dokument/ADR za DWG uvoz kao **zaseban importer**
  kroz postojeći plugin kontrakt (ADR-002), s: fiksiranom verzijom ACadSharpa; zajedničkim mapiranjem entiteta s
  netDxf uvozom (bez dupliciranja); obaveznim popisom nepodržanih entiteta kao upozorenjem; odbijanjem uvoza kad je
  rezultat prazan; regresijskim testovima na ovim parovima. Prije toga dopuniti uzorak blokovima, elipsama i
  barem jednim DWG 2004/2010/2018.
- **DWG pisanje: NO-GO** (nije ispitivano; O13 ostaje otvoren). Put preko ACadSharpovog DXF-a se odbacuje (§11.2).

### Odluka vlasnika (2026-10-11)
NO-GO za integraciju; GO za nastavak izoliranog istraživanja. Odobreno samo: dodavanje 5–10 uparenih DWG/DXF crteža
u `spikes/C0-1-DwgReadSpike/ulaz/` i pokretanje postojećeg spikea **bez izmjene koda**. Skup: ≥ 3 DWG verzije;
linije, lukovi, krugovi, polilinije; splineovi i elipse; blokovi s transformacijama; više kontura s rupama i
vanjskim obrisima; nekoliko kombiniranih crteža. Svaki DXF izvezen iz istog izvornog crteža. Crteži još nisu
dostupni — do tada je `fi55` samo osnovni test prolaza. Nije odobreno: produkcijski kod, paketi u glavnom
rješenju, DWG pisanje, integracija.

### Četiri kategorije nalaza (obvezno razvrstavanje u sljedećem izvještaju)
| # | Kategorija | Gdje se vidi u postojećem izlazu spikea |
|---|---|---|
| 1 | Objekti nebitni za rez (viewport, stilovi, rječnici) | notifikacije DwgReader/DxfReader koje se ne odnose na entitete modelskog prostora |
| 2 | Objekti koje ACadSharp ne može pročitati | notifikacije `NotImplemented`/greške; razlika popisa entiteta ACadSharp(DWG) prema ACadSharp(referentni DXF) |
| 3 | Pročitano, ali INOSTVOR ne pretvara u reznu geometriju | popis entiteta ACadSharpa prema „Tipovi izvora" i upozorenjima `UNSUPPORTED_ENTITY` INOSTVOR uvoza na strani B |
| 4 | **Tiho izgubljena ili promijenjena geometrija** | jedino usporedba kontura A ↔ B: neuparene konture, Hausdorff > 0,01 mm, razlika vrste/lukova — **bez** odgovarajuće notifikacije u kat. 2/3 |

Kategorija 4 je odlučujuća: ako se pojavi i na jednom crtežu, brojanje entiteta i notifikacije nisu dovoljna
zaštita za uvoz. Kategorije 2 i 3 spike danas prikazuje kao sirove popise (bez automatskog razvrstavanja); ako se
pokaže da ručno razvrstavanje nije pouzdano, automatsko razvrstavanje je promjena koda spikea i traži zasebno
odobrenje.

Ako vlasnik ne može dati referentne DXF-ove, alternativa je referenca koju vlasnik ručno potvrdi (izmjere u
AutoCAD LT), ali tada je rezultat „potvrđen ručno", ne „izmjeren".
