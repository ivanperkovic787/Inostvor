# ADR-017 — Parametric Parts Library (katalog parametarskih oblika)

**Status:** PRIHVAĆENO (odluka vlasnika projekta, 2026-07-31) — uz tri dorade (numerički
`ShapeParameterSet`, preview iz `Generate(Default)` uz opcijski override, `ShapeCategory` enum) i
konvenciju stabilnog `TemplateId` (v. §3.1).
**Kontekst:** `IShapeTemplate` (ADR-010 / task #18) već gradi geometriju bez CAD-a i teče kroz isti
`IGeometryPipeline` kao DXF. Danas postoji nekoliko oblika i uređivanja dimenzija u UI-u nema — dio
se doda s DEFAULT parametrima. Cilj: korisnik radi dijelove bez ijednog CAD programa, kategorizirano,
s uređivanjem svih dimenzija, na temelju koje izdrži 50+ oblika, favorite, scripting i AI generiranje.

## Glavna odluka

**Template opisuje GEOMETRIJU, ne UI.** Svaki oblik izlaže bogate METAPODATKE parametara; UI
(Properties editor, katalog-dijalog) gradi se generički iz tih metapodataka, a generator zna samo za
VRIJEDNOSTI. Nijedan UI pojam (kontrola, slider, textbox) ne ulazi u template.

## 1. Definicija parametra — `ShapeParameterDefinition`

Proširuje postojeći `ShapeParameter` (koji već ima Label/Unit/Min/Max/IsInteger):

```
sealed record ShapeParameterDefinition
{
    string           Key;          // stabilan ključ ("outer", "holeCount")
    string           DisplayName;  // "Vanjski promjer"
    ParameterType    Type;         // Length | Angle | Count | Bool | Enum  (Count = cjelobrojni; "Integer" pada na CA1720)
    string?          Unit;         // "mm", "°" (null za Bool/Enum)
    double           Default;      // uvijek numerički (v. §2)
    double?          Min;
    double?          Max;
    double?          Step;         // korak spinnera (numerički hint, NE kontrola)
    int?             Decimals;     // broj decimala za prikaz
    string?          Group;        // grupiranje U editoru: "Geometrija", "Rupe", "Opcije"
    string?          Description;  // tooltip
    IReadOnlyList<string>? Choices;// labele za Type=Enum (vrijednost = indeks)
}

enum ParameterType { Length, Angle, Count, Bool, Enum }
```

**Namjerno NE sadrži** `ControlType`/`UseSlider`/`Textbox` — to je UI. UI po `Type` sam bira kontrolu
(Length/Angle → NumberBox+Unit, Integer → cijeli NumberBox, Bool → CheckBox, Enum → ComboBox iz
`Choices`), grupirano po `Group`.

## 2. Vrijednosti — `ShapeParameterSet` (numeričke, ne `object`)

Umjesto golog `Dictionary<string,double>` uvodi se nepromjenjivi domenski tip:

```
sealed record ShapeParameterSet   // ordered key -> double, immutable
{
    double Get(string key, double fallback);
    ShapeParameterSet With(string key, double value);
    IReadOnlyDictionary<string,double> Values { get; }   // za serijalizaciju/fingerprint
}
```

> **Odluka (A3):** `PartSource.ShapeParameters` ZADRŽAVA `Dictionary<string,double>` — to je već
> JSON-friendly oblik i ulaz u fingerprint bez promjene. `ShapeParameterSet` se koristi ISKLJUČIVO na
> granici `IShapeTemplate.Generate/Validate` (zamota se `new ShapeParameterSet(dict)`), NE kao polje
> `PartSource`-a. Time nema polimorfne (`object`) niti custom-converter serijalizacije, a uređene
> dimenzije prežive Save/Open bez migracije. (Ako ikad zatreba, `PartSource` može prijeći na
> `ShapeParameterSet` uz JSON converter — ali danas nema koristi.)

**Vrijednosti ostaju numeričke (`double`); tip je u definiciji** (dorada u odnosu na `object
DefaultValue`). Bool = 0/1, Enum = indeks u `Choices`. Razlog: (a) fingerprint (ADR-014) i dalje hasha
sortirani `key→double` bez promjena; (b) JSON persistencija `PartSource.ShapeParameters` ostaje
IDENTIČNA (map key→broj) → **nula migracije**; (c) nema polimorfne (`object`) serijalizacije. `Set` je
dom validacije, defaulta i fingerprint-ulaza. Pravi tipizirani `ShapeValue` dodaje se tek ako zatreba
string-parametar (scripting/AI) — definicijski model se pritom ne mijenja.

## 3. Generacija i validacija

```
interface IShapeTemplate
{
    string Id;  string DisplayName;  ShapeCategory Category;
    IReadOnlyList<ShapeParameterDefinition> Parameters;
    IReadOnlyList<string> Validate(ShapeParameterSet values);      // "" = ispravno
    IReadOnlyList<ImportedEntity> Generate(ShapeParameterSet values);
    IReadOnlyList<ImportedEntity>? PreviewGeometry => null;        // opcijski (v. §5)
}
```

### 3.1 Stabilni `TemplateId`

`Id` je STABILAN string, neovisan o nazivu klase, po konvenciji `<kategorija>.<oblik>`:
`std.circle`, `std.rectangle`, `std.slot`, `std.hexagon`, `mech.washer`, `dec.star`… Preimenovanje
klase NE smije promijeniti `Id` — on je ključ u `PartSource.ShapeTemplateId` (persistencija) i ulaz u
fingerprint. Postojeći ids (`inostvor.shape.ring` itd.) ostaju NEPROMIJENJENI radi kompatibilnosti
spremljenih projekata; nova konvencija `std.*`/`mech.*`/`dec.*`/`util.*` vrijedi za nove oblike.

**Regeneracija na COMMIT vrijednosti**, ne na svaki keypress: NumberBox/SpinButton/Slider emitiraju
promjenu kad imaju novu numerički valjanu vrijednost (kao SolidWorks/Fusion). Fingerprint cache čini
regeneraciju jeftinom, ali suvišni izračun nema smisla.

## 4. Kategorije — `ShapeCategory` (enum)

```
enum ShapeCategory { Standard, Mechanical, Decorative, Utilities }
```

Explorer/dijalog grupira i filtrira po kategoriji. **Trade-off:** enum je zatvoren skup — plugin-oblik
ne može uvesti novu kategoriju bez izmjene enuma; prihvatljivo za ugrađene oblike, revidira se ako
zatreba plugin-kategorija. `Favorites`/`Recent` žive IZVAN enuma (korisničko stanje).

## 5. Preview / thumbnail

Katalog raste → treba thumbnail. **Preview = `Generate(Default)`** renderiran malo (uvijek u sinku sa
stvarnom geometrijom, reuse `SceneRenderer`). Template SMIJE nadjačati `PreviewGeometry` samo kad je
puna geometrija pregusta na ~24 px (npr. zupčanik → pojednostavljeni cog). Ne namećemo drugi obavezni
generator svakom obliku.

## 6. Dinamički Properties editor

Kad je odabrani dio `Shape`, desni Properties panel gradi editor iz `Parameters` (po `Type`, grupirano
po `Group`). Commit vrijednosti → `JobViewModel` ažurira `PartSource.ShapeParameters` (novi
`ShapeParameterSet`) → fingerprint se mijenja → reprocess → nova geometrija + (ako ima tehnologiju)
putanja. Metapodaci (naziv/količina/boja) i dalje ne diraju geometriju (ADR-014/016).

## 7. Utjecaj

- **Core:** `ShapeParameter → ShapeParameterDefinition` + `ParameterType` + `ShapeCategory` +
  `ShapeParameterSet`; `IShapeTemplate.Generate/Validate` na `ShapeParameterSet`; `PartSource`
  drži `ShapeParameterSet`; `PartFingerprintService` bez promjene ponašanja (isti `key→double`).
- **Katalog + oblici:** migrirati postojeće (ring/plate/test-cut) + 4 nova; svaki dobiva `Category`.
- **ViewModels:** `PartItemViewModel` izlaže definicije + vrijednosti; commit → regenerate.
- **App:** dinamički editor u `PropertiesView`; kategorizirani „Dodaj oblik".
- **Persistencija:** kompatibilna (map key→broj); round-trip test.
- PublicAPI ažuriranja u svim gornjima.

## 8. Faze

- **A (ova):** model (`ShapeParameterDefinition`/`ParameterType`/`ShapeCategory`/`ShapeParameterSet`)
  + `IShapeTemplate` proširenje + migracija postojećih + **4 temeljna oblika** (Krug, Pravokutnik,
  Slot, Šesterokut) + dinamički Properties editor + regeneracija na commit + testovi.
- **B:** mehanički (Podloška, Prirubnica, Base plate, Gusset) + vizualni katalog-dijalog s thumbnailima
  (`Generate(Default)` render) + grupiranje po kategorijama u izborniku.
- **C:** dekorativni (Zvijezda, Srce, Ornament) + `Favorites`/`Recent`.

## 9. Redoslijed faze A (backend-first, test-first)

1. **Domena:** `ShapeParameterDefinition`, `ParameterType`, `ShapeCategory`, `ShapeParameterSet` + testovi.
2. **Oblici:** `IShapeTemplate` na `ShapeParameterSet` + `Category`; migrirati postojeće; 4 nova oblika;
   testovi geometrije (dimenzije parametara se odražavaju u konturi; `Validate` hvata nevaljane odnose).
3. **Fingerprint/PartSource:** `ShapeParameterSet` ulazi u fingerprint (kompatibilno) + persistencija
   round-trip test (parametri oblika prežive Save/Open).
4. **ViewModels:** `PartItemViewModel` izlaže parametre; commit → regenerate; testovi.
5. **App XAML:** dinamički editor (po `Type`, grupe) + kategorizirani „Dodaj oblik".
6. **Build-gate + ručni smoke** (napravi krug Ø100, promijeni na Ø120 → geometrija se ažurira; dodaj
   tehnologiju → putanja; Save/Open → dimenzije očuvane).
