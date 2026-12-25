param(
    [string]$ProjectRoot = (Split-Path -Parent $PSScriptRoot),
    [switch]$SkipRestore
)

# Code de sortie : 0 = OK, 1 = ECHEC.
$ErrorActionPreference = "Stop"
Set-Location $ProjectRoot

$failures = New-Object System.Collections.Generic.List[string]
$report = New-Object System.Collections.Generic.List[string]

if (-not $SkipRestore) {
    Write-Host "== Restauration NuGet =="
    $restoreOutput = & dotnet restore OkScript.sln -nologo 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) {
        Write-Host $restoreOutput
        Write-Host "ECHEC : dotnet restore" -ForegroundColor Red
        exit 1
    }
}

foreach ($config in @("Debug", "Release")) {
    Write-Host "== Build $config =="
    $output = & dotnet build OkScript.sln -c $config --no-restore -nologo 2>&1 | Out-String
    $code = $LASTEXITCODE
    $warnings = ([regex]::Matches($output, ": warning ")).Count + ([regex]::Matches($output, ": avertissement ")).Count
    $errors = ([regex]::Matches($output, ": error ")).Count + ([regex]::Matches($output, ": erreur ")).Count
    $line = "Build {0} : code={1}, avertissements={2}, erreurs={3}" -f $config, $code, $warnings, $errors
    $report.Add($line)
    Write-Host $line
    if ($code -ne 0 -or $errors -gt 0) {
        $failures.Add("Build $config en echec ($errors erreur(s)).")
        ($output -split "`r?`n") | Where-Object { $_ -match "error|erreur" } | Select-Object -First 20 | ForEach-Object { Write-Host $_ -ForegroundColor Red }
    }
    elseif ($warnings -gt 0) {
        $failures.Add("Build $config : $warnings avertissement(s) (objectif 0).")
        ($output -split "`r?`n") | Where-Object { $_ -match "warning|avertissement" } | Select-Object -First 20 | ForEach-Object { Write-Host $_ -ForegroundColor Yellow }
    }
}

if ($failures.Count -gt 0) {
    Write-Host "`nECHEC : $($failures.Count) probleme(s) de build" -ForegroundColor Red
    $failures | ForEach-Object { Write-Host "  - $_" -ForegroundColor Red }
    exit 1
}
Write-Host "`nOK : compilations Debug et Release reussies, 0 avertissement."
exit 0
