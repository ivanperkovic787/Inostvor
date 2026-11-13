# ADR-049: Nesting part-in-part (komad u rupi drugog komada)

Status: ACCEPTED (smjer i specifikacija; Ivan, 2026-11-13). **Implementacija odgođena do nakon javnog demoa** — odobrenje
ADR-a nije nalog za pokretanje inkremenata. Nije implementirano.
Datum: 2026-11-13
Zamjenjuje/mijenja: odluku N3.1 (NFP čita samo vanjski prsten kao popunjen)

## Kontekst

- `NestingCollisionService` računa NFP (Minkowski) nad **vanjskim prstenom** oba komada. Rupe se svjesno ignoriraju (N3.1),
  pa raspoređivač ne može smjestiti komad u rupu drugog komada. Pritom ne dolazi do kolizije koju bi nesting propustio —
  samo se propušta ušteda.
- **Ručni smještaj već podržava part-in-part**: `PlacedMetal.Overlaps` (H2) radi na pravom obliku (even-odd preko vanjskih
  kontura i rupa), pa komad postavljen u rupu nije kolizija. Dakle problem je isključivo u automatskom raspoređivanju.
- Neto iskoristivost lima postoji (`SheetMetalArea`, prikaz uz marginu/razmak), pa se dobit od part-in-part vidi izravno.

## Odluka (prijedlog)

Uvesti **inner-fit zone**: za svaku rupu postavljenog komada izračuna se područje u koje ulazi referentna točka manjeg komada
tako da on ostane cijeli u rupi (NFP rupe obrnuto: Minkowski razlika rupe i komada, tj. „inner-fit polygon"). Kandidat-pozicije
raspoređivača tada su unija: (a) dosadašnje dopuštene translacije izvan vanjskih NFP-ova i (b) translacije unutar inner-fit
zona rupa.

Pravila:

1. **Samo komadi koji stanu**: komad je kandidat za rupu samo ako mu gabarit (u nekoj dopuštenoj rotaciji) stane u gabarit
   rupe umanjen za razmak `PartSpacingMm`. Ostalo se ne računa (brza odluka, nema Clipper poziva).
2. **Razmak** se računa kao i do sada, prema svim stijenkama rupe (offset rupe prema unutra).
3. **Zabranjene su** translacije u kojima komad siječe stijenku rupe — dosadašnji `PlacedMetal.Overlaps` ostaje konačni
   arbitar (provjera nakon smještaja), NFP je samo generator kandidata.
4. **Redoslijed rezanja**: unutarnji komad (u rupi) reže se **prije** komada koji ga okružuje, inače pada ili se pomiče.
   `NestingPlacementOrder` dobiva pravilo: komad čija je referentna točka u rupi drugog komada ide ispred njega. Ciklusa nema
   (rupa je strogo unutar komada).
5. **Zadano isključeno** za nove limove (postavka „Dopusti komad u rupi" u postavkama nestinga). Postojeći projekti i
   uobičajeni rezultati nestinga ne smiju promijeniti ponašanje; opciju uključuje operater.
6. **Minimalna veličina rupe**: postavka u **Nesting Profile**, u mm, početno **20 mm**. Ne zakucava se u kod (optimum ovisi
   o tehnologiji rezanja i veličini komada). 20 mm je **minimalna uporabiva širina prostora za smještaj** (najmanja dimenzija
   slobodnog prostora u rupi nakon razmaka), a ne dimenzija vanjskog gabarita rupe. Ovo je samo brzi prefiltar; stvarnu
   mogućnost smještaja potvrđuju geometrijska provjera i `PlacedMetal.Overlaps`.
7. **Više komada u istoj rupi: DA**, ako fizički stanu uz propisani razmak i bez preklapanja (svaki sljedeći se provjerava
   prema stijenkama rupe i prema već smještenim komadima u njoj).
8. **Bez rekurzije u prvoj verziji**: komad smješten u rupu drugog komada ne postaje nova „rupa-lim" za daljnje automatsko
   gniježđenje. Rupe komada koji je već u rupi se ne koriste kao inner-fit zone.

## Posljedice

- `NestingCollisionService` / `INestingCollisionService`: nova operacija za inner-fit (pomični komad, rupa → `NfpRegion`
  s semantikom „dopušteno unutar"). Keš ključ kao i dosad: par otisaka geometrije (rupa dobiva vlastiti ključ).
- `NfpRegion.Forbids` ostaje; dodaje se `Permits` za inner-fit zone.
- `NfpSheetArrangeStrategy`: generira kandidate iz inner-fit zona i dodaje ih u isti odabir (isti kriterij: lijevo-dolje).
- `NestingPlacementOrder`: pravilo iz točke 4; novi testovi poretka.
- G-kod: rezultat se mijenja samo kad je opcija uključena. Postojeći testovi i zaključani raspored (N5.11 M3) ostaju nepromijenjeni.
- Izvješće: iskoristivost (neto) ostaje točna jer broji metal bez rupa.

## Rizici

- Točnost Clipper offseta rupe s lukovima (poligonizacija): rezultat uvijek prolazi kroz `PlacedMetal.Overlaps` pa je najgori
  slučaj odbacivanje kandidata, ne kolizija.
- Vrijeme izračuna: inner-fit se računa samo za parove (rupa, komad) koji prođu gabaritni test (točka 1).
- Redoslijed rezanja u rubnim slučajevima (komad u rupi komada u rupi): topološko sortiranje po sadržavanju; testirati dubinu 2.

## Plan implementacije (inkrementi, svaki s vlastitim gateom)

1. Core: `SheetMetalArea` (gotovo), poligon rupe iz `PlacedMetal` + test sadržavanja (komad u rupi).
2. Cam: inner-fit izračun + keš + testovi (kvadrat u kvadratnoj rupi, krug u krugu, ne stane).
3. Strategija: kandidati iz zona iza postavke (zadano isključeno); testovi: dva komada, mali ulazi u rupu velikog.
4. Redoslijed rezanja: unutarnji prije vanjskog + testovi.
5. UI: kvačica „Komad u rupi" uz marginu/razmak lima; zapis u parametre lima (migracija SheetNestingParameters).

## Odluke (Ivan, 2026-11-13)

| Pitanje | Odluka |
|---|---|
| Više komada u jednoj rupi | DA |
| Rekurzivno gniježđenje rupa | NE, prva verzija |
| Zadano stanje | ISKLJUČENO za nove limove |
| Minimalna veličina rupe | 20 mm (minimalna uporabiva širina prostora) |
| Gdje se mijenja | Nesting Profile (mm) |
| Redoslijed rezanja | unutarnji komadi prije vanjskog; `PlacedMetal.Overlaps` ostaje autoritativna provjera |

Prioritet: napredni nesting u rupama čeka nakon javnog demoa. Pri implementaciji vrijedi plan iz prethodnog odjeljka.

## Implementacija v1 (2026-11-13) — odstupanje od plana

Prvi isporučeni korak je **zasebna naredba „Popuni rupe"**, ne izmjena automatskog raspoređivača. Razlozi: NFP raspoređivač
(`NfpSheetArrangeStrategy`) je optimiziran i zaključan nizom mjerenja (N5.7), a part-in-part se tako može isporučiti bez
diranja njegovih kandidata, kljuca ni cachea.

- `PartInHoleFiller` (Core): domaćini su komadi već na limu; za svaku rupu čiji je najmanji gabarit umanjen za razmak
  s obje strane ≥ minimalne veličine generira kandidate rešetkom (donji lijevi prvi) i potvrđuje ih ISKLJUČIVO s
  `PlacedMetal.Overlaps` + `MinimumDistance ≥ PartSpacingMm` prema svim komadima lima. Deterministična gornja granica broja
  provjera (20 000). Najmanja rupa prva; veći komadi prvi.
- Redoslijed rezanja: smješteni komad ide neposredno PRIJE domaćina u `NestedSheet.Placements`.
- Postavke u `NestingProfile.Settings` (bez promjene oblika profila): `nesting.partInHole` (zadano isključeno) i
  `nesting.partInHole.minMm` (zadano 20). Promjena je vlastiti korak povijesti.
- UI: kvačica „Komad u rupi" i gumb „Popuni rupe" uz Popuni; naredba je dostupna tek kad je kvačica uključena. Uređivanje
  minimalne veličine u sučelju nije napravljeno (vrijednost je u profilu).
- Nije napravljeno: inner-fit NFP unutar automatskog Presloži/Popuni, rekurzija (namjerno, odluka 8).
