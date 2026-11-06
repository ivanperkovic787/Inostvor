<#
.SYNOPSIS
  R3-E E3 (R3-D22) + R3-D19 b: referentni publish aplikacije i provjera STVARNIH izlaznih datoteka i obavijesti.

.DESCRIPTION
  1. Gradi Inostvor.App (x64) i u izlazu builda (putanja iz MSBuilda: TargetDir) provjerava sve ispod.
  2. Radi referentni publish u artifacts\publish-check\publish (win-x64, x64, self-contained) i provjerava isto.
  3. U obje mape:
     a) obvezne datoteke (exe, SVI projektni assemblyji, kljucni vanjski assemblyji i nativne biblioteke,
        THIRD-PARTY-NOTICES.txt); prazna datoteka (0 B) vrijedi kao da nedostaje;
     b) E3 blokovi licenci (ACadSharp, CSUtilities): SHA-256 nakon normalizacije (CRLF -> LF, rubne praznine);
     c) R3-D19 b kazalo (BEGIN/END INDEX): svaka navedena datoteka licence postoji u izlazu i BAJTNO je jednaka
        izvoru u src\Inostvor.App (SHA-256 sirovih bajtova, bez normalizacije); u izlaznoj mapi licenses nema
        datoteka kojih nema u kazalu;
     d) pokrivenost: paket iz Inostvor.App.deps.json je DISTRIBUIRAN ako barem jedna njegova datoteka stvarno
        postoji u izlazu; svaki distribuirani paket mora biti u kazalu (Packages), a svaki paket iz kazala mora
        biti distribuiran (nema zastarjelih zapisa) - strogo u publish izlazu (distribucija); u izlazu builda
        paket iz kazala bez datoteka je INFO. Paketi bez datoteka u izlazu samo se ispisuju (INFO);
     e) pripadnost: SVAKA datoteka u izlazu mora pripadati aplikaciji (Inostvor.*, *.xbf, resources.pri,
        obavijesti) ili distribuiranom paketu - po deps.json, a za datoteke koje deps.json ne navodi (npr.
        samostalno ugradjeni Windows App SDK) po imenu datoteke u mapi tog paketa u lokalnom NuGet cacheu,
        ukljucujuci datoteke unutar .msix/.appx u toj mapi;
     f) svaki projektni assembly iz deps.json mora biti u izlazu i u popisu obveznih datoteka skripte;
     g) (samo publish) paket koji deps.json navodi s datotekama, a nijedna nije u izlazu, je neuspjeh.
  4. Provjerava da skripta nije promijenila izvore (git status prije = poslije za src, tests, docs, sln, pakete).
  Build i publish rade restore u zakljucanom nacinu (RestoreLockedMode=true): lock datoteke se nikad ne prepisuju.

  Pise SAMO u artifacts\publish-check. Ne ulazi u gate. Izlaz: 0 = sve OK, 1 = barem jedan neuspjeh (popisan).

  NAPOMENA: prolaz ove provjere NIJE dozvola za javnu distribuciju - EULA i pravna provjera (R3-D19 c).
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
$appSource = Join-Path $root 'src\Inostvor.App'
New-Item -ItemType Directory -Force $work | Out-Null

$failures = New-Object System.Collections.Generic.List[string]
function Add-Fail([string]$message) { $failures.Add($message); Write-Host ("FAIL: " + $message) -ForegroundColor Red }
function Write-Ok([string]$message) { Write-Host ("OK:   " + $message) -ForegroundColor Green }
function Write-Info([string]$message) { Write-Host ("INFO: " + $message) }

# SHA-256 normaliziranog bloka licence (LF, bez rubnih praznina) - isti algoritam kao R3eLicenseNoticesTests.
$expectedSha = [ordered]@{
    'ACadSharp'   = 'E0F8D7CEB64FEABD72CD58D526692283BB08C34142E82A603D06139F9CCA22F2'
    'CSUtilities' = 'E6A25B6D80220BC31C4391DB542DF02942F0D6971FCDFB90D287C7669290D8E2'
}

# Obvezne datoteke: SVI projektni assemblyji koji ulaze u aplikaciju (Inostvor.App i njezin tranzitivni skup
# ProjectReference; R3PublishCheckCoverageTests provjerava da popis pokriva csproj), kljucni vanjski assemblyji i
# nativne biblioteke te obavijesti. Prazna (0 B) datoteka vrijedi kao da ne postoji.
$requiredFiles = @(
    # aplikacija
    'Inostvor.App.exe',
    'Inostvor.App.dll',
    # projektni assemblyji (izravni i tranzitivni ProjectReference)
    'Inostvor.Kernel.dll',
    'Inostvor.Core.dll',
    'Inostvor.Sdk.dll',
    'Inostvor.Cad.dll',
    'Inostvor.Cad.Dxf.dll',
    'Inostvor.Cad.Dwg.dll',
    'Inostvor.Cam.dll',
    'Inostvor.Data.dll',
    'Inostvor.Geometry.dll',
    'Inostvor.Import.Common.dll',
    'Inostvor.Import.AcadSharp.dll',
    'Inostvor.Import.NetDxf.dll',
    'Inostvor.Post.dll',
    'Inostvor.Rendering.dll',
    'Inostvor.ViewModels.dll',
    # vanjski assemblyji i nativne biblioteke koji nose licence iz kazala
    'ACadSharp.dll',
    'netDxf.dll',
    'Clipper2Lib.dll',
    'Dapper.dll',
    'Microsoft.Data.Sqlite.dll',
    'e_sqlite3.dll',
    'SkiaSharp.dll',
    'libSkiaSharp.dll',
    'CommunityToolkit.Mvvm.dll',
    'Serilog.dll',
    'Serilog.Extensions.Hosting.dll',
    'Serilog.Sinks.File.dll',
    'System.Drawing.Common.dll',
    'Microsoft.Win32.SystemEvents.dll',
    'System.Private.Windows.Core.dll',
    # obavijesti
    'THIRD-PARTY-NOTICES.txt'
)

$nugetRoot = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }

function Read-NormalizedText([string]$path) { return [System.IO.File]::ReadAllText($path).Replace("`r`n", "`n") }

function Get-LicenseBlocks([string]$path) {
    $text = Read-NormalizedText $path
    $options = [System.Text.RegularExpressions.RegexOptions]::Multiline -bor [System.Text.RegularExpressions.RegexOptions]::Singleline
    $regex = New-Object System.Text.RegularExpressions.Regex('^===== BEGIN LICENSE: (?<name>[^=\n]+?) =====\n(?<body>.*?)\n===== END LICENSE: \k<name> =====$', $options)
    $blocks = @{}
    foreach ($m in $regex.Matches($text)) {
        $blocks[$m.Groups['name'].Value] = $m.Groups['body'].Value.Trim()
    }
    return $blocks
}

# Kazalo: zapisi [Ime] s poljima "Kljuc: vrijednost" izmedju BEGIN/END INDEX (isti format kao R3d19bLicenseFilesTests).
function Get-NoticeIndex([string]$path) {
    $text = Read-NormalizedText $path
    $options = [System.Text.RegularExpressions.RegexOptions]::Multiline -bor [System.Text.RegularExpressions.RegexOptions]::Singleline
    $m = [System.Text.RegularExpressions.Regex]::Match($text, '^===== BEGIN INDEX =====\n(?<body>.*?)\n===== END INDEX =====$', $options)
    if (-not $m.Success) { return $null }
    $index = [ordered]@{}
    $current = $null
    foreach ($raw in $m.Groups['body'].Value.Split("`n")) {
        $line = $raw.Trim()
        if ($line.Length -eq 0) { continue }
        if ($line.StartsWith('[') -and $line.EndsWith(']')) {
            $current = @{}
            $index[$line.Substring(1, $line.Length - 2)] = $current
            continue
        }
        $colon = $line.IndexOf(':')
        if ($null -eq $current -or $colon -le 0) { return $null }
        $current[$line.Substring(0, $colon)] = $line.Substring($colon + 1).Trim()
    }
    return $index
}

function Get-Sha256Text([string]$text) {
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($text)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { return ([System.BitConverter]::ToString($sha.ComputeHash($bytes))).Replace('-', '') }
    finally { $sha.Dispose() }
}

function Get-RelativePath([string]$base, [string]$full) {
    return $full.Substring($base.TrimEnd('\').Length + 1)
}

# Indeks imena datoteka u mapi paketa (NuGet cache) - za datoteke koje deps.json ne navodi. Ukljucuje i datoteke
# UNUTAR .msix/.appx paketa u mapi paketa (samostalno ugradjeni Windows App SDK raspakira runtime iz MSIX-a).
Add-Type -AssemblyName System.IO.Compression.FileSystem
$packageFileCache = @{}
function Get-PackageFileNames([string]$libKey) {
    if (-not $packageFileCache.ContainsKey($libKey)) {
        $parts = $libKey.Split('/')
        $id = $parts[0] -replace '^runtimepack\.', ''
        $dir = Join-Path $nugetRoot (Join-Path $id.ToLowerInvariant() $parts[1])
        $names = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
        if (Test-Path -LiteralPath $dir) {
            foreach ($f in Get-ChildItem -LiteralPath $dir -Recurse -File -ErrorAction SilentlyContinue) {
                [void]$names.Add($f.Name)
                if ($f.Extension -eq '.msix' -or $f.Extension -eq '.appx') {
                    $zip = [System.IO.Compression.ZipFile]::OpenRead($f.FullName)
                    try { foreach ($e in $zip.Entries) { if ($e.Name) { [void]$names.Add([System.Uri]::UnescapeDataString($e.Name)) } } }
                    finally { $zip.Dispose() }
                }
            }
        }
        $packageFileCache[$libKey] = $names
    }
    # Zarez: PowerShell inace "razmota" kolekciju pri povratu (prazan skup -> $null, jedan clan -> string).
    return , $packageFileCache[$libKey]
}

function Test-OutputFolder([string]$label, [string]$dir, [bool]$isDistribution) {
    if (-not (Test-Path -LiteralPath $dir)) { Add-Fail ("{0}: mapa ne postoji: {1}" -f $label, $dir); return }
    $dir = (Resolve-Path -LiteralPath $dir).Path.TrimEnd('\')
    Write-Host ("--- {0}: {1}" -f $label, $dir)
    foreach ($file in $requiredFiles) {
        $requiredPath = Join-Path $dir $file
        if (-not (Test-Path -LiteralPath $requiredPath -PathType Leaf)) { Add-Fail ("{0}: nedostaje {1}" -f $label, $file) }
        elseif ((Get-Item -LiteralPath $requiredPath).Length -le 0) { Add-Fail ("{0}: {1} je prazna datoteka (0 B)" -f $label, $file) }
        else { Write-Ok ("{0}: {1}" -f $label, $file) }
    }

    $notices = Join-Path $dir 'THIRD-PARTY-NOTICES.txt'
    if (-not (Test-Path -LiteralPath $notices)) { return }

    # b) E3 blokovi (normalizirani SHA).
    $blocks = Get-LicenseBlocks $notices
    foreach ($name in $expectedSha.Keys) {
        if (-not $blocks.ContainsKey($name)) { Add-Fail ("{0}: nema bloka licence {1}" -f $label, $name); continue }
        $actual = Get-Sha256Text $blocks[$name]
        if ($actual -eq $expectedSha[$name]) { Write-Ok ("{0}: licenca {1} (SHA bloka {2})" -f $label, $name, $actual) }
        else { Add-Fail ("{0}: licenca {1} ima SHA {2}, ocekivano {3}" -f $label, $name, $actual, $expectedSha[$name]) }
    }

    # c) Kazalo i bajtno identicne datoteke licenci.
    $index = Get-NoticeIndex $notices
    if ($null -eq $index) { Add-Fail ("{0}: kazalo (BEGIN/END INDEX) nedostaje ili je neispravno" -f $label); return }
    $indexFiles = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    $indexPackages = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in $index.GetEnumerator()) {
        foreach ($f in ($entry.Value['Files'] -split ';')) {
            $f = $f.Trim()
            if ($f -and $f -ne 'inline') { [void]$indexFiles.Add($f) }
        }
        if ($entry.Value.ContainsKey('Packages')) {
            foreach ($p in ($entry.Value['Packages'] -split ',')) { if ($p.Trim()) { [void]$indexPackages.Add($p.Trim()) } }
        }
    }
    $licenseOk = 0
    foreach ($f in $indexFiles) {
        $rel = $f.Replace('/', '\')
        $outFile = Join-Path $dir $rel
        $srcFile = Join-Path $appSource $rel
        if (-not (Test-Path -LiteralPath $outFile)) { Add-Fail ("{0}: nedostaje datoteka licence {1}" -f $label, $f); continue }
        if (-not (Test-Path -LiteralPath $srcFile)) { Add-Fail ("{0}: nema izvora datoteke licence {1}" -f $label, $srcFile); continue }
        $a = (Get-FileHash -LiteralPath $outFile -Algorithm SHA256).Hash
        $b = (Get-FileHash -LiteralPath $srcFile -Algorithm SHA256).Hash
        if ($a -ne $b) { Add-Fail ("{0}: {1} nije bajtno jednaka izvoru ({2} != {3})" -f $label, $f, $a, $b) } else { $licenseOk++ }
    }
    Write-Ok ("{0}: kazalo {1} komponenti; {2}/{3} datoteka licenci bajtno jednako izvoru" -f $label, $index.Count, $licenseOk, $indexFiles.Count)
    $licDir = Join-Path $dir 'licenses'
    if (Test-Path -LiteralPath $licDir) {
        $extraLic = @(Get-ChildItem -LiteralPath $licDir -Recurse -File | ForEach-Object { (Get-RelativePath $dir $_.FullName).Replace('\', '/') } | Where-Object { -not $indexFiles.Contains($_) })
        foreach ($x in $extraLic) { Add-Fail ("{0}: datoteka licence izvan kazala: {1}" -f $label, $x) }
    }

    # deps.json izlaza i STVARNE datoteke u izlazu (paket je distribuiran samo ako mu datoteka postoji).
    $depsPath = Join-Path $dir 'Inostvor.App.deps.json'
    if (-not (Test-Path -LiteralPath $depsPath)) { Add-Fail ("{0}: nema Inostvor.App.deps.json" -f $label); return }
    $deps = Get-Content -Raw -LiteralPath $depsPath | ConvertFrom-Json

    $allFiles = @(Get-ChildItem -LiteralPath $dir -Recurse -File | ForEach-Object { Get-RelativePath $dir $_.FullName })
    $present = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($r in $allFiles) { [void]$present.Add($r) }

    $assetOwner = @{}      # relativna putanja u izlazu (lower) -> paket
    $declaredByPackage = @{}   # paket -> relativne putanje koje deps.json navodi (bez _._ rezerviranih mjesta)
    $libs = @()
    foreach ($lib in $deps.libraries.PSObject.Properties) {
        if ($lib.Value.type -eq 'project') { continue }
        $libs += $lib.Name
    }
    foreach ($target in $deps.targets.PSObject.Properties) {
        foreach ($lib in $target.Value.PSObject.Properties) {
            if ($libs -notcontains $lib.Name) { continue }
            foreach ($kind in 'runtime', 'native', 'resources') {
                $group = $lib.Value.$kind
                if ($null -eq $group) { continue }
                foreach ($asset in $group.PSObject.Properties) {
                    $leaf = Split-Path $asset.Name -Leaf
                    $rel = if ($kind -eq 'resources' -and $asset.Value.locale) { Join-Path $asset.Value.locale $leaf } else { $leaf }
                    $assetOwner[$rel.ToLowerInvariant()] = $lib.Name
                    if ($leaf -ne '_._') {
                        if (-not $declaredByPackage.ContainsKey($lib.Name)) { $declaredByPackage[$lib.Name] = New-Object System.Collections.Generic.List[string] }
                        $declaredByPackage[$lib.Name].Add($rel)
                    }
                }
            }
        }
    }

    $distributed = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($k in $assetOwner.Keys) { if ($present.Contains($k)) { [void]$distributed.Add($assetOwner[$k]) } }

    # f) Projektni assemblyji iz deps.json (ProjectReference, izravni i tranzitivni): svaki mora biti u izlazu i u popisu
    #    obveznih datoteka ove skripte (novi projekt bez zapisa u popisu = neuspjeh, ne tihi prolaz).
    $projectCount = 0
    foreach ($lib in $deps.libraries.PSObject.Properties) {
        if ($lib.Value.type -ne 'project') { continue }
        $projectName = $lib.Name.Split('/')[0]
        if ($projectName -ieq 'Inostvor.App') { continue }
        $projectCount++
        $projectDll = $projectName + '.dll'
        if (-not $present.Contains($projectDll)) { Add-Fail ("{0}: projektni assembly {1} iz deps.json nije u izlazu" -f $label, $projectDll) }
        if ($requiredFiles -notcontains $projectDll) { Add-Fail ("{0}: projektni assembly {1} je u deps.json, ali nije u popisu obveznih datoteka skripte" -f $label, $projectDll) }
    }
    if ($projectCount -eq 0) { Add-Fail ("{0}: deps.json ne navodi nijedan projektni assembly (neocekivano)" -f $label) }
    else { Write-Ok ("{0}: projektnih assemblyja u deps.json: {1}; svi u izlazu i u popisu obveznih datoteka" -f $label, $projectCount) }

    # g) Paket koji deps.json navodi s datotekama, a nijedna nije u izlazu: u distribuciji je to neuspjeh (inace bi paket
    #    tiho ispao iz "distribuiranih" i nikad ne bi trazio zapis u kazalu).
    if ($isDistribution) {
        foreach ($p in $declaredByPackage.Keys) {
            $anyPresent = $false
            foreach ($rel in $declaredByPackage[$p]) { if ($present.Contains($rel)) { $anyPresent = $true; break } }
            if (-not $anyPresent) { Add-Fail ("{0}: paket {1} u deps.json navodi datoteke (npr. {2}), a nijedna nije u izlazu" -f $label, $p, $declaredByPackage[$p][0]) }
        }
    }

    # e) Pripadnost svake datoteke u izlazu. Kandidati: paketi iz deps.json i iz kazala (runtime pack se u izlazu
    #    obicnog builda nalazi, a deps.json builda ga ne mora navesti). Paket kojem je pripisana datoteka iz izlaza
    #    po mapi paketa time je DISTRIBUIRAN (stvarna datoteka u izlazu).
    $candidates = @($libs) + @($indexPackages | Where-Object { $libs -notcontains $_ })
    $unattributed = New-Object System.Collections.Generic.List[string]
    $byPackageFolder = @{}
    foreach ($r in $allFiles) {
        $leaf = Split-Path $r -Leaf
        if ($r -like 'licenses\*' -or $r -eq 'THIRD-PARTY-NOTICES.txt' -or $leaf -like 'Inostvor.*' -or $leaf -like '*.xbf' -or $r -eq 'resources.pri') { continue }
        if ($assetOwner.ContainsKey($r.ToLowerInvariant())) { continue }
        $owner = $null
        foreach ($lib in $candidates) {
            if ((Get-PackageFileNames $lib).Contains($leaf)) { $owner = $lib; break }
        }
        if ($owner) { $byPackageFolder[$owner] = 1 + [int]$byPackageFolder[$owner]; [void]$distributed.Add($owner) }
        else { $unattributed.Add($r) }
    }
    foreach ($o in $byPackageFolder.GetEnumerator()) { Write-Info ("{0}: {1} datoteka pripisano paketu {2} po mapi paketa (nisu u deps.json)" -f $label, $o.Value, $o.Key) }
    if ($unattributed.Count -gt 0) {
        Add-Fail ("{0}: {1} datoteka ne pripada ni aplikaciji ni distribuiranom paketu" -f $label, $unattributed.Count)
        $unattributed | Select-Object -First 40 | ForEach-Object { Write-Host ("      " + $_) }
    }
    else { Write-Ok ("{0}: svih {1} datoteka pripisano aplikaciji ili distribuiranom paketu" -f $label, $allFiles.Count) }

    # d) Pokrivenost: svaki distribuirani paket je u kazalu; svaki paket iz kazala je distribuiran.
    foreach ($lib in $distributed) {
        if (-not $indexPackages.Contains($lib)) { Add-Fail ("{0}: distribuirani paket {1} nije u kazalu obavijesti" -f $label, $lib) }
    }
    foreach ($p in $indexPackages) {
        if (-not $distributed.Contains($p)) {
            # Kazalo opisuje DISTRIBUCIJU (publish). Obican build moze biti bez nekih paketa (npr. .NET runtime u
            # framework-dependent buildu) - tada INFO; u publish izlazu svaki paket iz kazala mora postojati.
            if ($isDistribution) { Add-Fail ("{0}: paket {1} je u kazalu, ali nema datoteka u izlazu" -f $label, $p) }
            else { Write-Info ("{0}: paket {1} iz kazala nema datoteka u ovom izlazu (nije distribucija)" -f $label, $p) }
        }
        elseif ($libs -notcontains $p) { Write-Info ("{0}: paket {1} nije u deps.json, ali su mu datoteke u izlazu (pripisano po mapi paketa)" -f $label, $p) }
    }
    foreach ($lib in $libs) {
        if (-not $distributed.Contains($lib) -and -not $indexPackages.Contains($lib)) { Write-Info ("{0}: paket {1} nema datoteka u izlazu (ne distribuira se)" -f $label, $lib) }
    }
    Write-Ok ("{0}: distribuirano paketa {1}, u kazalu {2}" -f $label, $distributed.Count, $indexPackages.Count)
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
        Test-OutputFolder 'build' $targetDir $false
    }
}

# 2) Referentni publish - izlaz je izricito zadan (-o), unutar artifacts.
if (Test-Path -LiteralPath $publishDir) { Remove-Item -LiteralPath $publishDir -Recurse -Force }
# RestoreLockedMode: restore NE smije prepisati lock datoteke; nesklad s lockom = jasan neuspjeh (NU1004).
& dotnet publish src\Inostvor.App\Inostvor.App.csproj -c $Configuration -r win-x64 -p:Platform=x64 --self-contained true -p:RestoreLockedMode=true -o $publishDir -nologo *> (Join-Path $work 'publish.log')
if ($LASTEXITCODE -ne 0) { Add-Fail ("dotnet publish exit {0} (vidi {1})" -f $LASTEXITCODE, (Join-Path $work 'publish.log')) }
else { Test-OutputFolder 'publish' $publishDir $true }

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

Write-Host 'PUBLISH-CHECK: OK (napomena: javna distribucija i dalje NO-GO do R3-D19 c - EULA i pravna provjera)' -ForegroundColor Green
exit 0
