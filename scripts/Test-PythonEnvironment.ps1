param(
    [string]$ProjectRoot = (Split-Path -Parent $PSScriptRoot),
    [switch]$RunTests
)

# Code de sortie : 0 = OK, 1 = ECHEC, 2 = NON VERIFIE (python absent).
$ErrorActionPreference = "Stop"
Set-Location $ProjectRoot

$failures = New-Object System.Collections.Generic.List[string]

Write-Host "== Environnement Python =="
$python = Get-Command python -ErrorAction SilentlyContinue
if ($null -eq $python) {
    Write-Host "NON VERIFIE : python introuvable dans le PATH." -ForegroundColor Yellow
    exit 2
}

$versionText = (@(& python --version 2>&1) -join " ")
Write-Host "Version        : $versionText"
& python -c "import sys; sys.exit(0 if sys.version_info >= (3, 10) else 1)" 2>$null | Out-Null
if ($LASTEXITCODE -ne 0) { $failures.Add("Python 3.10 ou superieur est requis ($versionText).") }

$venvCandidates = @(".venv", "venv", "integration\python\.venv")
$foundVenv = @($venvCandidates | Where-Object { Test-Path (Join-Path $ProjectRoot $_) })
if ($foundVenv.Count -gt 0) { Write-Host "Environnement  : $($foundVenv -join ', ')" }
else { Write-Host "Environnement  : aucun venv local detecte (python du PATH utilise)" }

& python -m pytest --version 2>&1 | Out-Null
if ($LASTEXITCODE -ne 0) { $failures.Add("pytest n'est pas installe pour ce python (python -m pytest --version).") }
else { Write-Host "pytest         : $((@(& python -m pytest --version 2>&1) -join ' '))" }

foreach ($dir in @("integration\python", "integration\python\tests", "tests\python")) {
    if (Test-Path (Join-Path $ProjectRoot $dir)) { Write-Host "present        : $dir" }
    else { $failures.Add("Dossier absent : $dir") }
}

$requirements = @("integration\python\requirements.txt", "requirements.txt") | Where-Object { Test-Path (Join-Path $ProjectRoot $_) } | Select-Object -First 1
if ($requirements) {
    Write-Host "requirements   : $requirements"
    $modules = @(& python -c "import importlib.util, re, sys; text = open(sys.argv[1], encoding='utf-8').read(); names = []; [names.append(re.split(r'[=<>!~;\[\s]', m)[0]) for m in re.findall(r'^\s*([A-Za-z0-9_.\-\[\]]+)', text, re.M) if m and not m.startswith('#')]; missing = [n for n in names if n and importlib.util.find_spec(n.replace('-', '_')) is None]; print(', '.join(missing)); sys.exit(1 if missing else 0)" $requirements 2>&1)
    if ($LASTEXITCODE -ne 0) {
        $missingText = (@($modules) -join " ").Trim()
        Write-Host "Modules absents : $missingText" -ForegroundColor Yellow
        Write-Host "NON VERIFIE : dependances Python incompletes (lancer : python -m pip install -r $requirements)." -ForegroundColor Yellow
    }
    else { Write-Host "Dependances    : toutes importables" }
}
else { Write-Host "requirements   : aucun fichier requirements.txt a la racine" }

if ($RunTests) {
    Write-Host "`n== pytest =="
    & python -m pytest integration/python/tests tests/python -q 2>&1 | Out-String | Write-Host
    if ($LASTEXITCODE -ne 0) { $failures.Add("pytest a echoue (code $LASTEXITCODE).") }
}

if ($failures.Count -gt 0) {
    Write-Host "`nECHEC : $($failures.Count) probleme(s) Python" -ForegroundColor Red
    $failures | ForEach-Object { Write-Host "  - $_" -ForegroundColor Red }
    exit 1
}
Write-Host "`nOK : environnement Python minimal present."
exit 0
