param(
    [string]$ProjectRoot = (Split-Path -Parent $PSScriptRoot)
)

# Code de sortie : 0 = OK, 1 = ECHEC.
$ErrorActionPreference = "Stop"
Set-Location $ProjectRoot

$failures = New-Object System.Collections.Generic.List[string]
$warnings = New-Object System.Collections.Generic.List[string]

function Invoke-ChildScript {
    param([string]$Path, [string[]]$Arguments = @())
    $all = @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", $Path) + $Arguments
    $output = & powershell.exe @all 2>&1 | Out-String
    return @{ Code = $LASTEXITCODE; Output = $output }
}

# 1. Tests .NET (toutes les solutions/projets).
Write-Host "== Tests .NET (Release) =="
$testOutput = & dotnet test OkScript.sln -c Release --no-restore -nologo 2>&1 | Out-String
$testCode = $LASTEXITCODE
$summaryLines = ($testOutput -split "`r?`n") | Where-Object { $_ -match "Réussi!|Échoué!|Total|total" }
$summaryLines | ForEach-Object { Write-Host $_ }
if ($testCode -ne 0) {
    $failures.Add("dotnet test a echoue (code $testCode).")
    ($testOutput -split "`r?`n") | Where-Object { $_ -match "\[FAIL\]|Échoué " } | Select-Object -First 20 | ForEach-Object { Write-Host $_ -ForegroundColor Red }
}
else { Write-Host "Tests .NET : OK" }

# 2. Tests Python.
Write-Host "`n== Tests Python =="
$python = Get-Command python -ErrorAction SilentlyContinue
if ($null -eq $python) {
    $failures.Add("python introuvable : tests Python non executes.")
}
else {
    $pytestOutput = & python -m pytest integration/python/tests tests/python -q 2>&1 | Out-String
    $pytestCode = $LASTEXITCODE
    Write-Host $pytestOutput.Trim()
    if ($pytestCode -ne 0) { $failures.Add("pytest a echoue (code $pytestCode).") }
    else { Write-Host "Tests Python : OK" }
}

# 3. Verifications statiques.
$staticChecks = @(
    @{ Name = "XML/XAML"; Script = "Test-XamlFiles.ps1" },
    @{ Name = "JSON"; Script = "Test-JsonFiles.ps1" },
    @{ Name = "References/couches"; Script = "Test-ProjectReferences.ps1" }
)
foreach ($check in $staticChecks) {
    Write-Host "`n== $($check.Name) =="
    $scriptPath = Join-Path (Join-Path $ProjectRoot "scripts") $check.Script
    $result = Invoke-ChildScript -Path $scriptPath -Arguments @("-ProjectRoot", $ProjectRoot)
    Write-Host $result.Output.Trim()
    if ($result.Code -eq 0) { continue }

    if ($check.Script -eq "Test-ProjectReferences.ps1") {
        # Dette technique connue TD-01 : acces Infrastructure de la vue LdPlayerDashboardWindow.
        $findingLines = @(($result.Output -split "`r?`n") | Where-Object { $_ -match "^\s+-\s+" })
        $unknown = @($findingLines | Where-Object { $_ -notmatch "Acces Infrastructure depuis une vue WPF" })
        if ($findingLines.Count -gt 0 -and $unknown.Count -eq 0) {
            $message = "TD-01 connu : $($findingLines.Count) acces Infrastructure depuis LdPlayerDashboardWindow (cible v2.1)."
            $warnings.Add($message)
            Write-Host $message -ForegroundColor Yellow
            continue
        }
    }
    $failures.Add("Verification $($check.Name) en echec (code $($result.Code)).")
}

Write-Host ""
if ($warnings.Count -gt 0) {
    Write-Host "Avertissements :"
    $warnings | ForEach-Object { Write-Host "  - $_" -ForegroundColor Yellow }
}
if ($failures.Count -gt 0) {
    Write-Host "`nECHEC : $($failures.Count) verification(s) en echec" -ForegroundColor Red
    $failures | ForEach-Object { Write-Host "  - $_" -ForegroundColor Red }
    exit 1
}
Write-Host "`nOK : tests .NET, tests Python et verifications statiques passes."
exit 0
