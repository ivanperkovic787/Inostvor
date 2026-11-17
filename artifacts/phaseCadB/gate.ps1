# Gate: CAD okruzenje u stilu AutoCAD-a (izbornik, paleta, naredbeni redak, jedinice). PowerShell 5.1, ASCII, bez exit; log i izlazni kodovi; TRX po projektu je izvor istine.
Set-Location C:\Dev\Inostvor
$out = 'C:\Dev\Inostvor\artifacts\phaseCadB'
$log = Join-Path $out 'gate.log'
$trxDir = Join-Path $out 'trx'
if (Test-Path $trxDir) { Remove-Item $trxDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $trxDir | Out-Null

# Pocetno stanje (HEAD 7ba6369): 4144 = Cad.Tests 433 + ViewModels.Tests 1365 + Integration.Tests 469 + ostalo 1877.
# Ocekivano (zapisano PRIJE pokretanja): +13 novih testova (CadEnvironmentViewModelTests), postojeci nepromijenjeni:
#   ViewModels.Tests 1411, ukupno 4223.
$expectedTotal = 5915   # 5906 + 4 (Integration.Tests: NfpLayoutEquivalenceTests - test cijelog rasporeda Clipper vs konvolucija). Ranije 5906 = 5855 + 51 (+2: namotaj nula u čvoru obrisa) (Cam.Tests: kolinearna preklapanja u NfpOuterBoundary: 6 testova umjesto 1, 40 rešetkastih parova + 1 stopa uspjeha, 3 testa dijagnostike vrhova). Ranije 5855 = 5817 + 38 (Cam.Tests: T-spojevi u NfpOuterBoundary: 3 testa umjesto 1 + 36 parova oblika). Ranije 5817 = 5790 + 27 (Cam.Tests: NfpOuterBoundaryTests - pracenje vanjskog obrisa konvolucije). Ranije 5790 = 5781 + 9 (Integration.Tests: NfpObrnutiParTests). Ranije 5781 = 5707 + 26 (Cad.Tests +3 do 1140; ViewModels.Tests +3 do 1802: PartExportTests; ostalo: Core.Tests PartInHoleFiller praznine, Rendering izvjestaj JOB-a). Ranije 5707 = 5698 + 4 (Core.Tests: PartInHoleFillerTests - komad u rupi: vise komada, redoslijed rezanja, minimalna velicina, ne stane, postavke; ADR-049). Ranije 5698 = 5696 + 2 (Core.Tests: SheetMetalAreaTests - neto povrsina metala i iskoristivost lima). Ranije 5696 = 5678 + 18 (Cad.Tests +11: CadIso286Tests; ViewModels.Tests +7: CadMechanicToolTests - MECH_DIM_FIT/SURF_TEXT/BALLOON/BOM). Ranije 5678 = 5676 + 2 (ViewModels.Tests: CadTemplateToolTests - TEMPLATE pretvorba i postavljanje). Ranije 5676: 5304 + 372 (Geometry.Tests: ShapeLibraryTests - 185 oblika x 2 + 2). Ranije 5304: 5288 + 11 (Cad.Tests: CadSpecialCoresTests - grupe, ALIGN, OVERKILL, VECTORDOCTOR, mostici) - 4 (ViewModels.Tests: CadLeaveGuardTests - Natrag vise ne gasi CAD). Ranije 5288 = 5245 + 1 (Cad.Tests: CadSnapTests - PER na produzetak linije pod pokazivacem). Ranije 5245 = 5240 + 5 (Cad.Tests: CadHatchChainTests +4 - HATCH otok od vise objekata, npr. dva luka kao leca; CadDwgSaveTests +1 - blok s kotama i vodilicama u DWG-u). Ranije 5240 = 5228 + 12 (ViewModels.Tests: CadInsertSceneTests - scena i renderer umetnutog bloka: sve konture, piksel-provjera svake kruznice, boja clana, zamjena postojeceg bloka). Ranije 5228 = 5218 + 10 (Cad.Tests: CadPrimLruTests - LRU primitiva za INSERT/BLOCK: identicnost nakon izbacivanja, paritet Find, redoslijed izbacivanja, racunovodstvo bajtova, paralelni pozivi). Ranije 5218 = 5185 + 33 (Cad.Tests: PrimsOfInsert, CollectNear paritet i ranije dodani testovi; stvarno stanje nakon paketa SNAP nad blokovima). Ranije 5185 = 5170 + 2 (ViewModels.Tests: CadBlockDialogTests - BLOCK bez odabira trazi objekte i brise staro stanje dijaloga; duplikat naziva bloka se odbija). Ranije 5170 = 5166 + 4 (ViewModels.Tests: CadArrayDialogTests - polarni nacini Items/Fill/Between, bazna tocka). Ranije 5166 = 5161 + 5 (ViewModels.Tests: CadArrayDialogTests - ARRAY dijalog: pravokutni, polarni, bez objekata, broj stavki, predlozeni razmaci). Ranije 5161 = 5127 + 22 (Cad.Tests +13: CadInsertTests - BLOCK/INSERT geometrija, transformacije, EXPLODE, DXF krug; ViewModels.Tests +9: CadBlockToolTests - BLOCK/INSERT/WBLOCK alati i aliasi). Ranije 5127 = 5122 + 5 (Cad.Tests: CadHersheyGlyphSourceTests - sest ugradjenih jednolinijskih Hershey fontova). Ranije 5122 = 5121 + 1 (ViewModels.Tests: filter fontova "Jedna linija"; CadSingleLineTextTests prepravljen na pravi jednolinijski izvor, Single Line pseudo-font uklonjen: Cad.Tests +0, ViewModels.Tests +1). Ranije 5121 = 5120 + 1 (Cad.Tests: CadVectorTextObjectTests - promjena krivulje teksta). Ranije 5120 = 5119 + 1 (Cad.Tests: CadVectorTextDxfTests - tekst na splineu zadrzava krivulju). Ranije 5119 = 5118 + 1 (ViewModels.Tests: CadVectorTextToolTests - Ctrl = privremeni ORTHO kuta). Ranije 5118 = 5094 + 8 (Cad.Tests: CadVectorTextDxfTests - Vector Text u DXF-u: konture + parametri, round trip, nepotpun skup, nezapisiva krivulja). Ranije 5094 = 5090 + 4 (ViewModels.Tests: CadVectorTextFavoritesTests - Favoriti/Stencil fontovi). Ranije 5090 = 5084 + 6 (Cad.Tests: CadVectorTextObjectTests - okomito/vodoravno rastezanje teksta u okviru). Ranije 5084 = 5081 + 3 (Cad.Tests: CadVectorTextObjectTests - margina teksta u okviru, Theory x3). Ranije 5081 = 5066 + 15 (Cad.Tests +8 CadVectorTextGripTests, ViewModels.Tests +7 CadVectorTextEditTests - gripovi i dvoklik Vector Texta). Ranije 5066 = 5062 + 4 (Cad.Tests: CadVectorTextObjectTests - više redaka, razmak, okvir, krivulja odbija). Ranije 5062 = 5052 + 10 (Cad.Tests +7 CadVectorTextObjectTests, ViewModels.Tests +3 CadVectorTextToolTests - Vector Text kao jedan objekt, tekst se unosi u karticu). Ranije 5052 = 5042 + 10 (Cad.Tests +7 CadUnitSettingsTests, ViewModels.Tests +3 CadUnitsCommandTests - UNITS). Ranije 5042 = 5037 + 5 (ViewModels.Tests: CadVectorTextCardTests - kartica Vector Text). Ranije 5037 = 5028 + 9 (ViewModels.Tests: CadVectorTextToolTests - VTEXT naredba). Ranije 5028 = 5013 + 15 (Cad.Tests: CadVectorTextTests - Vector Text jezgra: ravna linija, okvir, tekst na krivulji). Ranije 5013 = 4977 + 36 (Cad.Tests +19: CadDrawingAidsTests - SNAP rešetka, POLAR ograničenje, jednakost postavki; ViewModels.Tests +17: CadSnapPolarCommandsTests - SNAP, GRID, ORTHO, POLAR, POLARANG, POLARADDANG, Undo, ORTHO/POLAR isključivanje). Ranije 4977 = 4934 + 43 (Cad.Tests +27: CadArrayCoreTests - put po krivulji, ARRAY rect/polar/path, ALIGN, DONUT; ViewModels.Tests +16: CadArrayCommandsToolTests - DONUT, DIVIDE, MEASURE, ARRAY, ALIGN, aliasi). Ranije 4934 = 4915 + 19 (Cad.Tests: CadDwgSaveTests - DWG Save As v1 AC1018: round-trip, CENTER/HIDDEN, kote i spline odbijeni, potvrde, atomarni zapis, usmjeravanje po ekstenziji). Ranije 4915 = 4913 + 2 (Cad.Tests: CadDxfTruncatedInputTests - odrezani DXF bez EOF pada odmah). Ranije 4913 = 4911 + 2 (ViewModels.Tests: R3PublishCheckCoverageTests - popis obveznih datoteka publish-check pokriva sve projektne assemblyje; kazalo obavijesti pokriva svaki paket s datotekama iz assets; R1+R4 distribucijske obavijesti, uz izmjene R3d19bLicenseFilesTests brojaca 20->22 komponenti i 49->51 paketa bez promjene broja testova). Ranije 4911 = 4910 + 1 (Cad.Tests: LENGTHEN produljuje spline po tangenti; raniji test "ne moze produziti" zamijenjen). Ranije 4910 = 4874 + 36 (Cad.Tests +30: CadBreakTests 13 + CadLengthenTests 17; ViewModels.Tests +6: CadBreakLengthenToolTests - BREAK i LENGTHEN). Ranije 4874 = 4865 + 9 (Cad.Tests: CadPolylineSegmentCornerTests - FILLET/CHAMFER krajnji segment polilinije + dužina). Ranije 4865 = 4855 + 10 (ViewModels.Tests: CadPolylineWidthPropertiesTests - Properties sirine PLINE: konstantna, pocetna/zavrsna, po segmentu, Undo/Redo, DXF). Ranije 4855 = 4835 + 20 (Cad.Tests: CadPolylineWidthOperationsTests - sirine W/H kroz TRIM, EXTEND, FILLET, CHAMFER, OFFSET, Undo/Redo, DXF). Ranije 4835 = 4833 + 2 (ViewModels.Tests: PAN, OSNAP/LAYER/OPTIONS u naredbenom retku). Ranije 4833 = 4782 + 51 (PEDIT+JOIN: Cad.Tests +39 = CadPolylineEditTests 23 + CadJoinTests 16; ViewModels.Tests +12 = CadPeditJoinToolTests). Ranije 4782 = 4780 + 2 (Cad.Tests: CadSplineExtendReachTests EXTEND + gripovi splinea; ostalo: ikone, Layer picker, dvoklik Properties, ORTHO/ZOOM, EXPLODE ?, selekcija spline/elipse, pregled splinea, DWG sloj null-guard). Ranije 4725 + 55 (Cad.Tests +32 CadAciPaletteTests, +13 CadPolylineWidthTests; ViewModels.Tests +10 CadPolylineWidthToolTests: PLINE W/H, ACI paleta). Ranije 4711 + 14 (Cad.Tests: CadSplineClosedNurbsTests, zatvoreni spline DXF, NURBS, FILLET R=0). Ranije 4706 + 5 (Cad.Tests: CadArcEditTests, OFFSET/EXTEND polilinija s lukovima, EXTEND/FILLET elipsa). Ranije 4704 + 2 (ViewModels.Tests: COPY niz A/Fit). Ranije 4700 + 4 (ViewModels.Tests: RECT D/A/R, PLINE L). Ranije 4696 + 4 (ViewModels.Tests: ROTATE/SCALE Copy, OFFSET Erase/Multiple). Ranije 4687 + 9 (Cad.Tests: CadSplineEditTests, spline u TRIM/EXTEND/FILLET/OFFSET/MOVE/MIRROR; STRETCH test zamijenjen bez promjene broja). Ranije 4676 + 8 (Cad.Tests: CadSplineFitTests, SPLINE fit + DXF zapis) + 3 (ViewModels.Tests: CadSplineToolViewModelTests). Ranije 4669 + 6 (Cad.Tests: FILLET luk/kruznica, polilinija s lukovima, CHAMFER luk) + 1 (ViewModels.Tests: FILLET kruznica+duzina; CHAMFER kruznica test zadrzan). Ranije 4619 + 33 (Cad.Tests: CadCornersTests) + 17 (ViewModels.Tests: CadCornerToolsViewModelTests, aliasi su Theory x5). Ranije 4597 + 3 (Rendering.Tests: PlotSettingsStoreTests, pamcenje postavki ispisa). Ranije 4587 + 10 (Rendering.Tests: PlotStyleTests, tablice stilova ispisa). Ranije 4586 + 1 (ViewModels.Tests: PLOT odabir prozora). Ranije 4569 + 17 (Rendering.Tests +13 PLOT raspored/renderer, ViewModels.Tests +4 PLOT naredba/izvor). Ranije 4568 + 1 (Cad.Tests: DIMDLI/prekid/font po koti u XDATA). Ranije 4566 + 2 (Cad.Tests: oblik strelice po koti Oblique/Dot, round trip). Ranije 4564 + 2 (ViewModels.Tests: promjena pogleda pita za spremanje). Ranije 4562 + 2 (ViewModels.Tests: polilinija širina/visina, Undo debljine). Ranije 4550 = 4543 + 7 (ViewModels.Tests +7 MATCHPROP klik/okvir/Undo, SELECT ALL). Ranije 4543 = 4539 + 4 (Cad.Tests +1 aliasi MA/PR, ViewModels.Tests +3 PROPERTIES/MATCHPROP). Ranije 4539 = 4529 + 10 (Cad.Tests +5 postavke u povijesti, ViewModels.Tests +5 Undo postavki). Ranije 4529 = 4513 + 16 (Cad.Tests +10 tablice/DXF po koti, ViewModels.Tests +6 DIMSCALE/DIMLFAC/DIMUPDATE). Ranije 4513 = 4485 (commit 7c31c7f) + 28 (ViewModels.Tests: CadTabsTests, vise kartica crteza). Ranije: 4485 = 4442 (commit 87b5093) + 43 (Cad.Tests +25: zajednicka tangenta/snap, fontovi; ViewModels.Tests +18: ZOOM, LINE tangenta, DIMARC/AXIS, Spremi kao) (Cad.Tests: SCALE, alias SC, EXPLODE polilinije/teksta)
$expected = @{ 'Inostvor.Cad.Tests' = 1140; 'Inostvor.Integration.Tests' = 482; 'Inostvor.ViewModels.Tests' = 1802 }

"START $(Get-Date -Format s)" | Out-File $log -Encoding ascii
"HEAD: $(git rev-parse --short HEAD)" | Out-File $log -Append -Encoding ascii
"--- git status ---" | Out-File $log -Append -Encoding ascii
git status --short | Select-String -NotMatch 'artifacts/' | Out-File $log -Append -Encoding ascii
"--- git diff --stat ---" | Out-File $log -Append -Encoding ascii
git diff --stat | Out-File $log -Append -Encoding ascii

dotnet build Inostvor.sln --nologo 2>&1 | Out-File $log -Append -Encoding ascii
$buildExit = $LASTEXITCODE
"BUILD EXIT: $buildExit" | Out-File $log -Append -Encoding ascii
if ($buildExit -ne 0) {
    # Detaljni log App projekta (XAML kompajler ponekad pada bez poruke); cita se iz build-app.log
    dotnet build src\Inostvor.App\Inostvor.App.csproj --nologo -v:diag 2>&1 | Out-File (Join-Path $out 'build-app.log') -Encoding ascii
    "build-app.log napisan (App projekt, -v:diag)" | Out-File $log -Append -Encoding ascii
    "--- XAML compiler (output.json, vrijeme datoteke) ---" | Out-File $log -Append -Encoding ascii
    $oj = Join-Path $PSScriptRoot '..\..\src\Inostvor.App\obj\x64\Debug\net9.0-windows10.0.19041.0\win-x64\output.json'
    if (Test-Path $oj) {
        (Get-Item $oj).LastWriteTime | Out-File $log -Append -Encoding ascii
        Select-String -Path $oj -Pattern '"ErrorCode":"[^"]+"[^}]*?"Message":"[^"]*"' -AllMatches | ForEach-Object { $_.Matches.Value } | Out-File $log -Append -Encoding ascii
    }
}

$testExit = -1
if ($buildExit -eq 0) {
    dotnet test Inostvor.sln --no-build --nologo --logger "trx" --results-directory $trxDir 2>&1 | Out-File $log -Append -Encoding ascii
    $testExit = $LASTEXITCODE
}
"TEST EXIT: $testExit" | Out-File $log -Append -Encoding ascii

$perProject = @{}
$passed = 0; $failed = 0; $other = 0
foreach ($f in Get-ChildItem $trxDir -Filter *.trx) {
    [xml]$x = Get-Content -LiteralPath $f.FullName -Encoding UTF8
    $c = $x.TestRun.ResultSummary.Counters
    $first = $x.TestRun.TestDefinitions.UnitTest | Select-Object -First 1
    $dll = [System.IO.Path]::GetFileNameWithoutExtension($first.TestMethod.codeBase)
    $perProject[$dll] = @{ Passed = [int]$c.passed; Failed = [int]$c.failed; Total = [int]$c.total }
    $passed += [int]$c.passed
    $failed += [int]$c.failed
    $other += ([int]$c.total - [int]$c.passed - [int]$c.failed)
}

"--- po projektu (passed/failed/total) ---" | Out-File $log -Append -Encoding ascii
foreach ($k in ($perProject.Keys | Sort-Object)) {
    $p = $perProject[$k]
    $exp = ''
    if ($expected.ContainsKey($k)) { $exp = " (ocekivano passed=$($expected[$k]))" }
    "$k : passed=$($p.Passed) failed=$($p.Failed) total=$($p.Total)$exp" | Out-File $log -Append -Encoding ascii
}
"TRX: passed=$passed failed=$failed other=$other (ocekivano passed=$expectedTotal failed=0)" | Out-File $log -Append -Encoding ascii
"END $(Get-Date -Format s)" | Out-File $log -Append -Encoding ascii

Get-Content $log | Select-String -Pattern 'warning|error|EXIT|TRX:|passed=|Warning\(s\)|Error\(s\)|^ M |^\?\? | \| ' | Select-Object -Last 80
