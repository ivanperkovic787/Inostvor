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

## Otvoreno / nije riješeno

- [ ] Bilješka 11: stavka "Nesting" u kontekstnom izborniku je zasivljena (čeka odluku)
- [ ] Oko za putanju u Single Partu (nije dodano, odluka otvorena)
- [ ] Novi Paket B testovi nisu napisani; gate brojke ($expectedTotal, $expected) još nisu usklađene s njima

## Prije završne probe

- [ ] `dotnet build Inostvor.sln -c Release` zeleno, 0 upozorenja
- [ ] gate zelen
- [ ] commit po imenima datoteka
