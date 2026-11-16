Set-Location C:\Dev\Inostvor
Remove-Item Env:INOSTVOR_NFP_VERIFY -ErrorAction SilentlyContinue
$env:INOSTVOR_NFP_CONV = "1"
$env:INOSTVOR_NFP_PROFILE = "1"
& .\src\Inostvor.App\bin\x64\Debug\net9.0-windows10.0.19041.0\win-x64\Inostvor.App.exe
