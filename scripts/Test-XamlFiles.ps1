param(
    [string]$ProjectRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = "Stop"
Set-Location $ProjectRoot

$invalid = @()
$count = 0
$files = Get-ChildItem -Recurse -Include *.xaml,*.csproj,*.props,*.targets | Where-Object {
    $_.FullName -notmatch "\\(bin|obj|\.git)\\"
}
foreach ($file in $files) {
    $count++
    try {
        $raw = Get-Content $file.FullName -Raw
        [xml]$raw | Out-Null
    }
    catch {
        $invalid += "$($file.FullName) : $($_.Exception.Message)"
        Write-Host "XML/XAML invalide: $($file.FullName)" -ForegroundColor Red
    }
}
Write-Host "XML/XAML valides : $($count - $invalid.Count)/$count"
if ($invalid.Count -gt 0) { exit 1 }
exit 0
