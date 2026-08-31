# ADR-040 — Cutting / Path Rules (feed-rate modifiers po geometriji)

**Status:** PRIJEDLOG (PROPOSED — BUDUĆI) — samo evidencija da nam sadašnji model ostavi vrata otvorena. NE implementira se sada.
**Datum:** 2026-08-20
**Kontekst:** Po uzoru na SheetCAM „Path rules" — skup pravila koja lokalno modificiraju rez (najčešće feed rate) ovisno o geometriji, radi bolje kvalitete reza. Ivan: „OVO ZAPAMTI, morat ćemo dodati i ove funkcionalnosti."
**Načelo:** Pravila su **modifikatori izvedenog toolpatha, deklarativni i imenovani skupovi (rulesets)**; ne mijenjaju geometriju konture, samo parametre gibanja (feed, možda snaga/visina kasnije) na dijelovima putanje.

---

## 1. Što SheetCAM radi (referenca)

Ruleset = imenovani skup pravila, bira se u operaciji pod „Path rules". Primjeri pravila:

- **On small circles** — kad se reže krug manji od praga (npr. Ø < 30 mm) → feed na npr. 80%.
- **Near sharp corners** — X mm prije i poslije kuta oštrijeg od praga (npr. < 90°) → feed na npr. 80% (u previewu se taj dio putanje boji drugom bojom).

Pravila se lančaju (više njih u rulesetu), primjenjuju redom, i vizualno se označe na cut-path previewu.

## 2. Srodne funkcije iz istog SheetCAM „Jet cutting" dijaloga (inventar za paritet)

Zabilježeno da se ne izgubi (odvojene odluke pri aktivaciji):

- **Contour method:** Inside/Outside Offset (kod nas kerf strana; već imamo kerf-offset). 
- **Lead in / Lead out** kao NEZAVISNI: None/Arc/**Tangent**/Perpendicular + Length (mi trenutno imamo Arc/Line/None — dodati Tangent i Perpendicular).
- **Loop sharp corners:** None/Triangle/**Arc**, Loop size + Angle threshold — petlja na oštrom kutu da se izbjegne zaobljenje/potkop.
- **Overcut internal corners:** Angle threshold + Overcut scale (%) — produženje reza u unutarnjem kutu (imamo `OvercutService`/`OvercutLength` — ovo je uvjetna, per-corner varijanta).
- **Reverse cut direction** — ručni obrat smjera reza konture.
- **Max chain length**, **Start at centre of circles smaller than**, **Use code snippet** (per-operacija ubacivanje G-koda).

## 3. Skica arhitekture (za kasnije)

```
Toolpath (segmenti reza po konturi)
        ↓
IPathRule[]  (ruleset, deklarativan, imenovan)
   · SmallCircleRule(diameterThreshold, feedFactor)
   · SharpCornerRule(angleThreshold, distanceBefore/After, feedFactor)
   · …proširivo (plugin, kao ostali provideri)
        ↓
per-segment feed override (+ metapodatak za bojanje u previewu)
        ↓
Postprocesor emitira lokalni feed (F...) na tim segmentima
```

- Rulesets su **biblioteka/postavka** (kao Technology/Machine profili) — imenovani, ponovno iskoristivi, odabir po operaciji/tehnologiji.
- Pravilo NE dira konturu ni kerf — samo anotira segmente (`FeedFactor`, kasnije eventualno visina/snaga).
- Preview: obojani segmenti (naslanja se na postojeće ViewportLayers/preview markere, ADR-023).
- Determinizam: isti ulaz + isti ruleset → isti izlaz (bez skrivenog stanja).

## 4. Zašto vrata OSTAJU otvorena (provjera sadašnje arhitekture)

- Toolpath je već segmentiran (`CutMove`/sekvence) → per-segment feed override je dohvatljiv bez rezanja geometrije. ✓
- Postprocesor već emitira feed po potezu → lokalni F na dijelu putanje je proširenje, ne rekonstrukcija. ✓
- Biblioteke profila (ADR-031) → ruleset kao još jedna imenovana biblioteka po istom uzorku. ✓
- Preview slojevi (ADR-023) → bojanje zahvaćenih segmenata. ✓

## 5. Granice (što ADR-040 NE radi sada)

Ništa se ne implementira. Ne dizajnira se ruleset UI, editor pravila, ni emisija lokalnog feeda. Bilježe se koncept, načelo (modifikator izvedenog toolpatha, ne geometrije) i inventar srodnih SheetCAM funkcija (§2) za budući paritet. Pri aktivaciji se cijepa u vlastite inkremente (npr. prvo `IPathRule` + SmallCircle/SharpCorner motor test-first, pa UI/biblioteka, pa preview bojanje), uz zaseban build-gate.

---

## 6. A-1 — IPathRule motor + SmallCircle + SharpCorner (IMPLEMENTIRANO, nije wire-ano)

Uski prvi inkrement (odobreno). SVE interno u `Inostvor.Cam/Rules/`; NIJE spojeno u CAM pipeline ni G-code generator (dokaz arhitekture u izolaciji).

Zaključane odluke:
- `IPathRule.FeedFactor(in PathRuleContext) -> double?` — `null` = nema mišljenja; pravilo mijenja SAMO `CutMove.FeedRate`, nikad geometriju.
- `PathRuleProcessor.Apply(ToolpathProgram, IReadOnlyList<IPathRule>)` — primjenjuje samo na `MoveKind.Cut`; `LeadIn/LeadOut/Overcut` netaknuti; kombinacija = **MIN** faktor; prazan skup → **isti** program (referenca); `Geometry` ostaje ista referenca (dokazano testom); `Statistics` se NE preračunava (posao wiring-inkrementa).
- `SmallCircleRule(diameterThresholdMm, feedFactor)` — `Cut` luk s `2·R ≤ prag`. `SharpCornerRule(angleThresholdDeg, feedFactor)` — unutarnji kut na spoju s susjednim `Cut` potezom `< prag` (tangente konačnom razlikom). Parametri kroz konstruktor, bez hardkoda. Granularnost = cijeli `CutMove`.
- Testovi: `tests/Inostvor.Cam.Tests/PathRuleTests.cs` (normalan segment, mali/veliki krug, oštar/blag kut, dva pravila = MIN, referencijalni identitet geometrije, prazan ruleset = isti program, samo-Cut/lead netaknut).

**Arhitektura (zaključana):** `Geometry → CAM → Path Rules (feed override) → ToolpathProgram → Postprocessor → G-code`.

Sljedeći inkrementi (tek uz novi GO): wiring u pipeline + parametri iz tehnologije/rulesets biblioteke; preview bojanje zahvaćenih segmenata (ADR-023 slojevi); sub-segment granularnost (distance before/after kod kuta); dodatna pravila (§2 inventar).

---

## 7. A-2 — wiring u CAM pipeline (IMPLEMENTIRANO)

`PathRuleProcessor` je pozvan **TOČNO JEDNOM**, unutar `ToolpathGenerator.Generate`, **nakon `cutOrder`, PRIJE `ComputeStatistics`**. Zaključano:
- **Produkcijski ruleset = prazan** (`ToolpathGenerator._pathRules` default `[]`; nema izvora do A-3) → **no-op, izlaz identičan**. Testovi injektiraju pravila kroz (opcijski) ctor param.
- **Statistics iz POST-rules programa** — feed override utječe na `CutMove.Duration`, pa `ComputeStatistics` radi na već izmijenjenim sekvencama. Simulacija, prikaz i postprocesor dobivaju **isti** konačni `ToolpathProgram`.
- **Bez dvostruke primjene** — `Generate` je jedini pozivatelj; base cache (`IBaseToolpathCache`) sprema post-rules program, cache-hit ga vraća nepromijenjenog (`PartProcessor` grana `program = cached`).
- **Fingerprint/PipelineVersion NETAKNUTI** — jer je produkcijski ruleset prazan, `CacheKey.CanonicalTechnology` se ne mijenja → svi postojeći otisci/cachevi valjani. Fingerprintiranje konkretnog ruleseta (dodavanje `pathRules=<id+parametri>` u `CanonicalTechnology`, samo kad je ne-prazan) je **A-3**, kad ruleset postane stvarni proizvodni ulaz.
- Testovi: `tests/Inostvor.Cam.Tests/ToolpathGeneratorPathRulesTests.cs` (bez pravila = nepromijenjen feed; aktivno pravilo = override samo na Cut, leadovi netaknuti; Statistics iz post-rules; geometrija nepromijenjena; cache-hit primjenjuje jednom).

Ostaje za A-3 (novi GO): izvor ruleseta (tehnologija/biblioteka) + fingerprint-integracija ISTOVREMENO (nikad ne-prazan ruleset bez fingerprinta); UI; preview bojanje; sub-segment granularnost.

---

## 8. A-3 — Path Rules kao proizvodni input (IMPLEMENTIRANO)

Ruleset je sada STVARNI ulaz kroz tehnologiju (ne runtime injekcija). Zaključano:
- **Inline deklarativni ruleset u `TechnologySettings.PathRules`** (`PathRuleSet`, default `Empty`) — NE `PathRuleSetId`. Snapshot/kopija (ADR-031); `.ino` samodostatan i backward-compatible (novo polje s defaultom).
- **Novi Core tipovi (public, serijalizabilni):** `PathRuleKind` (SmallCircle/SharpCorner), `PathRuleDef(Kind, Threshold, FeedFactor)`, `PathRuleSet(Id?, Name?, Rules)`. Id/Name = provenance; fingerprint vode parametri.
- **`CanonicalTechnology`:** path-pravila ulaze **samo kad je ruleset ne-prazan** (deterministički, deklarirani redoslijed, svi parametri). Prazan/default → **identičan canonical kao prije** → postojeći otisci/cachevi valjani, **bez `PipelineVersion` bumpa**. Jedna točka → pokriva Layer-1, Layer-2 (SinglePartFingerprint gradi na part-otisku) i ADR-006.
- **`ToolpathGenerator` čita `technology.PathRules`**, razrješava internim **`PathRuleFactory`** (def→IPathRule, deklarirani redoslijed), predaje `PathRuleProcessor` (A-2, nepromijenjen). Generator NE traži po biblioteci/UI-ju. A-2 injektirani `_pathRules` field UKLONJEN.
- **`PathRuleProcessor` i pravila (A-1) nepromijenjeni** — CAM algoritam se ne dira.
- Testovi: `PathRuleFingerprintTests` (kanonizacija: prazan=kompatibilan, aktivan ulazi, promjena parametra/ruleseta mijenja, determinizam; PartProcessingFingerprint promjena; **cache invalidacija kroz stvarni `InMemoryBaseToolpathCache`**: rulesetA→entryA, rulesetB→MISS; `.ino` bez PathRules → default prazan preko JSON round-tripa); `PathRuleFactoryTests` (mapiranje+redoslijed); `ToolpathGeneratorPathRulesTests` (end-to-end kroz tehnologiju).

Ostaje za A-4+ (novi GO): biblioteka imenovanih ruleseta + kopiranje u tehnologiju pri primjeni; UI/editor; preview bojanje (ADR-023); sub-segment granularnost; dodatna pravila (§2 inventar). **Arhitektura ovo omogućuje bez diranja CAM algoritma.**

---

## 9. A-4 — biblioteka imenovanih ruleseta (IMPLEMENTIRANO)

Zrcali Technology biblioteku. Semantika: **Library = predložak → Technology = snapshot → Part = snapshot; nikad live link** (reproducibilnost `.ino`).
- **Model:** `PathRuleSetEntry` (Core.Model.Library, `record : IIdentifiable`) = `Guid Id` + `required Name` + `IReadOnlyList<PathRuleDef> Rules`. Simetrično `TechnologyEntry↔TechnologySettings :: PathRuleSetEntry↔PathRuleSet`.
- **Repozitorij:** `IPathRuleSetRepository` (GetAll/Save/Delete/Changed) → `PathRuleSetRepository` (SQLite, JSON blob u tablici `path_rule_sets(id,name,json)` preko `ProjectJson.Options`, `ON CONFLICT(id) DO UPDATE`). Tablica `CREATE TABLE IF NOT EXISTS` → **bez migracije**. DI: `AddInostvorData`.
- **Apply/Duplicate:** `PathRuleSetApplication.ApplyToTechnology(tech, ruleSet)` → `tech.Settings with { PathRules = new PathRuleSet { Id/Name = provenance, Rules = [.. ruleSet.Rules] } }` (**duboka kopija liste**). `Duplicate(entry, newName)` → novi `Guid` + neovisna lista. Naknadna primjena tehnologije na Part ide kroz postojeći `TechnologyApplication` (Settings snapshot nosi PathRules).
- **Fingerprint:** AUTOMATSKI (A-3) — primjena završava u `TechnologySettings.PathRules`; nema nove fingerprint logike, bez `PipelineVersion` bumpa.
- Testovi: `PathRuleSetApplicationTests` (Apply/Duplicate = duboka kopija dokazana STVARNOM mutacijom izvora nakon primjene; ne dira ostale Settingse; part reproducibilan neovisno o uređivanju biblioteke), `SqliteRepositoryTests.PathRuleSet_CrudRoundTrip` (JSON round-trip + upsert po Id-u + delete).

Bez UI-ja, seedanja i previewa u A-4. Sljedeće: **A-5 UI/editor** (operater konačno koristi biblioteku), pa A-6 preview, pa A-7 napredna pravila — svaki uz novi GO.

---

## 10. A-5 — Path Rules Library UI/editor (IMPLEMENTIRANO)

Zrcali Technology Library UI (ContentDialog + lijeva lista + editor + fiksni Spremi). UI SAMO uređuje podatke i zove A-4 repo/apply — NE reimplementira Path Rule logiku (`PathRuleProcessor`/`PathRuleFactory` netaknuti). Bez CAM/model izmjena, bez fingerprint promjena, bez `PipelineVersion` bumpa.
- **VM-ovi (Inostvor.ViewModels):** `PathRuleSetLibraryViewModel` (New/Duplicate/Delete/Save nad `IPathRuleSetRepository`; „Primijeni na tehnologiju" preko `PathRuleSetApplication.ApplyToTechnology` + `ITechnologyRepository.Save` — kopija, bez live linka), `PathRuleSetEditorViewModel` (mutable omotač; Name + `ObservableCollection` pravila; Add/RemoveRule; `ToEntry` čuva Id + duboka kopija), `PathRuleDefEditorViewModel` (redak; **`FeedPercent` 0–100 ↔ `FeedFactor` 0..1**, model ostaje 0..1; ljudske oznake „Ako je promjer ≤ … mm" / „Ako je kut ≤ … °"; nepoznat Kind ne ruši).
- **Validacija (ne dopušta besmislene vrijednosti):** naziv ne prazan; `FeedPercent` 0–100; prag > 0; prazan ruleset (bez pravila) je VALJAN. `Save` blokiran dok `Editor.IsValid` nije true (i footer gumb onemogućen).
- **View (Inostvor.App):** `PathRuleSetLibraryView` (UserControl u ContentDialogu), `PathRuleKindLabelConverter` (SmallCircle→„Mali krug", SharpCorner→„Oštar kut"). Dinamička lista pravila u ljudskom jeziku (bez P1/P2). Otvara se toolbar gumbom „Path Rules" (`OnOpenPathRuleLibrary`).
- **„Isključi pravilo" = ukloni iz liste** (bez model izmjene; `Enabled` flag odgođen).
- Testovi: `PathRuleSetLibraryViewModelTests` (CRUD/Duplicate/Apply, %↔FeedFactor, ljudske oznake, nepoznat Kind, ToEntry duboka kopija, validacija prazan naziv/prag 0/prazan-ruleset-valjan). XAML se ne unit-testira (ručni smoke, isti obrazac kao Technology).

Sljedeće: **A-6 preview** (bojanje zahvaćenih segmenata, ADR-023) i **A-7 napredna pravila** — svaki uz novi GO.

## 11. A-6 — Path Rules preview (IMPLEMENTIRANO)

Vizualno diskretno označava rezne segmente koje je EFEKTIVNO pravilo (MIN-pobjednik) doista pogodilo, plus legenda. Renderer/legenda NIKAD ne rekalkuliraju pravilo — CAM proizvede metapodatak jednom, prikaz ga samo čita (jedan izvor istine). G-kod, simulacija i geometrija nepromijenjeni.

- **Metapodatak (Core):** `PathRuleTag(PathRuleKind Kind, double Threshold, double FeedFactor, string? RuleSetName)` — `Kind + Threshold` = prirodni identitet konkretne definicije (BEZ GUID-a; razlikuje dva SmallCircle s različitim pragom), `FeedFactor` = efektivni, `RuleSetName` = provenance za legendu. Dodano OPCIJSKO init-svojstvo `CutMove.Rule` (aditivno; svi `new CutMove(g, kind, feed)` netaknuti; `null` = nijedno pravilo).
- **Žigosanje (CAM):** `PathRuleFactory.Resolve` sada vraća `ResolvedPathRule(IPathRule, PathRuleTag)` (tag iz defa + naziv ruleseta). `PathRuleProcessor.Apply` kod MIN-a stampa tag POBJEDNIČKOG pravila na potez (`move with { FeedRate *= min, Rule = winnerTag }`). Samo Cut potezi; leadovi/geometrija netaknuti (A-1 invarijanta vrijedi).
- **Cache:** `CacheKey.PipelineVersion` **5 → 6** — stari base-cache programi se regeneriraju s tagovima (bez migracije projekata; svugdje isti preview).
- **Renderer (Inostvor.Rendering):** novi `ViewportLayers.Rules = 1<<8` (default UKLJUČEN, zaseban od `Markers`). U `DrawToolpath` pogođeni rezni segment dobiva diskretan jantarni „halo" ISPOD crvene putanje; renderer čita SAMO `move.Rule`.
- **Legenda:** `PathRuleLegend.From(program)` (Core) izvodi distinct tagove iz stvarno pogođenih poteza — dedup po vrijednosti taga (Kind+Threshold+Factor+RuleSetName → jedna stavka). `PathRuleLegendText` (ViewModels) formatira „‹Ruleset› · Mali krug ≤ 5 mm · 60 %". `ICanvasHost.RuleLegend`/`HasRuleLegend` (Job + Single Part) → HUD kartica (jantarna točka + tekst). Vezano uz rezultat, NE uz aktivna pravila u biblioteci.
- **Nepromijenjeno:** simulacija (isti program; tag ignorira), postprocesor (tag ne ulazi u G-kod), geometrija (aditivno).
- Testovi: `PathRuleTests`/`PathRuleFactoryTests`/`ToolpathGeneratorPathRulesTests` (Cam — MIN-pobjednik dobiva tag, leadovi bez taga, tag nosi Kind/Factor/Name, bez pravila = bez tagova); `PathRulePreviewTests` (Core — aditivnost, legenda dedup + redoslijed, `PipelineVersion == 6`); `PathRuleLegendTextTests` (ViewModels — formatacija HR + dedup). Renderer bez pixel-testova (ručni smoke).

## 12. Integracijski checkpoint (IMPLEMENTIRANO, prije A-7)

Prije novih CAM pravila dokazan je CIJELI operaterski lanac `Technology → Path Rule Set → Part → Toolpath → Preview → Simulation → G-code` na stvarnim scenarijima — metapodatak putuje bez gubitka, a neaktivna pravila ništa ne mijenjaju. Bez novih funkcionalnosti; jedini produkcijski fix bio je gubitak taga u `ToolpathTransformService` (A-6 smoke).

- **#1 aktivno pravilo** (`PathRulesEndToEndTests`) — SmallCircle ≤ 20 → 60 %: pogođeni rezni potezi tagirani + `feed*0.6`; obris/veliki krugovi netaknuti; legenda 1 stavka.
- **#2 bez ruleseta = BIT-IDENTIČAN** — prazan/nepostojeći ruleset daje znak-za-znak isti G-kod (tvrda zaštita da A-1..A-6 nisu promijenili neaktivni CAM izlaz); nula tagova, feed netaknut.
- **#3 dva pravila → MIN** — slabije pravilo ne mijenja rezultat; tag nosi efektivni faktor.
- **#4 fingerprint/cache** — `PathRuleFingerprintTests` (promjena ruleseta → MISS).
- **#5 Save/Open `.ino`** (`PathRulePersistenceTests`) — ruleset na tehnologiji dijela I `PathRuleTag` na potezima (kroz base-cache) preživljavaju.
- **#6 transform/rotacija** — `ToolpathTransformServiceTests.CuvaPathRuleTag`.
- **#7 simulacija** (`PathRuleSimulationTests`) — `SimulationEngine` čita modificirani feed (trajanje reza raste 1/faktor).
- **#8 G-kod** — modificirani `F`, ali NIKAKAV preview metapodatak (naziv ruleseta/tip ne cure).
- **#9 nesting** (`SheetProgramComposerTests.Compose_CuvaPathRuleTag`) — tag preživi kompoziciju + transform.

Sljedeći koraci: vidi §13 (roadmap). Trenutno stanje = **STOP nakon A-6 + integracijskog checkpointa**.

## 13. Sljedeći koraci (roadmap — INFORMATIVNO, NIJE odobreno za implementaciju)

Ova sekcija je samo dokumentacija smjera. Ništa ovdje nije odobreno; svaka stavka ide zasebnim ritmom **inventar → mini-plan → GO → test-first → checkpoint**. Prvi kandidat je A-7.1.

1. **A-7.1 — Distance-around-corner**
   - Feed reduction PRIJE/NAKON oštrog kuta (npr. 10 mm prije + 10 mm poslije → 60 %), umjesto cijelog segmenta.
   - Zahtijeva sub-segment granularnost (rez poteza na dionice), ali NE mijenja osnovnu geometriju konture.
   - Zaseban GO.
2. **A-7.2 — Proširena klasifikacija**
   - Novi tipovi: vrlo mali otvori, kratki segmenti, uski kanali, unutarnje/vanjske konture itd.
   - Tek kad definiramo KONKRETNA pravila za svaki tip (ne špekulativno).
3. **A-7.3 — Materijal/debljina**
   - Ruleset ovisan o tehnologiji: materijal + debljina → cutting strategy (npr. Al 2 mm → mali krug ≤ 20 mm → 60 %; čelik 6 mm → ≤ 15 mm → 50 %).
   - Izvor = POSTOJEĆI Technology snapshot (bez novog izvora istine).
4. **A-7.4 — Enabled (uklj./isklj. pojedinačnih pravila)**
   - Tek kad ima dovoljno pravila da toggle ima smisla.
   - Zahtijeva svjesnu odluku: model + fingerprint + UI + preview (ne dodavati prije toga).
5. **ADR-043 — Lead geometrija (ZASEBAN krak, NE Path Rules)**
   - Tangent/perpendicular lead, novi lead-tipovi.
   - Geometrijske transformacije toolpatha ostaju IZVAN Path Rulesa (Path Rules = feed policy; leadovi = geometrija). Namjerno razdvojeno da se odgovornosti ne zamagle.

*(Status: A-7.1 IMPLEMENTIRAN — vidi §14. A-7.2–A-7.4 i ADR-043 ostaju informativni.)*

## 14. A-7.1 — Distance-around-corner (IMPLEMENTIRANO)

Feed reduction SAMO na dionici prije/poslije oštrog kuta, umjesto cijelog poteza. Ključna odluka: **`CutMove` ostaje atoman** (jedan feed po potezu); zonu s više feedova izražavamo **rezanjem poteza na više `CutMove`-ova**. Sub-segmentacija živi ISKLJUČIVO u `PathRuleProcessor`; svi nizvodni slojevi (transform, nesting, simulacija, statistika, postprocesor, A-6 preview) rade nepromijenjeni jer već iteriraju po potezima.

- **Feed-profil ugovor (interno, Cam):** `IPathRule.Contribute(ctx, zones)` doprinosi `FeedZone(FromDistance, ToDistance, Factor)` (arc-length mm). Whole-move pravila (`SmallCircleRule`, `SharpCornerRule`) vraćaju jednu zonu `[0, Length]` (A-1 behavior-preserving); `SharpCornerDistanceRule` (A-7.1) vraća parcijalne zone `[Length−dBefore, Length]` i/ili `[0, dAfter]` ovisno je li kut na kraju/početku poteza.
- **`PathRuleProcessor`:** za svaki Cut potez složi zone, izgradi komadni MIN-profil (breakpointi = clampane granice zona, deduplirane po toleranciji), i: (a) jedan interval `[0, Length]` → NE reže (whole-move; geometrija = ista referenca, kao A-1); (b) više intervala → reže na sub-segmente (`SegmentSplitter`), svaki komad dobiva svoj MIN faktor + `PathRuleTag` (ili `null` za 100 %).
- **`SegmentSplitter`:** lossless/path-preserving rez — `LineSeg` → nova linija između `PointAt(t0/t1)`; `ArcSeg` → luk istog centra/polumjera, pod-raspon kuta (smjer CW/CCW očuvan). Konkatenacija pod-segmenata = izvorni segment.
- **Kombinacija:** MIN po poziciji (SmallCircle 0.6 preko cijelog + SharpCorner-distance 0.5 na kraju → preklop 0.5, ostatak 0.6). Prvi u redu kod izjednačenja.
- **Clamp (A-7.1 granica):** `dBefore/dAfter > Length` → zona se clampa na taj segment; NEMA propagacije na sljedeći segment.
- **Model input:** `PathRuleDef` dobiva opcijske `DistanceBeforeMm`/`DistanceAfterMm` (init, default 0 = whole-move). `PathRuleFactory`: SharpCorner + distance > 0 → `SharpCornerDistanceRule`, inače `SharpCornerRule`.
- **Fingerprint/cache:** distance parametri ulaze u `CanonicalTechnology` SAMO kad su ≠ 0 (backward-compat A-1/A-3 tokena). `PipelineVersion` **6 → 7** (split mijenja izlaz).
- **Invarijante:** bez aktivnog distance pravila → nula rezanja → BIT-IDENTIČAN program/G-kod (dokazano). Whole-move (SmallCircle/SharpCorner) behavior-preserving. A-6 preview automatski pokazuje samo usporene pod-segmente (tag samo na njima).
- Testovi: `SegmentSplitterTests` (lossless Line/Arc), `SharpCornerDistanceTests` (10 mm prije/poslije, MIN preklop, clamp, bez-pravila=nepromijenjeno), `PathRuleFactoryTests` (whole vs distance mapping), `PathRuleFingerprintTests` (distance u canonical), `PathRulePreviewTests` (PipelineVersion==7). Postojeći A-1..A-6 + integracijski testovi ostaju zeleni (behavior-preserving).

Sljedeće: **A-7.2** (proširena klasifikacija) — uz novi GO. Trenutno stanje = STOP nakon A-7.1 checkpointa.

## 15. A-7.2a — SmallHole (konturni kontekst) (IMPLEMENTIRANO)

Prvi korak proširene klasifikacije. Ključna arhitektonska odluka: **Path Rules KONZUMIRAJU postojeću `Contour.Kind`/`Bounds`/`Length` klasifikaciju** (iz `ContourClassifier`), NE re-implementiraju „je li ovo rupa". Jedini stvarni posao je bio izložiti klasifikaciju pravilima.

- **`ContourClass` (interni adapter, Cam):** `(ContourKind Kind, double MinBoundMm, double LengthMm)`, `From(Contour)` = čisto čitanje iz gotove konture (bez novog izračuna). `Unknown` = fallback (nijedno konturno pravilo ne okida).
- **`PathRuleContext`** dobiva `ContourClass Contour`. **`PathRuleProcessor.Apply(program, rules, contourClasses?)`** — opcijska mapa `SourceContourId → ContourClass`; bez mape → `Unknown` (backward-compat za sve postojeće pozivatelje/testove). Generator složi mapu iz klasificiranih kontura i preda je.
- **`PathRuleKind.SmallHole` + `SmallHoleRule`:** okida ako je `Kind == Hole && MinBoundMm ≤ prag` → whole-move zona. Komplementaran `SmallCircleRule`-u (hvata ne-kružne male otvore). Uklapa se u A-7.1 feed-profil/MIN bez izmjene mehanizma.
- **Model:** SAMO nova `PathRuleKind` vrijednost; `PathRuleDef` nepromijenjen (bez `AppliesTo`). `PathRuleFactory` mapira SmallHole.
- **Fingerprint:** automatski kroz postojeći canonical token `{Kind}:{Threshold},{FeedFactor}`; **bez `PipelineVersion` bumpa** (aditivno — postojeća pravila daju bit-identičan izlaz; SmallHole mijenja izlaz samo kad ga se doda, a to je gejtano fingerprintom ruleseta).
- **A-6 preview:** `PathRuleTag.Kind == SmallHole` → legenda „Mali otvor ≤ X mm · Y %" (`PathRuleLegendText` + editor `KindLabelConverter`/dropdown/threshold-label).
- Testovi: `SmallHoleTests` (adapter čita Kind/MinBound/Length; okida na maloj rupi, NE na velikoj/vanjskoj/otvorenoj/unclassified; bez konteksta ne okida — backward-compat; MIN s SmallCircle), `PathRulesEndToEndTests` (SmallHole kroz cijeli generator označi male rupe). A-1..A-7.1 + integracijski ostaju zeleni.

**Namjerno izvan A-7.2a (svaki uz zaseban GO):** `AppliesTo` scope-modifikator (A-7.2b), kratki segment, uski kanal.

Sljedeće: **A-7.2b** (scope-modifikator: „primijeni SAMO na rupe/vanjske") ili druga klasifikacija — uz novi GO. Trenutno stanje = STOP nakon A-7.2a checkpointa.

## 16. A-7.2b — AppliesTo scope-modifikator (IMPLEMENTIRANO)

Postojeća pravila (SmallCircle/SharpCorner/SmallHole) mogu ciljati vrstu konture (Sve/Rupe/Vanjske/Otvorene) preko A-7.2a `ContourClass`. Bez novog geometrijskog sustava; bez diranja pojedinačnih pravila.

- **Model:** `RuleScope { All=0, Hole, Outer, Open }` (Core); `PathRuleDef.AppliesTo` (init, default `All`). `All == 0` → stari `.ino` bez polja dobiva `All` (STJ default, bez migracije).
- **Dekorator (interni Cam):** `ScopedPathRule(inner, scope)` — `Contribute` delegira `inner` SAMO ako `Matches(scope, ctx.Contour.Kind)`. `PathRuleFactory`: `All` → izvorno pravilo **BEZ omota** (identičan execution path, nula overhead u najčešćem slučaju); Hole/Outer/Open → omotano. Feed-profil/MIN/distance mehanizam netaknuti — scope samo gejta doprinos zona.
- **Fingerprint:** canonical token dobiva `,s{scope}` **samo kad ≠ All** → `All`/postojeći defovi daju IDENTIČAN token (backward-compat). **Bez `PipelineVersion` bumpa** (aditivno; scoped mijenja izlaz samo kad se koristi, gejtano fingerprintom).
- **Editor:** `PathRuleDefEditorViewModel.AppliesTo` + `ScopeOptions`; `ToDef()` sada radi preko izvornog defa (`with`) pa zadrži i skrivena polja (A-7.1 distance). `RuleScopeLabelConverter` (App: „Sve konture/Rupe/Vanjske/Otvorene") + ComboBox u retku pravila.
- **A-6 legenda:** BEZ promjene (tag ne nosi scope). Dva pravila istog Kind/Threshold/Factor različitog scopea → jedna legenda-stavka (prihvatljivo).
- Testovi: `ScopedRuleTests` (Matches; factory All-unwrapped vs Hole-wrapped; gating na rupi/vanjskoj; **All bit-identičan** neovisno o vrsti konture), `PathRuleFingerprintTests` (scope u canonical; All nepromijenjen; stari def → All), `PathRulePersistenceTests` (scope preživi `.ino`), `PathRuleSetLibraryViewModelTests` (ScopeOptions/ToDef round-trip + čuvanje skrivenih polja). A-1..A-7.2a ostaju zeleni.

**Namjerno izvan A-7.2b:** `Enabled`, ShortSegment, NarrowChannel.

## 17. A-7.2c — ContourClass oblik/dimenzije (IMPLEMENTIRANO)

Čisto proširenje ZAJEDNIČKOG konteksta (ADR-044 smjer), NE novo pravilo. Priprema jezika za ADR-045 (WHEN→THEN) i ADR-043 (leadovi).

- **`ContourShape { Unknown, Circular, Polygonal, Open }`** (Core.Model.Geometry) — reusable geometrijska klasifikacija uz `ContourKind`.
- **`ContourClass`** (Cam, interno) proširen: `Shape`, `WidthMm`, `HeightMm`, `SegmentCount` (init-svojstva; postojeći 3-param `new ContourClass(Kind, MinBound, Length)` ostaje valjan). `From(Contour)` izvodi ih iz POSTOJEĆE geometrije: otvorena → Open; zatvorena i svi segmenti lukovi istog centra/polumjera → Circular; inače → Polygonal. `ContourKind` (Outer/Hole/Open) ostaje izvor istine.
- **Bez ičega drugog:** nijedno pravilo ne čita nova polja → **nema promjene izlaza, nema fingerprint promjene, nema `PipelineVersion` bumpa**, nema UI-ja, bez `AreaMm2` (odgođeno), elipsa/splajn = Polygonal (bez `Elliptical`).
- Testovi: `ContourClassTests` (krug→Circular Ø; kvadrat→Polygonal; pravokutnik→W≠H, MinBound=min; otvorena→Open; Unknown→Unknown; Kind očuvan). Postojeći A-1..A-7.2b zeleni (aditivno).

Sljedeće (redoslijed zaključan u ADR-044): **ADR-045** (Unified Rule Model WHEN→THEN) → **ADR-043** (lead model) → **ADR-046** (Technology+Quality). Trenutno stanje = STOP nakon A-7.2c checkpointa.
