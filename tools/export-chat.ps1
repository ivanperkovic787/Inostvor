# Pretvara razgovor iz Claude izvoza (conversations.json) u citljiv Markdown.
#
# VAZNO: ova skripta je namjerno napisana ciljem ASCII-jem (bez dijakritike i
# posebnih znakova) jer Windows PowerShell 5.1 cita .ps1 kao ANSI kad nema BOM,
# pa bi ne-ASCII znakovi razbili parsiranje.
#
# Koristenje:
#   .\tools\export-chat.ps1 -Json "C:\put\do\conversations.json"
#       -> ispise popis razgovora (indeks, broj poruka, datum, naziv)
#
#   .\tools\export-chat.ps1 -Json "...\conversations.json" -Index 0 -Out "docs\sessions\rc1.md"
#       -> spremi odabrani razgovor kao Markdown
#
# Struktura izvoza se s vremenom mijenja; skripta je defenzivna i pokusava vise
# naziva polja. Ako nesto ne prepozna, javi kako izgleda JSON pa prilagodimo.

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Json,
    [int]$Index = -1,
    [string]$Out
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $Json)) { throw "Datoteka ne postoji: $Json" }

Write-Host "Ucitavam $Json ..." -ForegroundColor Cyan
$data = Get-Content -Raw -Encoding UTF8 $Json | ConvertFrom-Json

# Izvoz je obicno polje razgovora; ponekad omotano u objekt.
if ($data -is [array]) {
    $conversations = $data
}
elseif ($data.PSObject.Properties.Name -contains 'conversations') {
    $conversations = $data.conversations
}
else {
    $conversations = @($data)
}

function Get-Messages($conv) {
    foreach ($p in 'chat_messages', 'messages') {
        if ($conv.PSObject.Properties.Name -contains $p -and $conv.$p) { return $conv.$p }
    }
    return @()
}

function Get-Text($msg) {
    # Noviji format: content = niz blokova {type,text}. Stariji: text.
    if ($msg.PSObject.Properties.Name -contains 'content' -and $msg.content) {
        $parts = foreach ($b in $msg.content) {
            if ($b -is [string]) { $b }
            elseif ($b.PSObject.Properties.Name -contains 'text') { $b.text }
        }
        $joined = ($parts | Where-Object { $_ }) -join "`n`n"
        if ($joined) { return $joined }
    }
    if ($msg.PSObject.Properties.Name -contains 'text') { return $msg.text }
    return ""
}

function Get-Sender($msg) {
    foreach ($p in 'sender', 'role') {
        if ($msg.PSObject.Properties.Name -contains $p -and $msg.$p) { return $msg.$p }
    }
    return "?"
}

# --- Popis razgovora ---
if ($Index -lt 0) {
    Write-Host ""
    Write-Host "Pronadeno razgovora: $($conversations.Count)" -ForegroundColor Green
    Write-Host ""
    for ($i = 0; $i -lt $conversations.Count; $i++) {
        $c = $conversations[$i]
        if ($c.name) { $name = $c.name } else { $name = "(bez naziva)" }
        $count = (Get-Messages $c).Count
        if ($c.created_at) { $date = $c.created_at } else { $date = "" }
        "{0,4}  {1,5} poruka  {2}  {3}" -f $i, $count, $date, $name
    }
    Write-Host ""
    Write-Host "Zatim: .\tools\export-chat.ps1 -Json '$Json' -Index <broj> -Out 'docs\sessions\ime.md'" -ForegroundColor Yellow
    return
}

# --- Izvoz odabranog ---
if ($Index -ge $conversations.Count) {
    throw "Index $Index izvan raspona (0..$($conversations.Count - 1))"
}

$conv = $conversations[$Index]
$messages = Get-Messages $conv
if (-not $Out) { $Out = "docs\sessions\chat-$Index.md" }

$dir = Split-Path -Parent $Out
if ($dir -and -not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }

$sb = [System.Text.StringBuilder]::new()

if ($conv.name) { $title = $conv.name } else { $title = "Razgovor" }
[void]$sb.AppendLine("# $title")
[void]$sb.AppendLine()

if ($conv.created_at) {
    $meta = "_Zapoceto: " + $conv.created_at + " | poruka: " + $messages.Count + "_"
    [void]$sb.AppendLine($meta)
    [void]$sb.AppendLine()
}

[void]$sb.AppendLine("---")
[void]$sb.AppendLine()

foreach ($m in $messages) {
    $sender = Get-Sender $m
    if ($sender -match 'human|user') { $who = "## Ivan" }
    elseif ($sender -match 'assistant|claude') { $who = "## Claude" }
    else { $who = "## $sender" }

    [void]$sb.AppendLine($who)
    if ($m.created_at) {
        [void]$sb.AppendLine()
        [void]$sb.AppendLine("_" + $m.created_at + "_")
    }
    [void]$sb.AppendLine()
    [void]$sb.AppendLine((Get-Text $m))
    [void]$sb.AppendLine()
    [void]$sb.AppendLine("---")
    [void]$sb.AppendLine()
}

$sb.ToString() | Set-Content -Encoding UTF8 $Out
$msgCount = $messages.Count
Write-Host "Spremljeno: $Out ($msgCount poruka)" -ForegroundColor Green
