param(
    [string]$ProjectRoot = (Split-Path -Parent $PSScriptRoot),
    [string]$ArchiveSha256 = "3201d306efea0ca56a2109a0c2edc29d4682813f640fdb862b3cd527ed32f2fe"
)

$ErrorActionPreference = "Stop"
Set-Location $ProjectRoot

$exclude = @("\\.git\\", "\\bin\\", "\\obj\\", "\\pytest_cache\\", "\\__pycache__\\")
$files = Get-ChildItem -Recurse -File | Where-Object {
    $full = $_.FullName
    -not ($exclude | Where-Object { $full -match $_ })
}

$inventoryPath = Join-Path $ProjectRoot "docs\file-inventory.csv"
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $inventoryPath) | Out-Null
$files | Select-Object FullName, Length, Extension |
    Sort-Object FullName |
    Export-Csv -Path $inventoryPath -NoTypeInformation -Encoding UTF8

Write-Host "Fichiers inventories : $($files.Count) -> $inventoryPath"

Write-Host "`nProjets (.csproj) :"
Get-ChildItem -Recurse -Filter *.csproj | Where-Object {
    $_.FullName -notmatch $exclude
} | ForEach-Object { Write-Host "  $($_.FullName)" }

Write-Host "`nSolutions (.sln) :"
Get-ChildItem -Recurse -Filter *.sln | ForEach-Object { Write-Host "  $($_.FullName)" }

$cs = (Get-ChildItem -Recurse -Filter *.cs | Where-Object { $_.FullName -notmatch $exclude })
$json = (Get-ChildItem -Recurse -Filter *.json | Where-Object { $_.FullName -notmatch $exclude })
$xaml = (Get-ChildItem -Recurse -Filter *.xaml | Where-Object { $_.FullName -notmatch $exclude })
$py = (Get-ChildItem -Recurse -Filter *.py | Where-Object { $_.FullName -notmatch $exclude })

Write-Host "`nCompteurs :"
Write-Host "  .cs   : $($cs.Count) fichiers, $((($cs | Measure-Object -Property Length -Sum).Sum)) octets"
Write-Host "  .json : $($json.Count) fichiers"
Write-Host "  .xaml : $($xaml.Count) fichiers"
Write-Host "  .py   : $($py.Count) fichiers"

Write-Host "`nGit :"
git status --short
Write-Host "Branche : $(git branch --show-current)"
Write-Host "Derniers commits :"
git log -5 --oneline

Write-Host "`nSHA-256 de reference archive v1.6 : $ArchiveSha256"
$a = Get-ChildItem -Recurse -Filter *.zip | Where-Object { $_.Name -like "*3201d306*" } | Select-Object -First 1
if ($a) {
    $actual = (Get-FileHash $a.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-Host "SHA-256 archive locale : $actual"
    if ($actual -ne $ArchiveSha256) { throw "SHA-256 different de la reference." }
}
