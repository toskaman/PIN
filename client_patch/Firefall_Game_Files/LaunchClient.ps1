<#
.SYNOPSIS
    PowerShell launcher for Firefall prod-1962 (PIN server).
.PARAMETER HostAddress
    IP address or host name of the PIN server (default: 127.0.0.1).
.PARAMETER ExtraArgs
    Extra arguments passed to the client.
#>

[CmdletBinding()]
param(
    [string]$HostAddress = "127.0.0.1",
    [string]$ExtraArgs = ""
)

$rootDir = $PSScriptRoot
$clientExe = Join-Path $rootDir "system\bin\FirefallClient.exe"

if (-not (Test-Path $clientExe)) {
    Write-Host "[ERROR] FirefallClient.exe not found in:" -ForegroundColor Red
    Write-Host "  $clientExe" -ForegroundColor Yellow
    Write-Host "Make sure this script is in the root of your Firefall folder." -ForegroundColor Gray
    exit 1
}

Write-Host "=========================================================" -ForegroundColor Cyan
Write-Host "   Starting the Firefall prod-1962 client (PIN server)   " -ForegroundColor Cyan
Write-Host "   Server: $HostAddress                                 " -ForegroundColor Cyan
Write-Host "=========================================================" -ForegroundColor Cyan
Write-Host "Make sure the PIN servers are running." -ForegroundColor Gray

# Remove corrupted web-icon cache entries
$webIconsCache = "$env:LOCALAPPDATA\Red 5 Studios\Firefall\cache\web-icons"
if (Test-Path $webIconsCache) {
    Get-ChildItem -Path $webIconsCache -Filter "*.png" -ErrorAction SilentlyContinue | ForEach-Object {
        $bytes = [System.IO.File]::ReadAllBytes($_.FullName)
        if ($bytes.Length -gt 0 -and ($bytes[0] -eq 60 -or $bytes.Length -lt 8 -or $bytes[0] -ne 137)) {
            Remove-Item -Path $_.FullName -Force -ErrorAction SilentlyContinue
        }
    }
}

$argList = "--host=$HostAddress"
if ($ExtraArgs) {
    $argList += " $ExtraArgs"
}

Start-Process -FilePath $clientExe -ArgumentList $argList -WorkingDirectory $rootDir
Write-Host "[SUCCESS] FirefallClient.exe started." -ForegroundColor Green
