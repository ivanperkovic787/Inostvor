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
#   2. manifest iz git ls-files; s -Only skup R0 (nakon iskljucenja mapa) mora ostati IDENTICAN postojecem - provjerava
#      test prije ikakvog zapisivanja (inace STOP); sirova razlika u iskljucenim mapama ispisuje se i biljezi u zaglavlje
#   3. dotnet test samo blagoslova - test NAMJERNO pada i ispisuje sazetak
param(
    [Parameter(Mandatory = $true)][string]$ExpectedCommit,
    [string]$Only = ""
)

# B1 korak W3 (vlasnik, GO 2026-10-22): jedine datoteke koje selektivni blagoslov smije prepisati (SPLINE po ogradi
# zakrivljenosti; docs/design/R3-DWG-PLAN.md par. 16.20).
# Povijest: E1 (2026-10-12) - ByVendor/sub_93x51.dxf i ByVendor/LUBANJA_sub_200x190.dxf;
#           RG korak E - ByVendor/LUBANJA_sub_200x190.dxf;
#           R2 korak D - grunf_boljenesto_700x850, grunf_hajduk_800x1000, hajduk_210x210_plasma, sub_93x51,
#           spline_closed, spline_wave;
#           Common v5.1 V4 (2026-10-18) - LUBANJA_sub_200x190, sub_93x51, ellipse_arc, ellipse_full,
#           insert_nonuniform_scale.
$ApprovedOnly = @(
    "ByVendor/grunf_boljenesto_700x850.dxf",
    "ByVendor/grunf_hajduk_800x1000.dxf",
    "ByVendor/hajduk_210x210_plasma.dxf",
    "ByVendor/sub_93x51.dxf",
    "Decorative/spline_closed.dxf",
    "Decorative/spline_wave.dxf"
)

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

# B1 W1 (vlasnik, GO 2026-10-19): References/R3/dxf-characterization.json je odobreno ponovno snimljena referenca R3
# testa (nije ulaz R0 - R0 cita samo .dxf), pa se ovdje ne smatra izmjenom ulaznih podataka.
$dirtyData = git status --porcelain -- tests/TestData ":!tests/TestData/ByVendor/dwg dopuna" ":!tests/TestData/ByVendor/examples dwg dxf" ":!tests/TestData/References/R3/dxf-characterization.json"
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
$freshFile = Join-Path $root "tests\Inostvor.Integration.Tests\bin\r0-svjez-manifest.txt"
if ($onlyList.Count -gt 0) {
    # RG-E (vlasnik, opcija a): skup ulaza provjerava TEST nad skupom R0 (nakon iskljucenja mapa) i prekida PRIJE
    # zapisivanja ako se on razlikuje. Ovdje se samo ispisuje sirova razlika; manifest.txt se ne mijenja.
    $existing = @(Get-Content -Encoding UTF8 $manifest | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne "" })
    $rawDiff = @(Compare-Object $existing $fresh)
    if ($rawDiff.Count -gt 0) {
        Write-Host "Sirova razlika git / manifest.txt (odlucuje skup R0 u testu; manifest.txt se ne mijenja):"
        foreach ($d in $rawDiff) {
            if ($d.SideIndicator -eq "=>") { Write-Host ("  + samo u gitu: " + $d.InputObject) }
            else { Write-Host ("  - samo u manifest.txt: " + $d.InputObject) }
        }
    } else {
        Write-Host "Manifest nepromijenjen: $($fresh.Count) pracenih DXF datoteka (prije iskljucenja)."
    }
    New-Item -ItemType Directory -Force -Path (Split-Path $freshFile) | Out-Null
    $fresh | Set-Content -Encoding utf8 $freshFile
} else {
    $fresh | Set-Content -Encoding utf8 $manifest
    Write-Host "Manifest: $($fresh.Count) pracenih DXF datoteka (prije iskljucenja) -> $manifest"
}

$log = Join-Path $root "tests\Inostvor.Integration.Tests\bin\r0-blagoslov.log"
New-Item -ItemType Directory -Force -Path (Split-Path $log) | Out-Null
$env:INOSTVOR_R0_BLESS = "1"
$env:INOSTVOR_R0_COMMIT = $head
$env:INOSTVOR_R0_BLESS_ONLY = ($onlyList -join ";")
$env:INOSTVOR_R0_FRESH_MANIFEST = $freshFile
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
    Remove-Item Env:\INOSTVOR_R0_FRESH_MANIFEST -ErrorAction SilentlyContinue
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
