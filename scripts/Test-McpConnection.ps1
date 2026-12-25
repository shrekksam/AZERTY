param(
    [string]$ProjectRoot = (Split-Path -Parent $PSScriptRoot),
    [int]$TimeoutSeconds = 10
)

# Code de sortie : 0 = OK, 1 = ECHEC, 2 = NON VERIFIE (aucune connexion MCP locale).
# Le jeton Bearer n'est jamais affiche.
$ErrorActionPreference = "Stop"
Set-Location $ProjectRoot

$failures = New-Object System.Collections.Generic.List[string]

Write-Host "== Connexion MCP locale =="
$connectionDir = Join-Path (Join-Path (Join-Path $ProjectRoot "logs") "mcp") "connections"
Write-Host "Repertoire     : $connectionDir"
if (-not (Test-Path $connectionDir)) {
    Write-Host "NON VERIFIE : repertoire de connexions absent (runtime Python/MCP non lance)." -ForegroundColor Yellow
    exit 2
}

$files = @(Get-ChildItem -Path $connectionDir -Filter "*.json" | Sort-Object LastWriteTimeUtc -Descending)
$candidate = $null
$info = $null
foreach ($file in $files) {
    if ($file.Name -notmatch "^(\d+)-(\d+)\.json$") { continue }
    $filePid = [int]$Matches[1]
    $filePort = [int]$Matches[2]
    try { $json = Get-Content $file.FullName -Raw -Encoding UTF8 | ConvertFrom-Json } catch { continue }
    if ($null -eq $json) { continue }
    if ([string]::IsNullOrWhiteSpace($json.url) -or [string]::IsNullOrWhiteSpace($json.token)) { continue }
    if (-not $json.url.StartsWith("http://")) { continue }
    $uri = $null
    if (-not [System.Uri]::TryCreate($json.url, [System.UriKind]::Absolute, [ref]$uri)) { continue }
    $hostOk = ($uri.Host -eq "127.0.0.1" -or $uri.Host -eq "localhost")
    if (-not $hostOk) { continue }
    if ($uri.Port -ne $filePort) { continue }
    if ([string]::IsNullOrWhiteSpace($json.project_directory)) { continue }
    $expected = [System.IO.Path]::GetFullPath($ProjectRoot).TrimEnd('\', '/')
    $actual = [System.IO.Path]::GetFullPath($json.project_directory).TrimEnd('\', '/')
    if ($expected.ToLowerInvariant() -ne $actual.ToLowerInvariant()) { continue }
    $candidate = $file
    $info = $json
    $candidatePid = $filePid
    $candidatePort = $filePort
    break
}

if ($null -eq $info) {
    Write-Host "NON VERIFIE : aucun fichier de connexion <pid>-<port>.json valide." -ForegroundColor Yellow
    exit 2
}
Write-Host "Fichier        : $($candidate.Name) (PID $candidatePid, port $candidatePort)"
Write-Host "Endpoint       : $($info.url)"
Write-Host "Jeton          : present (masque)"

$headers = @{
    "Authorization" = "Bearer $($info.token)"
    "Accept"        = "application/json, text/event-stream"
}

function Read-RpcResult {
    param([string]$Content, [int]$ExpectedId)
    if ([string]::IsNullOrWhiteSpace($Content)) { return $null }
    $text = $Content
    if ($text -match "(?m)^data:") {
        $dataLines = @($text -split "`r?`n" | Where-Object { $_ -match "^data:" } | ForEach-Object { $_.Substring(5).Trim() } | Where-Object { $_ -ne "" -and $_ -ne "[DONE]" })
        if ($dataLines.Count -eq 0) { return $null }
        $text = $dataLines[-1]
    }
    $payload = $text | ConvertFrom-Json
    if ($null -eq $payload.id -or [int]$payload.id -ne $ExpectedId) { throw "Identifiant JSON-RPC inattendu." }
    if ($null -ne $payload.error) { throw "Erreur JSON-RPC : $($payload.error.message)" }
    return $payload.result
}

try {
    $initBody = @{
        jsonrpc = "2.0"
        id      = 1
        method  = "initialize"
        params  = @{
            protocolVersion = "2025-03-26"
            capabilities    = @{}
            clientInfo      = @{ name = "OkScript-Qualification"; version = "2.0" }
        }
    } | ConvertTo-Json -Depth 6 -Compress
    $initResponse = Invoke-WebRequest -Uri $info.url -Method Post -Headers $headers -ContentType "application/json" -Body $initBody -UseBasicParsing -TimeoutSec $TimeoutSeconds
    $initResult = Read-RpcResult -Content $initResponse.Content -ExpectedId 1
    if ($null -eq $initResult -or [string]::IsNullOrWhiteSpace($initResult.protocolVersion)) { throw "Reponse initialize sans version de protocole." }
    Write-Host "Initialize     : OK (protocole $($initResult.protocolVersion), serveur $($initResult.serverInfo.name) $($initResult.serverInfo.version))"

    $sessionId = $null
    try { $sessionId = $initResponse.Headers["MCP-Session-Id"] } catch { }
    if ($sessionId -is [array]) { $sessionId = $sessionId[0] }
    $sessionHeaders = @{
        "Authorization"        = "Bearer $($info.token)"
        "Accept"               = "application/json, text/event-stream"
        "MCP-Protocol-Version" = [string]$initResult.protocolVersion
    }
    if ($sessionId) { $sessionHeaders["MCP-Session-Id"] = [string]$sessionId }

    $notice = @{ jsonrpc = "2.0"; method = "notifications/initialized" } | ConvertTo-Json -Depth 4 -Compress
    Invoke-WebRequest -Uri $info.url -Method Post -Headers $sessionHeaders -ContentType "application/json" -Body $notice -UseBasicParsing -TimeoutSec $TimeoutSeconds | Out-Null

    $listBody = @{ jsonrpc = "2.0"; id = 2; method = "tools/list"; params = @{} } | ConvertTo-Json -Depth 4 -Compress
    $listResponse = Invoke-WebRequest -Uri $info.url -Method Post -Headers $sessionHeaders -ContentType "application/json" -Body $listBody -UseBasicParsing -TimeoutSec $TimeoutSeconds
    $listResult = Read-RpcResult -Content $listResponse.Content -ExpectedId 2
    $tools = @()
    if ($null -ne $listResult -and $null -ne $listResult.tools) { $tools = @($listResult.tools) }
    Write-Host "Outils exposes : $($tools.Count)"
    foreach ($tool in $tools) { Write-Host ("  - {0}" -f $tool.name) }
    if ($tools.Count -eq 0) { $failures.Add("Le serveur MCP repond mais n'expose aucun outil.") }
}
catch {
    $message = $_.Exception.Message
    $message = [regex]::Replace($message, "(?i)(Bearer\s+)[A-Za-z0-9._~+/-]+=*", '$1[REDACTED]')
    $message = $message.Replace([string]$info.token, "[REDACTED]")
    $failures.Add("Echec de la requete MCP : $message")
}

if ($failures.Count -gt 0) {
    Write-Host "`nECHEC : $($failures.Count) probleme(s) MCP" -ForegroundColor Red
    $failures | ForEach-Object { Write-Host "  - $_" -ForegroundColor Red }
    exit 1
}
Write-Host "`nOK : serveur MCP joignable, authentifie et outils lus."
exit 0
