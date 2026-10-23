# C6-PROOF — matematička revizija Common v6 (nacrt r7, 2026-10-17)

> **Status dokumenta:** nacrt r4 za pregled vlasnika. r3 je promijenio samo §3.4, r4 je dodao §2.4 (F13), r5 je ispravio samo §2.4, r6 je u §2.4 proširio uvjet (L) na (L1) i (L2), a r7 unosi tekstualne dopune iz pregleda vlasnika u tri dijela (§3, §5, §6, §7), bez promjene formula, algoritma i statusa.

**Revizija r2** (prema drugom pregledu vlasnika od 2026-10-17):

- **A, §3.4:** dodane su tri odvojene tvrdnje, T1 (točni kraj), T2 (P-komad unutar luka) i T3 (prošireni E-komad ne narušava H). Uz njih je opisana provjera (A4) na oba kraja s rubnim slučajevima. Stroži uvjet hi(s_Φ) ≤ σ* se ne uvodi.
- **C, §5.2:** popisani su izvori zaokruživanja i odvojena dva postupka: W1 (< 1,3·10⁻⁶⁰) i W2, doslovno prema v4 (< 2,6·10⁻⁵⁹). Dokazano je da širina nije uvjet sigurnosti.
- **E, §2.1:** P3a i P3b su vezani uz određeno okruženje. Za P3b su definirani domena D, kružna mjera pogreške i grana. Dodan je novi nalaz **F13** (N6 i omjer osi). Nije commitan. Ne mijenja plan Common v6, kod, testove, reference ni verzije.

**Revizija r1** (prema pregledu vlasnika od 2026-10-17, točke A–E):

- **A, §3.4:** komadi smiju izaći iz granice karte. Dodani su (A4) i (R1)–(R4) te preciziran korak 4. Stroža varijanta (hi(s_Φ) ≤ σ*) navedena je kao odluka vlasnika.
- **B, §4:** zadnja nejednakost je ≤, ne <.
- **C, §5.2:** izvedena je gornja granica širine π-intervala (< 1,3·10⁻⁶⁰). Matematička tvrdnja odvojena je od tvrdnje o kodu.
- **D, F9:** numeričko mjerenje je empirijsko, a ne rigorozna donja granica.
- **E, §2.1:** P3 je podijeljen na P3a (sin, cos) i P3b (atan2), sa zasebnim rasponom i mjerom pogreške.

Stavke koje je vlasnik prihvatio u pregledu označene su u §8.
> **Common v6: NO-GO za implementaciju.** R3-D19 c i javna distribucija su na čekanju.

## 0. Svrha, izvori i oznake statusa

Dokument obrađuje pet otvorenih dokaznih pitanja iz prijedloga od 2026-10-17:

1. P3, odnosno točnost `Math.Sin`, `Math.Cos` i `Math.Atan2`. Uz nju idu P1 i P2.
2. Leme S i V te pokrivanje K1 i K2.
3. Konstanta B̄ = 17/4 · ‖K′‖_F.
4. Taylorovi ostaci, π po Machinu, svođenje argumenta i usmjereno zaokruživanje.
5. Pregled prototipa `artifacts/c6/certifier_prototype.py` prema specifikaciji.

**Izvori.** Plan Common v6, verzije v1–v6, zasad postoji samo u razgovoru s vlasnikom; u repozitoriju nije zapisan kao dokument (vidi §7, točka O-DOK). Zato ovaj dokument ponavlja sve definicije koje koristi. Ugovor certifikatora nalazi se u `docs/design/R3-DWG-PLAN.md`, §16.18 (commit `c93cce4`). Dokazni paket i njegovi hashevi popisani su u `artifacts/c6/MANIFEST.txt`.

**Oznake statusa:**

- **DOKAZANO**: potpun izvod u ovom dokumentu, uz izričito navedene pretpostavke i granice primjenjivosti.
- **OTVORENO**: nedostaje dokaz, postoji neprovjerena pretpostavka ili tvrdnja vrijedi samo za prototip, a ne za buduću C# implementaciju.

Matematički dokaz tvrdnje nije isto što i dokaz da je neki kod ispravno implementira. Gdje tvrdnja ovisi o kodu, to je izdvojeno kao zasebna stavka sa svojim statusom.

## 1. Definicije

**Ulazi elipse:**

- središte C;
- poluosi a, b > 0;
- kut osi α = RotationDeg · π / 180;
- granice luka t₀ i t₁ (parametarski način) ili θ₀ i θ₁ (polarni način);
- zastavica „puna" prema semantičkom pravilu.

Svi ulazi su binary64 vrijednosti, dakle točni racionalni brojevi. π je točni realni broj.

**Izračunata transformacija.** M̂ je linearni dio u stupčanom obliku, T̂ translacija. Obje su točne binary64 vrijednosti koje je Common stvarno primijenio (odluka O2). Jamstvo se odnosi isključivo na Ê definiranu s M̂ i T̂.

**Referentna krivulja.** Ê = { M̂·(C + R_α·D·(cos t, sin t)) + T̂ : t na luku }, gdje je D = diag(a, b), a R(x) rotacija za kut x. Relativni zapis:

- γ(φ) = c_w + K′·w(φ), za φ ∈ [0, Φ];
- w(φ) = (cos φ, sin φ);
- c_w = M̂·C + T̂;
- K′ = M̂·R_α·D·R(t₀).

Ovo je točna identiteta, jer je (cos(t₀ + φ), sin(t₀ + φ)) = R(t₀)·w(φ).

**Kraj luka Φ.** Φ ∈ (0, 2π] je jedinstveni kut s cos Φ = cos x i sin Φ = sin x, gdje je x = t₁ − t₀. Za punu elipsu je Φ = 2π.

**Karte.** Uvodim sljedeće objekte:

- u(s) = ((1 − s²)/(1 + s²), 2s/(1 + s²));
- J = [[0, −1], [1, 0]];
- σ* = 21/50;
- β′ = 2·arctan σ*.

Karta j ∈ {0, …, 4} je preslikavanje s ↦ J^j·u(s) = w(jπ/2 + 2·arctan s), za |s| ≤ σ*.

**Komadi i kriteriji.** Komadi su definirani u planu v6, §4.4 (tablica). Kriteriji E1′–E4′ i P1–P4 te ishodi PROŠLO i NEDOKAZANO definirani su u v6 §4.5.

**Oznake kriterija (r7).** Da se kriteriji ne zamijene s pretpostavkama P1–P3 iz §2, u ovom dokumentu kriteriji nose oznake:

- **KE1′–KE4′** = E1′–E4′ iz v6 §4.5 (kriterij E, smjer elipsa → P̂);
- **KP1–KP4** = P1–P4 iz v6 §4.5, iz komentara `(P1)`–`(P4)` u `accept_P` i iz ugovora §16.18 (kriterij P, smjer P̂ → elipsa).

Oznake **P1, P2, P3 (P3a, P3b)** ostaju rezervirane za pretpostavke iz §2. Plan v6 i ugovor §16.18 ovdje se ne mijenjaju (§16.18 bez zasebnog GO-a). Zato vrijedi gornja tablica preslikavanja. U prototipu su to funkcije `pieces`, `accept_E` i `accept_P`.

**P̂.** P̂ je polilinija sastavljena od stvarno spremljenih duljina, uključujući zatvarajuću duljinu ako postoji. Mjera je dvostrana Hausdorffova udaljenost d_H(P̂, Ê).

---

## 2. Pitanje 1 — P1, P2 i P3

Ove pretpostavke koristi samo **implementacijsko** jamstvo, tj. tvrdnja da teselacija za svaki dopušteni ulaz daje d_H ≤ tol. **Certifikator ih ne koristi:** on radi u točnoj racionalnoj aritmetici i ne poziva `Math.*`.

### 2.1 P3: točnost `Math.Sin`, `Math.Cos` i `Math.Atan2`

Revizija r1: v3 je P3 zadao jednim rasponom |x| ≤ 72π. To je nepotpuno, jer `Math.Atan2` ima dva argumenta. P3 se zato dijeli na dvije zasebne tvrdnje.

**Okruženje (r2).** P3a i P3b su tvrdnje o **stvarnim izlazima u jednom određenom okruženju**. Okruženje E je uređena četvorka: verzija .NET runtimea, operacijski sustav, arhitektura CPU-a i biblioteka koja implementira funkcije (npr. UCRT, s verzijom). Tvrdnja za jedno okruženje ne prenosi se na drugo. Ciljno okruženje još nije određeno, i to je OTVORENO.

- **P3a (sin, cos), r2.** U okruženju E, za svaki **konačni** binary64 x s |x| ≤ 72π, vraćeni binary64 brojevi zadovoljavaju |Math.Sin(x) − sin x| ≤ 2⁻⁵⁰ i |Math.Cos(x) − cos x| ≤ 2⁻⁵⁰.
  - sin x i cos x su točne realne vrijednosti za točni racionalni broj x. Pogreška je **apsolutna**, bez jedinice, jer su vrijednosti iz [−1, 1].
  - Koriste je N2 (tᵢ), N3 (α, |α| ≤ 4π) i polarni put (θ̂, vidi P3b).
  - **Posljedica koju treba imati na umu:** 2⁻⁵⁰ ≈ 8,9·10⁻¹⁶ veće je od |sin(fl(kπ))| ≈ 1,2·10⁻¹⁶·k za male k. P3a zato dopušta da Math.Sin(x) za x blizu kπ vrati 0 ili broj suprotnog predznaka. To utječe na granu u P3b.
- **P3b (atan2), r2.**
  - **Domena D.** Ulazi su parovi koje polarni put stvarno proizvodi: y = fl(a·Ŝ) i x = fl(b·Ĉ), gdje su Ŝ = Math.Sin(θ̂) i Ĉ = Math.Cos(θ̂), θ̂ = fl(DegToRad(vrijednost)), a a, b ∈ [g, a_max] (`CadConversion.cs:628–634`). Tvrdnja se **ne** daje za sve konačne parove.
  - **Svojstva D (uz P3a i P1):**
    - |x|, |y| ≤ a_max(1 + 2⁻⁵⁰), dakle nema preljeva;
    - |Ĉ| i |Ŝ| ne mogu oba biti mala, jer je Ŝ² + Ĉ² ≥ (1 − 2·2⁻⁵⁰)²;
    - zato je max(|x|, |y|) ≥ g·0,7, nema para (0, 0) i nema subnormalnih vrijednosti u većoj koordinati;
    - jedna koordinata smije biti ±0 ili subnormalna.
  - **Mjera pogreške: kružna udaljenost u radijanima,** d_∘(u, v) = min_k |u − v − 2πk|. Tvrdnja glasi: za svaki (y, x) ∈ D vrijedi d_∘(Math.Atan2(y, x), atan2(y, x)) ≤ 2⁻⁵⁰ i Math.Atan2(y, x) ∈ [−π, π]. Ovdje je atan2(y, x) točni kut vektora (x, y), uz konvenciju predznaka nule iz IEEE 754 / C99 (atan2(±0, x < 0) = ±π, atan2(±0, x > 0) = ±0).
  - **Grana:** kružna mjera namjerno ne razlikuje −π od +π. Kad je y = ±0 ili je y pogrešnog predznaka zbog P3a, rezultat može skočiti za 2π. Tvrdnja to dopušta jer se t koristi samo kroz `NormalizeAngle(end − start)`. Je li ta operacija neosjetljiva na skok od 2π, uključujući pravilo „raspon < `Tolerance.Angular` daje 2π" kad je raspon blizu 0 ili 2π, **nije dio P3b**. To pitanje pripada F2 i ostaje OTVORENO.
  - **Vrlo male i vrlo velike vrijednosti:** zbog svojstava D veća koordinata nije ni mala ni preljevna. Manja koordinata smije biti po volji mala; P3b je pokriva istom kružnom mjerom.
- **Jedinice polarnih granica (r2):** O3 ograničava |start| i |end| na ≤ 64π, a za polarne granice, koje su u stupnjevima, nije zapisano na što se ta granica odnosi. To je OTVORENO, zajedno s F1. Isto vrijedi za a_max: ono je ograničeno samo posredno, preko σ̂·max(a, b) ≤ 10⁶, pa za vrlo mali σ̂ nije omeđeno.
- **Novi nalaz F13 (r2, OTVORENO; r4: izvod je u §2.4, a procjena ispod ostaje radi sljedivosti):** N6 iz v3 (polarni put, A_max·4·10⁻¹⁵) ne uzima u obzir uvjetovanost pretvorbe θ → t.
  - Pogreška Ŝ od 2⁻⁵⁰ pomiče y za do a·2⁻⁵⁰. Kako je |∂t/∂y| ≤ 1/|(x, y)|, a |(x, y)| može biti blizu min(a, b), pogreška u t može biti reda (max(a, b)/min(a, b))·2⁻⁵⁰.
  - Za omjer osi 1000 i A_max = 10⁶ to je pomak krajnje točke reda 10⁻⁶ mm, što premašuje proračun δ_n ≤ 5·10⁻⁸.
  - N6 zato treba izvesti ponovno, uz izričitu ovisnost o omjeru osi, ili ograničiti podržani omjer. Ovo je procjena reda veličine, ne dokaz, i za sada se odnosi samo na implementacijsko jamstvo.
- **Pretpostavka:** nijedna. Upravo se ona ispituje.
- **Činjenice:**
  - .NET ne dokumentira točnost ovih funkcija.
  - Na x64 i ARM64 runtime ih prosljeđuje biblioteci platforme: UCRT na Windowsu, glibc ili musl na Linuxu. Rezultat zato ovisi o platformi i verziji te biblioteke.
  - Ispitivanje na 10⁶ argumenata (plan v3) je samo empirijski pokazatelj. Ne pokriva sve binary64 ulaze, pa nije dokaz.
- **Prihvaćanje u O1** znači da je P3 privremena uvjetna pretpostavka. To nije dokaz.
- **Što bi P3 zatvorilo** (prijedlozi, bez GO-a):
  - **(a)** Vlastite funkcije sin, cos i atan2 u binary64 s dokazanom granicom pogreške: svođenje argumenta s dovoljno bitova π, polinom s dokazanim ostatkom i analiza zaokruživanja. To je veći opseg posla.
  - **(b)** Za svaki izlaz izvoditi certifikaciju u produkciji. Prema izmjerenim vremenima prototipa (3–46 s po elipsi u Pythonu) to je preskupo.
  - **(c)** Zadržati uvjetno jamstvo i izričito ga tako navoditi.
- **Odluka vlasnika (2026-10-17):** zasad (c). Prvo treba utvrditi može li se ograda opravdati za konkretan ciljni runtime i platformu. Ako se ne može, jamstvo se ograničava na dokazano podržano okruženje ili se vlastite funkcije razmatraju kao zaseban projekt. Odabir funkcija `Math.*` nije dokaz P3.
- **Status: OTVORENO** (P3a i P3b).

### 2.2 P1: aritmetika IEEE 754 binary64 sa zaokruživanjem na najbliže

- **Činjenice:** ECMA-335 dopušta da se međurezultati s pomičnim zarezom drže u većoj preciznosti. RyuJIT na x64 i ARM64 u praksi koristi SSE2/AVX, odnosno NEON, u binary64, ali to nije normativno jamstvo standarda.
- **Status: OTVORENO** (pretpostavka o platformi, nije dokazana).

### 2.3 P2: bez automatskog spajanja u FMA

- **Izvod:** ako JIT ipak spoji a·b + c u FMA, umjesto dva zaokruživanja ostaje jedno. Standardne granice oblika γ_n·Σ|·|, koje broje zaokruživanja, tada ostaju valjane.
- **Granica primjenjivosti:** ovo vrijedi samo za granice tog oblika. Ne vrijedi za tvrdnje o simetriji ili predznaku međurezultata. Plan v2–v3 takve tvrdnje ne koristi, ali ni to nije provjereno korak po korak.
- **Status: OTVORENO** (uvjetno valjano, nije zapisano za svaku granicu N1–N7).

### 2.4 F13 — pogreška polarne pretvorbe θ → t (revizija r6)

r4 dodaje samo ovaj odjeljak. Zamjenjuje procjenu reda veličine iz r2 izvodom. Odjeljak se odnosi **isključivo na implementacijsko jamstvo**. Certifikator ga ne koristi: certifikator provjerava stvarni izlaz, a polarni način u njemu ionako još nije prototipiran (F1).

Razlikujem tri razine tvrdnji:

- **(I)** granica koja je dokazana uz izričite pretpostavke;
- **(II)** brojčane posljedice te granice;
- **(III)** što iz toga slijedi za proračun i odluke. Razina (III) nije dokaz.

**Kod koji se analizira** (`CadConversion.cs:628–634`, `MathUtil.cs:31`):

- θ̂ = fl(v · c), uz c = fl(π̂/180), gdje je π̂ = `Math.PI`;
- Ŝ = Math.Sin(θ̂) i Ĉ = Math.Cos(θ̂);
- y = fl(a·Ŝ) i x = fl(b·Ĉ);
- t̂ = Math.Atan2(y, x).

**Točna semantika** (§1, Ê): θ = v·π/180, točno. Pripadni parametar je t* ≡ atan2(a·sin θ, b·cos θ) (mod 2π).

**Oznake:** A = max(a, b), B = min(a, b), ρ = A/B ≥ 1, E(t) = (a·cos t, b·sin t), u = 2⁻⁵³. Kružna udaljenost je d_∘(α, β) = min_k |α − β − 2πk|.

**Revizija r5** (prema pregledu vlasnika od 2026-10-17):

- popravljena je tablica najvećeg ρ; sada je konzervativna i računa se zaokruživanjem prema dolje;
- izričito je definiran predstavnik kuta θ′ i neprekinuto podizanje T̃;
- opseg teorema odvojen je od brojčanih scenarija.

#### (I) Izvod

**Pretpostavke teorema (I):**

- P1;
- P3a (za θ̂, dakle uz |θ̂| ≤ 72π);
- P3b (za par (y, x) iz domene D).

Teorem **ne** pretpostavlja H-θ. Pretpostavka |θ| ≤ 2π koristi se tek u brojčanom scenariju (II-1).

**Definicija F13-0 (neprekinuto podizanje).** Neka je T̃: ℝ → ℝ jedinstvena neprekinuta funkcija s T̃(0) = 0 i (cos T̃(θ), sin T̃(θ)) = (a·cos θ, b·sin θ)/|(a·cos θ, b·sin θ)| za svaki θ. Postoji jer je vektor (a·cos θ, b·sin θ) ≠ 0, neprekinut i glatk; T̃ je njegov kut podignut na ℝ. Tada vrijedi:

- T̃(θ) ≡ atan2(a·sin θ, b·cos θ) (mod 2π) za svaki θ;
- T̃(θ + 2π) = T̃(θ) + 2π;
- P(θ) := E(T̃(θ)) je točka elipse na zraci pod kutom θ, ali **samo kao točka**: P ne ovisi o izboru predstavnika, jer je E 2π-periodična.

Funkcija atan2 iz koda nije neprekinuta (grana na negativnoj osi x). Dokaz zato radi s T̃, a veza s izračunatim t̂ ostvaruje se samo kroz d_∘ i periodičnost funkcije E.

**Lema F13-1 (derivacija T̃).** T̃ je glatka i vrijedi T̃′(θ) = ab/(a²·sin²θ + b²·cos²θ) ∈ [B/A, A/B] za svaki θ.

*Dokaz:* deriviranjem kuta glatkog vektora (lokalno je T̃ = atan2 + konstanta, pa derivacija ne ovisi o grani). Nazivnik je konveksna kombinacija od a² i b², pa leži u [B², A²]. ∎

**Lema F13-2 (Lipschitz).**

- |E′(t)| = (a²·sin²t + b²·cos²t)^{1/2} ≤ A za svaki t ∈ ℝ.
- |P′(θ)| = |E′(T̃(θ))|·T̃′(θ) ≤ A²/B za svaki θ ∈ ℝ.
- Za realne θ₁, θ₂ prema teoremu o srednjoj vrijednosti vrijedi |P(θ₁) − P(θ₂)| ≤ (A²/B)·|θ₁ − θ₂|, a duljina dijela krivulje P([θ₁, θ₂]) je ≤ (A²/B)·|θ₁ − θ₂|.
- Za realne t₁, t₂ vrijedi isto s konstantom A.

Granice su globalne, pa nema članova drugog reda. ∎

**Lema F13-3 (pogreška ulaznog kuta).** Uz P1 je c = (π/180)(1 + e_c), gdje je |e_c| ≤ |π̂ − π|/π + u·(1 + |π̂ − π|/π), a θ̂ = v·c·(1 + e) uz |e| ≤ u. Oba broja, θ i θ̂, su realni brojevi bez predstavnika, pa je razlika jednoznačna: |θ̂ − θ| ≤ |θ|·r_θ, uz r_θ := (1 + e_c)(1 + u) − 1 < 2,611·10⁻¹⁶.

Za dokaz su dovoljne gornje granice |π̂ − π| < 1,3·10⁻¹⁶ i u = 2⁻⁵³. Vrijednosti |π̂ − π|/π ≈ 3,90·10⁻¹⁷ i r_θ ≈ 2,6103·10⁻¹⁶ izračunate su u mpmath (40 znamenaka). ∎

**Lema F13-4 (pogreška smjera i predstavnik θ′).**

1. (r8, pregledano 2026-10-23.) Model množenja s podljevom (P1): x = fl(b·Ĉ) = b·Ĉ·(1 + ε₁) + η₁ i y = fl(a·Ŝ) = a·Ŝ·(1 + ε₂) + η₂, uz |εᵢ| ≤ u, |ηᵢ| ≤ 2⁻¹⁰⁷⁵ i εᵢ·ηᵢ = 0 (obrazloženje i razvrstavanje slučajeva po točnom umnošku: blok „F13-4 — r8“ niže). Definiraju se C′ := x/b i S′ := y/a, dakle C′ = Ĉ(1 + ε₁) + η₁/b i S′ = Ŝ(1 + ε₂) + η₂/a, i vrijedi x = b·C′, y = a·S′.
2. (r8.) Prema domeni D je a, b ≥ g = 10⁻⁶ mm, pa je |η₁/b|, |η₂/a| ≤ 2⁻¹⁰⁷⁵/g. Uz P3a je |C′ − cos θ̂| ≤ 2⁻⁵⁰ + u·(1 + 2⁻⁵⁰) + 2⁻¹⁰⁷⁵/g =: e₁, i isto za S′. Vektor (C′, S′) je zato udaljen najviše e = √2·e₁ od jediničnog vektora w = (cos θ̂, sin θ̂), pri čemu je e < 1. (Konstanta δ_dir u točki 3 ostaje 1,4131·10⁻¹⁵: dodatni član je ≈ 2,47·10⁻³¹⁸, vidi niže.)
3. **Predstavnik (r5).** Neka je Δ ∈ (−π, π] predznačeni kut od w do (C′, S′). Definiram θ′ := θ̂ + Δ ∈ ℝ. To je predstavnik kuta vektora (C′, S′) najbliži θ̂, pa je |θ′ − θ̂| = d_∘(kut(C′, S′), θ̂). Za vektor w + δ, |δ| ≤ e < 1, kut prema w je najviše arcsin(e), pa je |θ′ − θ̂| ≤ arcsin(e) ≤ arcsin(e/(1 − e)) =: δ_dir < 1,4131·10⁻¹⁵.
4. Vrijedi (C′, S′) = |(C′, S′)|·(cos θ′, sin θ′), pa je (x, y) = |(C′, S′)|·(b·cos θ′, a·sin θ′). Zato je atan2(y, x) ≡ T̃(θ′) (mod 2π). ∎

**F13-4 — r8, PREGLEDAN 2026-10-23 (prijedlog upisan GO 2026-10-18; pregled: `artifacts/c6/r8/r8-pregled.md`). „Pregledan“ ne znači „dokazan“ ni „odobren za implementaciju“.**

*Nalaz pregleda.* Točka 1 koristi relativni model fl(b·Ĉ) = b·Ĉ·(1 + ε₁), |ε₁| ≤ u. Taj model ne vrijedi kad je umnožak
subnormalan, a domena D (P3b) dopušta da jedna koordinata bude ±0 ili subnormalna. P3a je apsolutna granica i nije
izvor problema; problem je samo množenje s b, odnosno s a.

*Predloženi ispravak točaka 1 i 2* (točke 3 i 4 i iskaz Teorema F13 ostaju isti):

1. Model množenja s podljevom (P1): x = fl(b·Ĉ) = b·Ĉ·(1 + ε₁) + η₁ i y = fl(a·Ŝ) = a·Ŝ·(1 + ε₂) + η₂, uz |εᵢ| ≤ u,
   |ηᵢ| ≤ 2⁻¹⁰⁷⁵ i εᵢ·ηᵢ = 0. Definiraju se C′ := x/b i S′ := y/a, dakle C′ = Ĉ(1 + ε₁) + η₁/b i
   S′ = Ŝ(1 + ε₂) + η₂/a, i vrijedi (x, y) = (b·C′, a·S′) kao i prije.
   *Izvor modela.* Model nije dodatna pretpostavka, nego posljedica P1 (IEEE 754 binary64, zaokruživanje na najbliže,
   ties-to-even) pod uvjetima: (i) operandi su konačni, (ii) točni umnožak z ne prelijeva. Slučajevi su razvrstani po
   **točnom** umnošku z (prije zaokruživanja), pa se ne preklapaju i nemaju prazninu:
   - **|z| ≥ 2⁻¹⁰²²** (normalni raspon): rezultat fl(z) je normalan i fl(z) = z(1 + ε), |ε| ≤ u, η = 0 (**relativni model**);
   - **|z| < 2⁻¹⁰²²**: fl(z) = z + η, |η| ≤ 2⁻¹⁰⁷⁵, ε = 0 (**apsolutni model**). Obrazloženje (dovoljno je |z|, jer je
     RN simetrično): skup binary64 brojeva u [0, 2⁻¹⁰²²] je točno {k·2⁻¹⁰⁷⁴ : k = 0, 1, …, 2⁵²} — nula, svi pozitivni
     subnormalni brojevi i **najmanji normalni broj 2⁻¹⁰²² = 2⁵²·2⁻¹⁰⁷⁴**. Za 0 ≤ |z| < 2⁻¹⁰²² oba susjedna binary64
     broja od |z| pripadaju tom skupu i razmaknuta su za točno 2⁻¹⁰⁷⁴ (gornji susjed je najviše 2⁻¹⁰²²). Zaokruživanje
     na najbliže bira jednog od njih, pa je |fl(z) − z| ≤ 2⁻¹⁰⁷⁴/2 = 2⁻¹⁰⁷⁵ — i onda kad je izabrani susjed 2⁻¹⁰²²
     (normalan rezultat), i za izjednačenje (ties-to-even mijenja samo izbor, ne granicu).

   *Posljedica po rezultatu:* subnormalan rezultat ili nula mogu nastati samo iz |z| < 2⁻¹⁰²², pa za njih uvijek vrijedi
   apsolutni model. Normalan rezultat nastaje iz |z| ≥ 2⁻¹⁰²² (relativni model) ili, na samoj granici, iz |z| < 2⁻¹⁰²²
   koji se zaokruži na 2⁻¹⁰²²; tada vrijedi **apsolutni** model (|η| ≤ 2⁻¹⁰⁷⁵, ε = 0). Razvrstavanje samo po rezultatu
   uz |ε| ≤ u ne bi bilo točno na toj granici: npr. z = 2⁻¹⁰²² − 2⁻¹⁰⁷⁵ zaokružuje se (ties-to-even) na 2⁻¹⁰²² s
   relativnom pogreškom u/(1 − u) > u. Uvjet ε·η = 0 izražava da se za svaki umnožak koristi točno jedan od dva modela
   (Higham, *Accuracy and Stability of Numerical Algorithms*, 2. izd., §2.1–2.2). *Primjena:* b, Ĉ, a i Ŝ su konačni (b, a ∈ [g, a_max]; |Ĉ|, |Ŝ| ≤ 1 + 2⁻⁵⁰
   po P3a), a |b·Ĉ|, |a·Ŝ| ≤ a_max·(1 + 2⁻⁵⁰), dakle bez preljeva (svojstvo domene D, P3b).
2. Prema domeni D je a, b ≥ g = 10⁻⁶ mm, pa je |η₁/b|, |η₂/a| ≤ 2⁻¹⁰⁷⁵/g ≈ 2,4703·10⁻³¹⁸ < 3·10⁻³¹⁸. Uz P3a slijedi
   |C′ − cos θ̂| ≤ 2⁻⁵⁰ + u·(1 + 2⁻⁵⁰) + 2⁻¹⁰⁷⁵/g =: e₁, i isto za S′.

*Kutna ograda (geometrijski izvod, za točku 3).* Neka je w jedinični vektor i |δ| ≤ e < 1. Tada:
(a) w·(w + δ) ≥ 1 − |δ| ≥ 1 − e > 0, pa je kut ∠(w, w + δ) manji od π/2; (b) |w + δ| ≥ 1 − e; (c)
sin ∠(w, w + δ) = |w × (w + δ)|/|w + δ| = |w × δ|/|w + δ| ≤ e/(1 − e). (d) Za primjenu arcsin potreban je uvjet
e/(1 − e) ≤ 1; njega daje brojčana provjera niže: e/(1 − e) < X (korak 3) i X ≤ 1/2 (korak 4), dakle
e/(1 − e) < 1/2 ≤ 1. Iz (a), (c) i (d), uz monotonost arcsin na [0, 1] i sin na [0, π/2], slijedi
∠(w, w + δ) ≤ arcsin(e/(1 − e)). Ograda je konzervativna (koristi donju granicu norme), ali valjana.

*Brojčana nejednakost δ_dir < 1,4131·10⁻¹⁵ — provjera konkretnih racionalnih nejednakosti.* Sve veličine su točni
racionalni brojevi; nijedna nejednakost ne ovisi o zaokruživanju:

1. e₁ = 2⁻⁵⁰ + 2⁻⁵³·(1 + 2⁻⁵⁰) + 2⁻¹⁰⁷⁵·10⁶ (točno; član 2⁻¹⁰⁷⁵/g uključen).
2. s := 141421356237309505/10¹⁷ (= 1,41421356237309505, točan decimalni racionalni broj); provjera: s² > 2, dakle
   √2 < s i e = √2·e₁ < E := s·e₁.
3. Provjera: E < 1. Neka je X := E/(1 − E). Funkcija t ↦ t/(1 − t) je rastuća na [0, 1), pa je e/(1 − e) < X.
4. Provjera: X ≤ 1/2. Za 0 ≤ X ≤ 1/2 vrijedi arcsin X ≤ X + X³. Obrazloženje: za 0 < X ≤ 1 red
   arcsin X = X + Σ_{k≥1} c_k X^{2k+1} konvergira, uz c_k > 0 (c₁ = 1/6). Zato je za X > 0 funkcija
   h(X) := (arcsin X − X)/X³ = Σ_{k≥1} c_k X^{2k−2} rastuća (zbroj nenegativnih potencija s pozitivnim koeficijentima),
   a u nuli se tumači limesom h(0⁺) = c₁ = 1/6. Za 0 < X ≤ 1/2 je stoga h(X) ≤ h(1/2) = 8·(π/6 − 1/2). Uz racionalnu
   ogradu π < 355/113 vrijedi 8·(π/6 − 1/2) < 8·(355/678 − 1/2) = 8·16/678 = 64/339 < 19/100 < 1, tj.
   arcsin X ≤ X + 0,19·X³ ≤ X + X³; za X = 0 nejednakost vrijedi trivijalno (jednakost 0 = 0).
5. Provjera: X + X³ < 14131/10¹⁹. Iz 3–5 i monotonosti arcsin slijedi δ_dir = arcsin(e/(1 − e)) < arcsin X ≤ X + X³ <
   1,4131·10⁻¹⁵.

Rezultat provjera 2–5 (točna racionalna aritmetika, Python `fractions.Fraction`, 2026-10-18): s² > 2 — istina;
E < 1 — istina; X ≤ 1/2 — istina; X + X³ < 14131/10¹⁹ — istina, s razlikom ≈ 1,6787·10⁻²⁰. Alat samo izvodi
navedene usporedbe racionalnih brojeva; logika dokaza je u koracima 1–5. (Ranija provjera u mpmath-u pri 300 bita nije
razlučivala član 2⁻¹⁰⁷⁵/g; pri 4000 bita daje isti zaključak — zamijenjena je ovim racionalnim zapisom. Rezerva je
≈ 1,7·10⁻²⁰, ne ≈ 2·10⁻¹⁹ kako je ranije navedeno u raspravi.)

*Status:* pregledan (2026-10-23): racionalne nejednakosti 2–5 ponovno provjerene u točnoj aritmetici (rezerva ≈ 1,6787·10⁻²⁰
potvrđena), model množenja s podljevom provjeren na 164 103 množenja (nikad iznad 2⁻¹⁰⁷⁵), greška nije nađena; točke 1–2 leme F13-4
ažurirane prema r8, točke 3–4 i iskaz Teorema F13 nepromijenjeni. Pregled ne zatvara F13: P3 (uključujući raspon |θ̂| ≤ 72π i Atan2),
(L1), (L2), F2 i H-θ ostaju OTVORENO. Common v6 / certifikator C6 ostaje NO-GO; kod, tolerancije i verzije se ne mijenjaju.

**Teorem F13 (pomak krajnje točke).** Uz P1, P3a i P3b, za izračunati t̂ = Math.Atan2(y, x) vrijedi:

1. d_∘(t̂, T̃(θ′)) ≤ 2⁻⁵⁰ (P3b i F13-4, točka 4). Neka je t′ ∈ ℝ predstavnik broja t̂ najbliži T̃(θ′); tada je |t′ − T̃(θ′)| ≤ 2⁻⁵⁰ i E(t′) = E(t̂).
2. |θ′ − θ| ≤ |θ′ − θ̂| + |θ̂ − θ| ≤ δ_dir + |θ|·r_θ. Sve tri veličine su realni brojevi, a θ′ je predstavnik iz F13-4, točka 3.
3. Vrijedi E(t*) = P(θ) = E(T̃(θ)). Duljina dijela elipse između t* i t̂, mjerena po neprekinutim predstavnicima T̃(θ) i t′, nije veća od duljine P([θ, θ′]) plus duljina E([T̃(θ′), t′]), dakle

   ℓ ≤ (A²/B)·(δ_dir + |θ|·r_θ) + A·2⁻⁵⁰.

   Posebno je |E(t̂) − E(t*)| ≤ ℓ. ∎

**Lema F13-5 (luk s pomaknutim krajevima).**

- *Tvrdnja:* neka su Γ = E([τ₀, τ₁]) i Γ′ = E([τ₀′, τ₁′]) lukovi iste krivulje, zadani realnim intervalima koji se preklapaju. Tada je d_H(Γ, Γ′) ≤ max(ℓ₀, ℓ₁), gdje je ℓ_k duljina E([τ_k, τ_k′]).
- *Dokaz:* točka koja leži u jednom luku, a ne u drugom, leži na jednom od krajnjih dijelova. Njezina udaljenost do zajedničkog kraja nije veća od duljine tog dijela. ∎

**Primjena.** Neka su τ₀ = T̃(θ₀) i τ₁ = T̃(θ₁) neprekinuti predstavnici točnih krajeva. Neka su τ₀′ = t₀′ i τ₁′ = t₁′ predstavnici izračunatih krajeva iz točke 1 teorema F13, tako da je |τ_k′ − τ_k| ≤ δ_k := ρ·(δ_dir + |θ_k|·r_θ) + 2⁻⁵⁰ (F13-1 i točke 1–2).

**Uvjet (L) (r6: proširen, opcija 2 iz pregleda vlasnika).** (L) je konjunkcija dvaju uvjeta:

- **(L1) Podizanje.** Luk koji kod stvarno uzorkuje je E([τ₀′, τ₁′]), tj. početni parametar je ≡ τ₀′ (mod 2π), a raspon iz `NormalizeAngle(t̂₁ − t̂₀)`, uključujući pravilo `Tolerance.Angular`, jednak je τ₁′ − τ₀′. Točni luk je E([τ₀, τ₁]) s τ₁ − τ₀ = Φ_par ∈ (0, 2π], gdje je Φ_par parametarski raspon točne semantike.
- **(L2) Preklapanje.** Realni intervali [τ₀, τ₁] i [τ₀′, τ₁′] se preklapaju: max(τ₀, τ₀′) ≤ min(τ₁, τ₁′).

**Lema F13-6 (dovoljan uvjet za L2).** Ako vrijedi (L1) i τ₁ − τ₀ ≥ δ₀ + δ₁, onda vrijedi (L2).

*Dokaz:* max(τ₀, τ₀′) ≤ τ₀ + δ₀ ≤ τ₁ − δ₁ ≤ min(τ₁, τ₁′). ∎

Dakle (L2) slijedi iz (L1) za svaki luk čiji točni parametarski raspon nije manji od δ₀ + δ₁. Uz (II-1) to iznosi ≤ 2·(ρ·k₁ + k₂), npr. ≤ 6,2·10⁻¹² rad za ρ = 1000. Lukovi kraći od toga, kao i svi slučajevi u kojima (L1) ne vrijedi (skok grane, raspon blizu 0 ili 2π, `Tolerance.Angular`), pripadaju F2.

**Zaključak primjene.** Uz (L1) i (L2), lema F13-5 primijenjena na [τ₀, τ₁] i [τ₀′, τ₁′], zajedno s točkom 3 teorema F13 za duljine krajnjih dijelova, daje u svijetu (množenjem sa σ = ‖M̂‖₂):

**δ_N6 := d_H(Ê(izračunati luk), Ê) ≤ σA·[ 2⁻⁵⁰ + ρ·(|θ_k|·r_θ + δ_dir) ], uz max po k ∈ {0, 1}.**

- (L1) i (L2) **nisu** dio ovog teorema, nego njegove pretpostavke. Kod ih zasad ne provjerava. Ako se zahtijeva da kod odbije ulaz kad uvjet nije dokaziv, to je dio odluke o F2 i (III-a), bez GO-a za kod.
- **Status (I): DOKAZANO uvjetno**, uz P1, P3a, P3b, (L1) i (L2). P3 i F2 su OTVORENO.

#### (II) Brojčani scenariji (nisu dio teorema; svaki ima svoju pretpostavku o rasponu)

Formula iz (I) vrijedi za svaki θ za koji P3a pokriva θ̂, tj. |θ̂| ≤ 72π. Koliki je stvarni raspon polarnih kutova iz netDxf-a nije utvrđeno; to je **H-θ, OTVORENO**, uz O3 i F1. Scenariji ispod su procjene **pod navedenom pretpostavkom o rasponu**, a ne posljedice teorema za stvarne ulaze.

- **(II-1) Pretpostavka |θ| ≤ 2π.** |θ|·r_θ + δ_dir < 2π·2,611·10⁻¹⁶ + 1,4131·10⁻¹⁵ < 3,054·10⁻¹⁵ < **k₁ := 3,06·10⁻¹⁵**. Uz k₂ := 8,9·10⁻¹⁶ ≥ 2⁻⁵⁰ dobiva se δ_N6 ≤ σA·(ρ·k₁ + k₂). Za ρ = 1 i σA = 10⁶ to je ≤ 3,95·10⁻⁹ mm, što odgovara N6 iz v3. **v3 je dakle točan samo za ρ ≈ 1.**
- **(II-2) Pretpostavka |θ| ≤ 4π.** Isti izraz daje < 4,7·10⁻¹⁵ umjesto k₁. P3a pokriva ovaj raspon.
- **(II-3) Pretpostavka |θ| ≤ 72π·(1 − 10⁻¹⁵).** Isti izraz daje < 6,1·10⁻¹⁴ umjesto k₁. Margina osigurava |θ̂| ≤ 72π, pa P3a još pokriva ovaj raspon. Za veće |θ| P3a, kako je sada zadan, ne vrijedi.

**Najveći dopušteni ρ (r5, konzervativno)**, uz (II-1): ρ_max = ⌊((R/σA) − k₂)/k₁⌋, gdje se k₁ i k₂ uzimaju kao gore (zaokruženi naviše), a rezultat se zaokružuje **prema dolje**. Izračunato točnim racionalnim brojevima:

| σA (mm) | R = 1,9·10⁻⁸ (raspodjela iz v3) | R = 0,96·10⁻⁶ (cijela preostala rezerva) |
|---|---|---|
| 10⁶ | ρ ≤ 5 (točno 5,918…) | ρ ≤ 313 (točno 313,43…) |
| 10⁵ | ρ ≤ 61 (61,80…) | ρ ≤ 3 136 (3 136,96…) |
| 10⁴ | ρ ≤ 620 (620,62…) | ρ ≤ 31 372 (31 372,25…) |
| 10³ | ρ ≤ 6 208 (6 208,85…) | ρ ≤ 313 725 (313 725,19…) |

(r4 je imao 314, 3 144, 31 442 i 314 428 u desnom stupcu te 62, 622 i 6 222 u lijevom. Te vrijednosti nisu bile konzervativne: izračunate su s neokruženim konstantama i zaokružene naviše. Hvala na nalazu.)

- **Primjer iz testnog plana v1** (ρ = 1000, a = 20 000, σ = 1), uz (II-1): δ_N6 ≤ 2·10⁴·(1000·k₁ + k₂) < 6,13·10⁻⁸ mm. To je iznad raspodjele iz v3, a unutar cijele rezerve.
- **Rezerva R = 0,96·10⁻⁶** zaokružena je prema dolje od 2·10⁻⁶ − g·(1 + 3u) − 3,3·10⁻¹² − 3,08·10⁻⁸ ≈ 0,9691·10⁻⁶. Ostali N (≈ 3,08·10⁻⁸ prema v3) su i sami OTVORENO, pa je R uvjetan.

#### (III) Što slijedi (nije dokaz; odluke su vlasnikove)

1. **N6 iz v3 je netočan za ρ ≫ 1.** Uz (II-1) i raspodjelu iz v3 vrijedi samo za ρ ≤ 5 pri σA = 10⁶.
2. **Uvjetovanost je svojstvo problema, a ne algoritma.** T̃′ doseže A/B, pa svaka binary64 pretvorba θ → t s relativnom pogreškom reda u u θ daje pomak reda ρ·A·u.
3. **Mogućnosti za zatvaranje F13** (za odluku, bez GO-a za kod):
   - **(a) Zaštita prije uzorkovanja:** provjera σ̂·A·(ρ·k₁ + k₂) ≤ R_dop, inače `DEGENERATE_ENTITY` s razlogom. Prije toga treba precizirati: (i) koji k₁ vrijedi, što ovisi o H-θ; (ii) R_dop; (iii) konzervativno računanje same provjere u binary64, uz rezervu za njezino zaokruživanje i za σ̂ ≠ σ.
   - **(b) Preraspodjela rezerve** unutar ε = tol − 2·10⁻⁶, kao zasebna odluka uz C6-d. Smije se osloniti samo na ispravljenu tablicu (r5).
   - **(c) Veća preciznost samo za pretvorbu krajeva:** promjena koda, zaseban opseg.
4. **Nijedna mogućnost sama ne zatvara F2, H-θ, (L1), (L2) ni N1–N5 i N7.** Uvjet C6-d nije ispunjen.

- **Status F13 (r6):**
  - (I) DOKAZANO uvjetno, uz P1, P3a, P3b, (L1) i (L2); **vlasnik je prihvatio matematički dio (2026-10-17, r6)**, kao i F13-6 kao dovoljan uvjet za preklapanje;
  - (II) scenariji, izračunati konzervativno; vlasnik ih je prihvatio kao uvjetne posljedice formule, a ne kao dokaz da stvarni ulazi ispunjavaju pretpostavke;
  - H-θ, (L1), (L2) i F2 su **OTVORENO**; za (L2) postoji dovoljan uvjet F13-6;
  - (III) čeka odluku vlasnika;
  - F13 ostaje **OTVORENO**.

---

## 3. Pitanje 2 — leme S, V, K1, K2 i teoremi E, P, H

### 3.1 Lema S (skalarna interpolacija)

**Tvrdnja.** Neka je f: [p, q] → ℝ dvaput derivabilna, f(p) = f(q) = 0 i |f″| ≤ B na (p, q). Tada za svaki s* ∈ [p, q] vrijedi

|f(s*)| ≤ B·(s* − p)(q − s*)/2 ≤ B·(q − p)²/8.

**Dokaz.**

1. Za s* ∈ {p, q} tvrdnja je trivijalna. Neka je zato s* ∈ (p, q).
2. Odaberem c tako da g(s) = f(s) − c·(s − p)(s − q) zadovoljava g(s*) = 0. To je moguće jer je (s* − p)(s* − q) ≠ 0.
3. g ima nultočke p < s* < q. Prema Rolleovu teoremu g′ ima nultočke ξ₁ ∈ (p, s*) i ξ₂ ∈ (s*, q).
4. Ponovno prema Rolleu postoji ξ ∈ (ξ₁, ξ₂) s g″(ξ) = 0, odnosno f″(ξ) = 2c.
5. Slijedi |f(s*)| = |c|·(s* − p)(q − s*) ≤ (B/2)·(s* − p)(q − s*).
6. Na kraju, (s* − p)(q − s*) ≤ (q − p)²/4 (AM-GM). ∎

- **Pretpostavke:** f je dvaput derivabilna i |f″| ≤ B na otvorenom intervalu.
- **Status: DOKAZANO.**

### 3.2 Lema V (vektorska)

**Tvrdnja.** Neka je e: [p, q] → ℝ² dvaput derivabilna i |e″| ≤ B. Tada za svaki s* ∈ [p, q] vrijedi

|e(s*)| ≤ max(|e(p)|, |e(q)|) + B·(q − p)²/8.

**Dokaz.** Ako je p = q, tvrdnja je trivijalna: |e(s*)| = |e(p)| = max(|e(p)|, |e(q)|). U nastavku pretpostavljam p < q (r7).

1. Neka je L(s) = e(p) + (s − p)/(q − p)·(e(q) − e(p)) i r = e − L. Tada je r(p) = r(q) = 0, a r″ = e″ jer je L″ = 0.
2. L(s*) je konveksna kombinacija vektora e(p) i e(q). Norma je konveksna, pa je |L(s*)| ≤ max(|e(p)|, |e(q)|).
3. Fiksiram s*. Ako je r(s*) = 0, tvrdnja vrijedi. Inače uzmem konstantan vektor w = r(s*)/|r(s*)| i definiram f(s) = ⟨r(s), w⟩.
4. f je dvaput derivabilna, f(p) = f(q) = 0, a |f″| = |⟨e″, w⟩| ≤ |e″| ≤ B (Cauchy–Schwarz, |w| = 1).
5. Lema S daje |r(s*)| = f(s*) ≤ B·(q − p)²/8.
6. Na kraju, |e(s*)| ≤ |L(s*)| + |r(s*)|. ∎

- **Status: DOKAZANO.**

### 3.3 Lema K1 i pripadnost karti

**Tvrdnje.**

- (a) cos β′ = (1 − σ*²)/(1 + σ*²) = 2059/2941.
- (b) β′ > π/4.
- (c) Neka je (c, s) jedinični vektor s kutom ψ ∈ (−π, π]. Tada vrijedi |ψ| ≤ β′ ⇔ c ≥ cos β′, a za |ψ| < π vrijedi tan(ψ/2) = s/(1 + c).
- (d) Ishodi pripadnosti za intervalnu enkloziju vektora (c, s):
  - lo(c) ≥ cos β′ dokazuje UNUTRA;
  - hi(c) < cos β′ dokazuje VANI;
  - inače je ishod NEODLUČIVO i ne dokazuje ništa.

**Dokaz.**

- **(a)** Vrijedi cos(2·arctan σ) = (1 − σ²)/(1 + σ²). Za σ = 21/50 dobiva se (1 − 441/2500)/(1 + 441/2500) = 2059/2941.
- **(b)** Tvrdnja je ekvivalentna s cos β′ < √2/2, odnosno 2·2059² < 2941², što je 8 478 962 < 8 649 481. To je točna cjelobrojna nejednakost; ekvivalencija vrijedi jer je cos padajuća na [0, π].
- **(c)** cos je parna i strogo padajuća na [0, π]. Formula za tan(ψ/2) je poznata identiteta polovičnog kuta.
- **(d)** Točni c leži u enkloziji, pa iz lo(c) ≥ cos β′ slijedi c ≥ cos β′, a iz hi(c) < cos β′ slijedi c < cos β′. ∎

**Brojčane posljedice:**

- β′ ≈ 0,79526;
- π/2 − β′ ≈ 0,7755 > 0;
- π − 2β′ ≈ 1,551 > 0;
- rezerva cos(π/4) − cos β′ ≈ 0,00700.

Brojčane vrijednosti služe samo kao orijentacija. U dokazima se koriste tri nejednakosti (r7):

- β′ > π/4, iz K1(b). To je točna cjelobrojna nejednakost i **ne** slijedi iz σ* < 1. Koristi se u K2-E (§3.4, korak 2, preklapanje susjednih karata).
- β′ < π/2, iz σ* < 1, jer je β′ = 2·arctan σ* < 2·arctan 1 = π/2.
- 2β′ < π, kao posljedica prethodne.

- **Status: DOKAZANO.**

### 3.4 Odabir karte jΦ i lema K2 (pokrivanje) — revizija r3

r3 je revizija samo ovog odjeljka, prema trećem pregledu vlasnika od 2026-10-17. Prijašnji dokaz K2 (r0–r2) zamijenjen je u cijelosti. Tvrdnje T1–T3 i A4 su zadržane i precizirane.

**Ključno razlikovanje.** Dvije obitelji komada imaju **različite** zahtjeve:

| Obitelj | Koristi je | Zahtjev za teorem H | Smije li komad izostati? |
|---|---|---|---|
| **E-komadi** (smjer elipsa → P̂) | teorem E | njihove slike moraju **pokrivati** cijeli luk [0, Φ] (nadskup je dopušten) | ne; dokazano je da nikad ne izostaju (K2-E) |
| **P-komadi** (smjer P̂ → elipsa) | teorem P | njihove slike moraju biti **podskup** luka [0, Φ]; pokrivanje luka **nije** potrebno | da; izostanak samo smanjuje izbor kandidata s |

P-komadi i E-komadi se zato **ne spajaju** u jedno pokrivanje. Pokrivanje luka traži se samo od E-komada.

Zašto P-komadi ne moraju pokrivati luk: teorem H u smjeru P̂ → elipsa traži da za **svaku točku P̂** postoji neka točka luka udaljena najviše tol. Teorem P to dokazuje s bilo kojim s iz bilo kojeg P-komada. Pokrivanje se pritom traži za parametar λ ∈ [0, 1] svake duljine P̂ (`certify`), a ne za luk.

**Pretpostavke** (sve se u certifikatoru provjeravaju točno, `choose_chart`):

- **(A1) UNUTRA za jΦ.** Neka je (c, s) = J^{−jΦ}·(Ĉ_Φ, Ŝ_Φ) izračunata enklozija relativnog vektora, gdje su Ĉ_Φ i Ŝ_Φ enklozije cos Φ i sin Φ. UNUTRA je **definirano** uvjetom na samu enkloziju: lo(c) ≥ 2059/2941 (K1(d); `membership`, redak 163: `cx.flo() >= COS_BETA`).
  - Za jΦ ∈ {1, 2, 3} uvjet se provjerava na c = `rel(jΦ, …)[0]`.
  - Za jΦ ∈ {0, 4} provjerava se na c = Ĉ_Φ, jer je J⁰ = J⁴ = I. Uz to vrijedi lo(Ŝ_Φ) > 0 za kartu 0, odnosno hi(Ŝ_Φ) < 0 za kartu 4.
  - Isti (c, s) koriste se i za s_Φ (`rel(jphi, …)`, redak 197). `rel` mijenja samo mjesta i predznake, što je točno, pa je enklozija ista kao pri klasifikaciji.
- **(A2) VANI za jΦ − 1** (za jΦ ≥ 1), na isti način. Za jΦ − 1 = 0 to je VANI područja 0/4.
- **(A3) Puna elipsa:** jΦ = 4 i s_Φ = [0, 0] točno (redak 172).
- **(A4)** −½ ≤ lo(s_Φ) i hi(s_Φ) ≤ ½, inače NEDOKAZANO (redak 199).

**Pomoćne činjenice.**

- **(R1)** A_j(s) = jπ/2 + 2·arctan s definirana je i strogo rastuća na ℝ. Vrijedi J^j·u(s) = w(A_j(s)), pa je γ_j(s) = γ(A_j(s)) točka elipse za svaki realni s. Posebno je A_j(±σ*) = jπ/2 ± β′ i A_j(0) = jπ/2.
- **(R2)** B̄ vrijedi za svaki realni s (§4).
- **(K1)** β′ > π/4 i β′ < π/2.

**T1 (točni kraj; r3, pojašnjenje vlasnikova pitanja).** Neka vrijedi (A1). Tada točni s_Φ := sin ψ/(1 + cos ψ), uz ψ = Φ − jΦπ/2, leži u [lo(s_Φ), hi(s_Φ)] i vrijedi A_{jΦ}(s_Φ) = Φ.

*Dokaz:*

1. **lo(c) ≥ 2059/2941 nije posljedica, nego definicija** UNUTRA na izračunatoj enkloziji (A1). Iz nje se izvodi tvrdnja o točnoj vrijednosti, a ne obratno: točni cos ψ leži u c, pa je cos ψ ≥ lo(c) ≥ cos β′. Prema K1(c) slijedi |ψ| ≤ β′, gdje je ψ predstavnik u (−π, π].
2. Na cijeloj enkloziji vrijedi 1 + c ≥ 1 + 2059/2941 > 1,7 > 0, pa je intervalno dijeljenje definirano. Inkluzija (§5.1) daje s_Φ ∈ s/(1 + c).
3. Iz s_Φ = tan(ψ/2) i |ψ/2| < π/2 slijedi 2·arctan s_Φ = ψ, odnosno A_{jΦ}(s_Φ) = Φ.
4. Puna elipsa: s_Φ = 0 i A_4(0) = 2π = Φ. ∎

**Činjenica F.** Iz T1, |ψ| ≤ β′, slijedi jΦπ/2 − β′ ≤ Φ ≤ jΦπ/2 + β′.

**Definicija komada** (točno prema `pieces`, retci 204–214). Za j = 0, …, jΦ:

| Komad | Lijevi kraj L_j | Desni kraj E: R_j^E | Desni kraj P: R_j^P | Uključen ako |
|---|---|---|---|---|
| j = 0 < jΦ | 0 | σ* | σ* | uvijek (σ* ≥ 0) |
| 1 ≤ j < jΦ | −σ* | σ* | σ* | uvijek |
| j = jΦ = 0 | 0 | hi(s_Φ) | min(lo(s_Φ), σ*) | R ≥ L |
| j = jΦ ≥ 1 | −σ* | hi(s_Φ) | min(lo(s_Φ), σ*) | R ≥ L |

Pripadne kutne slike, prema (R1):

| Komad | Slika E-komada | Slika P-komada |
|---|---|---|
| j = 0 < jΦ | [0, β′] | [0, β′] |
| 1 ≤ j < jΦ | [jπ/2 − β′, jπ/2 + β′] | isto |
| j = jΦ = 0 | [0, A_0(hi(s_Φ))] | [0, A_0(R_0^P)] |
| j = jΦ ≥ 1 | [jΦπ/2 − β′, A_{jΦ}(hi(s_Φ))] | [jΦπ/2 − β′, A_{jΦ}(R_{jΦ}^P)] |

**Lema K2-E (E-komadi nikad ne izostaju i pokrivaju [0, Φ]).**

*Tvrdnja:* svi E-komadi j = 0, …, jΦ su uključeni, a unija njihovih slika sadrži [0, Φ].

*Dokaz:*

1. **Nijedan E-komad ne izostaje.**
   - Za j < jΦ je R = σ* ≥ L.
   - Za j = jΦ ≥ 1 je hi(s_Φ) ≥ s_Φ = tan(ψ/2) ≥ tan(−β′/2) = −σ* = L (T1).
   - Za j = jΦ = 0 su lo(Ŝ_Φ) > 0 i 1 + c > 0, pa je s_Φ-enklozija pozitivna i hi(s_Φ) > 0 = L.
   - Za punu elipsu je hi(s_Φ) = 0 ≥ −σ*.
2. **Lanac.** Za 0 ≤ j < jΦ desni kut slike j je jπ/2 + β′, a lijevi kut slike j + 1 je (j + 1)π/2 − β′. Vrijedi (j + 1)π/2 − β′ < jπ/2 + β′ ⇔ π/2 < 2β′ ⇔ β′ > π/4 (K1). Uzastopne slike se dakle **preklapaju**, a lijevi kut slike 0 je 0.
3. Unija slika je zato interval [0, A_{jΦ}(hi(s_Φ))], uz jΦ = 0 kao trivijalan slučaj s jednim komadom.
4. Prema T1 i monotonosti je A_{jΦ}(hi(s_Φ)) ≥ A_{jΦ}(s_Φ) = Φ. Dakle unija ⊇ [0, Φ]. ∎

*Napomena:* K2-E **ne koristi** (A2) ni (A4). Višak unije iznad Φ, kao i dijelovi slika izvan karte, dopušteni su prema T3.

**Lema K2-P (svaki uključeni P-komad je podskup luka).**

*Tvrdnja:* za svaki uključeni P-komad j i svaki s ∈ [L_j, R_j^P] vrijedi 0 ≤ A_j(s) ≤ Φ.

*Dokaz:*

1. **Donja granica.** Za j = 0 je A_0(s) ≥ A_0(0) = 0. Za j ≥ 1 je A_j(s) ≥ jπ/2 − β′ ≥ π/2 − β′ > 0 (K1).
2. **Gornja granica, j < jΦ − 1.** Vrijedi A_j(s) ≤ jπ/2 + β′ ≤ (jΦ − 2)π/2 + β′ < jΦπ/2 − β′ ≤ Φ. Ovdje koristim 2β′ < π i činjenicu F.
3. **Gornja granica, j = jΦ − 1** (koristi (A2)). Iz F je Φ ≥ jΦπ/2 − β′ > (jΦ − 1)π/2 − β′. Neka je d = Φ − (jΦ − 1)π/2. Iz F je d ≥ π/2 − β′ > 0, a iz Φ ≤ 2π i jΦ ≥ 1 slijedi d ≤ 2π. VANI je definirano na enkloziji relativnog vektora karte jΦ − 1 kao hi(c) < 2059/2941 (`membership`, redak 165). Točna vrijednost c = cos d leži u enkloziji, pa je cos d ≤ hi(c) < cos β′. Za d ∈ (0, 2π] to isključuje d ∈ (0, β′], pa je d > β′. Dakle Φ > (jΦ − 1)π/2 + β′ ≥ A_{jΦ−1}(s).
   - **Puna elipsa** (j = 3, jΦ = 4): VANI se ne provjerava, ali vrijedi A_3(s) ≤ 3π/2 + β′ < 2π = Φ jer je β′ < π/2.
4. **Gornja granica, j = jΦ** (T2). Iz s ≤ R^P ≤ lo(s_Φ) ≤ s_Φ i monotonosti slijedi A(s) ≤ Φ. Ako je R^P < L, komad je izostavljen i nema što dokazivati. ∎

*Izostavljeni P-komad:* to se može dogoditi samo za j = jΦ ≥ 1 kad je lo(s_Φ) < −σ*. Tada teorem P ima manji skup kandidata s. Ishod može biti NEDOKAZANO, ali ne i lažno PROŠLO, jer K2-P i dalje vrijedi za sve preostale komade, a teorem H od P-komada ne traži pokrivanje.

**T3 (prošireni E-komad).** Teorem E (§3.5) traži samo da je γ_j dvaput derivabilna i da je |γ″| ≤ B̄ na [p, q]. Oba uvjeta vrijede za svaki realni s (R1, R2). Prihvaćeni E-interval je zato točna tvrdnja dist(γ_j(s), P̂) ≤ tol za **sve** svoje točke, i one izvan luka i one izvan karte.

Teorem H iz E-smjera koristi samo točke luka, a njihovo pokrivanje daje K2-E. Ako je točka izvan luka daleko od P̂, njezin interval ne prolazi, dijeli se i ishod je NEDOKAZANO. Nijedan korak ne koristi hi(s_Φ) ≤ σ*. ∎

**Posebni slučajevi:**

| Slučaj | E-komadi (pokrivanje) | P-komadi (podskup) |
|---|---|---|
| jΦ = 0 | jedan komad [0, hi(s_Φ)], slika ⊇ [0, Φ] (T1) | [0, min(lo(s_Φ), σ*)] uz lo(s_Φ) > 0, dakle uvijek uključen |
| jΦ ∈ {1, 2, 3} | lanac 0, …, jΦ (K2-E) | j < jΦ prema točkama 2 i 3 (A2); j = jΦ prema T2 ili izostavljen |
| jΦ = 4, nije puna | lanac 0, …, 4; slika komada 4 je [2π − β′, A_4(hi(s_Φ))] ⊇ [2π − β′, Φ] | j = 3 traži VANI (A2); j = 4 prema T2 |
| puna elipsa (A3) | lanac 0, …, 4; komad 4 je [−σ*, 0], slika [2π − β′, 2π] | j = 3 bez VANI (točka 3); slika komada 4 je [2π − β′, 2π] ⊆ [0, Φ] |
| R^P < L za j = jΦ | — (E-komadi ne izostaju) | izostavljen; samo manje kandidata |

**(A4).** Prototip vraća NEDOKAZANO ako je hi(s_Φ) > ½ ili lo(s_Φ) < −½, dakle na oba kraja i neovisno o predznaku. (A4) se ne koristi ni u T1, K2-E, K2-P ni T3; samo omeđuje parametre. Stroži uvjet hi(s_Φ) ≤ σ* se ne uvodi.

**Napomena o kodu.** Tablica definicije komada prenosi `pieces` (retci 204–214) i `choose_chart` (retci 170–201) prema mojem čitanju. To je tvrdnja o kodu i ulazi u neovisni pregled (§6), a nije dio matematičkog dokaza.

- **Status (r3):** K2-E, K2-P, T1 i T3 su **matematički prihvaćeni** od vlasnika (2026-10-17) za parametarski način i punu elipsu, uz (A1)–(A3). Podudarnost tablice komada s `pieces` i `choose_chart` je tvrdnja o kodu i nije neovisno potvrđena (§6). Cijeli C6-PROOF još nije formalno prihvaćen. Za polarni način vidi F1.

### 3.5 Teorem E (smjer elipsa → P̂)

**Tvrdnja.** Neka je [p, q] ⊆ komad karte j i neka je prihvaćen kriterij E. To znači:

- **(KE1′)** točke q_p i q_q leže na istoj duljini i, s racionalnim μ ∈ [0, 1];
- **(KE2′)** rem = (q − p)²·B̄/8;
- **(KE3′)** tol − rem ≥ 0;
- **(KE4′)** hi(|γ(p) − q_p|²) ≤ (tol − rem)², i isto za q.

Tada za svaki s ∈ [p, q] vrijedi dist(γ_j(s), P̂) ≤ tol, gdje je γ_j(s) = c_w + K′·J^j·u(s).

**Dokaz.**

1. Neka je ℓ(s) afina veza od q_p do q_q po s. ℓ(s) je konveksna kombinacija vektora q_p i q_q, pa leži na duljini i, dakle na P̂.
2. e = γ_j − ℓ je glatka funkcija, a e″ = γ_j″ = K′·J^j·u″, pa je |e″| ≤ B̄ (§4).
3. Izračunata enklozija vrijednosti γ_j(p) − q_p sadrži točnu vrijednost. To slijedi iz inkluzije (§5.1), iz toga da točni K′ i c_w leže u svojim enklozijama (§4, točka 7), i iz točnosti racionalnih q_p i u(p). Zato je točni |e(p)|² ≤ hi(·) ≤ (tol − rem)², pa je |e(p)| ≤ tol − rem. Isto vrijedi za q (r7).
4. Lema V daje |e(s)| ≤ (tol − rem) + rem = tol.
5. Na kraju, dist(γ_j(s), P̂) ≤ |γ_j(s) − ℓ(s)|. ∎

- **Status: DOKAZANO.**

### 3.6 Teorem P (smjer P̂ → elipsa)

**Tvrdnja.** Neka je x(λ) = p_i + λ·(p_{i+1} − p_i) i neka je [λ_a, λ_b] ⊆ [0, 1] prihvaćen kriterijem P. To znači:

- **(KP1)** s_a i s_b leže u istom P-komadu iste karte j, provjereno točno;
- **(KP2)** rem = (s_b − s_a)²·B̄/8;
- **(KP3)** tol − rem ≥ 0;
- **(KP4)** hi(|x(λ_a) − γ_j(s_a)|²) ≤ (tol − rem)², i isto za b.

Tada za svaki λ ∈ [λ_a, λ_b] vrijedi dist(x(λ), Ê) ≤ tol.

**Dokaz.**

1. KP4 se pretvara u tvrdnju o točnoj vrijednosti preko inkluzije, kao u teoremu E, korak 3 (§5.1; §4, točka 7). Dobiva se |x(λ_a) − γ_j(s_a)| ≤ tol − rem, i isto za b. Za λ_a = λ_b tvrdnja time slijedi izravno (r7).
2. Inače neka je s(λ) afina funkcija sa s(λ_a) = s_a i s(λ_b) = s_b. Komad je interval, pa je s(λ) u komadu. Prema K2-P γ_j(s(λ)) leži na Ê.
3. Neka je g(λ) = x(λ) − γ_j(s(λ)). Tada je g″(λ) = −γ_j″(s(λ))·((s_b − s_a)/(λ_b − λ_a))², pa je |g″| ≤ B̄·(s_b − s_a)²/(λ_b − λ_a)².
4. Lema V na [λ_a, λ_b] daje dodatak (λ_b − λ_a)²/8 · B̄·(s_b − s_a)²/(λ_b − λ_a)² = rem.
5. Zato je dist(x(λ), Ê) ≤ |g(λ)| ≤ tol. ∎

- **Status: DOKAZANO.**

### 3.7 Teorem H (ishod PROŠLO povlači d_H ≤ tol)

**Tvrdnja.** Pretpostavimo da su ispunjena dva uvjeta:

- u svakom E-komadu prihvaćeni intervali pokrivaju komad, uz točno iste racionalne granice;
- za svaku duljinu P̂ prihvaćeni intervali pokrivaju [0, 1].

Tada vrijedi d_H(P̂, Ê) ≤ tol.

**Dokaz.**

- Svaka točka Ê je γ(φ) za neki φ ∈ [0, Φ] (r7, precizirano):
  1. Prema K2-E postoje karta j i parametar s u E-komadu j za koje je A_j(s) = φ.
  2. Prihvaćeni intervali pokrivaju E-komad j, pa s leži u nekom prihvaćenom intervalu [p, q].
  3. Prema (R1) vrijedi γ(φ) = γ(A_j(s)) = γ_j(s).
  4. Teorem E na [p, q] daje dist(γ_j(s), P̂) ≤ tol.
- Svaka točka P̂ je x(λ) na nekoj duljini, za λ u nekom prihvaćenom intervalu. Teorem P daje dist ≤ tol.
- Iz oba smjera slijedi d_H ≤ tol. ∎

**Pretpostavke izvan matematike** (zasebni statusi):

- **(H-a)** Kod certifikatora računa točno ono što je ovdje specificirano. Za prototip vidi §6; za C# je to OTVORENO.
- **(H-b)** P̂ su točno spremljene duljine.
- **(H-c)** Ê ima istu semantiku kao entitet. Uključuje način zadavanja granica, zastavicu „puna" i pragove; vidi F1 i F2.

**Status:** matematički dio je **DOKAZANO**. Primjena na stvarni kod je **OTVORENO**, prema (H-a)–(H-c).

---

## 4. Pitanje 3 — konstanta B̄ = 17/4 · ‖K′‖_F

**Tvrdnja.** Za svaki realni s i svaki j vrijedi |d²/ds² (K′·J^j·u(s))| ≤ ‖K′‖₂·|u″(s)| ≤ 4·‖K′‖_F ≤ (17/4)·‖K′‖_F.

(Revizija r1: zadnja nejednakost je ≤. Stroga je samo za ‖K′‖_F > 0, a to se ne pretpostavlja.)

**Dokaz.**

1. Vrijedi u(s) = (cos θ, sin θ), s θ = 2·arctan s. Odatle je θ′ = 2/(1 + s²) i θ″ = −4s/(1 + s²)².
2. u″ = θ″·(−sin θ, cos θ) − θ′²·(cos θ, sin θ). Dva vektora su ortogonalna i jedinična, pa je |u″|² = θ″² + θ′⁴.
3. Uvrštavanjem: 16s²/(1 + s²)⁴ + 16/(1 + s²)⁴ = 16/(1 + s²)³ ≤ 16. Dakle |u″| ≤ 4 za **svaki** realni s, ne samo za |s| ≤ ½. Simbolički je provjereno u sympyju: |u″|² = 16/(s⁶ + 3s⁴ + 3s² + 1).
4. J^j je ortogonalna, pa ne mijenja normu.
5. Vrijedi ‖K′‖₂ ≤ ‖K′‖_F (standardno: ‖A‖₂² = λ_max(AᵀA) ≤ tr(AᵀA)).
6. Ako svaki element točne matrice K′ leži u intervalu [lo, hi], onda je |k_il| ≤ max(|lo|, |hi|). Zato je ‖K′‖_F ≤ √(Σ max(|lo|, |hi|)²) ≤ sqrt_hi(·), a sqrt_hi je dokazana gornja granica (§5.5).
7. Točni K′ leži u intervalnom jer je izračunat intervalnom aritmetikom iz enklozija R_α i R(t₀) (§5). ∎

**Posljedica.** Plan v4 izveo je 17/4 iz zasebnih granica θ′ ≤ 2 i |θ″| ≤ 1,28 za |s| ≤ ½. Ta granica je valjana, ali gruba: točni maksimum je 4. Konstantu 17/4 ne predlažem mijenjati, jer bi promjena promijenila ishode u odnosu na prototip i obvezni regresijski skup. Provjera (A4), |s_Φ| ≤ ½, zato nije potrebna za valjanost B̄. Ostaje dio definicije komada (§3.4) i može samo uzrokovati NEDOKAZANO.

- **Status: DOKAZANO.**

---

## 5. Pitanje 4 — aritmetika certifikatora

### 5.1 Intervalna aritmetika i usmjereno zaokruživanje

**Tvrdnja (inkluzija).** Neka su X i Y zatvoreni intervali s racionalnim granicama koji sadrže točne vrijednosti x i y. Tada sljedeći rezultati sadrže točne vrijednosti:

- X + Y = [lo X + lo Y, hi X + hi Y];
- X − Y = [lo X − hi Y, hi X − lo Y];
- X · Y = [min, max] od četiri produkta krajeva;
- X² = [0, max(lo², hi²)] ako 0 ∈ X, inače [min, max] kvadrata krajeva;
- 1/Y = [1/hi Y, 1/lo Y] za 0 ∉ Y.

Nakon svake operacije donja granica zaokružuje se prema dolje (⌊·2²⁰⁰⌋/2²⁰⁰), a gornja prema gore (⌈·⌉). Novi interval sadrži stari.

**Dokaz.**

- Zbrajanje i oduzimanje su monotoni po svakom argumentu.
- x·y je bilinearan, pa na pravokutniku X × Y ekstreme postiže u vrhovima.
- x² je padajuća na (−∞, 0] i rastuća na [0, ∞).
- 1/y je padajuća na svakom intervalu jednog predznaka.
- Zaokruživanje prema van samo proširuje interval.
- Indukcijom po stablu izraza: ako svaki **primitivni ulaz** ima valjanu enkloziju, svaka izračunata enklozija sadrži vrijednost istog izraza nad točnim realnim ulazima. ∎

**Podjela ovisnosti (r7):**

1. §5.1 dokazuje samo da su operacije zatvorene za inkluziju nad već valjanim intervalnim ulazima.
2. Valjanost primitivnih enklozija dokazuje se zasebno: za π u §5.2, za sin i cos u §5.3–§5.4, za korijen u §5.5. Ti dokazi koriste samo operacije iz §5.1, pa nema kruga.
3. Ulazi iz binary64 su točni racionalni brojevi, pa im matematički pripada enklozija širine 0. Da kod (`I.of`) tu enkloziju stvarno gradi ispravno, tvrdnja je o implementaciji (§6.1).

- **Status: DOKAZANO.**

### 5.2 π po Machinu

**Tvrdnja.** π = 16·arctan(1/5) − 4·arctan(1/239), a izračunati interval sadrži π.

**Dokaz identiteta.**

1. Vrijedi (5 + i)⁴ = 476 + 480i i (476 + 480i)(239 − i) = 114 244 + 114 244i, pa je argument umnoška π/4 mod 2π.
2. Argument je ujedno 4·arctan(1/5) − arctan(1/239) ∈ (0, π/2): 4·arctan(1/5) < 4/5 < π/2, a arctan(1/239) < 4·arctan(1/5).
3. Zato je jednak točno π/4.

**Dokaz enklozije.**

1. Za 0 < x < 1 red arctan x = Σ (−1)ᵏ x^{2k+1}/(2k+1) konvergira.
2. Apsolutne vrijednosti članova strogo padaju prema 0. Prema Leibnizovu kriteriju suma leži između dviju uzastopnih parcijalnih suma.
3. Prototip koristi 90 članova za 1/5 i 30 za 1/239. Oba broja su parna, pa sljedeći član ima pozitivan predznak i enklozija je [S_n, S_n + a_n].
4. Kombinacija: lo = 16·lo(A) − 4·hi(B) i hi = 16·hi(A) − 4·lo(B). ∎

**Širina (matematički).** Enklozija prije zaokruživanja ima širinu 16·a₉₀(1/5) + 4·a₃₀(1/239), gdje je a_n(x) = x^{2n+1}/(2n+1):

- a₉₀(1/5) = 5⁻¹⁸¹/181 < 10⁻¹²⁸;
- a₃₀(1/239) = 239⁻⁶¹/61 < 10⁻¹⁴⁶.

Obje vrijednosti su < 10⁻¹²⁶, pa je točni doprinos reda manji od 2·10⁻¹²⁶.

**Izvori zaokruživanja (r2).** Granica ovisi o tome **kojim se postupkom** dolazi do konačnog intervala, pa navodim dva postupka.

- **W1 (jedno zaokruživanje po granici).**
  - Postupak: sume S_n i granice 16·lo(A) − 4·hi(B) i 16·hi(A) − 4·lo(B) računaju se točno, kao racionalni brojevi, a na mrežu 2⁻²⁰⁰ zaokružuje se samo konačni rezultat: donja granica prema dolje, gornja prema gore.
  - Svaka granica pomakne se za manje od 2⁻²⁰⁰. Drugih zaokruživanja nema.
  - Širina je < 2·10⁻¹²⁶ + 2·2⁻²⁰⁰ = 2·10⁻¹²⁶ + 2⁻¹⁹⁹ < 1,25·10⁻⁶⁰ < **1,3·10⁻⁶⁰**.
- **W2 (zaokruživanje nakon svake operacije, doslovno prema v4 §4.1).**
  - Postupak: A i B se najprije zaokruže na mrežu, svaki uz proširenje < 2·2⁻²⁰⁰. Množenje točnim cijelim brojem (16 ili 4) i oduzimanje dvaju brojeva s mreže ostaju točno na mreži, pa ne dodaju zaokruživanje.
  - Širina je < 2·10⁻¹²⁶ + 16·2·2⁻²⁰⁰ + 4·2·2⁻²⁰⁰ = 2·10⁻¹²⁶ + 40·2⁻²⁰⁰ < **2,6·10⁻⁵⁹**.
- **Koji postupak koristi prototip** (`pi_interval`, redak 103) tvrdnja je o kodu, a ne dio ovog dokaza (§6). Prema čitanju koda to je W1.
- **Širina nije uvjet sigurnosti.** Sigurnost traži samo π ∈ Π (enklozija iznad). Širina Π ulazi samo u širinu r pri svođenju argumenta, kao |k|·w(Π)/2 uz |k| ≤ 145 (|x| ≤ 72π daje |x/(π/2)| ≤ 144, a zaokruživanje na najbliži cijeli broj dodaje najviše 1). To je doprinos od najviše 145·1,3·10⁻⁶⁰/2 < 10⁻⁵⁸ za W1, odnosno < 2·10⁻⁵⁷ za W2.

Taj doprinos **nije** manji od Taylorova ostatka (≈ 1/53! ≈ 2·10⁻⁷⁰ za |ρ| ≤ 1), ali je zanemariv prema kriterijima prihvaćanja (tol = 10⁻²). U svakom slučaju ne može dati lažno PROŠLO, jer šira enklozija daje samo NEDOKAZANO.

(r2: ranija formulacija „zanemarivo prema Taylorovu ostatku" bila je netočna.)

(Revizija r1: u nacrtu je pisalo „< 10⁻⁶⁰"; ta tvrdnja nije dokazana. Revizija r2 je odvojila postupke W1 i W2.)

**Razdvajanje (revizija r1).**

- **Matematički:** identitet, enklozija i gornje granice širine za W1 i W2 su DOKAZANO.
- **Konkretna intervalna aritmetika:** koji postupak kod stvarno izvodi i izvodi li ga ispravno zasebna je tvrdnja (§6; za C# F4).
- **Izmjereno:** da je prototip proizveo interval širine 6·10⁻⁶¹ zasebna je tvrdnja o izvođenju koda. Ona ovisi o provjeri koda (§6) ili neovisnoj reprodukciji i nije dio ovog dokaza.

Isto razdvajanje vrijedi za sve tvrdnje u §5.

- **Status:** matematički **DOKAZANO**; sukladnost prototipa je zasebna provjera (§6).

### 5.3 Svođenje argumenta i kvadrantna tablica

**Tvrdnja.** Za svaki cijeli k i svaki realni x neka je r = x − kπ/2. Tada vrijedi:

| k mod 4 | sin x | cos x |
|---|---|---|
| 0 | sin r | cos r |
| 1 | cos r | −sin r |
| 2 | −sin r | −cos r |
| 3 | −cos r | sin r |

Interval X − k·Π·½ sadrži točni r za svaki x ∈ X.

**Dokaz.**

- Adicijski teorem: sin(r + kπ/2) = sin r·cos(kπ/2) + cos r·sin(kπ/2), gdje su cos(kπ/2), sin(kπ/2) ∈ {0, ±1} prema k mod 4. Analogno za cos.
- Enklozija r slijedi iz §5.1, jer je x ∈ X i π ∈ Π. ∎

Izbor k (zaokruživanjem sredine) utječe samo na širinu, ne i na valjanost. **k je jedan fiksni cijeli broj za cijeli izračun intervala X − k·Π·½** (r7). Inkluzija vrijedi za taj k, ma kako bio odabran. Kad bi se k birao zasebno za svaku točku x ∈ X, to više ne bi bio isti intervalni izraz.

- **Status: DOKAZANO.**

### 5.4 Taylorovi ostaci i Lipschitzova širina

**Tvrdnja.** Neka je S(ρ) = Σ_{k=0}^{25} (−1)ᵏ ρ^{2k+1}/(2k+1)! i C(ρ) = Σ_{k=0}^{25} (−1)ᵏ ρ^{2k}/(2k)!. Tada za svaki realni ρ vrijedi:

- |sin ρ − S(ρ)| ≤ |ρ|⁵³/53!;
- |cos ρ − C(ρ)| ≤ |ρ|⁵²/52!.

Za interval r sa sredinom ρ_m i poluširinom w, i za svaki ρ ∈ r, vrijedi sin ρ ∈ [S(ρ_m) − R̄ − w, S(ρ_m) + R̄ + w], gdje je R̄ = |ρ_m|⁵³/53!. Analogno za cos.

**Dokaz.**

1. Koeficijent uz ρ⁵² u Taylorovu razvoju sinusa je 0, pa je S Taylorov polinom stupnja 52.
2. Lagrangeov ostatak je sin⁽⁵³⁾(ξ)·ρ⁵³/53!, a |sin⁽⁵³⁾| = |cos| ≤ 1.
3. Za kosinus: C je Taylorov polinom stupnja 51, ostatak je cos⁽⁵²⁾(ξ)·ρ⁵²/52!, a |cos⁽⁵²⁾| = |cos| ≤ 1.
4. sin i cos su 1-Lipschitzove funkcije, pa je |sin ρ − sin ρ_m| ≤ |ρ − ρ_m| ≤ w.
5. Nejednakost trokuta. ∎

U prototipu se S(ρ_m), C(ρ_m) i R̄ računaju točno, u `Fraction`; zaokružuje se tek pri omotaču (`I.hull`). Uvjet |r| ≤ 2 služi samo za širinu enklozije.

- **Status: DOKAZANO.**

### 5.5 Gornja granica korijena

**Tvrdnja.** Za h ≥ 0 neka je r = isqrt(h·2^P) + 1. Tada je (r/2^P)² > h/2^P, pa je r/2^P > √(h/2^P).

**Dokaz.** isqrt(n) je najveći cijeli m s m² ≤ n. Zato je (m + 1)² > n. ∎

(r7) Da je skaliranje argumenta i rezultata u kodu usklađeno s ovom formulom (h kao cjelobrojni brojnik na mreži 2⁻ᴾ), tvrdnja je o implementaciji i ulazi u §6.1 i u neovisni pregled.

- **Status: DOKAZANO.**

### 5.6 Primjena na C#

Dokazi u §5.1–§5.5 su matematički. Za C# implementaciju aritmetike to **nije** dokaz, jer ovisi o konkretnom ponašanju cjelobrojnih operacija. Detalji su u §6, nalaz F4.

- **Status za C#: OTVORENO.**

---

## 6. Pitanje 5 — pregled prototipa prema specifikaciji

**Opseg.** Pregledao sam svaki redak datoteke `certifier_prototype.py` (SHA-256 `ec47508f…19448`, MANIFEST) prema §1–§5.

**Ograničenje: ovo je autorski pregled.** Prototip sam napisao ja, pa pregled nije neovisan. **Neovisni pregled je OTVORENO**: treba ga obaviti netko drugi, vlasnik ili drugi recenzent, prema tablici sukladnosti ispod.

### 6.1 Sukladnost (redak u prototipu → tvrdnja)

| Prototip | Tvrdnja | Nalaz |
|---|---|---|
| `fl`, `ce` (r. 12–17) | §5.1 zaokruživanje | Python `//` je floor, a `ce` je −floor(−x). Sukladno. |
| `I.of` (r. 28–31) | §5.1, podjela ovisnosti, točka 3 | Ulaz se pretvara u `Fraction` (točno za binary64), a zatim u [fl, ce]; enklozija sadrži točni ulaz. Sukladno (r7: redak dodan). |
| `I.__add__/__sub__/__neg__` (r. 37–41) | §5.1 | Sukladno. |
| `I.__mul__` (r. 43–46) | §5.1 | Četiri produkta na skali 2^{2P}; `>> P` je floor za cijele brojeve u Pythonu. Sukladno. |
| `I.sq` (r. 49–54) | §5.1 | Sukladno. |
| `_inv`, `inv` (r. 56–75) | §5.1 | 0 ∈ Y daje NEDOKAZANO; za Y istog predznaka [1/b, 1/a]. Sukladno. |
| `sqrt_hi` (r. 78–83) | §5.5 | Sukladno (s `assert`). |
| `arctan_inv_enclosure`, `pi_interval` (r. 91–103) | §5.2 | Parni broj članova, predznak sljedećeg člana i kombinacija granica. Sukladno. |
| `taylor_sin`, `taylor_cos` (r. 112–127) | §5.4 | Rekurzija članova, 26 članova, ostaci 53/53! i 52/52!. Sukladno. |
| `sincos` (r. 130–143) | §5.3, §5.4 | `k % 4` u Pythonu je ≥ 0 i za negativni k; tablica odgovara §5.3. Sukladno. |
| `SIG`, `COS_BETA`, `assert` (r. 147–150) | §3.3 | Sukladno. |
| `rel`, `membership` (r. 155–167) | §3.3(c, d) | J⁻¹ preslikava (c, s) u (s, −c). Sukladno. |
| `choose_chart` (r. 170–201) | §3.4 (A1–A3) | Sukladno. Područje 0/4 kad je NEODLUČIVO: NEDOKAZANO, osim ako je hi(sin Φ) < 0, jer tada ne može biti karta 0. Puna elipsa: vidi F8. |
| `pieces` (r. 204–214) | §3.4 | Sukladno; vidi „Napomena o kodu" u §3.4 (r7). |
| `Curve.__init__` (r. 227–252) | §1, §4 | K′ = M̂_stupčano·R_α·D·R(t₀); c_w; B̄ = sqrt_hi(Σ max²)·17/4. Sukladno. |
| `u_of` (r. 217–222), `Curve.point` (r. 254–257) | §1 | u(s) točno, J^j kao (x, y) ↦ (−y, x). Sukladno. |
| `dist2_hi` (r. 264–267) | KE4′, KP4 | Cijeli intervali, bez sredina. Sukladno. |
| `accept_E` (r. 289–297) | Teorem E | Ista duljina i za oba kraja; μ iz binary64 je točno u [0, 1]; vidi F5. Sukladno. |
| `accept_P` (r. 364–384) | Teorem P, ugovor 16.18 | Točno ograničavanje, pa KP1, KP2, KP3 i KP4 (u kodu komentari `(P1)`–`(P4)`); karta po min-max heuristici. Sukladno. |
| `certify` (r. 308–333) | Teorem H | Polovljenje s točnim racionalnim granicama, potpuno pokrivanje oba smjera. Sukladno; vidi F3. |

### 6.2 Nalazi

| # | Nalaz | Utjecaj na sigurnost | Status |
|---|---|---|---|
| **F1** | **Polarni način granica nije implementiran ni ispitan.** Prototip i obvezni skup pokrivaju samo parametarski način. DXF put (netDxf) koristi `CadEllipseBounds.PolarAngleDegrees` (`NetDxfCadReader.cs:113`), a pretvorba u kodu je t = atan2(a·sin θ, b·cos θ) (`CadConversion.cs:628–640`). Specifikacija v4/v5 definira polarni način (cos Φ = u₀·u₁, sin Φ = u₀ × u₁), ali on traži normiranje s intervalnim korijenom i nije prototipiran. To je glavni proizvodni put za DXF. | Nema lažnog PROŠLO u pokrivenom dijelu. **Polarni dio nije pokriven ničim.** | **OTVORENO** |
| **F2** | **Semantička pravila implementacije nisu modelirana:** `IsFull`, „raspon < `Tolerance.Angular` znači 2π" i `NormalizeAngle` (`CadConversion.cs:587–599`). Prototip prima zastavicu `full` kao ulaz. Certifikator dokazuje udaljenost do krivulje koju sam definira. Ako je ta definicija drukčija od semantike entiteta, PROŠLO dokazuje udaljenost do pogrešne krivulje. Semantika se mora izvoditi iz dokumentiranog pravila, ne iz izlaza implementacije. Prag unutar 10⁻⁹ daje NEDOKAZANO prema planu v3. **To je zahtjev specifikacije koji prototip ne provodi** (r7). | Ovisi o (H-c). | **OTVORENO** |
| **F3** | **Parametri pretrage razlikuju se od specifikacije:** `max_depth = 40` (spec: 60), početna podjela 64 (E) i 4 (P), mreža 33 i 70 koraka zlatnog reza. Oni utječu samo na ishod (PROŠLO ili NEDOKAZANO), ne i na sigurnost. Gate traži iste ishode kao prototip, pa ugovor mora fiksirati upravo ove vrijednosti. | Nema. | **OTVORENO** (odluka) |
| **F4** | **Zamke pri prijenosu u C#:** `BigInteger.Divide` i `/` zaokružuju prema nuli, pa floor i ceil za negativne brojeve treba pisati izričito; `%` je negativan za negativni k, pa treba ((k % 4) + 4) % 4; ponašanje `>>` za negativni `BigInteger` treba potvrditi testom prije upotrebe; Taylorove sume u prototipu su točni razlomci (`Fraction`), pa C# treba točne racionalne brojeve ili dokazano zaokruživanje prema van. | Pogrešan prijenos može dati lažno PROŠLO. | **OTVORENO** (zahtjev ugovora) |
| **F5** | μ ∈ [0, 1] (KE1′) se ne provjerava izričito. Jamči ga binary64 `max/min`, koji je točan. C# mora provjeravati izričito. | Nema u prototipu. | Zahtjev ugovora |
| **F6** | KP1 je nakon točnog ograničavanja uvijek ispunjen. To je u skladu s pravilom 1 (16.18, ondje „P1"): ograničavanje je postupak, a KP1 je dokaz. Je li ograničavanje u kodu baš ono koje traži specifikacija, ulazi u neovisni pregled. | Nema. | Sukladno |
| **F7** | `certify` radi nad popisom vrhova V. Implementacija predaje popis duljina (`BuildSampledSegments` briše vrhove bliže od g i zatvarajuću duljinu ako je < g). C# certifikator mora certificirati upravo spremljene duljine (H-b). Obvezni skup sprema vrhove, pa je za regresiju to u redu. | Pogrešan P̂ znači dokaz za drugu poliliniju. | **OTVORENO** (integracija) |
| **F8** | Za punu elipsu `choose_chart` izravno vraća kartu 4, bez provjere da je karta 3 VANI. To je valjano: 3π/2 + β′ < 2π, jer je β′ < π/2 (§3.4, lema K2-P, točka 3, „Puna elipsa"; r7: referenca ispravljena). | Nema. | DOKAZANO |
| **F9** | (r1) `measured_err` u `verify_prototype.py` je **empirijsko mjerenje** u binary64 (numpy): udaljenost uzoraka prave elipse do polilinije. U točnoj aritmetici maksimum po uzorcima bio bi donja granica od d_H. Za izračunatu vrijednost granica pogreške nije izvedena, pa ona **nije** certificirana donja granica ni točna pogreška. Najmanja izmjerena gruba vrijednost (0,010468 mm) je 0,00026 mm iznad praga 0,0102. Rezultati služe samo za izbor regresijskih slučajeva, ne kao dokaz. Isto vrijedi za naziv „donja granica" u ugovoru 16.18, u `tests/TestData/CommonV6/README.md` i u `MANIFEST.txt`: čitati kao empirijsko mjerenje. Promjenu tih tekstova predlažem samo uz zaseban GO. | Nema. | Napomena (empirijska) |
| **F10** | **Pokrivenost obveznog skupa je uska:** nema polarnog načina, omjera osi ≤ 0,1, velikog N (tisuće), ugniježđene transformacije s negativnom determinantom i rotacijom, slučajeva NEDOKAZANO zbog nejasnoće (sin Φ ≈ 0) ni Φ blizu granica karata (te granice postoje samo u sintetici §4.4). Skup se ne mijenja. Proširenje bi bio novi skup s novim hashem i novom odlukom vlasnika. | Nema; ograničava zaključke. | **OTVORENO** (opseg) |
| **F11** | B̄ je konzervativan (točni maksimum je 4, §4). | Nema. | Napomena |
| **F12** | Razmak v6 slučajeva od tolerancije je malen (najveća empirijski izmjerena vrijednost 0,00994 prema tol = 0,01; vidi F9; r7). Druga binary64 heuristika u C# može promijeniti broj dijeljenja; ishod se uspoređuje u gateu. | Nema. | Napomena |

**Status pitanja 5:**

- autorski pregled sukladnosti je proveden: nijedno odstupanje od §1–§5 ne narušava sigurnost;
- **neovisni pregled je OTVORENO;**
- **F1, F2, F3, F4, F7 i F10 su OTVORENO.**

---

## 7. Ostale tvrdnje plana (implementacijsko jamstvo) — status

Ove tvrdnje nisu među pet pitanja, ali ih plan koristi. Ovdje im je samo dodijeljen status; nove tvrdnje se ne uvode.

| Tvrdnja (plan) | Pretpostavke | Status |
|---|---|---|
| σ_max(M) = Q + R, uz E, F, G, H iz v2. Gornja granica: M = S + K, S je Q·rotacija, K je R·zrcaljenje, \|Mv\| ≤ (Q + R)·\|v\|; jednakost se postiže. | Točna aritmetika | **DOKAZANO** (provjereno: S + K = M po elementima). r7: za jamstvo je potrebna samo gornja granica (nejednakost trokuta). Jednakost ne slijedi iz nje, nego iz strukture: Q·rotacija i R·zrcaljenje (v2, korak 5). |
| A1: \|γ − Lᵢ\| ≤ Δ²·σ·max(a, b)/8 (Lema V uz e(p) = e(q) = 0; γ″ = −M̂·R_α·D·(cos t, sin t)) | Točni tᵢ, točna aritmetika | **DOKAZANO** |
| N prema formuli daje ε_N ≤ ε | Točna aritmetika | **DOKAZANO** (algebra) |
| Isto, s izračunatim σ̂, korijenom i ⌈·⌉ u binary64 (faktor 1 + 10⁻¹²) | P1; analiza γ₆ za σ̂ | **OTVORENO** (skica u v3, nije izvedeno korak po korak) |
| A2: brisanje vrhova bližih od g daje d_H ≤ g, za postupak u kojem se uspoređuje sa zadnjim zadržanim vrhom, a zatvarajuća duljina se dodaje samo ako je ≥ g. | Točna aritmetika | **DOKAZANO** za opisani postupak (argument konveksne kugle iz v2). r7: da `BuildSampledSegments` (`CadConversion.cs:487–509`) provodi upravo taj postupak, to sam pročitao autorski. To je tvrdnja o implementaciji i ulazi u neovisni pregled. |
| A2 s izračunatom udaljenošću (faktor 1 + 3u) | P1 i implementacija `DistanceTo` | **OTVORENO** |
| N1–N7 i δ_n ≤ 5·10⁻⁸ mm | P1, P2, P3 | **OTVORENO** (skice u v3). r4: N6 iz v3 je netočan za ρ ≫ 1; ispravna granica je teorem F13, uvjetno dokazan (§2.4). N1–N5 i N7 su i dalje skice. |
| Ukupno: d_H ≤ tol za svaki dopušteni ulaz | Sve gore navedeno | **OTVORENO** (uvjetno; ovisi o P1–P3 i N1–N7) |
| §2(c-bis): pogreška sastavljanja M̂ | — | **procjena (nedokazana)**, izvan jamstva (O2) |
| **O-DOK:** plan Common v6 (v1–v6) nije zapisan u repozitoriju | — | Dokumentacijski status, ne matematički (r7). Nacrt `docs/design/C6-PLAN.md` (r2) čeka pregled i commit. |

## 8. Sažetak statusa

| Pitanje | DOKAZANO | OTVORENO |
|---|---|---|
| 1. P1, P2, P3; F13 | F13: teorem (I) uvjetno, uz P1, P3a, P3b, (L1) i (L2) (§2.4, r6) | P3a, P3b (vezani uz okruženje E, koje još nije određeno), P1, P2; F13: H-θ, (L1), (L2), F2 i odluka (a), (b) ili (c) |
| 2. Leme i pokrivanje | S, V, K1, K2 (r3: K2-E i K2-P, parametarski način i puna elipsa, uz A1–A3), teoremi E, P i matematički dio teorema H | primjena H na kod (H-a, H-b, H-c); polarni način |
| 3. B̄ = 17/4·‖K′‖_F | da (uz pooštrenje: točni maksimum je 4; r1: ≤) | — |
| 4. Aritmetika | inkluzija i zaokruživanje, Machin, kvadrant, Taylor, Lipschitz, sqrt_hi (matematički) | prijenos u C# (F4) |
| 5. Prototip | autorska sukladnost, F6, F8 | neovisni pregled, F1, F2, F3, F4, F7, F10 |

**Pregled vlasnika (2026-10-17, prije r1):**

- **Prihvaćeno:**
  - leme S i V; K1;
  - teoremi E i P, uvjetno na K2 i točnu implementaciju kriterija;
  - matematički dio teorema H;
  - 17/4, uz korekciju koju unosi r1;
  - matematički dio §5;
  - nalazi F1, F2, F4, F5, F6, F7, F8, F10;
  - F3 kao otvorena odluka ugovora;
  - F9 kao empirijska napomena;
  - F11 uz korekciju u §4;
  - F12 kao upozorenje.
- **Traženo:** dopuna K2, koju unosi r1. Ostale korekcije su A–E u zaglavlju.
- **Ostaje OTVORENO:** P1, P2, P3; neovisni pregled; H-a, H-b, H-c.

**Drugi pregled vlasnika (2026-10-17, nakon r1, na temelju sažetka):**

- **B:** prihvaćeno.
- **D:** prihvaćeno u nacrtu. Zapisi u §16.18, README i MANIFEST ostaju nepromijenjeni bez zasebnog GO-a; skup v6b i njegov hash ostaju netaknuti.
- **A i C:** uvjetno prihvaćeno. Formalno prihvaćanje čeka čitanje punog teksta; r2 dopunjuje T1–T3 te W1 i W2.
- **E:** smjer je dobar, ali ostaje OTVORENO. r2 je precizirao definicije.

**Treći pregled vlasnika (2026-10-17, r3):** §3.4 r3 je matematički prihvaćen (K2-E, K2-P, T1, T3). To se ne odnosi na podudarnost s kodom ni na ostatak dokumenta. P3, F13 i ostale otvorene stavke ostaju OTVORENO, a cijeli dokument nije formalno prihvaćen.

**Zaključak.** Ako je ishod PROŠLO, d_H(P̂, Ê) ≤ tol vrijedi matematički (teorem H). To vrijedi za parametarski način i punu elipsu, uz točnu implementaciju specifikacije. Prije odluke o GO/NO-GO za C# implementaciju ostaju otvoreni ovi uvjeti:

- polarni način (F1);
- semantička pravila (F2);
- fiksni parametri pretrage (F3);
- zahtjevi za C# aritmetiku (F4);
- certificiranje stvarno spremljenih duljina (F7);
- neovisni pregled.

Implementacijsko jamstvo za svaki dopušteni ulaz ostaje uvjetno, uz P1–P3, i otvoreno do izvoda N1–N7.

Common v6: **NO-GO za implementaciju**. R3-D19 c i javna distribucija su na čekanju.
