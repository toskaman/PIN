param(
    [string]$Root = (Split-Path -Parent $PSScriptRoot),
    [switch]$Package,
    [switch]$RequireAssets,
    [switch]$RequireCleanTree
)

$ErrorActionPreference = 'Stop'
$findings = [System.Collections.Generic.List[object]]::new()
function Add-Finding([string]$Name, [string]$Status, [string]$Detail) {
    $findings.Add([pscustomobject]@{ Name = $Name; Status = $Status; Detail = $Detail })
}

$accountPath = Join-Path $Root 'ServerData/accounts.json'
if (Test-Path -LiteralPath $accountPath) {
    try {
        $accounts = Get-Content -LiteralPath $accountPath -Raw | ConvertFrom-Json
        if ($accounts.Mode -eq 'strict') {
            Add-Finding 'Account mode' 'PASS' 'strict'
        } else {
            Add-Finding 'Account mode' 'BLOCK' "Mode=$($accounts.Mode); verify account flow before switching to strict"
        }
        if ($accounts.ClaimUnownedCharacters -ne $false) {
            Add-Finding 'Ownership claiming' 'BLOCK' 'ClaimUnownedCharacters must explicitly be false'
        } else { Add-Finding 'Ownership claiming' 'PASS' 'automatic claiming disabled' }
        if ($null -eq $accounts.Accounts) { Add-Finding 'Account storage' 'BLOCK' 'Accounts list missing' }
    } catch {
        Add-Finding 'Account mode' 'BLOCK' 'accounts.json cannot be parsed'
    }
} else {
    Add-Finding 'Account mode' 'BLOCK' 'accounts.json is missing'
}

$configPath = Join-Path $Root 'UdpHosts/GameServer/App.config'
if ($Package) { $configPath = Join-Path $Root 'GameServer/GameServer.dll.config' }
if (Test-Path -LiteralPath $configPath) {
    try {
        [xml]$config = Get-Content -LiteralPath $configPath -Raw
        $admin = $config.configuration.appSettings.add | Where-Object { $_.key -eq 'AdminCommandsForEveryone' } | Select-Object -First 1
        if ($admin.value -eq 'false') {
            Add-Finding 'Admin commands' 'PASS' 'restricted in App.config'
        } else {
            Add-Finding 'Admin commands' 'BLOCK' 'AdminCommandsForEveryone is enabled or missing'
        }
        if ($RequireAssets) {
            foreach ($key in @('StaticDBPath','AssetDBPath','MapsPath')) {
                $entry = $config.configuration.appSettings.add | Where-Object key -eq $key | Select-Object -First 1
                if ($entry -and $entry.value -and (Test-Path -LiteralPath $entry.value)) {
                    Add-Finding $key 'PASS' 'configured asset exists'
                } else { Add-Finding $key 'BLOCK' 'required asset is missing; run Initialize-Release.ps1' }
            }
        }
    } catch {
        Add-Finding 'Admin commands' 'BLOCK' 'App.config cannot be parsed'
    }
} else {
    Add-Finding 'Admin commands' 'BLOCK' 'App.config is missing'
}

# TestDrive (2026-10-03): the loopback test hub and the in-client test agent are development
# tools. A public server must run with the hub disabled and no player package may contain the agent.
if (Test-Path -LiteralPath $configPath) {
    try {
        [xml]$testDriveConfig = Get-Content -LiteralPath $configPath -Raw
        $testDriveSettings = @($testDriveConfig.configuration.appSettings.add)
        $testDriveKey = $testDriveSettings | Where-Object { $_.key -eq 'EnableTestDrive' } | Select-Object -First 1
        $testDriveOn = $false
        if ($testDriveKey -and [bool]::TryParse([string]$testDriveKey.value, [ref]$testDriveOn) -and $testDriveOn) {
            Add-Finding 'TestDrive hub' 'BLOCK' 'EnableTestDrive=true; set it to false for a public server'
        } else {
            Add-Finding 'TestDrive hub' 'PASS' 'disabled in configuration'
        }
        $testDriveBind = $testDriveSettings | Where-Object { $_.key -eq 'TestDriveBindAddress' } | Select-Object -First 1
        if ($testDriveBind -and $testDriveBind.value -and ([string]$testDriveBind.value -notmatch '^(127\.|localhost$|::1$)')) {
            Add-Finding 'TestDrive bind' 'BLOCK' "TestDriveBindAddress=$($testDriveBind.value) is not a loopback address"
        }
    } catch {
        Add-Finding 'TestDrive hub' 'BLOCK' 'configuration cannot be parsed'
    }
}
$testDriveEnv = [Environment]::GetEnvironmentVariable('PIN_TESTDRIVE_ENABLE')
$testDriveEnvOn = $false
if ($testDriveEnv -eq '1' -or ([bool]::TryParse([string]$testDriveEnv, [ref]$testDriveEnvOn) -and $testDriveEnvOn)) {
    Add-Finding 'TestDrive environment' 'BLOCK' 'PIN_TESTDRIVE_ENABLE is set; servers started from this environment would enable the test hub'
}

$testDriveAgentFiles = @('lib_PINTestDrive.lua', 'PINTestDrive.xml', 'PINTestDrive.lua', 'PINTestDriveLogin.xml', 'PINTestDriveLogin.lua', 'Install-TestDrive.ps1', 'mcp_server.py')
$agentHits = [Collections.Generic.List[string]]::new()
$rootFull = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
$scanDirectories = if ($Package) { @($Root) } else { @((Join-Path $Root 'client_patch')) }
foreach ($directory in $scanDirectories) {
    Get-ChildItem -LiteralPath $directory -Recurse -File -ErrorAction SilentlyContinue |
        Where-Object { $testDriveAgentFiles -contains $_.Name } |
        ForEach-Object {
            $relative = if ($_.FullName.StartsWith($rootFull)) { $_.FullName.Substring($rootFull.Length).TrimStart('\', '/') } else { $_.FullName }
            $agentHits.Add($relative)
        }
}
$patchArchives = if ($Package) {
    @(Get-ChildItem -LiteralPath $Root -Filter '*.zip' -File -ErrorAction SilentlyContinue | ForEach-Object FullName)
} else {
    @((Join-Path $Root 'client_patch/Firefall_Client_Patch_PIN.zip'), (Join-Path $Root 'Firefall_Client_Patch_PIN.zip'))
}
$unreadableArchives = 0
foreach ($archivePath in $patchArchives) {
    if (!(Test-Path -LiteralPath $archivePath)) { continue }
    try {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $zip = [IO.Compression.ZipFile]::OpenRead($archivePath)
        try {
            foreach ($entry in $zip.Entries) {
                if ($testDriveAgentFiles -contains $entry.Name) { $agentHits.Add("$([IO.Path]::GetFileName($archivePath))!$($entry.FullName)") }
            }
        } finally { $zip.Dispose() }
    } catch {
        $unreadableArchives++
    }
}
if ($agentHits.Count -gt 0) {
    Add-Finding 'TestDrive client agent' 'BLOCK' ("test agent in player files: " + (($agentHits | Select-Object -First 3) -join ', '))
} elseif ($unreadableArchives -gt 0) {
    Add-Finding 'TestDrive client agent' 'REVIEW' "$unreadableArchives client patch archive(s) could not be inspected"
} else {
    Add-Finding 'TestDrive client agent' 'PASS' 'not present in player files'
}

$git = Get-Command git -ErrorAction SilentlyContinue
if ($Package) {
    foreach ($app in @('GameServer','MatrixServer','WebHostManager')) {
        foreach ($suffix in @('.dll','.runtimeconfig.json','.deps.json')) {
            if (!(Test-Path -LiteralPath (Join-Path $Root "$app/$app$suffix"))) { Add-Finding 'Published application' 'BLOCK' "Missing $app/$app$suffix" }
        }
    }
    if (!(Test-Path -LiteralPath (Join-Path $Root 'WebHostManager/config/appsettings.json'))) { Add-Finding 'Web configuration' 'BLOCK' 'appsettings.json missing' }
    if (!(Test-Path -LiteralPath (Join-Path $Root 'GameServer/StaticDB/CustomData'))) { Add-Finding 'Custom data' 'BLOCK' 'published CustomData missing' }
    Add-Finding 'Release tree' 'PASS' 'published package; source-tree inventory is not applicable'
} elseif ($git) {
    # Windows PowerShell 5.1 turns git's stderr into a terminating error under 'Stop' (e.g. outside a repository).
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $gitOutput = @(git -C $Root status --porcelain=v1 --untracked-files=normal 2>&1 | ForEach-Object { "$_" })
    $ErrorActionPreference = $previousPreference
    $status = @($gitOutput | Where-Object { $_ -match '^(\?\?|[ MADRCU?!]{2}) ' })
    $warnings = @($gitOutput | Where-Object { $_ -notmatch '^(\?\?|[ MADRCU?!]{2}) ' })
    if ($LASTEXITCODE -eq 0) {
        $untracked = @($status | Where-Object { $_.StartsWith('?? ') }).Count
        $modified = $status.Count - $untracked
        if ($warnings.Count -gt 0) {
            Add-Finding 'Release tree' 'REVIEW' "Git reported $($warnings.Count) path warnings; inventory is incomplete"
        } elseif ($status.Count -eq 0) {
            Add-Finding 'Release tree' 'PASS' 'clean Git working tree'
        } else {
            $treeStatus = if ($RequireCleanTree) { 'BLOCK' } else { 'REVIEW' }
            Add-Finding 'Release tree' $treeStatus "$untracked untracked entries; $modified tracked changes; review release contents"
        }
    } else {
        Add-Finding 'Release tree' 'REVIEW' 'Git status failed'
    }
} else {
    Add-Finding 'Release tree' 'REVIEW' 'Git unavailable'
}

$logDirs = @(
    (Join-Path $Root 'logs'),
    (Join-Path $Root 'UdpHosts/GameServer/bin/Debug/net9.0/logs'),
    (Join-Path $Root 'UdpHosts/GameServer/bin/Debug/net10.0/logs'),
    (Join-Path $Root 'UdpHosts/GameServer/bin/Release/net10.0/logs'),
    (Join-Path $Root 'UdpHosts/GameServer/bin/Release/net9.0/logs')
)
if ($Package) {
    $logDirs += (Join-Path $Root 'GameServer/logs')
}
$latestLog = $logDirs | ForEach-Object {
    Get-ChildItem -LiteralPath $_ -Filter 'master_*.log' -File -ErrorAction SilentlyContinue
} | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($latestLog) {
    Add-Finding 'Server log' 'REVIEW' "Latest $($latestLog.FullName) at $($latestLog.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss')); inspect with matching client log"
} else {
    Add-Finding 'Server log' 'REVIEW' 'No master_*.log found'
}

$findings | Format-Table -AutoSize | Out-String -Width 240 | Write-Output
if (@($findings | Where-Object Status -eq 'BLOCK').Count -gt 0) { exit 1 }
