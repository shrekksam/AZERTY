param(
    [string]$ProjectRoot = (Split-Path -Parent $PSScriptRoot),
    [string]$InstallDirectory = "C:\LDPlayer\LDPlayer9",
    [int]$TimeoutSeconds = 20
)

# Code de sortie : 0 = OK, 1 = ECHEC, 2 = NON VERIFIE (LDPlayer absent ou aucune instance).
$ErrorActionPreference = "Stop"
Set-Location $ProjectRoot

$failures = New-Object System.Collections.Generic.List[string]

Write-Host "== Installation LDPlayer =="
$console = Join-Path $InstallDirectory "ldconsole.exe"
$adb = Join-Path $InstallDirectory "adb.exe"
Write-Host "Dossier        : $InstallDirectory"
if (-not (Test-Path $console)) {
    Write-Host "NON VERIFIE : ldconsole.exe introuvable ($console)." -ForegroundColor Yellow
    exit 2
}
if (-not (Test-Path $adb)) {
    $failures.Add("adb.exe introuvable dans $InstallDirectory.")
    Write-Host "adb.exe        : absent" -ForegroundColor Red
}
else { Write-Host "adb.exe        : present" }
Write-Host "ldconsole.exe  : present"

$listOutput = & $console list2 2>&1 | Out-String
$listCode = $LASTEXITCODE
if ($listCode -ne 0) {
    Write-Host "ECHEC : ldconsole list2 a echoue (code $listCode)." -ForegroundColor Red
    Write-Host $listOutput
    exit 1
}

$instances = @()
foreach ($line in ($listOutput -split "`r?`n")) {
    $trimmed = $line.Trim()
    if ($trimmed -eq "") { continue }
    $fields = $trimmed -split ","
    if ($fields.Count -lt 7) { continue }
    $index = 0
    if (-not [int]::TryParse($fields[0], [ref]$index)) { continue }
    $started = ($fields[4].Trim() -eq "1" -or $fields[4].Trim().ToLowerInvariant() -eq "true")
    $pidValue = 0
    [void][int]::TryParse($fields[5], [ref]$pidValue)
    $instances += [pscustomobject]@{ Index = $index; Title = $fields[1]; Started = $started; ProcessId = $pidValue }
}

Write-Host "Instances declarees : $($instances.Count)"
if ($instances.Count -eq 0) {
    Write-Host "NON VERIFIE : aucune instance LDPlayer configuree (creer une instance dans LDPlayer)." -ForegroundColor Yellow
    exit 2
}

# Serials vus par adb, pour verifier la correspondance index <-> serial.
$adbSerials = @()
if (Test-Path $adb) {
    $adbOutput = & $adb devices 2>&1 | Out-String
    foreach ($line in ($adbOutput -split "`r?`n")) {
        $trimmed = $line.Trim()
        if ($trimmed -eq "" -or $trimmed -match "^List of devices" -or $trimmed -match "^\* daemon") { continue }
        $parts = $trimmed -split "\s+"
        if ($parts.Count -ge 2 -and $parts[1] -eq "device") { $adbSerials += $parts[0] }
    }
}

$startedCount = 0
foreach ($instance in $instances) {
    $serial = ""
    if ($instance.Started) {
        $startedCount++
        $serialOutput = & $console adb --index $instance.Index --command get-serialno 2>&1 | Out-String
        $serial = (@($serialOutput -split "`r?`n" | Where-Object { $_.Trim() -ne "" }) | Select-Object -Last 1)
        if ($serial) { $serial = $serial.Trim() }
        if ($serial -match "unknown|error" -or $serial -eq "") {
            $serial = ""
            $failures.Add("Instance #$($instance.Index) ($($instance.Title)) : serial ADB introuvable via ldconsole.")
        }
        elseif ($adbSerials.Count -gt 0 -and ($adbSerials -notcontains $serial)) {
            $failures.Add("Instance #$($instance.Index) ($($instance.Title)) : serial '$serial' absent de 'adb devices'.")
        }
    }
    $stateText = "Arrete"
    if ($instance.Started) { $stateText = "Demarre" }
    $serialText = "non associe"
    if ($serial) { $serialText = $serial }
    Write-Host ("  #{0}  {1,-20} {2,-8} PID={3,-6} serial={4}" -f $instance.Index, $instance.Title, $stateText, $instance.ProcessId, $serialText)
}

if ($startedCount -eq 0) {
    Write-Host "`nNON VERIFIE : aucune instance LDPlayer demarree (correspondance index/serial non verifiable)." -ForegroundColor Yellow
    exit 2
}
if ($failures.Count -gt 0) {
    Write-Host "`nECHEC : $($failures.Count) probleme(s) LDPlayer" -ForegroundColor Red
    $failures | ForEach-Object { Write-Host "  - $_" -ForegroundColor Red }
    exit 1
}
Write-Host "`nOK : $startedCount instance(s) LDPlayer demarree(s), index et serial coherents."
exit 0
