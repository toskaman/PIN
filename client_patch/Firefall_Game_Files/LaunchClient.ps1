<#
.SYNOPSIS
    Lanceur PowerShell securise pour Firefall prod-1962 (Serveur PIN).
.PARAMETER HostAddress
    Adresse IP ou nom d'hote du serveur PIN (defaut: 127.0.0.1).
.PARAMETER ExtraArgs
    Arguments supplementaires a transmettre au client.
#>

[CmdletBinding()]
param(
    [string]$HostAddress = "127.0.0.1",
    [string]$ExtraArgs = ""
)

$rootDir = $PSScriptRoot
$clientExe = Join-Path $rootDir "system\bin\FirefallClient.exe"

if (-not (Test-Path $clientExe)) {
    Write-Host "[ERREUR] FirefallClient.exe introuvable dans :" -ForegroundColor Red
    Write-Host "  $clientExe" -ForegroundColor Yellow
    Write-Host "Assurez-vous que ce script se trouve a la racine de votre dossier Firefall." -ForegroundColor Gray
    exit 1
}

Write-Host "=========================================================" -ForegroundColor Cyan
Write-Host "   Lancement du Client Firefall prod-1962 (Serveur PIN)  " -ForegroundColor Cyan
Write-Host "   Serveur cible : $HostAddress                         " -ForegroundColor Cyan
Write-Host "=========================================================" -ForegroundColor Cyan
Write-Host "Assurez-vous que les serveurs PIN sont actifs." -ForegroundColor Gray

# Assainissement preventif du cache web-icons corrompu
$webIconsCache = "$env:LOCALAPPDATA\Red 5 Studios\Firefall\cache\web-icons"
if (Test-Path $webIconsCache) {
    Get-ChildItem -Path $webIconsCache -Filter "*.png" -ErrorAction SilentlyContinue | ForEach-Object {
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

Start-Process -FilePath $clientExe -ArgumentList $argList -WorkingDirectory $rootDir
Write-Host "[SUCCES] FirefallClient.exe demarre." -ForegroundColor Green
