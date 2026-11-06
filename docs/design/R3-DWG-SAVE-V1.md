# DWG Save As v1 (AC1018)

Opseg (odobreno): samo AC1018 (AutoCAD 2004), projekt `Inostvor.Cad.Dwg` (ACadSharp 3.8.0 DwgWriter). Tijek je postojeci `CadSavePipeline`
(privremena datoteka, SHA-256, atomarna zamjena s povratom, `MarkSavedTo` jednom). Izvorni crtez se ne mijenja.

## Podrzano
LINE, ARC, CIRCLE, POINT, ELLIPSE (puna i luk, parametri u radijanima), LWPOLYLINE (bulge, zatvorena, promjenjive sirine), cisti kubicni SPLINE
(`CadSplineFit.IsWritable`), razbijeni tekst/strelice kota (CadBlock -> otvorene polilinije, kao u DXF izvozu). Slojevi (boja, vidljivost,
zakljucan, zamrznut, ispis, debljina, tip linije), boja/debljina/mjerilo tipa linije entiteta, jedinice ($INSUNITS).
Tipovi linije iz `CadLinetypeLibrary` zapisuju se kao STVARNE definicije u LTYPE tablici (CENTER 32/-6/6/-6, HIDDEN 9/-4, ...), ne kao puna linija.

## Odbijeno (bez potvrde koja to moze zaobici)
Kote (CadDimension); SPLINE koji nije cisti kubicni; bilo koji entitet ili tip linije koji se ne moze preslikati; odredista koja nisu `.dwg`;
izvorna datoteka kao odrediste (postojeca zastita izvora).

## Potvrda korisnika (kao u DXF izvozu)
Nepodrzani objekti (`UnsupportedEntity`), DIMBREAK, atributi koje model ne cuva (`CadAttributeLossText`).

## Provjera prije zavrsetka spremanja
Zapisani DWG se ponovno cita (privremena datoteka) i usporeduje s modelom: broj i potpis svakog entiteta (geometrija, sloj, boja, tip linije, debljina,
mjerilo), slojevi, jedinice, uzorci tipova linije, verzija AC1018. Obavijesti writera NotImplemented/NotSupported/Error su greska. Bilo koja razlika
= spremanje se odbija, odrediste ostaje netaknuto.

## AutoCAD
Datoteke nisu TrustedDWG: AutoCAD prikazuje "Foreign DWG file"; otvara se s "Continue opening". Tekst: `DwgCadDocumentSaver.ForeignDwgNotice`
(prikazuje se nakon uspjesnog spremanja). Ne tvrdi se da je datoteka Autodeskov proizvod.

## Poznati gubici
Kote se ne izvoze (v1). CadBlock kote postaju polilinije bez kotne semantike. Ispuna strelica (CadBlock Arrow) izvozi se samo kao obris.
Boja entiteta izvan 1..255 postaje ByLayer. Tipovi linije su INOSTVOR uzorci (nisu bajtno jednaki AutoCAD standardnim definicijama).
