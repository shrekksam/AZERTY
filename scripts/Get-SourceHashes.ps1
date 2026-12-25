param(
    [string]$ProjectRoot = (Split-Path -Parent $PSScriptRoot),
    [string]$OutputPath
)

$ErrorActionPreference = "Stop"
Set-Location $ProjectRoot

if (-not $OutputPath) { $OutputPath = Join-Path $ProjectRoot "docs\source-hashes.txt" }

$exclude = "\\(bin|obj|\.git|\.pytest_cache|__pycache__)\\"
$files = Get-ChildItem -Recurse -File | Where-Object {
    $_.FullName -notmatch $exclude -and $_.Name -ne "source-hashes.txt"
} | Sort-Object FullName

$lines = foreach ($f in $files) {
    $rel = $f.FullName.Substring((Resolve-Path $ProjectRoot).Path.Length).TrimStart('\', '/')
    $hash = (Get-FileHash $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $rel"
}

New-Item -ItemType Directory -Force -Path (Split-Path -Parent $OutputPath) | Out-Null
$lines | Set-Content -Path $OutputPath -Encoding ASCII
Write-Host "Empreintes SHA-256 : $($lines.Count) fichiers -> $OutputPath"
