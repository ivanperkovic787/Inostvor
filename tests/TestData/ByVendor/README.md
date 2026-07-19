# ByVendor — native CAD exporti

Ovdje idu DXF datoteke izvezene IZRAVNO iz komercijalnih CAD alata, po poddirektoriju
alata (npr. `AutoCAD/`, `SolidWorks/`, `Fusion360/`, `QCAD/`). Uz svaku datoteku
navesti alat + verziju + postavke exporta u ovom README-u. Svaka datoteka dobiva
vlastiti regresijski test.

svi dxf-ovi ovdje su izrađeni u ili su prošli kroz korekturu u autocad-u 2000/2002

## Katalog datoteka i njihovih regresijskih testova

| Datoteka | Opis | Očekivano ponašanje (test) |
|---|---|---|
| `LUBANJA_VW_200x190.dxf` | stvarni dio, 1700 entiteta, arc-heavy | 21 kontura (1/20/0), 22 sekvence, review: KERF_SPLITS na konturi #9 |
| `fi55.dxf` | ⌀55 mm, jedan CIRCLE | 1 kontura, 1 sekvenca, G02/G03 (ne poligon) |
| `100x100_20xHF.dxf` | ploča 100×100, 56 LINE + 8 CIRCLE | 1 vanjska, bez grešaka validacije |
| `1.dxf` | mali dio, 2 LWPOLYLINE | import + putanja bez grešaka |
| `test1.dxf` | ploča s malim rupama (⌀6, latica…) | leadovi NIKAD izvan otpada (LeadContainment) |
| `New.dxf` | AC1009 (R12), POLYLINE/VERTEX | uredan neuspjeh: poruka upućuje na AutoCad2000+ |
| `DXFPAR10.DXF` | valjani DXF BEZ HEADER sekcije (entities-only, stari CAM izvoz) | uredan neuspjeh: poruka kaže da JE DXF bez zaglavlja + uputa |
| `fi55.dwg` | DWG (nije DXF) | izvan opsega importera |