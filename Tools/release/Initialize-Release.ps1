param(
    [Parameter(Mandatory)][string]$FirefallDirectory,
    [string]$BackupDirectory,
    [string]$WebBindAddress = '127.0.0.1'
)
$ErrorActionPreference = 'Stop'
$installation = [IO.Path]::GetFullPath($FirefallDirectory)
$paths = @{
    StaticDBPath = Join-Path $installation 'system/db/clientdb.sd2'
    AssetDBPath = Join-Path $installation 'system/assetdb'
    MapsPath = Join-Path $installation 'system/maps'
}
foreach ($key in $paths.Keys) { if (!(Test-Path -LiteralPath $paths[$key])) { throw "Missing required client asset: $($paths[$key])" } }
$webConfigPath = Join-Path $PSScriptRoot 'WebHostManager/config/appsettings.json'
if (!(Test-Path -LiteralPath $webConfigPath -PathType Leaf)) { throw "Missing web host configuration: $webConfigPath" }
try { $null = [System.Net.IPAddress]::Parse($WebBindAddress) } catch { throw "WebBindAddress must be an IPv4 or IPv6 address: $WebBindAddress" }
$web = Get-Content -LiteralPath $webConfigPath -Raw | ConvertFrom-Json
if (!$web.Firefall.WebHosts) { throw 'WebHostManager config has no Firefall:WebHosts entries.' }
$publicWebPorts = @('4400', '4401', '4402', '4403', '4406', '4408', '4410')
foreach ($hostConfig in $web.Firefall.WebHosts.PSObject.Properties) {
    if ([string]::IsNullOrWhiteSpace([string]$hostConfig.Value.urls)) { throw "Web host has no URL binding: $($hostConfig.Name)" }
    $urls = ([string]$hostConfig.Value.urls).Split(';', [StringSplitOptions]::RemoveEmptyEntries)
    $hostConfig.Value.urls = (@($urls | ForEach-Object {
        $builder = [System.UriBuilder]::new($_.Trim())
        $builder.Host = if ($publicWebPorts -contains [string]$builder.Port) { $WebBindAddress } else { '127.0.0.1' }
        $builder.ToString()
    }) -join ';')
}
$configPath = Join-Path $PSScriptRoot 'GameServer/GameServer.dll.config'
[xml]$config = Get-Content -LiteralPath $configPath -Raw
foreach ($setting in $config.configuration.appSettings.add) {
    if ($paths.ContainsKey($setting.key)) { $setting.SetAttribute('value', [string]$paths[[string]$setting.key]) }
}
if (!$BackupDirectory) {
    if ($env:OS -eq 'Windows_NT' -and ![string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) {
        $BackupDirectory = Join-Path $env:LOCALAPPDATA 'PIN/FirefallReleaseBackups'
    } else {
        $BackupDirectory = Join-Path $PSScriptRoot 'backups'
    }
}
$manifestPath = Join-Path $PSScriptRoot 'release-manifest.json'
$manifest = $null
if (Test-Path -LiteralPath $manifestPath -PathType Leaf) {
    try { $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json }
    catch { throw "Release manifest is invalid: $manifestPath" }
}
$backupRoot = [IO.Path]::GetFullPath($BackupDirectory)
New-Item -ItemType Directory -Force -Path $backupRoot | Out-Null
Get-ChildItem -LiteralPath $backupRoot -Filter 'PIN_*.zip' -File |
    Where-Object LastWriteTime -lt (Get-Date).AddDays(-90) | ForEach-Object {
        if ([IO.Path]::GetFullPath($_.DirectoryName) -ne $backupRoot.TrimEnd('/','\')) { throw 'Unexpected backup path' }
        Remove-Item -LiteralPath $_.FullName
    }
$archive = Join-Path $backupRoot ('PIN_' + (Get-Date -Format 'yyyy-MM-dd_HH-mm-ss') + '.zip')
$backupFiles = @($configPath, $webConfigPath)
if ($manifest) { $backupFiles += $manifestPath }
Compress-Archive -LiteralPath $backupFiles -DestinationPath $archive
$backupNames = if ($manifest) { 'GameServer/GameServer.dll.config, WebHostManager/config/appsettings.json, release-manifest.json' } else { 'GameServer/GameServer.dll.config, WebHostManager/config/appsettings.json' }
Write-Output "Delta backup: $archive; files: $backupNames"
$config.Save($configPath)
ConvertTo-Json -InputObject $web -Depth 20 | Set-Content -LiteralPath $webConfigPath -Encoding utf8
if ($manifest) {
    $manifest.Initialized = $true
    $manifest | Add-Member -NotePropertyName InitializedAtUtc -NotePropertyValue ([DateTime]::UtcNow.ToString('o')) -Force
    $manifest | Add-Member -NotePropertyName WebBindAddress -NotePropertyValue $WebBindAddress -Force
    ConvertTo-Json -InputObject $manifest -Depth 20 | Set-Content -LiteralPath $manifestPath -Encoding utf8
}
Write-Output 'Asset paths configured. Existing accounts and characters were preserved. No game client was launched.'
