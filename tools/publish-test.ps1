<#
  Prijenosna interna testna distribucija: INOSTVOR-Test-Windows-x64.zip
  Release, win-x64, self-contained, unpackaged (WindowsPackageType=None, WindowsAppSDKSelfContained=true iz csproj-a).
  Ne mijenja csproj ni kod; sve ide kroz parametre naredbe. Ne potpisuje, ne pravi MSI/MSIX.

  Pokretanje:  cd C:\Dev\Inostvor; .\tools\publish-test.ps1
#>
param([string]$Configuration = 'Release')

$ErrorActionPreference = 'Stop'
Set-Location (Split-Path -Parent $PSScriptRoot)

$name   = 'Inostvor-Test-Windows-x64'
$root   = Join-Path (Get-Location) 'artifacts\publish'
$outDir = Join-Path $root $name
$zip    = Join-Path $root 'INOSTVOR-Test-Windows-x64.zip'
$log    = Join-Path $root 'publish-test.log'
$report = Join-Path $root 'publish-test-report.txt'

New-Item -ItemType Directory -Force -Path $root | Out-Null
if (Test-Path $outDir) { Remove-Item -Recurse -Force $outDir }
if (Test-Path $zip)    { Remove-Item -Force $zip }

$cmd = "dotnet publish src\Inostvor.App\Inostvor.App.csproj -c $Configuration -r win-x64 -p:Platform=x64 --self-contained true -o `"$outDir`" -nologo"
Write-Host "NAREDBA: $cmd"
& dotnet publish src\Inostvor.App\Inostvor.App.csproj -c $Configuration -r win-x64 -p:Platform=x64 --self-contained true -o $outDir -nologo *> $log
if ($LASTEXITCODE -ne 0) { Write-Host "PUBLISH PAO (exit $LASTEXITCODE), vidi $log"; exit 1 }

# README-TEST.txt
$readme = @"
INOSTVOR - interna testna verzija (Windows 10/11, x64)

POKRETANJE
1. Raspakirajte ZIP (npr. na C:\Inostvor-Test; izbjegavajte mape s vrlo dugim putanjama).
2. Otvorite mapu.
3. Pokrenite Inostvor.App.exe.

PREDUVJETI
- Windows 10 verzija 1809 (build 17763) ili noviji, ili Windows 11; samo 64-bitni (x64).
- Nije potrebna instalacija .NET-a ni Windows App SDK-a (self-contained, unpackaged).
- Administratorska prava nisu potrebna.
- Ako Windows prikaze SmartScreen upozorenje: aplikacija nije potpisana (interna test verzija);
  "Dodatne informacije" -> "Svejedno pokreni".
- Ako je ZIP preuzet s mreze, prije raspakiranja: desni klik na ZIP -> Svojstva -> "Unblock".

NAPOMENE
- Ovo je interna testna verzija, ne javno izdanje.
- Vasi DXF/DWG crtezi se ne mijenjaju pri otvaranju; "Spremi kao" pise novu datoteku.
- Obavijesti trecih strana: THIRD-PARTY-NOTICES.txt i mapa licenses.
- Ako se aplikacija ne pokrene, posaljite sadrzaj mape Logs (ako postoji) i verziju Windowsa (winver).
"@
Set-Content -LiteralPath (Join-Path $outDir 'README-TEST.txt') -Value $readme -Encoding UTF8

# Provjere paketa (statičke; pokretanje i CAD/CAM provjere radi korisnik)
$checks = New-Object System.Collections.Generic.List[string]
function Check([string]$what, [bool]$ok) { $script:checks.Add(("{0}  {1}" -f ($(if ($ok) { 'OK  ' } else { 'FAIL' })), $what)) }

Check 'Inostvor.App.exe postoji'                 (Test-Path (Join-Path $outDir 'Inostvor.App.exe'))
Check 'hostfxr/coreclr (self-contained .NET)'    ((Test-Path (Join-Path $outDir 'coreclr.dll')) -and (Test-Path (Join-Path $outDir 'hostfxr.dll')))
Check 'Microsoft.WindowsAppRuntime.Bootstrap.dll' (Test-Path (Join-Path $outDir 'Microsoft.WindowsAppRuntime.Bootstrap.dll'))
Check 'Microsoft.ui.xaml.dll / Microsoft.UI.Xaml mapa (WinUI)' ((Test-Path (Join-Path $outDir 'Microsoft.ui.xaml.dll')) -or (Test-Path (Join-Path $outDir 'Microsoft.WinUI.dll')))
Check 'e_sqlite3.dll (SQLite native)'            (Test-Path (Join-Path $outDir 'e_sqlite3.dll'))
Check 'libSkiaSharp.dll (Skia native)'           (Test-Path (Join-Path $outDir 'libSkiaSharp.dll'))
Check 'THIRD-PARTY-NOTICES.txt + licenses'       ((Test-Path (Join-Path $outDir 'THIRD-PARTY-NOTICES.txt')) -and (Test-Path (Join-Path $outDir 'licenses')))

# razvojne putanje u tekstualnim konfiguracijama
$hits = Get-ChildItem $outDir -Recurse -File -Include *.json,*.config,*.xml,*.txt -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -ne 'README-TEST.txt' } |
    Select-String -Pattern 'C:\\Dev\\Inostvor' -SimpleMatch:$false -ErrorAction SilentlyContinue
Check ("nema 'C:\Dev\Inostvor' u tekstualnim datotekama paketa ({0} pogodaka)" -f @($hits).Count) (@($hits).Count -eq 0)

# ZIP
Compress-Archive -Path (Join-Path $outDir '*') -DestinationPath $zip -CompressionLevel Optimal

function Size([string]$p) {
    if ((Get-Item $p).PSIsContainer) { $b = (Get-ChildItem $p -Recurse -File | Measure-Object Length -Sum).Sum } else { $b = (Get-Item $p).Length }
    '{0:N1} MB' -f ($b / 1MB)
}

$tfm = (& dotnet msbuild src\Inostvor.App\Inostvor.App.csproj -nologo -getProperty:TargetFramework -getProperty:RuntimeIdentifier -getProperty:TargetPlatformMinVersion "-p:Configuration=$Configuration" -p:Platform=x64) -join ' '
$files = (Get-ChildItem $outDir -Recurse -File).Count

$lines = @(
    "NAREDBA: $cmd",
    "csproj svojstva: $tfm",
    "Datoteka u paketu: $files",
    "Mapa:  $outDir  ($(Size $outDir))",
    "ZIP:   $zip  ($(Size $zip))",
    "Git HEAD: $(git rev-parse --short HEAD)",
    '',
    'PROVJERE PAKETA:'
) + $checks + @('', 'GIT STATUS (pracene promjene):', (git status --short --untracked-files=no))
$lines | Tee-Object -FilePath $report
Write-Host ''
Write-Host "Izvjestaj: $report"
if ($checks | Where-Object { $_ -like 'FAIL*' }) { exit 2 }
