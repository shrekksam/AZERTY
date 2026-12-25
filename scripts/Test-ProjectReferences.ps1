param(
    [string]$ProjectRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = "Stop"
Set-Location $ProjectRoot

$failures = New-Object System.Collections.Generic.List[string]

# 1. References between projects.
$projects = Get-ChildItem -Recurse -Filter *.csproj | Where-Object {
    $_.FullName -notmatch "\\(bin|obj)\\"
}

$graph = @{}
foreach ($p in $projects) {
    [xml]$xml = Get-Content $p.FullName -Raw
    $name = [System.IO.Path]::GetFileNameWithoutExtension($p.Name)
    $refs = @()
    foreach ($node in $xml.SelectNodes("//*[local-name()='ProjectReference']")) {
        $inc = $node.GetAttribute("Include")
        if ($inc) {
            $full = [System.IO.Path]::GetFullPath((Join-Path $p.DirectoryName $inc))
            $refs += [System.IO.Path]::GetFileNameWithoutExtension($full)
        }
    }
    $graph[$name] = $refs
    $packages = @()
    foreach ($node in $xml.SelectNodes("//*[local-name()='PackageReference']")) {
        $packages += "$($node.GetAttribute('Include')) $($node.GetAttribute('Version'))"
    }
    Write-Host ("{0} -> {1}" -f $name, ($(if ($refs.Count) { $refs -join ", " } else { "(aucune)" })))
    if ($packages.Count) { Write-Host ("  packages: {0}" -f ($packages -join "; ")) }
}

# Cycles.
$state = @{}
function Visit([string]$node) {
    if ($state[$node] -eq 1) { $failures.Add("Cycle de references detecte sur $node"); return }
    if ($state[$node] -eq 2) { return }
    $state[$node] = 1
    foreach ($r in $graph[$node]) { if ($graph.ContainsKey($r)) { Visit $r } }
    $state[$node] = 2
}
foreach ($k in $graph.Keys) { Visit $k }

# Layering rules.
$forbidden = @{
    "OkScript.Domain" = @("OkScript.Application", "OkScript.Infrastructure", "OkScript.App", "OkScript.Infrastructure.Tests")
    "OkScript.Application" = @("OkScript.Infrastructure", "OkScript.App", "OkScript.Infrastructure.Tests")
    "OkScript.Infrastructure" = @("OkScript.App", "OkScript.Infrastructure.Tests")
}
foreach ($p in $forbidden.Keys) {
    if (-not $graph.ContainsKey($p)) { continue }
    foreach ($bad in $forbidden[$p]) {
        if ($graph[$p] -contains $bad) { $failures.Add("Reference interdite : $p -> $bad") }
    }
}

# WPF views must not reference Infrastructure.
$views = Get-ChildItem -Path "src\OkScript.App" -Recurse -Include *.xaml,*.xaml.cs | Where-Object {
    $_.FullName -notmatch "\\(bin|obj)\\"
}
foreach ($v in $views) {
    $text = Get-Content $v.FullName -Raw
    if ($text -match "OkScript\.Infrastructure") {
        $failures.Add("Acces Infrastructure depuis une vue WPF : $($v.FullName)")
    }
}

# Hardcoded MCP ports in C# sources.
$csFiles = Get-ChildItem -Path "src" -Recurse -Filter *.cs | Where-Object { $_.FullName -notmatch "\\(bin|obj)\\" }
foreach ($f in $csFiles) {
    $text = Get-Content $f.FullName -Raw
    if ($text -match "https?://(127\.0\.0\.1|localhost):\d+") {
        $failures.Add("Port MCP code en dur : $($f.FullName)")
    }
}

# ADB commands without explicit serial.
$ldplayer = Get-ChildItem -Path "src\OkScript.Infrastructure\LdPlayer" -Recurse -Filter *.cs | Where-Object { $_.FullName -notmatch "\\(bin|obj)\\" }
foreach ($f in $ldplayer) {
    $lines = Get-Content $f.FullName
    $i = 0
    foreach ($line in $lines) {
        $i++
        if ($line -cmatch '"-s"' -and $line -notmatch 'serial') {
            $failures.Add("Argument -s sans serial explicite : $($f.FullName):$i")
        }
        if ($line -cmatch '"adb"\s*,' -and $line -notmatch '--index|serial') {
            $failures.Add("Commande adb potentiellement sans serial : $($f.FullName):$i")
        }
    }
}

if ($failures.Count -gt 0) {
    Write-Host "`nECHEC : $($failures.Count) probleme(s)" -ForegroundColor Red
    $failures | ForEach-Object { Write-Host "  - $_" }
    exit 1
}
Write-Host "`nOK : references, couches et regles de risque verifiees."
exit 0
