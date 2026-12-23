#Requires -RunAsAdministrator
param(
    [string]$Root = $(if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'release-manifest.json')) { $PSScriptRoot } else { Split-Path -Parent $PSScriptRoot })
)

$ErrorActionPreference = 'Stop'
$rootPath = (Resolve-Path -LiteralPath $Root).Path
$portablePackage = Test-Path -LiteralPath (Join-Path $rootPath 'release-manifest.json')
$rules = @(
    @{ Name = 'PIN-Public-Web-Release'; PackagePath = 'WebHostManager\WebHostManager.exe'; SourcePath = 'WebHosts\WebHostManager\bin\Release\net10.0\WebHostManager.exe'; Protocol = 'TCP'; Ports = @('4400-4403', '4406', '4408', '4410') },
    @{ Name = 'PIN-Public-Matrix-Release'; PackagePath = 'MatrixServer\MatrixServer.exe'; SourcePath = 'UdpHosts\MatrixServer\bin\Release\net10.0\MatrixServer.exe'; Protocol = 'UDP'; Ports = @('25000') },
    @{ Name = 'PIN-Public-Game-Release'; PackagePath = 'GameServer\GameServer.exe'; SourcePath = 'UdpHosts\GameServer\bin\Release\net10.0\GameServer.exe'; Protocol = 'UDP'; Ports = @('25001') }
)

# Validate all programs before changing any rule.
foreach ($rule in $rules) {
    $relativePath = if ($portablePackage) { $rule.PackagePath } else { $rule.SourcePath }
    $program = Join-Path $rootPath $relativePath
    if (!(Test-Path -LiteralPath $program -PathType Leaf)) { throw "Release program missing: $program" }
}

foreach ($rule in $rules) {
    $relativePath = if ($portablePackage) { $rule.PackagePath } else { $rule.SourcePath }
    $program = Join-Path $rootPath $relativePath
    $existing = Get-NetFirewallRule -Name $rule.Name -ErrorAction SilentlyContinue
    if ($existing) {
        $existing | Set-NetFirewallRule -Direction Inbound -Action Allow -Enabled True -Profile Any -Program $program -Protocol $rule.Protocol -LocalPort $rule.Ports | Out-Null
    } else {
        New-NetFirewallRule -Name $rule.Name -DisplayName $rule.Name -Direction Inbound -Action Allow -Enabled True -Profile Any -Program $program -Protocol $rule.Protocol -LocalPort $rule.Ports | Out-Null
    }
    Write-Output "$($rule.Name): $($rule.Protocol) $($rule.Ports -join ', ') -> $program"
}

$lan = @(Get-NetIPAddress -AddressFamily IPv4 -ErrorAction SilentlyContinue | Where-Object { $_.IPAddress -notlike '127.*' -and $_.IPAddress -notlike '169.254.*' } | Select-Object -ExpandProperty IPAddress)
Write-Output ("Router: forward the same external/internal ports to this computer's LAN address (" + ($lan -join ', ') + ") and reserve it in the router's DHCP settings.")
Write-Output 'Keep TCP 4407 (local chat relay), 4499 (catch-all/test tooling), 5201 (internal RPC) and unserved 4404/4405/4409/4411 closed.'
Write-Output 'A firewall rule does not verify router forwarding, external reachability, TLS, or a real player login.'
