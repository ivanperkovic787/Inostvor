# R0 - jednokratni blagoslov zlatne baze DXF uvoza (docs/design/R0-ZLATNA-BAZA-PLAN.md).
#
# PAZNJA: blagoslov biljezi TRENUTACNO ponasanje, ukljucujuci postojece greske. Pokrece se JEDNOM, na polaznom
# commitu, prije R1. Kasniji blagoslov samo uz izricitu odluku vlasnika - neobjasnjena razlika = STOP, ne blagoslov.
#
# Koraci:
#   1. provjera: HEAD = ocekivani commit; src/ i tests/TestData/ bez izmjena (R0 datoteke smiju biti necommitane)
#   2. manifest iz git ls-files (samo pracene DXF datoteke; iskljucenja primjenjuje test)
#   3. dotnet test samo blagoslova uz INOSTVOR_R0_BLESS=1 - test NAMJERNO pada i ispisuje sazetak
param(
    [string]$ExpectedCommit = "7d2a841"
)

$ErrorActionPreference = "Stop"
# Git ispisuje UTF-8; bez ovoga Windows PowerShell 5.1 kvari ne-ASCII imena datoteka u manifestu.
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$root = Resolve-Path (Join-Path $PSScriptRoot "..")
Set-Location $root

$head = (git rev-parse HEAD).Trim()
if (-not $head.StartsWith($ExpectedCommit)) {
    Write-Error "HEAD je $head, ocekivano $ExpectedCommit. STOP."
}

$dirty = git status --porcelain -- src tests/TestData
if ($dirty) {
    Write-Host $dirty
    Write-Error "src/ ili tests/TestData/ imaju izmjene ili nepracene datoteke. STOP."
}

$manifest = Join-Path $root "tests\Inostvor.Integration.Tests\Golden\R0\manifest.txt"
New-Item -ItemType Directory -Force -Path (Split-Path $manifest) | Out-Null
git -c core.quotepath=off ls-files tests/TestData |
    Where-Object { $_ -match '(?i)\.dxf$' } |
    Set-Content -Encoding utf8 $manifest
$count = (Get-Content $manifest | Measure-Object).Count
Write-Host "Manifest: $count pracenih DXF datoteka (prije iskljucenja) -> $manifest"

$log = Join-Path $root "tests\Inostvor.Integration.Tests\bin\r0-blagoslov.log"
New-Item -ItemType Directory -Force -Path (Split-Path $log) | Out-Null
$env:INOSTVOR_R0_BLESS = "1"
$env:INOSTVOR_R0_COMMIT = $head
# PowerShell 5.1: uz "Stop" i preusmjeravanje *> svaki redak stderr-a postaje prekidna greska (NativeCommandError),
# pa skripta pukne prije sazetka. Za dotnet test vrijedi izlazni kod, ne stderr.
$ErrorActionPreference = "Continue"
try {
    dotnet test tests\Inostvor.Integration.Tests --nologo --filter "FullyQualifiedName~R0BaselineTests.Blagoslov_ZapisujeBazuIPada" *> $log
    $code = $LASTEXITCODE
}
finally {
    Remove-Item Env:\INOSTVOR_R0_BLESS -ErrorAction SilentlyContinue
    Remove-Item Env:\INOSTVOR_R0_COMMIT -ErrorAction SilentlyContinue
    $ErrorActionPreference = "Stop"
}

Write-Host "dotnet test izlazni kod: $code (ocekivano razlicit od 0 - blagoslov namjerno pada). Puni izlaz: $log"
$summary = Get-ChildItem -Path (Join-Path $root "tests\Inostvor.Integration.Tests\bin") -Recurse -Filter "blagoslov-sazetak.txt" |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($summary) {
    Write-Host "----- SAZETAK BLAGOSLOVA ($($summary.FullName)) -----"
    Get-Content -Encoding UTF8 $summary.FullName
} else {
    Write-Error "Sazetak nije nastao - blagoslov nije prosao do kraja. Vidi $log. STOP."
}

Write-Host "----- izmjene u gitu (samo pregled) -----"
git status --short -- tests/Inostvor.Integration.Tests/Golden/R0
