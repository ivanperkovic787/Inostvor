# Gradi i pokrece WinUI aplikaciju.
# Koristi ovo umjesto build.ps1 dok rasplecemo XAML/WinUI greske —
# jezgra je vec zelena, nema smisla je graditi svaki put.
$ErrorActionPreference = "Stop"
$app = Join-Path $PSScriptRoot "..\src\Inostvor.App"

# UPOZORENJE NA ELEVACIJU: WinUI 3 file pickeri (Otvori DXF, Spremi, G-kod) NE RADE
# u procesu pokrenutom kao administrator — shell broker padne prije prikaza dijaloga
# i aplikacija se srusi. Pokreni iz OBICNOG PowerShella, ne "Run as administrator".
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
if ($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host "UPOZORENJE: PowerShell je pokrenut KAO ADMINISTRATOR." -ForegroundColor Yellow
    Write-Host "WinUI file pickeri (Otvori DXF / Spremi / G-kod) tada ne rade i rusi se app." -ForegroundColor Yellow
    Write-Host "Zatvori ovaj prozor i pokreni iz OBICNOG PowerShella.`n" -ForegroundColor Yellow
    $answer = Read-Host "Ipak nastaviti? (nije preporuceno) [d/N]"
    if ($answer -ne 'd') { throw "Prekinuto: pokreni iz ne-elevated PowerShella." }
}

Write-Host "=== BUILD Inostvor.App (WinUI) ===" -ForegroundColor Cyan
dotnet build $app -c Debug
if ($LASTEXITCODE -ne 0) { throw "Build aplikacije neuspjesan." }

Write-Host "`n=== POKRETANJE ===" -ForegroundColor Green
Write-Host "Log datoteka: $env:LOCALAPPDATA\Inostvor\logs\" -ForegroundColor DarkGray
dotnet run --project $app -c Debug --no-build
