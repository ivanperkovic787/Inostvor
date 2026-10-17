<#
.SYNOPSIS
  R3-E E3 (R3-D22): referentni publish aplikacije i provjera STVARNIH izlaznih datoteka.

.DESCRIPTION
  1. Gradi Inostvor.App (x64) i u izlazu builda (putanja iz MSBuilda: TargetDir) provjerava komponente i obavijesti.
  2. Radi referentni publish u artifacts\publish-check\publish (win-x64, x64, self-contained) i provjerava isto.
  3. U obje mape provjerava THIRD-PARTY-NOTICES.txt: blokovi licenci (izmedju BEGIN/END LICENSE) imaju ocekivani
     SHA-256 nakon normalizacije zavrsetaka redaka (CRLF -> LF) i rubnih praznina.
  4. Provjerava da skripta nije promijenila izvore (git status prije = poslije za src, tests, docs, sln, pakete).
  Build i publish rade restore u zakljucanom nacinu (RestoreLockedMode=true): lock datoteke se nikad ne prepisuju.

  Pise SAMO u artifacts\publish-check. Ne ulazi u gate. Izlaz: 0 = sve OK, 1 = barem jedan neuspjeh (popisan).

  NAPOMENA: prolaz ove provjere NIJE dozvola za javnu distribuciju - obavijesti za ostale distribuirane
  komponente (R3-D19 b) jos nisu dodane.
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release'
)

# Continue: nativni alati (dotnet, git) pisu na stderr; uspjeh se provjerava preko $LASTEXITCODE.
$ErrorActionPreference = 'Continue'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Set-Location $root

$work = Join-Path $root 'artifacts\publish-check'
$publishDir = Join-Path $work 'publish'
New-Item -ItemType Directory -Force $work | Out-Null

$failures = New-Object System.Collections.Generic.List[string]
function Add-Fail([string]$message) { $failures.Add($message); Write-Host ("FAIL: " + $message) -ForegroundColor Red }
function Write-Ok([string]$message) { Write-Host ("OK:   " + $message) -ForegroundColor Green }

# SHA-256 normaliziranog bloka licence (LF, bez rubnih praznina) - isti algoritam kao R3eLicenseNoticesTests.
$expectedSha = [ordered]@{
    'ACadSharp'   = 'E0F8D7CEB64FEABD72CD58D526692283BB08C34142E82A603D06139F9CCA22F2'
    'CSUtilities' = 'E6A25B6D80220BC31C4391DB542DF02942F0D6971FCDFB90D287C7669290D8E2'
}

$requiredFiles = @(
    'Inostvor.App.exe',
    'Inostvor.App.dll',
    'ACadSharp.dll',
    'Inostvor.Import.AcadSharp.dll',
    'Inostvor.Import.NetDxf.dll',
    'netDxf.dll',
    'THIRD-PARTY-NOTICES.txt'
)

function Get-LicenseBlocks([string]$path) {
    $text = [System.IO.File]::ReadAllText($path).Replace("`r`n", "`n")
    $options = [System.Text.RegularExpressions.RegexOptions]::Multiline -bor [System.Text.RegularExpressions.RegexOptions]::Singleline
    $regex = New-Object System.Text.RegularExpressions.Regex('^===== BEGIN LICENSE: (?<name>[^=\n]+?) =====\n(?<body>.*?)\n===== END LICENSE: \k<name> =====$', $options)
    $blocks = @{}
    foreach ($m in $regex.Matches($text)) {
        $blocks[$m.Groups['name'].Value] = $m.Groups['body'].Value.Trim()
    }
    return $blocks
}

function Get-Sha256Text([string]$text) {
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($text)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { return ([System.BitConverter]::ToString($sha.ComputeHash($bytes))).Replace('-', '') }
    finally { $sha.Dispose() }
}

function Test-OutputFolder([string]$label, [string]$dir) {
    if (-not (Test-Path -LiteralPath $dir)) { Add-Fail ("{0}: mapa ne postoji: {1}" -f $label, $dir); return }
    Write-Host ("--- {0}: {1}" -f $label, $dir)
    foreach ($file in $requiredFiles) {
        if (Test-Path -LiteralPath (Join-Path $dir $file)) { Write-Ok ("{0}: {1}" -f $label, $file) }
        else { Add-Fail ("{0}: nedostaje {1}" -f $label, $file) }
    }

    $notices = Join-Path $dir 'THIRD-PARTY-NOTICES.txt'
    if (Test-Path -LiteralPath $notices) {
        $blocks = Get-LicenseBlocks $notices
        foreach ($name in $expectedSha.Keys) {
            if (-not $blocks.ContainsKey($name)) { Add-Fail ("{0}: nema bloka licence {1}" -f $label, $name); continue }
            $actual = Get-Sha256Text $blocks[$name]
            if ($actual -eq $expectedSha[$name]) { Write-Ok ("{0}: licenca {1} (SHA bloka {2})" -f $label, $name, $actual) }
            else { Add-Fail ("{0}: licenca {1} ima SHA {2}, ocekivano {3}" -f $label, $name, $actual, $expectedSha[$name]) }
        }
    }
}

$guardPaths = @('src', 'tests', 'docs', 'Inostvor.sln', 'Directory.Packages.props')
$before = (& git status --porcelain --untracked-files=all -- $guardPaths) -join "`n"

# 1) Build izlaz - putanju daje MSBuild (ne pretpostavlja se).
& dotnet build src\Inostvor.App\Inostvor.App.csproj -c $Configuration -p:Platform=x64 -p:RestoreLockedMode=true -nologo *> (Join-Path $work 'build.log')
if ($LASTEXITCODE -ne 0) { Add-Fail ("dotnet build exit {0} (vidi {1})" -f $LASTEXITCODE, (Join-Path $work 'build.log')) }
else {
    $targetDir = ((& dotnet msbuild src\Inostvor.App\Inostvor.App.csproj -nologo -getProperty:TargetDir "-p:Configuration=$Configuration" -p:Platform=x64) -join '').Trim()
    if ([string]::IsNullOrWhiteSpace($targetDir)) { Add-Fail 'MSBuild nije vratio TargetDir aplikacije' }
    else {
        if ($targetDir -notmatch '\\bin\\x64\\') { Add-Fail ("izlaz builda nije x64: {0}" -f $targetDir) }
        Test-OutputFolder 'build' $targetDir
    }
}

# 2) Referentni publish - izlaz je izricito zadan (-o), unutar artifacts.
if (Test-Path -LiteralPath $publishDir) { Remove-Item -LiteralPath $publishDir -Recurse -Force }
# RestoreLockedMode: restore NE smije prepisati lock datoteke; nesklad s lockom = jasan neuspjeh (NU1004).
& dotnet publish src\Inostvor.App\Inostvor.App.csproj -c $Configuration -r win-x64 -p:Platform=x64 --self-contained true -p:RestoreLockedMode=true -o $publishDir -nologo *> (Join-Path $work 'publish.log')
if ($LASTEXITCODE -ne 0) { Add-Fail ("dotnet publish exit {0} (vidi {1})" -f $LASTEXITCODE, (Join-Path $work 'publish.log')) }
else { Test-OutputFolder 'publish' $publishDir }

# 3) Izvori nepromijenjeni.
$after = (& git status --porcelain --untracked-files=all -- $guardPaths) -join "`n"
if ($before -ne $after) { Add-Fail 'skripta je promijenila stanje izvora (git status prije != poslije)' }
else { Write-Ok 'izvori nepromijenjeni (git status prije = poslije)' }

Write-Host ''
if ($failures.Count -gt 0) {
    Write-Host ("PUBLISH-CHECK: FAIL ({0})" -f $failures.Count) -ForegroundColor Red
    $failures | ForEach-Object { Write-Host (" - " + $_) }
    exit 1
}

Write-Host 'PUBLISH-CHECK: OK (napomena: javna distribucija i dalje NO-GO do R3-D19 b)' -ForegroundColor Green
exit 0
