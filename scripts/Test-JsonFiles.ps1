param(
    [string]$ProjectRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = "Stop"
Set-Location $ProjectRoot

$invalid = @()
$count = 0
$files = Get-ChildItem -Recurse -Filter *.json | Where-Object {
    $_.FullName -notmatch "\\(bin|obj|\.git|\.pytest_cache)\\"
}
foreach ($file in $files) {
    $count++
    try {
        $raw = Get-Content $file.FullName -Raw
        if ([string]::IsNullOrWhiteSpace($raw)) { throw "fichier vide" }
        $raw | ConvertFrom-Json -ErrorAction Stop | Out-Null
    }
    catch {
        $invalid += "$($file.FullName) : $($_.Exception.Message)"
        Write-Host "JSON invalide: $($file.FullName)" -ForegroundColor Red
    }
}
Write-Host "JSON valides : $($count - $invalid.Count)/$count"
if ($invalid.Count -gt 0) { exit 1 }
exit 0
