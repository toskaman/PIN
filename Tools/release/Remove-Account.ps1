<#
.SYNOPSIS
  RGPD erasure: deletes a player account and all its characters. Run with the servers STOPPED.
.EXAMPLE
  ./Remove-Account.ps1 -Email player@example.com
#>
param([Parameter(Mandatory)][string]$Email, [string]$Root = $PSScriptRoot, [switch]$Force)
$ErrorActionPreference = 'Stop'
$exe = Join-Path $Root 'WebHostManager/WebHostManager.exe'
if (!(Test-Path $exe)) { $exe = Join-Path $Root 'WebHostManager/WebHostManager' }
$env:PIN_ROOT = [IO.Path]::GetFullPath($Root)
$argsList = @('--erase-account', $Email); if ($Force) { $argsList += '--force' }
& $exe @argsList
exit $LASTEXITCODE
