# Popis zahtjeva nakon isprobavanja aplikacije (13.11.2026.)

Status svih stavki: **zabilježeno, nije započeto** (čeka "kreni"). Brojevi odgovaraju bilješkama u razgovoru.

## A. CORRECTOR (bivši VECTORDOCTOR)

1. **Trim prelaska i produženje do sjecišta.** Slobodni kraj (stupanj čvora 1) s kratkim ostatkom preko sjecišta odreže se u sjecištu; kratka praznina se produži do sjecišta. Pravi križ (X) se ne dira. Redoslijed: duplikati, prekoračenja, praznine, omče, mikro-segmenti (< 0,01), provjera zatvorenosti s izvještajem. Jedna tolerancija u mm (zadano 0,1), pojedini koraci uključivi. Pregled prije primjene (prekoračenja crveno, praznine žuto, brojač), Undo jednim korakom, izvještaj u Validation panelu.
2. **Preimenovanje** VECTORDOCTOR u **CORRECTOR**, alias **COR**. Ikona: bijelo H na plavoj podlozi (znak bolnice).

## B. VTEXT

3. Nakon upisa teksta fokus ostaje u dijalogu pa se ne može upisati koordinata točke postavljanja (osnap radi).
4. Kod 9 gripova: odabran grip i upisan `@0,0` ne postavlja tekst na upisanu točku (samo ga prisloni na os, ostali gripovi idu samo u jednom smjeru). Upisane koordinate moraju imati prednost.

## C. Izgled i postavke

5. **Crna pozadina** za crtanje umjesto sive (boje objekata moraju ostati čitljive).
6. **Opcije, boje aplikacije** (kao AutoCAD "Colors"): pozadina modela, križić, osnap marker, selekcija, gripovi, preview, rešetka i drugo.

## D. Nazivi i redoslijed u JOB ekranu

7. "CAD pregled" postaje **CAD mode**.
8. Redoslijed: **Single Part mode, Nesting mode, CAD mode**.

## E. ALIGNGROUP / GROUP

9. **ALIGNGROUP dijalog** kao u LightBurnu: rešetka 3x2 (Top, Centers vodoravno, Bottom / Left, Centers okomito, Right) i veliki gumb Align Center desno. Ikone: tanki obrub, zaobljeni pravokutnici u stilu tvoje slike za LEFT. Center-center: dva centrirana pravokutnika s tankim osima. OK/Cancel i živi pregled. Gumb u paleti s trokutićem (zadnja birana na vrhu seta). U naredbenom retku naredba otvara prozor, ostale opcije više nisu potrebne. Sidro je zadnji odabrani objekt (treba pamtiti redoslijed klikova).
10. **GROUP nakon spremanja i ponovnog otvaranja:** neke grupe ostaju cijele, nekima nedostaju dijelovi. Vjerojatni uzrok: grupe se vežu uz Id-eve u viewer-u, ne uz dokument. Popraviti brisanjem/vezanjem grupa uz dokument. Pitanje: zapisivati grupe u DXF/DWG ili ne.

## F. Naredbe

11. **OVERKILL** ne prepoznaje kratke linije preko stranica pravokutnika (polilinija). Usporediti dužine sa segmentima polilinija i lukova.
12. **BRIDGE / BRIDGEAUTO:** pravi most od dvije paralelne linije od vanjske konture do unutarnje (otok slova se drži uz lim), umjesto samog prekida konture. Rezultat je jedna zatvorena kontura.
13. **REGION:** nove polilinije dobivaju tekući sloj i njegovu boju, a ne svojstva izvorne geometrije.
14. **QSELECT:** dodati izbor područja odabira (cijeli crtež, trenutni odabir, odaberi područje). Boja kao padajući popis s uzorcima umjesto upisa broja; isto za ostala polja s ograničenim izborom.
15. **SELECTSIMILAR:** kriteriji sada samo vrsta i sloj. Predloženo: kvačice za vrstu, sloj, boju, tip i debljinu linije (opcijski polumjer kružnice). Čeka tvoj izbor zadanih kriterija.
16. **FLATTEN / uvoz s Z:** čitač sada preskače objekte s Z ≠ 0 ili nagnutom normalom. FLATTEN treba odbaciti Z (projekcija na XY, upozorenje o broju objekata). Pitanje: nuditi spljoštenje pri otvaranju ili samo preko FLATTEN-a.
17. **Zum:** pri vrlo velikom zumu (0,005 jedinica) linije nestaju (vjerojatno ograničenje preciznosti Skia / clipping). Izrezati na vidljivi dio u double preciznosti i ograničiti najveći zum.

## G. Spremanje i Undo

18. **Spremanje u JOB:** makni kvačicu iz izbornika File, a opciju "Dodaj u otvoreni JOB" s poljima Stroj/Materijal/Debljina/Količina ugraditi u dijalog spremanja (kao na tvojoj slici). Pitanje: isto i za WBLOCK/WB+.
19. **Undo po crtežu i po ekranu:** svaki crtež pamti povijest od otvaranja do zatvaranja (i nakon spremanja); JOB i CAD imaju zasebne povijesti kroz prelaske JOB-CAD-JOB.

## H. Nesting mode

20. **Part-in-part:** manji dijelovi u rupe većih. Rezanje: prvo unutarnji dio, pa vanjski.
21. **Pregled više limova:** strelice lijevo/desno (Prethodni/Sljedeći) umjesto izlaska i klika na drugi lim.
22. **Neto iskoristivost lima** uz pregled; ostatak koji se kasnije odreže ne ulazi kao potrošak.

## I. Predlošci (templates)

23. Isti prozor u JOB-u i u CAD-u. U CAD-u traži točku postavljanja i stvara običnu geometriju (za crtanje detalja; izvoz za rezanje preko WB/WB+). U JOB-u sprema parametarski dio u stablo. Polja koja ne pripadaju CAD-u (debljina, stroj, komada) su zasivljena.

## J. Strojarsko označavanje (podmeni MECHANIC u S izborniku)

24. **MECH_SURF_TEXT:** ISO simbol hrapavosti (vrijednost, način obrade, uklanjanje materijala), okomito na liniju, sloj DIMENSION.
25. **MECH_DIM_FIT:** kotiranje s dosjedima (H7, g6) i odstupanjima iz tolerancijske baze, npr. `20 g6 (-0.007 / -0.020)`; način prikaza SymbolOnly/LimitsOnly/Combined.
26. **MECH_BALLOON i MECH_BOM:** balon s brojem pozicije sprema podatke u bazu crteža; BOM generira tablicu sastavnice na sloju BOM.
27. **MECH_ZIGZAG:** linija prekida (cik-cak ili val) s veličinom i produžetkom. U DRAW paleti ispod LINE kao flyout.

## K. DRAW izbornik i paleta

28. **DONUT** u DRAW izborniku, ikona narančasti prsten.
29. **Osi na postojećoj kružnici/luku** (flyout ispod CIRCLE): klik na objekt, odmicanje miša određuje koliko osi strše; sloj AXIS.
30. **Križić u centru** kružnica, lukova i drugih objekata s centrom: sloj AXIS, veličina kao postavka uz veličinu točke u Opcijama.

## L. Ikone (predložak s interneta, naš stil, ne doslovno)

31. **GROUP:** okvir s gripovima i oblicima unutra.
32. **UNGROUP:** ista, prekrižena crvenim X.
33. **OVERKILL:** crni pravokutnik s narančastim linijama koje strše ("kontaminiran").
34. **CORRECTOR:** znak bolnice (bijelo H na plavom).
35. **BRIDGEAUTO:** silueta lučnog mosta (s trokutićem), **BRIDGE** (ručno): most s ručicom kao PAN, iza prve u flyoutu.
36. **ALIGNGROUP:** vidi stavku 9.

## Stanje implementacije (kraj sesije, NIJE BUILDANO)
Gotovo: A (CORRECTOR/COR trim+extend), B (VTEXT fokus + grip tipkanje), F (OVERKILL polilinija, REGION sloj, pravi BRIDGE, zum linije, GROUP po dokumentu, SELECTSIMILAR: tip+sloj+boja+linetype+debljina),
D (CAD mode naziv + redoslijed), C (crna pozadina CAD-a; Opcije boja NIJE), K (DONUT meni+ikona, CENTERAXES/CAX, CENTERMARK/CMK, MECH_ZIGZAG/ZZ + flyoutovi).
Nije napravljeno: C Opcije boja, E ALIGNGROUP dijalog/flyout, G dijalog "Dodaj u JOB" + Undo po crtežu, H Nesting, I Templates, J MECH (osim ZIGZAG), L ikone (osim DONUT/ZIGZAG/CENTER*), QSELECT area/boja, FLATTEN Z.
