param(
    [string]$ProjectRoot = (Split-Path -Parent $PSScriptRoot)
)

# Code de sortie : 0 = OK, 1 = ECHEC, 2 = NON VERIFIE (outil absent).
$ErrorActionPreference = "Stop"
Set-Location $ProjectRoot

$failures = New-Object System.Collections.Generic.List[string]
$info = New-Object System.Collections.Generic.List[string]

Write-Host "== Environnement Windows / .NET / Python =="
$info.Add("OS            : $([System.Environment]::OSVersion.VersionString)")
$info.Add("PowerShell    : $($PSVersionTable.PSVersion)")
$info.Add("Projet        : $ProjectRoot")

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if ($null -eq $dotnet) {
    $failures.Add("dotnet introuvable dans le PATH.")
}
else {
    $version = (& dotnet --version 2>&1 | Select-Object -First 1)
    $sdks = @(& dotnet --list-sdks 2>&1) -join " | "
    $runtimes = @(& dotnet --list-runtimes 2>&1)
    $info.Add("dotnet        : $version")
    $info.Add("SDK .NET      : $sdks")
    if (-not ($sdks -match "10\.0\.")) { $failures.Add("SDK .NET 10 absent.") }
    if (-not ($runtimes | Where-Object { $_ -match "Microsoft\.NETCore\.App 10\." })) { $failures.Add("Runtime Microsoft.NETCore.App 10.x absent.") }
    if (-not ($runtimes | Where-Object { $_ -match "Microsoft\.WindowsDesktop\.App 10\." })) { $failures.Add("Runtime Microsoft.WindowsDesktop.App 10.x absent.") }
}

$python = Get-Command python -ErrorAction SilentlyContinue
if ($null -eq $python) {
    $failures.Add("python introuvable dans le PATH.")
}
else {
    $pyVersion = (@(& python --version 2>&1) -join " ")
    & python -c "import sys; sys.exit(0 if sys.version_info >= (3, 10) else 1)" 2>$null | Out-Null
    $pyCode = $LASTEXITCODE
    $info.Add("python        : $pyVersion")
    if ($pyCode -ne 0) { $failures.Add("Python 3.10 ou superieur est requis.") }
}

$git = Get-Command git -ErrorAction SilentlyContinue
if ($null -ne $git) { $info.Add("git           : $((& git --version 2>&1 | Select-Object -First 1))") }
else { $info.Add("git           : absent (non bloquant)") }

foreach ($required in @("OkScript.sln", "src\OkScript.App\OkScript.App.csproj", "integration\python", "scripts\Invoke-ReleaseValidation.ps1")) {
    if (Test-Path (Join-Path $ProjectRoot $required)) { $info.Add("present       : $required") }
    else { $failures.Add("Fichier ou dossier requis absent : $required"); $info.Add("absent        : $required") }
}

$ldconsole = Join-Path $env:SystemDrive "LDPlayer\LDPlayer9\ldconsole.exe"
if ($env:SystemDrive -eq $null -or $env:SystemDrive -eq "") { $ldconsole = "C:\LDPlayer\LDPlayer9\ldconsole.exe" }
if (Test-Path $ldconsole) { $info.Add("LDPlayer      : present ($ldconsole)") }
else { $info.Add("LDPlayer      : non installe a $ldconsole (voir Test-LdPlayerInstallation.ps1)") }

$info | ForEach-Object { Write-Host $_ }

if ($failures.Count -gt 0) {
    Write-Host "`nECHEC : $($failures.Count) probleme(s) d'environnement" -ForegroundColor Red
    $failures | ForEach-Object { Write-Host "  - $_" -ForegroundColor Red }
    exit 1
}
Write-Host "`nOK : environnement minimal present (dotnet 10 + python)."
exit 0
