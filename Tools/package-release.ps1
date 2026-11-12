param(
    [string]$Root = (Split-Path -Parent $PSScriptRoot),
    [Parameter(Mandatory)][string]$Output,
    [ValidateSet('win-x64','linux-x64','osx-arm64')][string]$Runtime = 'win-x64'
)
$ErrorActionPreference = 'Stop'
$Root = [IO.Path]::GetFullPath($Root)
$Output = [IO.Path]::GetFullPath($Output)
if (Test-Path -LiteralPath $Output) { throw 'Output already exists. Choose a new empty release directory; existing installations are never overwritten.' }
New-Item -ItemType Directory -Path $Output | Out-Null
$applications = @{
    GameServer = 'UdpHosts/GameServer/GameServer.csproj'
    MatrixServer = 'UdpHosts/MatrixServer/MatrixServer.csproj'
    WebHostManager = 'WebHosts/WebHostManager/WebHostManager.csproj'
}
foreach ($name in $applications.Keys | Sort-Object) {
    & dotnet publish (Join-Path $Root $applications[$name]) -c Release -r $Runtime --self-contained false -p:DebugType=None -p:DebugSymbols=false -o (Join-Path $Output $name)
    if ($LASTEXITCODE -ne 0) { throw "Publication failed: $name ($LASTEXITCODE). Partial output is retained for diagnosis." }
}
Copy-Item -LiteralPath (Join-Path $Root 'Tools/release/Start-Release.ps1') -Destination $Output
Copy-Item -LiteralPath (Join-Path $Root 'Tools/release/Initialize-Release.ps1') -Destination $Output
Copy-Item -LiteralPath (Join-Path $Root 'Tools/release/Smoke-Release.ps1') -Destination $Output
Copy-Item -LiteralPath (Join-Path $Root 'Tools/release/RELEASE.md') -Destination $Output
Copy-Item -LiteralPath (Join-Path $Root 'Tools/release/Remove-Account.ps1') -Destination $Output
Copy-Item -LiteralPath (Join-Path $Root 'legal') -Destination (Join-Path $Output 'legal') -Recurse
Copy-Item -LiteralPath (Join-Path $Root 'Tools/release-preflight.ps1') -Destination $Output
Copy-Item -LiteralPath (Join-Path $Root 'Tools/Configure-PublicFirewall.ps1') -Destination $Output
if ($Runtime -eq 'win-x64') { Copy-Item -LiteralPath (Join-Path $Root 'Tools/release/Start.cmd') -Destination $Output }
if ($Runtime -eq 'win-x64') {
    foreach ($bat in 'StartServers.bat','StartGameServer.bat','StartMatrixServer.bat','StartWebHostManager.bat','LaunchClient.bat') {
        Copy-Item -LiteralPath (Join-Path $Root $bat) -Destination $Output
    }
}
New-Item -ItemType Directory -Path (Join-Path $Output 'ServerData') | Out-Null
'{"Mode":"strict","ClaimUnownedCharacters":false,"Accounts":[]}' | Set-Content -LiteralPath (Join-Path $Output 'ServerData/accounts.json') -Encoding utf8
'[]' | Set-Content -LiteralPath (Join-Path $Output 'ServerData/characters.json') -Encoding utf8
[xml]$config = Get-Content -LiteralPath (Join-Path $Root 'UdpHosts/GameServer/App.Default.config') -Raw
foreach ($setting in $config.configuration.appSettings.add) {
    switch ($setting.key) {
        'StaticDBPath' { $setting.value = '__CONFIGURE_STATIC_DB__' }
        'AssetDBPath' { $setting.value = '__CONFIGURE_ASSET_DB__' }
        'MapsPath' { $setting.value = '__CONFIGURE_MAPS__' }
        'CachePath' { $setting.value = './cache' }
        'AdminCommandsForEveryone' { $setting.value = 'false' }
        'EnableLocalAdminCommandBridge' { $setting.value = 'false' }
        'EnableTestDrive' { $setting.value = 'false' }
        'TestDriveToken' { $setting.value = '' }
        'TestDriveBindAddress' { $setting.value = '127.0.0.1' }
    }
}
$config.Save((Join-Path $Output 'GameServer/GameServer.dll.config'))
$webPath = Join-Path $Output 'WebHostManager/config/appsettings.json'
$web = Get-Content -LiteralPath $webPath -Raw | ConvertFrom-Json
foreach ($hostConfig in $web.Firefall.WebHosts.PSObject.Properties) { $hostConfig.Value.urls = $hostConfig.Value.urls.Replace('0.0.0.0','127.0.0.1') }
$web | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $webPath -Encoding utf8
$development = Join-Path $Output 'WebHostManager/config/appsettings.Development.json'
if (Test-Path -LiteralPath $development) { Remove-Item -LiteralPath $development }
# No repository ServerData, certificates, client installation or research binaries are copied.
@{ Runtime = $Runtime; CreatedUtc = [DateTime]::UtcNow.ToString('o'); Applications = @($applications.Keys | Sort-Object); Initialized = $false } |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path $Output 'release-manifest.json') -Encoding utf8
Write-Output "Published portable server package: $Output. Run Initialize-Release.ps1 before startup."
