param(
    [Parameter(Mandatory = $true)][string]$Label,
    [double]$Tolerance = 0.01,
    [string]$ModeA = 'clipper',
    [string]$ModeB = 'conv'
)

# Usporedba rasporeda PO DIJELU: dump-<Label>-<ModeA>.txt (referenca) naspram dump-<Label>-<ModeB>.txt.
# Primjerci istog dijela su zamjenjivi (redoslijed pri jednakoj povrsini ovisi o Id-evima koji se u aplikaciji stvaraju iznova pri svakom runu),
# zato se za svaku pretragu i svaki dio skup (kut, X, Y) uparuje: svaki polozaj reference mora imati polozaj istog dijela i ISTOG kuta
# unutar tolerancije u drugom rasporedu. Neuparen polozaj = razlika u odluci.
$inv = [System.Globalization.CultureInfo]::InvariantCulture
$a = Get-Content "C:\Dev\Inostvor\artifacts\nfp\dump-$Label-$ModeA.txt"
$b = Get-Content "C:\Dev\Inostvor\artifacts\nfp\dump-$Label-$ModeB.txt"
Write-Host "Posao: $Label   redaka $ModeA=$($a.Count) $ModeB=$($b.Count)"

function Read-Searches($lines) {
    $searches = New-Object System.Collections.Generic.List[object]
    $cur = $null
    foreach ($l in $lines) {
        if ($l.StartsWith('#')) {
            $cur = [pscustomobject]@{ Header = $l; Parts = @{}; Unplaced = @{} }
            $searches.Add($cur)
        }
        else {
            $f = $l.Split(';')
            if ($f[1] -eq '-') {
                if (-not $cur.Unplaced.ContainsKey($f[0])) { $cur.Unplaced[$f[0]] = 0 }
                $cur.Unplaced[$f[0]]++
            }
            else {
                if (-not $cur.Parts.ContainsKey($f[0])) { $cur.Parts[$f[0]] = New-Object System.Collections.Generic.List[object] }
                $cur.Parts[$f[0]].Add([pscustomobject]@{
                    X = [double]::Parse($f[1], $inv); Y = [double]::Parse($f[2], $inv); Kut = [double]::Parse($f[3], $inv) })
            }
        }
    }
    return , $searches
}

$sa = Read-Searches $a
$sb = Read-Searches $b
$diffs = New-Object System.Collections.Generic.List[string]
$exact = 0; $within = 0; $maxDev = 0.0; $pieces = 0
if ($sa.Count -ne $sb.Count) { $diffs.Add("razlicit broj pretraga: $($sa.Count) naspram $($sb.Count)") }

for ($s = 0; $s -lt [Math]::Min($sa.Count, $sb.Count); $s++) {
    $x = $sa[$s]; $y = $sb[$s]
    if ($x.Header -ne $y.Header) { $diffs.Add("pretraga $($s + 1): zaglavlje '$($x.Header)' naspram '$($y.Header)'") }
    foreach ($part in $x.Parts.Keys) {
        $listA = $x.Parts[$part]
        # Bez "if" izraza: PowerShell bi listu s jednim elementom raspakirao u skalar (Count ostaje prazan).
        $listB = New-Object System.Collections.Generic.List[object]
        if ($y.Parts.ContainsKey($part)) { $listB = $y.Parts[$part] }
        if ($listA.Count -ne $listB.Count) { $diffs.Add("pretraga $($s + 1), dio ${part}: smjesteno $($listA.Count) naspram $($listB.Count)") }
        $used = New-Object 'System.Collections.Generic.HashSet[int]'
        foreach ($pa in $listA) {
            $pieces++
            $best = -1; $bestDev = [double]::MaxValue
            for ($j = 0; $j -lt $listB.Count; $j++) {
                if ($used.Contains($j) -or $listB[$j].Kut -ne $pa.Kut) { continue }
                $dev = [Math]::Max([Math]::Abs($pa.X - $listB[$j].X), [Math]::Abs($pa.Y - $listB[$j].Y))
                if ($dev -lt $bestDev) { $bestDev = $dev; $best = $j }
            }
            if ($best -lt 0 -or $bestDev -gt $Tolerance) {
                $diffs.Add("pretraga $($s + 1), dio ${part}: polozaj ($([Math]::Round($pa.X, 3)); $([Math]::Round($pa.Y, 3))) kut $($pa.Kut) nema pandana u drugom rasporedu (najblize $([Math]::Round($bestDev, 3)) mm)")
            }
            else {
                [void]$used.Add($best)
                if ($bestDev -gt $maxDev) { $maxDev = $bestDev }
                if ($bestDev -eq 0) { $exact++ } else { $within++ }
            }
        }
    }
    foreach ($part in $y.Parts.Keys) {
        if (-not $x.Parts.ContainsKey($part)) { $diffs.Add("pretraga $($s + 1), dio ${part}: smjesten samo u drugom rasporedu") }
    }
}

Write-Host "Polozaja: $pieces   tocno jednako: $exact   unutar $Tolerance mm: $within   najveci otklon: $([Math]::Round($maxDev, 6)) mm   razlika u odluci: $($diffs.Count)"
if ($diffs.Count -gt 0) {
    $diffs | Select-Object -First 20 | ForEach-Object { Write-Host "  - $_" }
    Write-Host "REZULTAT: RAZLIKE"
    exit 1
}
Write-Host "REZULTAT: ISTI RASPORED (po dijelu, primjerci istog dijela zamjenjivi)"
