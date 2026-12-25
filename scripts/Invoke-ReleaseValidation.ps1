param(
    [string]$ProjectRoot = (Split-Path -Parent $PSScriptRoot),
    [string]$LdPlayerDirectory = "C:\LDPlayer\LDPlayer9",
    [switch]$SkipBuild,
    [switch]$SkipTests,
    [string]$ReportPath = ""
)

# Qualification complete Windows.
# Codes des scripts enfants : 0 = OK, 1 = ECHEC, 2 = NON VERIFIE (outil ou appareil absent).
# Sortie : 0 si aucune ECHEC (les NON VERIFIE sont listes et signales), 1 sinon.
$ErrorActionPreference = "Stop"
Set-Location $ProjectRoot
$scriptsDir = Join-Path $ProjectRoot "scripts"

$results = New-Object System.Collections.Generic.List[object]

function Invoke-Check {
    param([string]$Name, [string]$Script, [string[]]$Arguments = @())
    Write-Host ""
    Write-Host ("=" * 70)
    Write-Host "== $Name =="
    Write-Host ("=" * 70)
    $path = Join-Path $scriptsDir $Script
    if (-not (Test-Path $path)) {
        $results.Add([pscustomobject]@{ Name = $Name; Code = 1; Status = "ECHEC"; Detail = "script introuvable : $Script" })
        return
    }
    $all = @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", $path) + $Arguments
    & powershell.exe @all
    $code = $LASTEXITCODE
    $status = "OK"
    $detail = ""
    if ($code -eq 1) { $status = "ECHEC" }
    elseif ($code -eq 2) { $status = "NON VERIFIE"; $detail = "outil, appareil ou instance indisponible" }
    elseif ($code -ne 0) { $status = "ECHEC"; $detail = "code $code" }
    $results.Add([pscustomobject]@{ Name = $Name; Code = $code; Status = $status; Detail = $detail })
}

if ($SkipBuild) {
    Invoke-Check -Name "Environnement" -Script "Test-Environment.ps1" -Arguments @("-ProjectRoot", $ProjectRoot)
}
else {
    Invoke-Check -Name "Environnement" -Script "Test-Environment.ps1" -Arguments @("-ProjectRoot", $ProjectRoot)
    Invoke-Check -Name "Build .NET (Debug + Release)" -Script "Test-DotNetBuild.ps1" -Arguments @("-ProjectRoot", $ProjectRoot)
}
if ($SkipTests) {
    Invoke-Check -Name "Tests Python" -Script "Test-PythonEnvironment.ps1" -Arguments @("-ProjectRoot", $ProjectRoot)
}
else {
    Invoke-Check -Name "Tests .NET + Python + statiques" -Script "Test-AllProjects.ps1" -Arguments @("-ProjectRoot", $ProjectRoot)
}
Invoke-Check -Name "ADB" -Script "Test-AdbConnection.ps1" -Arguments @("-ProjectRoot", $ProjectRoot, "-AdbExecutable", (Join-Path $LdPlayerDirectory "adb.exe"))
Invoke-Check -Name "Installation LDPlayer" -Script "Test-LdPlayerInstallation.ps1" -Arguments @("-ProjectRoot", $ProjectRoot, "-InstallDirectory", $LdPlayerDirectory)
Invoke-Check -Name "Connexion MCP" -Script "Test-McpConnection.ps1" -Arguments @("-ProjectRoot", $ProjectRoot)

Write-Host ""
Write-Host ("=" * 70)
Write-Host "== Synthese de la qualification =="
Write-Host ("=" * 70)
foreach ($result in $results) {
    $color = "Green"
    if ($result.Status -eq "ECHEC") { $color = "Red" }
    elseif ($result.Status -eq "NON VERIFIE") { $color = "Yellow" }
    $suffix = ""
    if ($result.Detail) { $suffix = " ($($result.Detail))" }
    Write-Host ("{0,-10} {1}{2}" -f $result.Status, $result.Name, $suffix) -ForegroundColor $color
}

$failed = @($results | Where-Object { $_.Status -eq "ECHEC" })
$notVerified = @($results | Where-Object { $_.Status -eq "NON VERIFIE" })
Write-Host ""
Write-Host "Total : $($results.Count) · OK : $($results.Count - $failed.Count - $notVerified.Count) · ECHEC : $($failed.Count) · NON VERIFIE : $($notVerified.Count)"

if ($ReportPath) {
    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add("# Rapport de qualification")
    $lines.Add("")
    $lines.Add("Date : $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')")
    $lines.Add("")
    $lines.Add("| Verification | Statut | Detail |")
    $lines.Add("| --- | --- | --- |")
    foreach ($result in $results) {
        $detail = $result.Detail
        if (-not $detail) { $detail = "-" }
        $lines.Add("| $($result.Name) | $($result.Status) | $detail |")
    }
    $fullPath = $ReportPath
    if (-not [System.IO.Path]::IsPathRooted($fullPath)) { $fullPath = Join-Path $ProjectRoot $fullPath }
    Set-Content -Path $fullPath -Value $lines -Encoding UTF8
    Write-Host "Rapport ecrit : $fullPath"
}

if ($failed.Count -gt 0) {
    Write-Host "`nQUALIFICATION EN ECHEC : $($failed.Count) controle(s) en echec." -ForegroundColor Red
    exit 1
}
if ($notVerified.Count -gt 0) {
    Write-Host "`nQUALIFICATION PARTIELLE : aucun echec, mais $($notVerified.Count) controle(s) NON VERIFIE(S) (LDPlayer/ADB/MCP absents sur cette machine)." -ForegroundColor Yellow
    exit 0
}
Write-Host "`nQUALIFICATION COMPLETE : tous les controles sont OK."
exit 0
