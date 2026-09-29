# N5.4 — inventar za NFP u dokazanom async okviru (samo čitanje)

Ništa nije mijenjano. Ulaz: zatvoren N5.4 lifecycle (async, otkazivanje, zastarjelost, snimka iz
rasporeda) i tri otvorena pitanja iz `N5-4-INVENTAR.md` §6.3, plus izričit zahtjev: **gdje završava
predračun, a počinje pretraga**.

Oznake: **[I]** postoji i koristi se · **[E]** postoji, nije spojeno · **[N]** ne postoji.

---

## 1. Rotirani nesting obris

### 1.1 Što postoji

| dio | stanje | gdje | vidljivost |
|---|---|---|---|
| obris pri 0° (tess. → napuhivanje → normalizacija) | **[E]** | `NestingGeometryService.Resolve` | javno kroz `INestingGeometryService` |
| `Tessellate`, `Inflate`, `Normalize` | **[E]** | isti razred, linije ~107 / ~145 / ~181 | **`private static`** |
| rotacija + zrcaljenje točke | **[I]** | `PlacementTransform.Apply(Point2)` (Core) | javno |
| `Key.RotationDegrees` | **[E]** | `Resolve` ga puni s **`0.0`** | — |

`Resolve` ne zna za rotaciju. Komentar u kodu to i kaže: rotacija stoji u ključu „da uvođenje
rotacija u N5 ne postane tihi promašaj keša".

### 1.2 Dva ulaza za istu geometriju

- `NestingGeometryService.Resolve(part, dxfSources, …)` **ponovno razrješava** geometriju kroz
  `IPartGeometryResolver` + `IGeometryPipeline` — dakle ponovno uvozi DXF.
- ViewModel već ima gotove konture: `PartItemViewModel.PreviewScene` gradi se iz
  `result.Contours` (`PartItemViewModel.cs:660`), dakle iz istog pipelinea, već izračunato.

Gabaritni adapter (N5.2) koristi drugi put. NFP adapter bi, idući kroz `Resolve`, dobio **drugi
izvor istine** za istu geometriju i platio ponovni uvoz.

### 1.3 Redoslijed rotacije i normalizacije — nije kozmetika

- **Rotacija je izometrija**, pa je napuhati-pa-zakrenuti geometrijski isto kao zakrenuti-pa-
  napuhati. Ali **ne bitovno isto**: zaobljenje spoja i tessellacija lukova diskretiziraju po kutu,
  pa se broj vrhova čuva, a položaji ne.
- **`Normalize` se mora ponoviti nakon rotacije.** Leksikografski najmanja točka mijenja se s
  rotacijom, a o toj početnoj točki ovisi determinizam koji keš pretpostavlja.
- **Nakon zrcaljenja `Normalize` je obavezan dvostruko:** zrcaljenje okreće CCW u CW, a `Normalize`
  je jedino mjesto koje vraća CCW.

### 1.4 Posljedica — dvije opcije, obje traže izmjenu N1 servisa

| opcija | što se mijenja |
|---|---|
| rotacija **unutar** `Resolve` | potpis dobiva orijentaciju; `Key.RotationDegrees` prestaje biti uvijek 0 |
| rotacija **izvan** `Resolve`, nad gotovim obrisom kroz `PlacementTransform` | `Normalize` mora prestati biti `private` (zajednički pomoćnik) |

Nijedna nije besplatna. Zajedničko obema: **transformacija ide kroz `PlacementTransform`** — ne kroz
vlastiti `Zakreni`, koji postoji samo u mjernim testovima i ne smije u produkciju.

Neovisno o tome ostaje §1.2: odakle obris uopće dolazi — iz `Part` + DXF-a ili iz već izračunatih
kontura.

---

## 2. Token → NFP predračun

### 2.1 Petlja predračuna ne postoji

`INestingCollisionService.GetForbiddenTranslations(stationary, moving)` je **jedan par, sinkrono**.
Petlje preko skupa parova nema nigdje. **Nema ni jednog produkcijskog pozivatelja** servisa —
pretraga po `src/` daje samo DI registraciju (`Inostvor.Cam/ServiceCollectionExtensions.cs:27,32`).

### 2.2 Gdje petlja smije živjeti

Petlja ne treba Clipper — zove samo `INestingCollisionService`, koji je sučelje u **Core**. Dakle:

- petlja, token i napredak mogu živjeti u **Core** (orkestracija);
- **`Inostvor.Cam` i Clipper ne vide ni token ni napredak** — `GetForbiddenTranslations` ostaje
  sinkron i nedjeljiv.

To je upravo granica koju si tražio: async ne curi u geometrijski kod.

### 2.3 Jedinica napretka i prekida

- **Napredak** = obrađenih parova / ukupno. Ukupno je poznato **prije** prvog para (zatvoren skup,
  izmjereno u `ZAKLJUCAK-N5-4.md` §1).
- **Točka prekida** = između parova. Jedan `MinkowskiDiff` je nedjeljiv.

**Posljedica koju treba prihvatiti svjesno:** najgora latencija prekida je trajanje jednog para. Za
LUBANJA-klasu to je **28–56 s** nakon klika na „Prekini". Za `sub` / `fi55` ~0,1–0,8 s. To nije kvar
nego cijena nedjeljive operacije i mora biti vidljivo operateru.

---

## 3. Keš

`src/Inostvor.Cam/Nesting/NestingCollisionService.cs`, `GetForbiddenTranslations`:

```csharp
if (_cache.TryGetValue(key, out var cached)) { CacheHits++; return cached; }
CacheMisses++;
var region = Compute(stationary, moving);
_cache[key] = region;
```

- **utrka nije dokumentirana** — pretraga `utrk|race|atomar|dretv|thread` u datoteci: nula;
- sekvencijalni predračun je ne aktivira, pa je za sada **poznata granica, ne kvar**;
- `CacheHits++` / `CacheMisses++` nisu atomarni — mjerni brojači, ne ugovor.

Treba je zapisati u komentar razreda kad se datoteka sljedeći put dira. Sinkronizacija se ne uvodi
dok paralelni predračun nije odluka.

---

## 4. Granica predračun ↔ pretraga — najvažniji nalaz

### 4.1 Danas je granica implicitna

Jedini „nositelj" izračunatih NFP-ova je **unutarnji keš DI singletona** `NestingCollisionService`.
Nema objekta koji bi predračun predao pretrazi.

Ako pretraga dohvaća NFP-ove kroz `GetForbiddenTranslations`:

- par koji predračun nije pokrio **tiho se izračuna usred pretrage** — 28–56 s, bez napretka;
- tada i pretraga mora znati za token i napredak;
- **async curi u pretragu**, a pretraga je geometrijski kod.

Promašaj ne bi bio vidljiv: rezultat bi bio ispravan, samo bi „pretraga" jednom trajala minutu.

### 4.2 Alternativa: eksplicitna predaja

Predračun proizvede **nepromjenjiv skup NFP-ova** po paru ključeva. Pretraga čita **samo taj skup**;
promašaj je **greška ugovora (iznimka)**, nikad izračun.

- pretraga je **čisto sinkrona nad podacima** — bez tokena, bez napretka, bez Clippera;
- token i napredak žive **samo u petlji predračuna** (§2.2);
- nepokriven par se vidi odmah, kao iznimka, umjesto kao tajanstveno sporo pokretanje.

Ne biram između ovoga dvoje — ali §4.1 izravno proturječi zahtjevu da async ne curi u geometriju.

### 4.3 Dva sustava ključeva

| | ključ | identitet |
|---|---|---|
| NFP keš | `(NestingGeometryKey, NestingGeometryKey)` | **dio** (`PartId`) × rotacija × razmak × tolerancija |
| ulaz raspoređivača | `SheetArrangeOrientationKey` | **placement** (`PlacementId`) × rotacija |

NFP mora biti po dijelu — inače 50 kopija istog dijela ne dijeli izračun (izmjereno: zasićenje
ovisi upravo o tome). Raspoređivač radi po placementu. **Netko mora preslikati placement → dio**, i
to je prirodno mjesto gdje se izračunava i skup potrebnih parova: različiti `(dio, rotacija)` na
limu, svi uređeni parovi među njima — uključujući dio sam sa sobom, jer kopija istog dijela može
biti i nepomična i pomična.

### 4.4 Ulaz raspoređivača se ne mijenja

`SheetArrangeInput` ostaje kakav jest. `N5-2-ARRANGE-INPUT.md` §2.5 je već zaključao da NFP izvedba
dobiva **vlastiti** ulazni zapis, a zajedničko ostaje konvencija ključa (placement × orijentacija),
koordinatni sustav (orijentirano, `Position = 0`) i pravilo `Position = kut − Min`.

---

## 5. Zaključak

### 5.1 Spremno

- **async okvir** — dokazan, s gabaritnim raspoređivačem (`NestingArrangeLifecycleTests`);
- **`PlacementTransform`** kao jedini izvor transformacije;
- **NFP servis i keš** — rade, izmjereni, ali bez ijednog produkcijskog pozivatelja;
- **zatvoren skup parova** — ukupno poznato unaprijed, dakle napredak ima smislen nazivnik.

### 5.2 Nedostaje

1. Rotirani (i kasnije zrcaljeni) obris — traži izmjenu `NestingGeometryService` u jednom od dva
   oblika (§1.4).
2. Izbor izvora geometrije — `Part` + DXF naspram gotovih kontura (§1.2).
3. Petlja predračuna s tokenom i napretkom — ne postoji ništa.
4. Objekt koji predaje NFP-ove pretrazi — ne postoji; danas bi to bio implicitni keš (§4.1).
5. Preslikavanje placement → dio i izračun potrebnog skupa parova (§4.3).
6. Zapis utrke u keširanju kao poznate granice (§3).

### 5.3 Otvorena pitanja

1. **Rotacija unutar ili izvan `Resolve`** (§1.4).
2. **Obris iz `Part` + DXF-a ili iz gotovih kontura** (§1.2).
3. **Implicitna ili eksplicitna predaja NFP-ova pretrazi** (§4.1 / §4.2) — o tome ovisi hoće li async
   ostati u orkestraciji ili procuriti u pretragu.
4. **Latencija prekida do 56 s** kod LUBANJA-klase (§2.3) — prihvatljiva, ili traži da se prekid
   barem **vidi** kao „prekidam nakon trenutnog para"?

### 5.4 Prijedlog sljedećeg koraka

Pitanje 3 je jedino koje određuje **strukturu**, pa bih njega riješio prvo. Ako je predaja
eksplicitna, pitanja 1 i 2 postaju lokalna odluka unutar predračuna, a pitanje 4 je samo tekst u
statusu — nijedno više ne dira pretragu.
