# C0.1 — izolirani ACadSharp DWG read spike

Nije dio `Inostvor.sln`; aplikacija ga ne referencira. `spikes/Directory.Build.props` prekida nasljeđivanje
korijenskih pravila (analizatori, central package management). Postojeći INOSTVOR projekti (`Import.NetDxf`,
`Geometry`) koriste se samo za usporedbu i ne mijenjaju se.

## Pokretanje (iz korijena repozitorija)

```powershell
dotnet run --project spikes\C0-1-DwgReadSpike -c Release
```

Rezultat: `spikes\C0-1-DwgReadSpike\izlaz\<vrijeme>\rezultati.md` (+ privremeni `*.iz-dwg.dxf`). Mapa `izlaz\`
je u `.gitignore`.

## Dodatni nacrti (širi skup)

1. Napravi `spikes\C0-1-DwgReadSpike\ulaz\` (u `.gitignore` — nikad ne ide u commit).
2. Za svaki crtež stavi `ime.dwg` i, ako postoji, `ime.dxf` **izvezen iz istog crteža u izvornom CAD-u**
   (referenca). Bez referentnog DXF-a rezultat je **NEPOTVRĐEN**.
3. Ponovno pokreni gornju naredbu.

Preporučeni sastav (5–10): R14, 2000, 2004, 2007, 2010, 2013, 2018; sadržaj — linije, lukovi, krugovi, LWPOLYLINE s
bulgeom, SPLINE, ELLIPSE, blokovi (INSERT sa skalom/rotacijom/zrcaljenjem), te barem jedan „problematičan"
(proxy objekt, dinamički blok, REGION/3DSOLID). Kupčeve datoteke samo uz odobrenje vlasnika.

## Sigurnost

Izvornici se samo čitaju; spike odbija pisati na putanju izvornika i bilježi SHA-256 prije i poslije.

## C0.1b (put B bez netDxf-a)

- **A** — referentni DXF kroz postojeći INOSTVOR uvoz (netDxf).
- **B** — ACadSharp entiteti modelskog prostora izravno u INOSTVOR geometriju (`ImportedEntity`) u samom spikeu;
  podržano LINE, ARC, CIRCLE, LWPOLYLINE, SPLINE. Ostalo (npr. ELLIPSE, INSERT, TEXT) se broji kao **nepodržano** i
  ispisuje. Produkcijski uvoz se ne mijenja i ne kopira; pravila (puni krug, OCS ±Z, duplicirani vrh, adaptivna
  teselacija splinea) preslikana su u spike i opisana u kodu.
- **C** — kontrola: ACadSharp zapis DXF AC1018 → postojeći netDxf uvoz (samo dijagnostika kompatibilnosti).
- Presuda: PROLAZ samo uz uspješan uvoz obje strane, nepraznu geometriju, isti broj kontura/vrsta/smjera, isti broj
  lukova gdje nema teselacije, Hausdorff ≤ 0,01 mm (lučno-linijske) i ≤ 0,05 mm (konture s teseliranim
  krivuljama — dvije različite teselacije iste krivulje). Prazno, neuspjelo ili neusporedivo = NEPOTVRĐENO.
