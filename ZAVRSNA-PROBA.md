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
- [ ] Nova pozicija NE preuzima stroj ostalih pozicija: stroj se bira u dijalogu pri unosu (ili kasnije skupno u stablu)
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

## Namjena konture i Strana lead-in/out (commit 8fac0a0)

Properties pozicije i višestruka selekcija imaju „Namjena konture" (Zadrži komad / Zadrži lim / Rez po liniji) i „Strana lead-in/out" (Automatski / Unutra / Izvana).

- [ ] Zadrži komad (zadano): ponašanje kao prije (kerf izvana na vanjskoj, s materijalne strane na rupi)
- [ ] Zadrži lim na vanjskoj konturi s rupama: vanjska se NE reže, sve unutarnje (rupe, perforacije) režu se normalno; Validation: „rub lima se ne reže; N unutarnjih kontura reže se normalno"
- [ ] Zadrži lim na samostalnoj konturi (npr. perforacija sa 300+ kružnica, bez vanjskog pravokutnika): reže se kao otvor u limu, kerf s materijalne strane, lead u slug; Validation: JEDAN nalaz „N kontura … reže se kao otvor u limu" (ne po redak po konturi)
- [ ] Zadrži lim: obris konture crta se sivo-plavo (boja virtualnog okvira lima), bez inverzne ispune; pozicija je u Nestingu u „Nije za nesting" s razlogom
- [ ] Rez po liniji: kerf 0, rez ide po nominalnoj geometriji; otvorena kontura bez promjene
- [ ] Strana lead-in/out: Unutra / Izvana mijenja stranu leada neovisno o namjeni i strani kerfa; kad na odabranoj strani nema mjesta lead se izostavlja uz upozorenje LEAD_OMITTED (nema tihog prebacivanja na suprotnu stranu)
- [ ] Undo/Redo za promjenu namjene i strane leada (jedan korak); preživi Spremi/Otvori projekt
- [ ] Višestruka selekcija pozicija: batch promjena namjene i strane leada; „miješano" stanje se prikazuje
- [ ] Putanja se u JOB prikazu stvara tek na „Kreiraj putanju" (Pierces: 0 prije toga je očekivano)
- [ ] CAD → „Spremi kao novu poziciju" iz izmjene: Properties nove pozicije odmah prikazuje materijal, debljinu, stroj i količinu originala (ne prazno/0)
- [ ] Single Part: Extents i Kerf prikaz na poziciji s Namjenom ≠ Zadrži komad (provjeriti okvir lima i kerf liniju)

## Otvoreno / nije riješeno

- [ ] „Popuni rupe" (ikona desno u grupi Slaganje): na hollywood-2.ino i na slučaju s tri velika okvira provjeriti da se već složeni mali komadi premjeste u rupe; Undo vraća. Za dijagnozu ostaje `INOSTVOR_POCKET_REPORT=1`
- [ ] Opcije > Prikaz: stupac „Zadano" stane u redak (uži natpis i polje); boje gornje trake i bočnih panela su u „Boje JOB prikaza"
- [ ] Kontekstni izbornik pozicije > „Nesting": otvara Nesting; ako je pozicija na limu, odmah taj lim (bilješka 11)
- [ ] Oko za putanju u Single Partu (dodano u paketu C-18; provjeriti)
- Testovi: dodana 2 (zamjena manjom geometrijom ostaje na limu; uvoz ne preuzima stroj). Gate: 6193, ViewModels 1902. Ostala UI ponašanja provjeravaju se samo na probi

## Primjedbe s probe (popravljeno u kodu; provjeriti na probi)

JOB sučelje i izbornik
- [ ] Promjena teme/boje u JOB sučelju: preview odmah živ; „U redu" primjenjuje, odustajanje vraća staro
- [ ] JOB izbornik, redoslijed: Novi projekt, Otvori projekt, Otvori crtež, Predlošci (Templates), CAD, pa ostalo; ikone lijevo od naziva (iste kao u CAD-u: crne s narančastim detaljem)
- [ ] JOB izbornik, na dnu iza separatora „Nedavno": 5 zadnje otvorenih .ino projekata, najnoviji prvi. Popis se crta iz pamćenih putanja BEZ pristupa disku; provjera tek pri kliku (try/catch); nedostupan/nepostojeći projekt (npr. izvađen stick) = poruka i izbacivanje s popisa, bez rušenja
- [ ] Gornja alatna traka: ukloniti Import DXF/DWG (postoji uz Pozicije)
- [ ] Panel Pozicije: Koš je zadnja ikona u nizu; Koš MORA biti zasivljen kad nema odabrane ni označene pozicije (sada nije)
- [ ] Opcije > Prikaz: „Tema sučelja" mijenja samo JOB pa ide dolje uz „Boje JOB prikaza" (preimenovati u „Tema JOB sučelja"); CAD tema (preset pozadine i elemenata prikaza) je buduća stavka
- [ ] Opcije > Prikaz > QSELECT popis boja: pri otvaranju kreće od broja 1 (ne od 130–140)
- [ ] Upravitelj tipova linije: red „Novi tip linije" je odrezan desno (gumb Dodaj nevidljiv)
- [ ] Ikona dijaloga ostatka lima: priložena skica, bez ispune, linije reza narančaste

Nova pozicija i uvoz
- [ ] Svaka nova pozicija, kojim god putem nastala (uvoz, Otvori crtež, Dodaj crtež u JOB, Odabrano u JOB…), pita stroj, materijal, debljinu i količinu (sada pita ne uvijek). Nema automatskog preuzimanja stroja od ostalih pozicija (ukloniti). Skupna izmjena kasnije u stablu ostaje
- [ ] Zamjena pozicije uređene u CAD-u koja je već na limu: komad na limu dobiva novu geometriju na istom mjestu; ako se preklapa ili ne stane, uklanja se s lima uz upozorenje da korisnik presloži (sada lim ostaje sa starom, nepostojećom geometrijom bez upozorenja)

Nesting
- [ ] Desni klik na traku komada ispod lima: nema izbornika (Single Part, Uredi u CAD-u, Obriši)
- [ ] Nakon nestinga na više limova (i pri svakom otvaranju gotovog nestinga s više limova): uvijek prikazan lim 1; oznaka „Lim 1/x" dvaput zatreperi (bold)
- [ ] „Kreiraj putanju" samo uključuje vidljivost kao oko; mora stvarno generirati putanju i dati povratnu informaciju
- [ ] „Popuni rupe" radi samo za nove pozicije; već složeni mali komadi ne ulaze u velike rupe (primjer: tri velika dijela s praznim rupama, a male pozicije složene uz rub); odluka: premještati složene komade u rupe uz pregled, ili presložiti lim

Napomene uz popravke
- Dijalog klasifikacije sada se pojavljuje i za ikonu uvoza uz Pozicije, Predloške/oblike i „Spremi kao novu poziciju“ iz CAD-a; odustanak = pozicija se ne dodaje.
- Živi preview: teme/boje JOB-a u Opcijama (Odustani vraća staro), font u Opcijama > Stil teksta i u VTEXT panelu (strelice po otvorenom popisu; Enter/klik potvrđuje, Esc vraća).
- JOB izbornik (i Uredi, Opcije): iste SVG ikone kao CAD izbornik (obris u boji teksta, narančasti detalj).
- „Popuni rupe“ sada prvo premješta već složene nezaključane komade u rupe drugih komada (bez obzira na prekidač „Komad u rupi“, koji je bio razlog da se to u Popuni nije događalo), pa dodaje preostale iz trake. Jedan korak Undo.

## Primjedbe s druge probe (popravljeno u kodu; provjeriti)

- [ ] Desni klik na poziciju (galerija, stablo, Nesting, traka ispod lima) > „Uredi u CAD-u" otvara KLIKNUTU poziciju, ne onu označenu u stablu
- [ ] Nesting, popis pozicija: klik u prazno poništava odabir (i kvačice u stablu JOB-a)
- [ ] Ikona ostatka lima po skici: obris lima, obris komada dolje lijevo, narančasti rez vodoravno pa okomito; bez ispune
- [ ] Putanja na limu skrivena dok se ne klikne „Kreiraj putanju"; klik pita „Kojom metodom?" (red po red / cik-cak / najbliža), primijeni je (Undo) i ta ikona u grupi Rezanje ostaje istaknuta; otvaranje lima ističe metodu kojom je red složen
- [ ] Nesting (Popuni): iste pravokutne pozicije (≥ 4 kom, obris ≥ 95 % okvira) slažu se u uredan blok redova uz donji rub lima; ostale pozicije NFP slaže iznad/oko bloka i u rupe
- [ ] Opcije > Prikaz > „Tema CAD sučelja": izbor teme popuni pozadinu CAD-a i boje elemenata prikaza; vrijedi po „U redu"

## Predlošci (novi katalog — provjeriti)

- [ ] JOB > Predlošci (i ikona uz Pozicije, i TEMPLATE u CAD-u): lijevo grupe Pravokutne ploče, Profili, Trokuti/trapezi/rebra, Ušice, Spojnice i poluge, Krugovi i prstenovi, Prirubnice, Podloške, Razvoji, Moji predlošci, Ostalo (stari katalog); stari zupčanici/srca samo pod „Ostalo"
- [ ] Traži po nazivu radi kroz sve grupe
- [ ] Klik na oblik: dijalog s tri dijela — lijevo shema s kotama (b, h, d1…), sredina tablica mjera, desno živi pregled + gabarit; promjena mjere odmah mijenja shemu i pregled
- [ ] Krivi unos (izvan granica, prazno, necijeli broj rupa) je crven, tooltip kaže granice, „U redu" zasivljen; poruka zašto (npr. „Rupa d1 izlazi preko ruba")
- [ ] Pravokutna ploča: vrsta kuta sličicama (oštar/zaobljen/skošen/udubljen/pravokutni izrez); „Svaki kut posebno" sakrije skupne i pokaže T1..T4 / k1..k4
- [ ] „← Katalog" vraća u katalog; ponovno otvaranje istog oblika nudi zadnje upisane mjere
- [ ] „Naziv pozicije" iz dijaloga postaje naziv pozicije u stablu; nakon „U redu" slijedi klasifikacija (materijal, debljina i količina su zadnje upisani, stroj se bira)
- [ ] „Spremi u Moje predloške" (naziv + podgrupa) — pojavi se u „Moji predlošci" s podgrupom ispod naziva
- [ ] Moji predlošci: „Dodaj crtež (DXF/DWG) kao predložak…" → naziv/podgrupa → Spremi; odabir crteža dodaje poziciju (fiksna geometrija), u CAD-u ga postavlja kao TEMPLATE
- [ ] Desni klik na ugrađeni oblik: „Sakrij iz kataloga"; „Prikaži skrivene" ga pokaže blijedo s „Vrati u katalog". Desni klik na moj predložak: „Obriši…" uz potvrdu
- [ ] Desni klik na poziciju (galerija/stablo) > „Spremi kao moj predložak" (oblik s trenutnim mjerama ili kopija DXF-a)
- [ ] „Otvori mapu predložaka" otvara `%LOCALAPPDATA%\Inostvor\predlosci` (templates.json + crtezi\) — kopiranjem mape prenosi se biblioteka
- [ ] Prirubnica EN 1092-1: DN/PN iz tablice (npr. DN100 PN16 → D 220, K 180, 8 × Ø18); tablica provjerena iz EN 1092-1:2007, Tablice 11–15 (DN10–600, PN6–40; B1 za tip 01)
- [ ] Razvoji (stožac, kvadrat–krug, segment koljena): probni komad od tankog lima prije serije (neutralne mjere)

## Primjedbe na predloške i nesting (popravljeno u kodu; provjeriti)

- [ ] Sužena ušica: novo polje c (ravni okomiti dio uz bazu), obostrano i jednostrano; kota c na shemi
- [ ] Grupa se zove samo „Ostalo"; stari duplikati (krug, prsten, pravokutnik, slot, L/T/U/Z/H/I/križ, okrugle prirubnice s N rupa, ušice, poluge, trokuti, trapez…) se ne prikazuju, a stari projekti s njima i dalje rade
- [ ] Profili: novi I i H profil (b, h, t1, t2, r); u „Profili" su samo stvarni profili (C, H, I, L, T, U, Z) — križ, latinski križ, češalj, stepenice i pravokutnici s utorom su u „Ostalo"
- [ ] Opcije > JOB > „Nova pozicija": zadani stroj i materijal (ili „(zadnji korišten)"); dijalog klasifikacije ih nudi, debljina i količina su zadnje upisane (pamti se i nakon ponovnog pokretanja)
- [ ] Kvadratna prirubnica: „Po obodu (x, ns)" — ns rupa po stranici; polja koja odabrani raspored ne koristi se skrivaju (i kod okvira, EN 1092 otvora, rebra, plašta, kutova ploče: r samo za zaobljen/udubljen, ds samo za skošen/izrez)
- [ ] Grupa „Nedavno" na vrhu: zadnjih 20 oblika s mjerama (opis „300 × 150"), klik otvara te mjere; desni klik: Preimenuj, Spremi u Moje predloške, Ukloni iz Nedavno
- [ ] Preimenovanje: Moji predlošci (Preimenuj, Premjesti u podgrupu), ugrađeni oblici (Preimenuj / Vrati izvorni naziv — pretraga nalazi oba)
- [ ] Moji predlošci > „Dodaj crtež…": obrazac se pojavi odmah ispod gumba (više se ne gubi ispod rešetke), Spremi radi
- [ ] Nesting Popuni: iste nepravokutne pozicije (rebra, ušice; uključen 180°) slažu se u parove „na preklop" (drugi zakrenut 180°) iznad bloka pravokutnika
- [ ] Nesting: crvena traka gore desno dok god nešto nije složeno (npr. „Nije složeno: 1 kom — Razvoj plašta…: veći od lima 600 × 900 …"), tooltip s cijelim popisom; nestaje kad je sve složeno
- [ ] Dodaj lim: količina zadano 0 („Količina *", ispod „* 0 = neograničena količina")

## Primjedbe na primjedbe (popravljeno u kodu; provjeriti na templates_600x900.ino i templates_1000x2000.ino)

- [ ] Ikona Predložaka (JOB > Predlošci, Pozicije, CAD > TEMPLATE): ploča s rupom i narančastim kotama a, b, d umjesto 4 kvadratića
- [ ] Promjena teme (Opcije > boje traka svijetla/tamna): ikone izbornika JOB i CAD odmah mijenjaju boju obrisa i vide se na obje pozadine; kartice CAD crteža čitljive na obje
- [ ] Rebro s izrezom za zavar: nema retka „v / Oblik izreza", ispod polja k dvije sličice (skošen 45° / lučni); skrivene kad je k = 0
- [ ] Popuni: iste nepravokutne pozicije idu u NFP kao PAKET (dva komada „na preklop", trokuti hipotenuza uz hipotenuzu) i slažu se gdje ima mjesta; kad paket ne stane, razbija se i komadi idu pojedinačno na isti lim
- [ ] Popuni s 0/90/180 bez 270: poruka savjetuje uključiti 270° (paketi tada mogu ležati i uspravno)
- [ ] Komad u rupi: prirubnice i ušice (komadi s vlastitom praznom rupom) sada ulaze u rupe okvira — rupe okvira 63/64 više nisu prazne
- [ ] Prelazak preko limova: komadi s kasnijih limova sele se u rupe i praznine ranijih; prazan lim se briše; poruka „N kom. preseljeno na raniji lim, M lim ušteđen"; na 1000 × 2000 na drugom limu ostaje samo plašt
- [ ] Zadnji lim se nakon preseljenja zbija (manja iskorištena duljina, veći ostatak) — poruka „zadnji lim zbijen"
- [ ] Undo vraća cijeli Popuni (uključujući preseljenje) jednim korakom

## Nesting: zadani lim, miješano zbijanje, brzina (commitovi 6ada310, 5295916, 4979b99; provjeriti)

- [ ] Opcije > JOB > „Nova pozicija i izvještaj" > „Zadani novi lim" (širina, visina, količina; 0 = neograničeno): „+ Dodaj lim" nudi te vrijednosti; pamte se nakon ponovnog pokretanja
- [ ] Zbijanje zadnjeg lima smije mijenjati orijentaciju komada (0°/90°): 7 komada na limu 600 × 900 daje rez ≈ 470 mm (bilo ≈ 570 mm). Poruka „zadnji lim zbijen" pojavljuje se u toastu samo kad je zbijanje stvarno skratilo lim (ne mora se pojaviti ako je Popuni već dao zbijen raspored)
- [ ] Zbijanje nema vlastiti gumb: radi se automatski na kraju „Popuni". Ikona „Resetiraj raspored grupe" (zaglavlje grupe u popisu limova) je zasivljena dok grupa nema limova; iskoristivost u izvještaju je s jednom decimalom
- [ ] Brzina u Release buildu (`dotnet run --project src\Inostvor.App -c Release --no-build --no-launch-profile`; Debug nije mjerodavan): hollywood-2 ≈ 15 s i ≈ 791 mm (bilo 79 s / 859 mm); zbijanje zadnjeg lima ima ograničenje 4 s
- [ ] Izduženi komadi (omjer stranica ≥ 3:1) preferiraju nižu gornju stranicu; blok jednakih pravokutnika prije NFP-a je isključen (uključuje ga `INOSTVOR_RECT_BLOCK=1`) — provjeriti i na poslu s više istih ploča (npr. 12 kom): usporediti rez i vrijeme s uključenim i isključenim blokom
- [ ] Razmak unutar rupe/udubine = postotak razmaka komada (zadano 90 %, polje u flyoutu lima, raspon 0–100 %); „Za sve limove isto" prenosi marginu, razmak i postotak na sve limove

## Otvoreno (odgođeno)

- CAD teme: nakon otvaranja CAD-a zasivljene ikone trake se ne razlikuju dovoljno od aktivnih — doraditi kasnije
- Nesting: džepovi I/H profila (prostor uz hrbat između pojasnica) koriste se samo kroz „Komad u rupi" kao udubine; namjerno uglavljivanje profila jedan u drugi (pomak za pola) nije napravljeno
- Nesting: dodatni prolaz koji komade s vrha rasporeda spušta na niža slobodna mjesta (čeka .ino primjer)

## Prije završne probe

- [x] `dotnet build Inostvor.sln -c Release` zeleno, 0 upozorenja (stanje na 8fac0a0)
- [x] gate zelen (6191/6191 na 8fac0a0; 6438/6438 na 2ba9566)
- [x] commit po imenima datoteka (8fac0a0)
- [x] Ponoviti build + gate na zadnjem commitu neposredno prije probe (2b571fb: 0 upozorenja, 6440/6440)
