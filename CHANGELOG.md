# Changelog

## v1.0.0-rc1 — Release Candidate 1

Prva zamrznuta baseline. Fokus RC1: kvaliteta, stabilnost i pouzdanost — bez novih
mogućnosti. Jezgra (M0–M8) je terenski provjerena na stvarnim proizvodnim DXF-ovima;
javna površina je zamrznuta i zaštićena analyzerom.

### Stabilnost i arhitektura

- **Zamrznut javni API** (Microsoft.CodeAnalysis.PublicApiAnalyzers): 764 javna
  člana u `PublicAPI.Shipped.txt` po biblioteci; svaka buduća promjena javne
  površine ruši build dok se svjesno ne deklarira. `Unshipped` prazan.
- **Strogi analyzer režim** trajno uključen (`StrictAnalysis`): 0 upozorenja,
  warninzi su greške. CA1848 svjesno suzbijen (obrazloženo).
- **Moduli skrivaju implementacije**: `AddInostvorX()` registracijske ekstenzije;
  26 tipova prebačeno na `internal`. Kompozicijski korijen ne vidi konkretne
  tipove modula.
- **Arhitektonsko čišćenje (ADR-008)**: uklonjena mrtva `Cam→Geometry` referenca;
  point-in-polygon konsolidiran u Kernel; simulacijski podatkovni model premješten
  Cam→Core (renderer više ne ovisi o CAM-u). Graf ovisnosti acikličan.

### Ispravci (test-first, sa stvarnih DXF-ova)

- Arc fitting: sagitta provjera — luk kroz rijetke točke više se ne izbočuje.
- Leadovi režu ISKLJUČIVO otpad (kerf-svjesni containment, even-odd preko svih
  prstenova konture); prije su ulazili u zdravi materijal.
- Kerf-offset pravokutnik više nije izobličen (verifikacija skraćenog prozora).
- Neuspio DXF import / oporavak autosavea više ne ruše aplikaciju.
- Točna dijagnoza za R12 i DXF bez HEADER sekcije.

### Novo u RC1 (dijagnostika i sigurnost, ne nove značajke)

- **Manufacturing Review (ADR-007)**: detekcija topoloških promjena kerfa
  (`KERF_SPLITS_CONTOUR`, `KERF_REMOVES_CONTOUR`) i leadova (`LEAD_OMITTED`,
  `LEAD_SHORTENED`) — dijagnoza + prijedlozi popravka, klik-zoom na problem.
- **REZATI / NE REZATI po konturi**: pomoćne linije (savijanje) operater
  isključuje iz reza; undoable, sprema se u projekt.
- Mikro-razmaci pri uvozu agregirani u jednu poruku (bez floodanja).
- Default stroj: UC300ETH / UCCNC Plasma (floating head, M31 touch-off).

### Stroj i procesi

- UC300ETH/UCCNC (Mach3 dijalekt) i EC300 postprocesori; profili strojeva.
- Puni lanac: DXF → konture → validacija → kerf → leadovi → putanja → simulacija
  → G-kod.

### Poznata ograničenja (planirano za V2 — vidi `docs/ROADMAP-V2.md`)

- Bez UI editora tehnologije/strojeva/postprocesora (aktivna tehnologija je default).
- Bez rotacije/skaliranja/nestinga; bez kataloga parametarskih oblika.
- R12/R13/R14 i entities-only DXF traže konverziju u DXF 2000+.
- Automatska primjena prijedloga popravka (Apply) dolazi u V2.
