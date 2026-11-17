param(
    [Parameter(Mandatory = $true)][string]$Label,
    [Parameter(Mandatory = $true)][ValidateSet('clipper', 'clipper2', 'conv')][string]$Mode
)

# Pokreće aplikaciju s ispisom rasporeda (INOSTVOR_NFP_DUMP). U aplikaciji otvori posao, pokreni Presloži/Popuni, pa zatvori aplikaciju.
Set-Location C:\Dev\Inostvor
$dump = "C:\Dev\Inostvor\artifacts\nfp\dump-$Label-$Mode.txt"
if (Test-Path $dump) { Remove-Item $dump }
Remove-Item Env:INOSTVOR_NFP_VERIFY -ErrorAction SilentlyContinue
Remove-Item Env:INOSTVOR_NFP_SHADOW -ErrorAction SilentlyContinue
if ($Mode -eq 'conv') { $env:INOSTVOR_NFP_CONV = '1' } else { $env:INOSTVOR_NFP_CONV = '0' }   # konvolucija je zadana; Clipper se bira s 0
$env:INOSTVOR_NFP_DUMP = $dump
Write-Host "Ispis rasporeda: $dump  (mod: $Mode)"
& .\src\Inostvor.App\bin\x64\Debug\net9.0-windows10.0.19041.0\win-x64\Inostvor.App.exe
if (Test-Path $dump) { Write-Host "Zapisano redaka: $((Get-Content $dump).Count)" } else { Write-Host "UPOZORENJE: nema ispisa - nesting nije pokrenut?" }
