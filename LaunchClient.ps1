[CmdletBinding()]
param(
    [string]$HostAddress = "127.0.0.1",
    [string]$ExtraArgs = ""
)

$candidates = @(
    "E:\SteamLibrary\steamapps\common\Firefall",
    "D:\SteamLibrary\steamapps\common\Firefall",
    "C:\SteamLibrary\steamapps\common\Firefall",
    "${env:ProgramFiles(x86)}\Steam\steamapps\common\Firefall",
    "$env:ProgramFiles\Steam\steamapps\common\Firefall"
)

$workingDir = $null
foreach ($c in $candidates) {
    if (Test-Path (Join-Path $c "system\bin\FirefallClient.exe")) {
        $workingDir = $c
        break
    }
}

if (-not $workingDir) {
    Write-Host "[ERREUR] FirefallClient.exe introuvable dans les bibliotheques Steam standards." -ForegroundColor Red
    exit 1
}

$clientExe = Join-Path $workingDir "system\bin\FirefallClient.exe"

Write-Host "=========================================================" -ForegroundColor Cyan
Write-Host "   Lancement du Client Firefall prod-1962 ($HostAddress) " -ForegroundColor Cyan
Write-Host "=========================================================" -ForegroundColor Cyan
Write-Host "Assurez-vous que les serveurs sont actifs (ServerManager.ps1)." -ForegroundColor Gray

# Sanitize corrupted/legacy web-icons cache
$webIconsCache = "$env:LOCALAPPDATA\Red 5 Studios\Firefall\cache\web-icons"
if (Test-Path $webIconsCache) {
    Get-ChildItem -Path $webIconsCache -Filter "*.png" | ForEach-Object {
        $bytes = [System.IO.File]::ReadAllBytes($_.FullName)
        if ($bytes.Length -gt 0 -and ($bytes[0] -eq 60 -or $bytes.Length -lt 8 -or $bytes[0] -ne 137)) {
            Remove-Item -Path $_.FullName -Force -ErrorAction SilentlyContinue
        }
    }
}

$argList = "--host $HostAddress"
if ($ExtraArgs) {
    $argList += " $ExtraArgs"
}

Start-Process -FilePath $clientExe -ArgumentList $argList -WorkingDirectory $workingDir
Write-Host "[SUCCES] FirefallClient.exe démarré." -ForegroundColor Green
