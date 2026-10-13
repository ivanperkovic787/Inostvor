# R0 - blagoslov zlatne baze DXF uvoza (docs/design/R0-ZLATNA-BAZA-PLAN.md, E1-ELIPSA-PLAN.md).
#
# PAZNJA: blagoslov biljezi TRENUTACNO ponasanje, ukljucujuci postojece greske. Neobjasnjena razlika = STOP, ne blagoslov.
#
# Nacini:
#   - prvi (opci) blagoslov: samo dok baza ne postoji (R0, commit 7d2a841) - test ga odbija ako baza postoji;
#   - selektivni blagoslov (-Only): samo datoteke s UNAPRIJED ODOBRENOG popisa ($ApprovedOnly). Test racuna SVE datoteke
#     i prekida PRIJE ikakvog zapisivanja ako se bilo sto izvan popisa razlikuje.
#
# Koraci:
#   1. provjera: HEAD = ocekivani commit; tests/TestData/ bez izmjena (iskljucene mape se ne gledaju);
#      bez -Only i src/ mora biti cist; s -Only src/ smije imati radne izmjene (ispravak koji se blagoslivlja)
#   2. manifest iz git ls-files; s -Only mora ostati IDENTICAN postojecem (inace STOP)
#   3. dotnet test samo blagoslova - test NAMJERNO pada i ispisuje sazetak
param(
    [Parameter(Mandatory = $true)][string]$ExpectedCommit,
    [string]$Only = ""
)

# E1 (vlasnik, 2026-10-12): jedine datoteke koje selektivni blagoslov smije prepisati.
$ApprovedOnly = @("ByVendor/sub_93x51.dxf", "ByVendor/LUBANJA_sub_200x190.dxf")

$ErrorActionPreference = "Stop"
# Git ispisuje UTF-8; bez ovoga Windows PowerShell 5.1 kvari ne-ASCII imena datoteka u manifestu.
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$root = Resolve-Path (Join-Path $PSScriptRoot "..")
Set-Location $root

$onlyList = @($Only.Split(";") | ForEach-Object { $_.Trim().Replace("\", "/") } | Where-Object { $_ -ne "" })
if ($onlyList.Count -gt 0) {
    $notApproved = @($onlyList | Where-Object { $ApprovedOnly -notcontains $_ })
    if ($notApproved.Count -gt 0 -or $onlyList.Count -ne $ApprovedOnly.Count) {
        Write-Error ("-Only smije sadrzavati tocno odobrene datoteke: " + ($ApprovedOnly -join "; ") + ". Dobiveno: " + ($onlyList -join "; ") + ". STOP.")
    }
}

$head = (git rev-parse HEAD).Trim()
if (-not $head.StartsWith($ExpectedCommit)) {
    Write-Error "HEAD je $head, ocekivano $ExpectedCommit. STOP."
}

$dirtyData = git status --porcelain -- tests/TestData ":!tests/TestData/ByVendor/dwg dopuna" ":!tests/TestData/ByVendor/examples dwg dxf"
if ($dirtyData) {
    Write-Host $dirtyData
    Write-Error "tests/TestData/ ima izmjene ili nepracene datoteke (izvan iskljucenih mapa). STOP."
}

if ($onlyList.Count -eq 0) {
    $dirtySrc = git status --porcelain -- src
    if ($dirtySrc) {
        Write-Host $dirtySrc
        Write-Error "src/ ima izmjene; opci blagoslov trazi cisto stablo. STOP."
    }
} else {
    Write-Host "Selektivni blagoslov; radne izmjene u src/ (pregled):"
    git status --short -- src
}

$manifest = Join-Path $root "tests\Inostvor.Integration.Tests\Golden\R0\manifest.txt"
New-Item -ItemType Directory -Force -Path (Split-Path $manifest) | Out-Null
$fresh = @(git -c core.quotepath=off ls-files tests/TestData | Where-Object { $_ -match '(?i)\.dxf$' })
if ($onlyList.Count -gt 0) {
    $existing = @(Get-Content -Encoding UTF8 $manifest | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne "" })
    if (Compare-Object $existing $fresh) {
        Write-Error "Manifest iz gita razlikuje se od postojeceg - skup ulaza se promijenio. STOP."
    }
    Write-Host "Manifest nepromijenjen: $($fresh.Count) pracenih DXF datoteka (prije iskljucenja)."
} else {
    $fresh | Set-Content -Encoding utf8 $manifest
    Write-Host "Manifest: $($fresh.Count) pracenih DXF datoteka (prije iskljucenja) -> $manifest"
}

$log = Join-Path $root "tests\Inostvor.Integration.Tests\bin\r0-blagoslov.log"
New-Item -ItemType Directory -Force -Path (Split-Path $log) | Out-Null
$env:INOSTVOR_R0_BLESS = "1"
$env:INOSTVOR_R0_COMMIT = $head
$env:INOSTVOR_R0_BLESS_ONLY = ($onlyList -join ";")
# PowerShell 5.1: uz "Stop" i preusmjeravanje *> svaki redak stderr-a postaje prekidna greska (NativeCommandError),
# pa skripta pukne prije sazetka. Za dotnet test vrijedi izlazni kod, ne stderr.
$ErrorActionPreference = "Continue"
$start = Get-Date
try {
    dotnet test tests\Inostvor.Integration.Tests --nologo --filter "FullyQualifiedName~R0BaselineTests.Blagoslov_ZapisujeBazuIPada" *> $log
    $code = $LASTEXITCODE
}
finally {
    Remove-Item Env:\INOSTVOR_R0_BLESS -ErrorAction SilentlyContinue
    Remove-Item Env:\INOSTVOR_R0_COMMIT -ErrorAction SilentlyContinue
    Remove-Item Env:\INOSTVOR_R0_BLESS_ONLY -ErrorAction SilentlyContinue
    $ErrorActionPreference = "Stop"
}

Write-Host "dotnet test izlazni kod: $code (ocekivano razlicit od 0 - blagoslov namjerno pada). Puni izlaz: $log"
$summary = Get-ChildItem -Path (Join-Path $root "tests\Inostvor.Integration.Tests\bin") -Recurse -Filter "blagoslov-sazetak.txt" |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($summary -and $summary.LastWriteTime -gt $start) {
    Write-Host "----- SAZETAK BLAGOSLOVA ($($summary.FullName)) -----"
    Get-Content -Encoding UTF8 $summary.FullName
} else {
    Write-Host "Sazetak nije nastao u ovom pokretanju - blagoslov je PREKINUT ili nije prosao do kraja. Poruka testa:"
    Select-String -Path $log -Pattern "PREKINUT|BLOKIRAN|STOP|razlike|Error Message" -Context 0,12 | Select-Object -First 5
}

Write-Host "----- izmjene u gitu (samo pregled) -----"
git status --short -- tests/Inostvor.Integration.Tests/Golden/R0
