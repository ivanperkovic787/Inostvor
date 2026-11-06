# CAD Paket B: TEXT, MTEXT, HATCH, BLOCK/INSERT, XLINE, RAY (plan i procjena rizika)

Stanje: Paket A i SNAP/POLAR su gotovi (commit 632458f). Ovaj dokument je izvod iz pregleda koda prije implementacije.

## Nalaz pregleda

Svaki novi tip entiteta dira otprilike 30 datoteka. Mjereno na CadEllipse: 84 pojavljivanja u 34 datoteke. Obuhvaćeni slojevi:

- model (CadEntities, Bounds, DistanceTo, TypeName) i CadTransforms (Move/Scale/Rotate/Mirror);
- scena i prikaz (CadSceneBuilder), Properties (CadPropertyRows), opis (CadEntityDescription), LIST/AREA/MASSPROP (CadInquiry, CadMoments);
- selekcija, snap (CadSnap), gripovi (CadGrips), STRETCH, TRIM/EXTEND/FILLET/OFFSET/BREAK/LENGTHEN (svaki mora ili podržati tip ili ga izričito odbiti);
- DXF R/W (CadDxfReader/Writer), DWG mapper i DwgSignature, uvoz u rezanje (CadConversion, NetDxf i AcadSharp čitači);
- politika izvoza (CadExportPolicy): što se smije zapisati bez gubitka.

Nepodržane operacije se moraju odbiti izričitom porukom, ne tiho preskočiti.

## Odluke po naredbi

| Naredba | Model | Glavni rizik | Odluka |
|---|---|---|---|
| XLINE, RAY | `CadXLine`, `CadRay` (točka + smjer), beskonačni | Bounds/Fit/zoom/odabir/snap/render moraju znati za beskonačnost; TRIM/EXTEND/OFFSET/FILLET moraju s njima raditi ili ih odbiti | Bounds = samo definirajuća točka, render se reže na prikaz; uvoz u rezanje ih izričito preskače |
| TEXT, MTEXT | `CadText` (točka, visina, rotacija, stil, poravnanje, sadržaj), `CadMText` (okvir, širina, sadržaj s formatiranjem) | Fontovi: postoji TrueType izlaz u konture za kote (CadBlock), ali nema tekstnih stilova ni fontova u dokumentu. MTEXT formatiranje (\P, \f, \H, stupci) je velik skup | Prvo TEXT s postojećim izvlačenjem obrisa; MTEXT s podskupom koda (\P, \H, \f, \C), ostalo izričito javljeno kao gubitak |
| HATCH | `CadHatch` (granice kao petlje, uzorak, mjerilo, kut, asocijativnost) | Novi primitiv ispune u sceni (Skia), granice kao polilinije s lukovima, otoci i nasuprotne petlje, uzorci (ANSI/ISO) iz knjižnice, asocijativnost s granicom | Solid + osnovni linijski uzorci; asocijativna ispuna zasad nije podržana i javlja se izričito |
| BLOCK, INSERT | Tablica definicija blokova u `CadDocument` + `CadInsert` (ime, točka, mjerilo X/Y/Z, rotacija, niz) | Najveća promjena: dokument dobiva drugu tablicu, entiteti unutar bloka imaju lokalne koordinate, ugniježđeni blokovi, EXPLODE, BEDIT/REFEDIT, atributi (ATTDEF/ATTRIB), vidljivost slojeva unutar bloka, Undo koje vraća i definiciju | Postojeći `CadBlock` (razbijene kote) se NE koristi ponovno: dobiva ime npr. `CadDimGlyph` ili ostaje, a blokovi dobivaju vlastitu tablicu. Atributi i dinamički blokovi izvan opsega i izričito odbijeni pri uvozu |

## Redoslijed isporuke (vertikalni rezovi, svaki završen do kraja)

1. TEXT (jedan red teksta, STYLE minimalno: font + visina) kroz model, prikaz, Properties, Undo, DXF/DWG.
2. BLOCK/INSERT/EXPLODE s definicijama u dokumentu (najveći rizik, ranije od HATCH/MTEXT jer o njemu ovise DIVIDE/MEASURE opcija Block i uvoz).
3. XLINE i RAY.
4. HATCH (SOLID, zatim linijski uzorci).
5. MTEXT.

Svaki rez: pregled → implementacija → testovi (opcije pojedinačno i u kombinaciji, Undo/Redo, Properties, DXF/DWG round-trip s izričitim odbijanjem gubitaka) → puni Gate.

## Granice (ne skrivaju se pojednostavljenjem)

- `.ino` se ne primjenjuje: CAD dokumenti se spremaju samo kao DXF/DWG.
- DWG zapis je AC1018 preko ACadSharp 3.8.0: svaki novi tip mora proći re-read provjeru (DwgSignature) prije nego što se smije zapisati; do tada ga pisač odbija.
- Opcije AutoCAD-a 2021 koje model ne pokriva dokumentiraju se uz preporuku kompatibilnog rješenja.
