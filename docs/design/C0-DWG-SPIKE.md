# C0 — DWG spike: istraživanje (bez koda)

Datum: 2026-10-11 · Status: 📝 izvještaj za odluku vlasnika · Opseg: samo istraživanje i dokumentacija — bez koda,
bez paketa, bez promjene ponašanja aplikacije.

> **Važno o razini dokaza.** Sve u ovom dokumentu je iz javnih izvora (stranice projekata, NuGet, službeni
> cjenici), provjereno 2026-10-11. **Nijedna biblioteka nije isprobana na našim crtežima.** Tvrdnje o vjernosti
> su zato tvrdnje proizvođača, ne izmjerene činjenice (❔). Mjerenje je prijedlog za sljedeći korak (§7).

## 1. Polazište u projektu

- Uvoz danas: `Inostvor.Import.NetDxf` (netDxf 3.0.1, MIT) — samo DXF; netDxf čita DXF formata AutoCAD 2000 i
  novije (AC1015+). DWG uvoz ne postoji.
- JOB-ova kopija geometrije je **DXF** (O1a, potvrđeno nakon G5). DWG bi zato ulazio kroz **pretvorbu u DXF pri
  uvozu**, a ne kao drugi unutarnji format.
- Ciljani CAD je AutoCAD LT 2000/2002 → njegov format je **AC1015** (DWG/DXF 2000).
- U `tests/TestData/ByVendor` postoji par **`fi55.dwg` (zaglavlje AC1015) + `fi55.dxf` (AC1015)** — gotov
  referentni par za mjerenje vjernosti pretvorbe.

## 2. Realne opcije

| Opcija | DWG čitanje | DWG pisanje | Licenca / trošak | .NET | Ocjena |
|---|---|---|---|---|---|
| **ACadSharp** (DomCR) | AC1014–AC1032 (R14 → 2018+); AC1012 i starije **ne** | AC1014, AC1015, AC1018, AC1024, AC1032; AC1021 (2007) **ne**; AC1027 različito po izvoru (vidi §3) | **MIT**, besplatno, distribucija bez ograničenja | da, NuGet | glavni kandidat za **čitanje**; pisanje nedokazano |
| **ODA Drawings SDK** | sve verzije (industrijski standard) | sve verzije | Commercial: 3.000 USD prva god., 2.250 obnova; **do 100 distribuiranih kopija**; istekom pretplate **prestaje pravo distribucije**. Sustaining 7.500 / 4.500 (neograničeno) | da (.NET wrapper) | najveća vjernost, najviši trošak i trajna ovisnost |
| **WoutWare CadLib** (WW.Cad) | da (verzije nisu javno navedene ❔) | da (verzije ❔) | komercijalna; cijena nije službeno objavljena (stari oglas treće strane ~1.239 USD ❔) | da, .NET 6/8/10 | ozbiljna komercijalna alternativa; treba upit i probu |
| **Aspose.CAD for .NET** | da, R11 → 2024 (prema prodavaču ❔) | DWG izrada od 23.9; DXF pisanje „djelomično" | komercijalna, od ~783 USD (preprodavač ❔) | da | pisanje DWG-a novije i slabo dokumentirano |
| **LibreDWG** (GNU) | R1.2–R2018 („99 %") | samo **R2000 i starije** | **GPLv3+** | ne (C) | **isključeno**: GPLv3 bi obvezao INOSTVOR na GPL; nema .NET-a |
| **ODA File Converter** (besplatni alat) | da | da (DWG↔DXF) | besplatan, ali ODA ga opisuje kao primjer SDK-a: **ne-članovi samo za nekomercijalnu uporabu**; ODA ga ne distribuira kao proizvod | vanjski exe | **ne smije se ugraditi ni pozivati iz INOSTVOR-a**; smije se samo spomenuti korisniku kao njegov vlastiti alat, uz njegovu odgovornost za licencu |

## 3. Verzije — čitanje i pisanje se razlikuju

- **ACadSharp:** čita više nego što piše. Pisanje AC1021 (2007) neće uskoro (drukčija kompresija i raspored).
  - NuGet 2.3.1-beta (zadnje izdanje): pisanje AC1014/1015/1018/1024/1032; **AC1018 označen kao najstabilniji i
    preporučen**; AC1014 „valjana datoteka, ali neki entiteti nedostaju"; **AC1015 ovisi o implementaciji
    VP_ENT_HDR za ispravne viewporte**.
  - README na `master` grani navodi i pisanje AC1027 — to je stanje izvornog koda, ne izdanog paketa.
  - DXF R12 (AC1009): ACadSharp ga čita, ne piše; DWG R12 ne podržava.
- **Posljedica za nas:** za čitanje kupčevih DWG-ova (R14–2018) ACadSharp pokriva praktično sve. Za **pisanje u
  AC1015** (AutoCAD LT 2000/2002) postoji izričito upozorenje proizvođača — to je upravo verzija koja nama treba.

## 4. Vjernost — što se može izgubiti ili promijeniti (❔ dok se ne izmjeri)

Za rezanje je bitna samo **2D geometrija konture**: LINE, ARC, CIRCLE, LWPOLYLINE/POLYLINE (s bulgeom), SPLINE,
ELLIPSE, i njihov raspored kroz BLOCK/INSERT (skaliranje, rotacija, zrcaljenje). Slojevi su korisni za
razlikovanje kontura; ostalo (kote, tekst kao anotacija, šrafure, layouti, viewporti) za rez nije bitno.

Poznati rizici po javnim izvorima:
- ACadSharp prijavljuje nepročitane objekte kroz `NotificationHandler` — dakle **zna što je preskočio**; to se mora
  pretvoriti u upozorenje korisniku, nikad tiho ispustiti (isto pravilo kao O15).
- Proxy / custom objekti (ARX), dinamički blokovi, 3D tijela (REGION/3DSOLID) — tipično se ne čitaju ili čitaju
  djelomično. Za plazmu rijetki, ali se moraju prijaviti.
- ACadSharp pisanje AC1014: nedostaju entiteti; AC1015: viewporti — pisanje je dakle **rizičnije od čitanja**.
- Tekst (TEXT/MTEXT) kao geometrija za rez (gravura) — fontovi SHX/TTF nisu dio DWG-a; ovo je zasebna faza (T).

## 5. DXF kao zamjenski put

- **Uvoz:** DWG → (ACadSharp čitanje) → DXF AC1015/AC1018 (ACadSharp ili netDxf pisanje) → postojeći uvoz. JOB tada
  drži DXF kopiju točno kao danas (G2/O1a). Izvorni DWG se samo čita.
- **Spremanje:** za dio čiji je izvor DWG, „Spremi geometriju kao…" nudi **DXF** (već u C5b). DWG spremanje ostaje
  ❌ dok se ne dokaže (§7, korak 3).
- Pouzdanost pretvorbe za CNC geometriju je **vjerojatna, ali nedokazana**: mjeri se usporedbom kontura
  (`fi55.dwg` → naš uvoz vs `fi55.dxf` → naš uvoz).

## 6. Sigurnost izvornika

Svaka opcija mora poštovati odluke iz G1–G5 i §2.2:
- DWG se **samo čita**; pretvorba ide u JOB-ovu kopiju (radno spremište), nikad u izvornu datoteku.
- Nema automatskog pisanja u kupčev DWG/DXF; „Spremi u izvornu" za DWG izvor **ne nudi DWG** dok O13 nije
  dokazan — nudi „Spremi kao DXF".
- Podrijetlo (G3) bilježi format „DWG"; detekcija promjene (G4) radi jednako (hash izvorne datoteke).

## 7. Preporuka

1. **Čitanje DWG-a: ACadSharp (MIT)** kao jedini kandidat bez troška i ograničenja distribucije — **uvjetno**,
   tek nakon mjerenja vjernosti na našim crtežima.
2. **Pisanje DWG-a: ne sada.** INOSTVOR ne oglašava DWG spremanje; ostaje DXF (AC1015). O13 ostaje otvoren.
3. **Komercijalna opcija (ODA / CadLib)** razmatra se samo ako ACadSharp padne na mjerenju. ODA Commercial ima
   tvrdo ograničenje od 100 kopija i gubitak prava distribucije istekom pretplate — za proizvod koji se širi
   javnosti to je poslovna, ne tehnička odluka vlasnika.
4. **LibreDWG i ugradnja ODA File Convertera: isključeni** (GPLv3; nekomercijalna uporaba).

### Predloženi sljedeći korak (traži zaseban GO — uključuje dodavanje paketa)
Izolirani spike projekt **izvan rješenja aplikacije** (npr. `spikes/DwgSpike`), bez utjecaja na INOSTVOR:
1. ACadSharp (zadnji izdani paket) čita `fi55.dwg` i 5–10 stvarnih kupčevih DWG-ova (R14, 2000, 2004, 2010, 2013,
   2018), bilježi sve notifikacije.
2. Pretvorba u DXF AC1015 → naš postojeći uvoz → usporedba kontura s izravnim DXF-om (broj kontura, zatvorenost,
   gabarit, duljina, odstupanje vrhova ≤ 0,01 mm).
3. Samo radi informacije: ACadSharp zapiše AC1015 DWG; provjera otvaranja u AutoCAD LT 2000/2002 (ručno, kod
   vlasnika). Ishod se samo bilježi — ne mijenja odluku iz točke 2 bez nove odluke.
4. Izlaz: tablica rezultata + preporuka DA/NE za DWG uvoz (F2).

## 8. Neprovjereno (❔)

- Točan popis entiteta koje ACadSharp ne čita u izdanoj verziji.
- CadLib i Aspose: podržane verzije za pisanje i službene cijene.
- Sadržaj licence ODA File Convertera za krajnjeg korisnika u komercijalnoj radionici (izvor navodi samo
  „nekomercijalno za ne-članove").
- Ponašanje AutoCAD LT 2000/2002 nad DWG-om koji zapiše ACadSharp.

## Izvori

- ACadSharp — [GitHub README (tablica verzija, MIT)](https://github.com/DomCR/ACadSharp), [NuGet 2.3.1-beta (napomene o pisanju)](https://www-1.nuget.org/packages/ACadSharp)
- ODA — [cjenik članstva](https://www.opendesign.com/pricing.md), [usporedba prve godine](https://www.opendesign.com/pricing/compare), [ODA File Converter](https://www.opendesign.com/guestfiles/oda_file_converter.md), [što su ODA Viewer i File Converter](https://www.opendesign.com/node/3218)
- LibreDWG — [GNU priručnik (verzije, pisanje)](https://www.gnu.org/software/libredwg/manual/LibreDWG.html), [Wikipedia (GPLv3)](https://en.wikipedia.org/wiki/LibreDWG)
- WoutWare CadLib — [NuGet WW.Cad_Net10.0](https://www.nuget.org/packages/WW.Cad_Net10.0), [heise listing (cijena, 2024)](https://www.heise.de/download/product/cadlib-39758)
- Aspose.CAD — [ComponentSource](https://www.componentsource.com/fr/product/aspose-cad-for-net)
