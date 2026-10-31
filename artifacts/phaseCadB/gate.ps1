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
$expectedTotal = 4394   # 4394 = 4374 (zadnji zeleni) + 19 (Cad.Tests: aliasi, validacija, spremanje, opcije) + 1 (ViewModels.Tests: zadane vrste snapa)
$expected = @{ 'Inostvor.Cad.Tests' = 536; 'Inostvor.Integration.Tests' = 469; 'Inostvor.ViewModels.Tests' = 1508 }

"START $(Get-Date -Format s)" | Out-File $log -Encoding ascii
"HEAD: $(git rev-parse --short HEAD)" | Out-File $log -Append -Encoding ascii
"--- git status ---" | Out-File $log -Append -Encoding ascii
git status --short | Select-String -NotMatch 'artifacts/' | Out-File $log -Append -Encoding ascii
"--- git diff --stat ---" | Out-File $log -Append -Encoding ascii
git diff --stat | Out-File $log -Append -Encoding ascii

dotnet build Inostvor.sln --nologo 2>&1 | Out-File $log -Append -Encoding ascii
$buildExit = $LASTEXITCODE
"BUILD EXIT: $buildExit" | Out-File $log -Append -Encoding ascii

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
