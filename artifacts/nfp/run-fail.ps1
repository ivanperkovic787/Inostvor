param(
    [Parameter(Mandatory = $true)][string]$Label
)

# Pokreće aplikaciju s konvolucijom i ispisom lanaca za koje je praćenje odustalo (INOSTVOR_NFP_DUMP_FAIL).
# U aplikaciji otvori posao, pokreni Presloži/Popuni, pa zatvori aplikaciju. Izlaz: artifacts\nfp\fail-<Label>.txt
Set-Location C:\Dev\Inostvor
$dump = "C:\Dev\Inostvor\artifacts\nfp\fail-$Label.txt"
if (Test-Path $dump) { Remove-Item $dump }
Remove-Item Env:INOSTVOR_NFP_VERIFY -ErrorAction SilentlyContinue
Remove-Item Env:INOSTVOR_NFP_SHADOW -ErrorAction SilentlyContinue
Remove-Item Env:INOSTVOR_NFP_DUMP -ErrorAction SilentlyContinue
$env:INOSTVOR_NFP_CONV = '1'
$env:INOSTVOR_NFP_DUMP_FAIL = $dump
Write-Host "Ispis neuspjelih praćenja: $dump"
& .\src\Inostvor.App\bin\x64\Debug\net9.0-windows10.0.19041.0\win-x64\Inostvor.App.exe
if (Test-Path $dump) { Write-Host "Zapisano redaka: $((Get-Content $dump).Count)" } else { Write-Host "Nema ispisa - praćenje nije odustajalo ili nesting nije pokrenut." }
