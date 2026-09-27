# ADR-046 — referentno stanje (2026-09-27)

Popratni dokument uz `ADR-046-core-post-boundary.md`. ADR opisuje **odluke**; ovo opisuje **gdje smo** —
što je implementirano i potvrđeno, što je samo pripremljeno, a što ostaje otvoreno.

> **Načelo koje ovaj dokument čuva:** ADR-046 se **ne zatvara umjetno** da bi popis bio prazan. Preostale
> stavke evidentirane su kao otvorene ili odgođene, ali **nisu razlog za novi inkrement**. Sljedeći posao
> bira se iz stvarnog rada s aplikacijom, ne s ovog popisa.

---

## 1. Zaključeno, implementirano i potvrđeno na stroju

| stavka | dokaz |
|---|---|
| **§2** — kad je odluka određena semantikom procesa/toolpatha, jezgra je vlasnik odluke; post je vlasnik njezine G-code reprezentacije | vrijedi kroz cijeli lanac ispod |
| **§5.4** — kadenca re-referenciranja po prijeđenom putu | stvarni izvoz: **20 `M31` uz prag 0** (= broj proboda, egzaktno), **8 uz prag 250** |
| **R-1 `ReferencePlanner`** | kontinuitet kroz cijeli `SheetProgram`, globalni indeksi, luk ulazi u akumulator, prva sekvenca uvijek |
| **R-2 emisija** kroz `EmitContext.ReferenceActive` | šest goldena bajt-identično; preskočen `Probe` ne nosi `ResetsModalFeed`, pa `F` ostaje modalan |
| **R-3** `MachineProfile.ReferenceDistanceMm` + `AreEquivalent` + editor | stale simetrično u oba smjera (`0 → 250`, `250 → 0`, `250 → 75`) |
| **`inostvor.post.uccnc`** — identitet ≠ dijalekt | zaglavlje kaže `UCCNC`, emitter dijeljen s Mach3; mjerenje u `artifacts/sheetcam-repro/ANALIZA-A-E.md` |

**Lanac:** §5.3 → §5.4 → R-1 → R-2 → R-3 → §5.5.

## 2. Pripremljen mehanizam, bez produkcijskog korisnika

**§5.5 — višeredni `Probe`.** Radi i testiran je, ali **nijedna proizvodna sekvenca ga ne deklarira**.
Čeka kontroler koji touch-off nema kao makro. Referentni stroj (UC300ETH / UCCNC) koristi `M31` i iz
postojanja ovog mehanizma **ne slijedi** da mu treba inline oblik.

## 3. Stvarno otvoreno

| stavka | koga boli |
|---|---|
| `dwell` model — kod + oznaka + položaj + faktor | ~40 od 228 postova; **nas nijedan** |
| vrijeme sondiranja izvan `TotalTimeSeconds` | **jedina stavka s neposrednom vezom na stvarni izvještaj** — „Procj. vrijeme" ne broji probe cikluse. Uz prag > 0 pogreška je sada manja nego prije, ali postoji. |
| `ThcEnabled` / `MachineCapability.Thc` nečitani | **naš stroj — ima THC, trenutno izvan pogona.** Dok je izgašen, nema posljedice. Kad se upali, način rada je drukčiji, a model tu razliku još ne zna izreći: `Capability` kaže „ima ga", `ThcEnabled` kaže „koristi ga za ovaj rez", ali nema mjesta za „ima ga, a nije u pogonu" — isti razred problema koji je kod touch-offa riješen s `TouchOffMode`. **Ne dizajnira se unaprijed.** |
| ADR-033 §10.1 — default „Nepoznat stroj" | „nikad klasificiran" i „profil obrisan" oba daju `Unknown`; stanje je ispravno, poruka laže o uzroku |
| 042-W1 — `PostResult.Warnings` bez UI puta | upozorenje postoji, nitko ga ne vidi |
| ADR-042 §16.4 — zaobiđen keš toolpatha | viđeno jednom, uzrok neutvrđen |
| duplirani `ResolveContent` (`PropertiesView.xaml.cs` ÷ `PropertiesPanelViewModel`) | proizveo stvarnu posljedicu: birač postprocesora dobiva pun katalog samo na App putu |

## 4. Svjesno odgođeno

- **`MachineProfile` se ne širi** poljima sondiranja (`ProbeDepthMm`, `ProbeFeedRate`, `SwitchOffsetMm`) —
  §5.5.2. Iz jednog konkretnog problema ne otvara se nov model konfiguracije stroja bez dokaza.
- **`PausePlanner` i `ReferencePlanner` ne broje isto.** Prvi uzima `ToolpathProgram.Rapids[i]` po indeksu,
  drugi računa hod iz lanca sekvenci — a emitter `Rapids` uopće ne čita. Nepodudarnost je zabilježena,
  nije popravljena.
- **Marker / `toolClass` / drugi alat** — nema pojma u toolpathu. SheetCAM scriber post zato nije
  reproducibilan, i to je rezultat mjerenja, ne propust.

## 5. Ispravak ranijeg zapisa

U prvoj verziji ovog inventara stajalo je da naš stroj **nema** THC. Netočno: ima ga, ali je izvan pogona
i može se jednog dana uključiti. Redak u §3 nosi ispravnu formulaciju.
