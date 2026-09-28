# N2 spike — zaključak

Ručna analiza nad `IZVJESTAJ.md`, koji generira `NfpSpikeTests`.

## Ishod: **A — `MinkowskiDiff` je upotrebljiv temelj NFP-a**

**0 neslaganja** na ~216 provjerenih položaja kroz četiri para oblika. Za svaki položaj uspoređeno je
članstvo u NFP-u s **neovisno** izračunatim preklapanjem (booleov presjek stvarnih poligona, površina > 0).

| par | A → B točaka | NFP točaka | NFP okvir | neslaganja |
|---|---|---|---|---|
| pravokutnik ÷ pravokutnik | 4 → 4 | 12 | 140 × 90 | 0 |
| L-oblik ÷ pravokutnik | 6 → 4 | 16 | 125 × 125 | 0 |
| **L-oblik ÷ L-oblik** | 6 → 6 | 17 | 160 × 160 | 0 |
| krug ÷ krug (tesselirano) | 63 → 39 | 103 | 109.9 × 110.0 | 0 |

Konveksni slučaj dodatno se slaže s **analitičkim** odgovorom: NFP dvaju pravokutnika je pravokutnik
zbrojenih dimenzija (100+40) × (60+30) = 140 × 90.

## Što je utvrđeno

**Poredak argumenata je `MinkowskiDiff(B, A)`** — uzorak je B (dio koji se pomiče), staza je A (dio koji
stoji. Isti poredak radi u sva četiri para. Obrnuti poredak nije prošao provjeru.

**Koordinatni sustav rezultata je sustav translacije**: točka NFP-a je translacija koju treba primijeniti
na B da bi se dodirnuo/preklopio s A. Zato se `PointInPolygon(nfp, t)` može zvati izravno translacijom,
bez ikakvog pomaka referentne točke.

**Konkavnost ne smeta.** Par dvaju L-oblika — slučaj zbog kojega NFP uopće radimo — prošao je bez
ijednog neslaganja, uključujući položaje u kojima se manji oblik uvlači u usjek većega.

**Tesselirani lukovi prolaze.** 63 + 39 točaka daje NFP od 103 točke. Broj točaka je otprilike zbroj
ulaznih — korisno za procjenu troška kad N3 bude radio nad stvarnim dijelovima.

**`MinkowskiDiff` uvijek vraća 2 prstena**, u sva četiri slučaja. Uzima se onaj veće površine i to je
dosad uvijek bio ispravan izbor.

**Dodir se ponaša po konvenciji.** Clipperov `IsOn` pojavio se 35 puta i **u svakom od tih slučajeva
stvarno preklapanje bilo je 0**. Konvencija „dodir nije preklapanje" time je dosljedna s mjerenjem.

## Granice — što OVAJ spike NE dokazuje

- **Izbor poretka i provjera dijele isti skup položaja.** `Nfp()` bira poredak tako da ga isproba na
  kontrolnim položajima, a zatim se na tim istim položajima provjerava. Jaki dokaz je to što je **jedan te
  isti poredak** prošao za sva četiri različita para oblika i što se konveksni slučaj slaže s analitičkim
  odgovorom — ali provjera nije potpuno neovisna o izboru.
- **Drugi prsten nije istražen.** Ne zna se što je, samo da je manje površine. Prije N3 treba utvrditi je
  li to rupa, degenerirani artefakt ili nešto što u nekom slučaju može biti veće od pravog NFP-a.
- **`IsOn` uz preklapanje nije viđen**, pa nije ni dokazano da se ne može dogoditi. Utvrđena je
  dosljednost, ne nemogućnost.
- Oblici su sintetski (pravokutnik, L, krug). **Stvarni DXF dio iz pogona nije provučen.**
- Nisu mjereni ni vrijeme ni ponašanje pri stotinama dijelova.
- Rupe nisu ispitane jer ih N1 ionako ne propušta — `NestingPolygon` nosi samo vanjski obris.

## Što ovo znači za N3

Put je otvoren: kandidat-pozicije i Inner Fit mogu se graditi nad ovim NFP-om. Prije toga treba razriješiti
drugi prsten i provući barem jedan stvarni dio iz `artifacts/` — oboje je jeftino i spada u početak N3, ne
u novi spike.

## Što je spike ostavio u kodu

`ClipperAdapter` je dobio tri javne metode označene kao **N2 SPIKE** — `MinkowskiDiff`,
`IntersectionArea`, `PointInPolygon`. Nitko ih ne poziva osim spike testova. Ako bi ishod bio B, brišu se
bez posljedica; uz ishod A, `MinkowskiDiff` postaje temelj N3 i oznaku spikea tada treba maknuti.

**Ništa drugo nije dirnuto:** `NestingService`, `ShelfNestingStrategy`, `Placement`, UI i cache ostali su
netaknuti, kako je opseg N2 i tražio.
