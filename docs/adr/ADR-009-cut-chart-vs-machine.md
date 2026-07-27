# ADR-009 — Cut-chart (tehnologija) vs. stroj: gdje žive visine i THC

**Status:** prihvaćeno (odluka vlasnika projekta)
**Datum:** 2026-07-27
**Kontekst:** V2, Technology Library Editor

## Problem

RC1 je držao pierce/cut visine i THC na `MachineProfile` (stroju). Pri gradnji
Technology Library Editora pokazalo se da ti parametri ovise o **materijalu i
debljini**, a ne o stroju: deblji lim traži veću pierce visinu; THC se gasi na
tankom limu jer luk nije stabilan. Postavljanje na stroj znači da bi jedan stroj
morao imati zaseban "profil" po materijalu — kriva dekompozicija.

## Provjera kod etabliranih alata

- **SheetCam** — parametri reza (kerf, pierce delay, **pierce/cut visina**, feed,
  amperaža) žive u "Toolu/toolsetu" po materijalu; postprocesor je odvojen. Visine
  se emitiraju samo ako stroj ima Z pod G-kod kontrolom.
- **Lantek Expert** — "technology tables" ključane po **materijal + debljina**
  (+ kvaliteta) drže snagu, brzinu, gas, piercing, lead-in/out; konfiguracija
  stroja je zasebna.
- **MyPlasm CNC** — baza parametara materijala (pierce visina/vrijeme); THC se
  gasi po rezu (rupe/mali objekti). Potvrđuje da je THC-enable stvar reza.

Sva tri konvergiraju: cut-chart = materijal+debljina; stroj = hardver + dijalekt.

## Odluka

Podjela po vlasništvu parametra:

| Sloj | Drži |
|---|---|
| **Tehnologija** (`TechnologySettings` / `TechnologyEntry`, cut-chart) | kerf, feed, pierce delay, **pierce visina, cut visina**, gas, amperaža, **ThcEnabled**, lead in/out, overcut |
| **Stroj** (`MachineProfile`) | hardver: `HasThc` (postoji li THC), stol, `SafeZ`, `ProbeMacro`, id postprocesora |

Ključna finesa THC-a: **hardver** (`HasThc`) je stvar stroja, **koristi-li-se-za-ovaj-rez**
(`ThcEnabled`) je stvar tehnologije. Postprocesor emitira THC kontrolu samo ako
`HasThc && ThcEnabled`.

## Posljedice

- `MachineProfile` više NE nosi `PierceHeight`/`CutHeight` — preseljene u
  `TechnologySettings` (defaulti nepromijenjeni: 3.8 / 1.5, pa golden G-kod ostaje
  bajt-identičan).
- `GCodePostBase` i EC300 čitaju visine iz `program.Technology`, ne iz profila.
  "Jedan dijalekt, više strojeva" i dalje vrijedi — stroj se razlikuje po `SafeZ`,
  a visine po tehnologiji.
- THC G-kod emisija je pripremljena kao gated hook (`HasThc && ThcEnabled`), ali
  konkretni kontrolerski THC kodovi dolaze kad se konfigurira stroj s THC-om
  (floating-head UC300ETH ga nema).
- Persistencija bez migracije sheme: `TechnologyEntry`/`MachineProfile` su JSON
  redci, nova polja se deserijaliziraju s defaultima za stare zapise.

## Ne mijenja

ADR-004 (postprocesori kao pluginovi) i dalje vrijedi: ovo je promjena vlasništva
DOMENSKIH parametara, ne arhitekture postprocesora.
