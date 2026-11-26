# INOSTVOR — popis za završnu probu

Svaka stavka je prošla probu u razvoju. Na konačno ispeglanom Release buildu (build + gate zeleni) prolazi se još jednom, sve redom. Dok to ne napraviš, stanje svega ostaje "čeka završnu probu".

## Paket A (commit 226a125)

- [ ] Dijalog reza ostatka: živi preview, "Primijeni" zatvara dijalog
- [ ] Single Part → "Natrag" vraća u Limove (ako se došlo iz Nestinga)
- [ ] Grupa u CAD-u: jedna grupa, 9 gripova na zajedničkom okviru, ALIGNGROUP centrira grupe
- [ ] "Uredi u CAD-u" u izborniku Uredi: zasivljen bez pozicije, aktivan s pozicijom

## Paket B

- [ ] JOB: izbornici (JOB, Uredi) u gornjem retku, ikone u retku ispod
- [ ] "x" (Zatvori JOB) u gornjem lijevom kutu crnog ekrana; uvijek pita o spremanju
- [ ] Ikona Spremi i u Nestingu, Limovima i Single Partu
- [ ] Panel Pozicije: ikone Import, Predlošci, Koš desno od natpisa "Pozicije"; Koš zasivljen bez odabira, radi i s označenom pozicijom (kvačica)
- [ ] Dvoklik na poziciju otvara Single Part: stablo, galerija u JOB-u, pikogrami u popisu grupa u Nestingu
- [ ] Traka ispod lima: klik i dvoklik slažu komade; desni klik daje izbornik (Single Part, Uredi u CAD-u, Obriši)
- [ ] CAD: "Odabrano u JOB kao novu poziciju…" (odabrana kontura s rupama, pita za naziv)
- [ ] Nova pozicija bez odabranog stroja preuzima stroj ostalih pozicija (ako su svi isti) i ulazi u nesting
- [ ] Pozicija uređena u Single Partu, pa povratak u Limove: promjene su vidljive i pozicija je u nestingu (ne u "Nije za nesting")
- [ ] Lim u Nestingu: ikona oka lijevo od "Extents"; zasivljena dok sve pozicije na limu nemaju istu tehnologiju; tooltip daje razlog
- [ ] "Selected" u Nestingu uklapa pogled na odabrane komade

## Paket C

- [ ] Ručno povlačenje komada: pri otpuštanju uz rub ili uz drugi komad skače na najbliži dopušteni položaj (margina ruba + razmak iz postavki lima); i grupa odabranih komada
- [ ] Nestiranje: putanja je po defaultu skrivena; gumb "Kreiraj putanju" je zasivljen dok sve pozicije na limu nemaju istu tehnologiju, inače izradi i prikaže putanju; oko skriva/prikazuje
- [ ] Single Part: oko lijevo od "Extents" skriva/prikazuje putanju (simulacija i G-kod ne ovise o njemu)
- [ ] Ostatak: ručna linija (klikovi, desni klik/ESC završava) ulazi u G-kod kao zadnji rez kad je uključeno "rez u G-kodu" (već postojalo; provjeriti)

## Paket D (CAD)

- [ ] Naredba `ALI` / `ALIASEDIT` otvara Opcije na kartici Skraćenice
- [ ] Opcije > Boje sučelja > "Elementi prikaza": križić, točke GRID-a, okvir odabira (Window/Crossing), preview, gripovi, aktivni grip mijenjaju boju odmah; "Zadano" vraća; preživi restart
- [ ] `DS` / `DSETTINGS` / `SE` i desni klik na SNAP/GRID/ORTHO/POLAR otvaraju Postavke crtanja: razmak snapa X/Y, kut i bazna točka rešetke, Grid/Polar snap, razmak mreže, polarni prirast i dodatni kutovi; Primijeni = jedan korak Undo; neispravan unos ostavlja dijalog otvoren s porukom
- [ ] GRID s drugim razmakom iscrtava točke na novom razmaku; SNAP hvata na točke rešetke; POLAR i ORTHO se međusobno isključuju
- [ ] `QSELECT`: Primijeni na (cijeli crtež / trenutni odabir), vrsta objekta, svojstvo (sloj, boja, vrsta i debljina linije, površina, polumjer) + operator (=, <>, >, <, uzorak * ?) + vrijednost, Uključi/Isključi, Dodaj trenutnom odabiru
- [ ] `SSS` / `SSSETTINGS`: izbor svojstava (boja, sloj, vrsta linije, debljina) pa `SELECTSIMILAR` podudara samo označena
- [ ] `LT` / `LINETYPE`: upravitelj tipova linije; "Učitaj .lin…" uvozi (složeni tipovi i ugrađeni nazivi preskočeni s porukom); novi tip iz uzorka (npr. `12 -6 0 -6`); Obriši samo korisnički; tipovi su dostupni u slojevima, traci svojstava i izboru tipa linije; preživi restart; DXF spremanje zapisuje korisnički tip
- [ ] Opcije > elementi prikaza i pozadina: gumb "Odaberi…" otvara paletu boja i upisuje hex
- [ ] QSELECT > Boja: popis 1–256 s uzorkom boje uz svaki broj
- [ ] POLAR + naredba (npr. LINE): kad pokazivač uhvati polarni kut, iscrtava se isprekidani polupravac od bazne točke pod tim kutom

## Paket E (JOB/CAD sučelje)

- [ ] Povratak iz JOB-a u CAD: fokus je odmah u naredbenom retku (može se odmah tipkati naredbu)
- [ ] `LINETYPE` se otvara kao zaseban pomičan prozor (povuci za naslov; crtež ostaje dostupan iza njega); drugi poziv samo ga dovodi naprijed
- [ ] Svaka funkcija ima stavku izbornika: Uredi (QSELECT, SELECTSIMILAR, SSSETTINGS, EXPLODE, ARRAY, GROUP, UNGROUP, ALIGNGROUP), Umetni (BLOCK, INSERT, WBLOCK, WB+, TEXT, MTEXT, VTEXT, HATCH), Format (LAYER, LINETYPE, UNITS), Alati (DSETTINGS, OSNAP, ALIASEDIT); stavke se pokreću i vraćaju fokus u naredbeni redak
- [ ] Nesting: umjesto dva velika gumba natpis „G-kod" + ikona oka (pregled bez snimanja) + ikona diskete (snimi); opis pri prelasku mišem
- [ ] Zasivljene ikone u alatnim trakama i dalje pokazuju opis pri prelasku mišem
- [ ] JOB / Nesting / Single Part: platno je crno; Opcije > Boje sučelja > „Boje JOB prikaza" mijenjaju pozadinu, ispunu i rub lima; „Zadano" vraća; preživi restart
- [ ] Pozicije (JOB): nova ikona šestara otvara CAD
- [ ] Opcije > Stil teksta: pregled uzorka teksta uživo mijenja font, veličinu, širinu i nagib dok se unosi
- [ ] Vector Text (dvoklik na VTEXT): „Primijeni izmjene" je na dnu kartice i svijetli narančasto (podebljano) dok ima neprimijenjenih izmjena; nakon primjene nestaje isticanje
- [ ] WB+: s kvačicom „Dodaj u JOB" mapa može ostati prazna; sve pozicije idu izravno u JOB (jedna klasifikacija)
- [ ] Nesting s puno pozicija: vodoravna traka pomicanja ispod pozicija je debela, narančasta i stalno raširena (lako se hvata)

## Paket E — dorade

- [ ] Alati > Postavke object snapa i Postavke crtanja (i SSSETTINGS): nakon zatvaranja fokus je u naredbenom retku
- [ ] Nesting G-kod: zjenica oka je narančasta, disketa je ista kao u CADu
- [ ] Pozicije (JOB): ikona šestara je crna, samo luk u sredini narančast
- [ ] Nesting alatna traka: natpisi grupa (Lim, Rezanje, Raspored, Slaganje) su iznad ikona, ikone unutar okvira grupe; nema vodoravnog scrolla

## Otvoreno / nije riješeno

- [ ] „Dopuni rupe": provjeriti s `INOSTVOR_POCKET_REPORT=1` stane li još pozicija na lim (hollywood-2.ino)
- [ ] Opcije > Prikaz: stupac „Zadano" je odrezan; odabir boja okolnih panela

- [ ] Bilješka 11: stavka "Nesting" u kontekstnom izborniku je zasivljena (čeka odluku)
- [ ] Oko za putanju u Single Partu (nije dodano, odluka otvorena)
- [ ] Novi Paket B testovi nisu napisani; gate brojke ($expectedTotal, $expected) još nisu usklađene s njima

## Prije završne probe

- [ ] `dotnet build Inostvor.sln -c Release` zeleno, 0 upozorenja
- [ ] gate zelen
- [ ] commit po imenima datoteka
