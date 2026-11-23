# Prijenosna verzija INOSTVOR-a: self-contained win-x64 publish + zip.
# Pokretanje iz korijena repoa:  .\publish-portable.ps1
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$out = Join-Path $PSScriptRoot 'artifacts\portable\Inostvor'
$zip = Join-Path $PSScriptRoot 'artifacts\portable\Inostvor-portable.zip'

if (Test-Path $out) { Remove-Item $out -Recurse -Force }
if (Test-Path $zip) { Remove-Item $zip -Force }

dotnet publish src\Inostvor.App -c Release -r win-x64 --self-contained true -p:Platform=x64 -o $out
if ($LASTEXITCODE -ne 0) { throw "publish nije uspio (kod $LASTEXITCODE)" }

Compress-Archive -Path "$out\*" -DestinationPath $zip -Force
$mb = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host "Gotovo: $zip ($mb MB). Raspakiraj i pokreni Inostvor.App.exe."
