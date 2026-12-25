param(
    [string]$ProjectRoot = (Split-Path -Parent $PSScriptRoot),
    [string]$AdbExecutable = "C:\LDPlayer\LDPlayer9\adb.exe",
    [int]$TimeoutSeconds = 15
)

# Code de sortie : 0 = OK, 1 = ECHEC, 2 = NON VERIFIE (adb absent ou aucun appareil).
$ErrorActionPreference = "Stop"
Set-Location $ProjectRoot

$failures = New-Object System.Collections.Generic.List[string]

Write-Host "== Connexion ADB =="
$adb = $null
if ($AdbExecutable -and (Test-Path $AdbExecutable)) { $adb = $AdbExecutable }
else {
    $found = Get-Command adb -ErrorAction SilentlyContinue
    if ($null -ne $found) { $adb = $found.Source }
}
if ($null -eq $adb) {
    Write-Host "NON VERIFIE : adb introuvable ($AdbExecutable et PATH)." -ForegroundColor Yellow
    exit 2
}
Write-Host "adb            : $adb"

function Invoke-Adb {
    param([string[]]$Arguments)
    $job = Start-Job -ScriptBlock { param($exe, $argsList) & $exe @argsList 2>&1 | Out-String; exit $LASTEXITCODE } -ArgumentList $adb, $Arguments
    if (-not (Wait-Job $job -Timeout $TimeoutSeconds)) { Stop-Job $job; Remove-Job $job; return $null }
    $output = Receive-Job $job
    $code = $job.ChildJobs[0].JobStateInfo.State
    Remove-Job $job
    return [pscustomobject]@{ Output = $output; Completed = ($code -eq "Completed") }
}

$result = Invoke-Adb -Arguments @("devices", "-l")
if ($null -eq $result) {
    Write-Host "ECHEC : 'adb devices -l' n'a pas repondu en $TimeoutSeconds s." -ForegroundColor Red
    exit 1
}
$output = $result.Output

$devices = @()
foreach ($line in ($output -split "`r?`n")) {
    $trimmed = $line.Trim()
    if ($trimmed -eq "" -or $trimmed -match "^List of devices" -or $trimmed -match "^\* daemon") { continue }
    $parts = $trimmed -split "\s+", 2
    if ($parts.Count -lt 2) { continue }
    $serial = $parts[0]
    $rest = $parts[1]
    $state = ($rest -split "\s+", 2)[0]
    $model = ""
    if ($rest -match "model:([^\s]+)") { $model = $Matches[1] }
    $devices += [pscustomobject]@{ Serial = $serial; State = $state; Model = $model; Raw = $trimmed }
}

if ($devices.Count -eq 0) {
    Write-Host "NON VERIFIE : adb repond mais aucun appareil n'est connecte." -ForegroundColor Yellow
    Write-Host "  (demarrer une instance LDPlayer puis relancer ce script)"
    exit 2
}

foreach ($device in $devices) {
    $color = "Gray"
    if ($device.State -eq "device") { $color = "Green" } else { $color = "Yellow" }
    Write-Host ("{0,-22} {1,-12} {2}" -f $device.Serial, $device.State, $device.Model) -ForegroundColor $color
    if ($device.State -eq "device") {
        $stateCheck = Invoke-Adb -Arguments @("-s", $device.Serial, "get-state")
        if ($null -eq $stateCheck -or $stateCheck.Output.Trim() -ne "device") {
            $failures.Add("Serial $($device.Serial) : 'adb -s <serial> get-state' n'a pas retourne 'device'.")
        }
        else { Write-Host ("  -s {0} get-state : device" -f $device.Serial) }
    }
    elseif ($device.State -eq "unauthorized") {
        $failures.Add("Serial $($device.Serial) : appareil non autorise (accepter la cle USB/debug).")
    }
    elseif ($device.State -eq "offline") {
        $failures.Add("Serial $($device.Serial) : appareil hors ligne.")
    }
}

$ready = @($devices | Where-Object { $_.State -eq "device" })
if ($ready.Count -eq 0) {
    Write-Host "`nNON VERIFIE : aucun appareil ADB a l'etat 'device'." -ForegroundColor Yellow
    exit 2
}
if ($failures.Count -gt 0) {
    Write-Host "`nECHEC : $($failures.Count) probleme(s) ADB" -ForegroundColor Red
    $failures | ForEach-Object { Write-Host "  - $_" -ForegroundColor Red }
    exit 1
}
Write-Host "`nOK : $($ready.Count) appareil(s) ADB pret(s) : $($ready.Serial -join ', ')"
exit 0
