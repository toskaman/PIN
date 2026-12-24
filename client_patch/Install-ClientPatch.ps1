<#
.SYNOPSIS
    Installs the Firefall prod-1962 client patch for the PIN server (manual alternative to PIN-Launcher.exe).
.DESCRIPTION
    Finds the Steam installation of Firefall, backs up the files it replaces, copies every patch file
    (binary, configuration, d3d9/DXVK proxies, UI Lua/XML scripts), installs the required addons (CraftPin, MPU)
    into Documents\Firefall\Addons, and cleans the icon cache. There is no automatic restore: use the launcher for that.
#>

[CmdletBinding()]
param(
    [string]$FirefallPath = "",
    # Release 2026-10-03: public address (IP or DNS name) of the PIN server. Empty = local server (127.0.0.1).
    [string]$ServerHost = ""
)

Write-Host "=========================================================" -ForegroundColor Cyan
Write-Host "          PIN - FIREFALL CLIENT PATCH INSTALLER          " -ForegroundColor Cyan
Write-Host "=========================================================" -ForegroundColor Cyan
Write-Host ""

$patchRoot = $PSScriptRoot
$gameFilesDir = Join-Path $patchRoot "Firefall_Game_Files"
$addonsDir = Join-Path $patchRoot "Addons"

if (-not (Test-Path $gameFilesDir)) {
    Write-Host "[CRITICAL ERROR] Folder 'Firefall_Game_Files' not found in: $patchRoot" -ForegroundColor Red
    exit 1
}

# 1. Find the Firefall installation folder
$targetDir = $FirefallPath

if (-not $targetDir) {
    # Usual locations
    $candidates = @(
        "E:\SteamLibrary\steamapps\common\Firefall",
        "D:\SteamLibrary\steamapps\common\Firefall",
        "C:\SteamLibrary\steamapps\common\Firefall",
        "${env:ProgramFiles(x86)}\Steam\steamapps\common\Firefall",
        "$env:ProgramFiles\Steam\steamapps\common\Firefall"
    )

    # The script may be run from inside the game folder
    $parent = (Get-Item $patchRoot).Parent
    if ($parent -and (Test-Path (Join-Path $parent.FullName "system\bin\FirefallClient.exe"))) {
        $targetDir = $parent.FullName
    }

    if (-not $targetDir) {
        foreach ($c in $candidates) {
            if (Test-Path (Join-Path $c "system\bin\FirefallClient.exe")) {
                $targetDir = $c
                break
            }
        }
    }
}

if (-not $targetDir -or -not (Test-Path (Join-Path $targetDir "system\bin\FirefallClient.exe"))) {
    Write-Host "[INFO] Firefall folder not found automatically." -ForegroundColor Yellow
    $promptPath = Read-Host "Enter the full path of your Firefall folder (e.g. E:\SteamLibrary\steamapps\common\Firefall)"
    if ($promptPath) {
        $targetDir = $promptPath.Trim('"').Trim()
    }
}

if (-not $targetDir -or -not (Test-Path (Join-Path $targetDir "system\bin\FirefallClient.exe"))) {
    Write-Host "[ERROR] Invalid Firefall folder, or FirefallClient.exe not found in: $targetDir" -ForegroundColor Red
    exit 1
}

Write-Host "[TARGET] Firefall folder: $targetDir" -ForegroundColor Green
Write-Host ""

# 2. Back up the original files
$timestamp = (Get-Date).ToString("yyyy-MM-dd_HH-mm-ss")
$backupDir = Join-Path $targetDir "_backups\patch_$timestamp"
New-Item -ItemType Directory -Path $backupDir -Force | Out-Null
Write-Host "[BACKUP] Backup folder: $backupDir" -ForegroundColor Gray

# Keep a copy of the original binary once
$stockBackup = Join-Path $targetDir "_backups\bin\FirefallClient.exe.original"
$targetExe = Join-Path $targetDir "system\bin\FirefallClient.exe"
if (Test-Path $targetExe) {
    $currentHash = (Get-FileHash -Path $targetExe -Algorithm SHA256).Hash.ToUpper()
    if ($currentHash -eq "B04C7CB98868FD0DD09FBB1BFE10C879F88748CB89142A977B33AEBBE3DCD10A" -and -not (Test-Path $stockBackup)) {
        New-Item -ItemType Directory -Path (Split-Path $stockBackup) -Force | Out-Null
        Copy-Item -Path $targetExe -Destination $stockBackup -Force
        Write-Host "[BACKUP] Original binary saved as: $stockBackup" -ForegroundColor Gray
    }
}

# 3. Copy the game files (Firefall_Game_Files)
Write-Host "Copying the patch files..." -ForegroundColor Cyan
$sourceFiles = Get-ChildItem -Path $gameFilesDir -Recurse | Where-Object { -not $_.PSIsContainer }
$totalCopied = 0

foreach ($f in $sourceFiles) {
    $relPath = $f.FullName.Substring($gameFilesDir.Length).TrimStart('\', '/')
    $destPath = Join-Path $targetDir $relPath
    $destDir = Split-Path $destPath

    # Back up the existing target file first
    if (Test-Path $destPath) {
        $backupDest = Join-Path $backupDir $relPath
        New-Item -ItemType Directory -Path (Split-Path $backupDest) -Force | Out-Null
        Copy-Item -Path $destPath -Destination $backupDest -Force
    }

    if (-not (Test-Path $destDir)) {
        New-Item -ItemType Directory -Path $destDir -Force | Out-Null
    }

    Copy-Item -Path $f.FullName -Destination $destPath -Force
    $totalCopied++
}

Write-Host "[SUCCESS] $totalCopied patch files copied into the game." -ForegroundColor Green

# 3b. Release 2026-10-03: point the client to a remote server (firefall.ini and launch scripts).
if ($ServerHost) {
    $ServerHost = $ServerHost.Trim()
    if ($ServerHost -notmatch '^[A-Za-z0-9][A-Za-z0-9.\-]*$') {
        Write-Host "[ERROR] Invalid server address: $ServerHost" -ForegroundColor Red
        exit 1
    }

    $hostFiles = @(
        (Join-Path $targetDir "firefall.ini"),
        (Join-Path $targetDir "system\bin\firefall.ini"),
        (Join-Path $targetDir "LaunchClient.bat"),
        (Join-Path $targetDir "LaunchClient.ps1")
    )
    foreach ($hf in $hostFiles) {
        if (Test-Path $hf) {
            $content = [System.IO.File]::ReadAllText($hf)
            $updated = $content -replace '(?<![\w.])(localhost|127\.0\.0\.1)(?![\w.])', $ServerHost
            [System.IO.File]::WriteAllText($hf, $updated)
            Write-Host "  Server $ServerHost set in: $hf" -ForegroundColor Gray
        }
    }
    Write-Host "[SUCCESS] Client configured for server $ServerHost." -ForegroundColor Green
}

# 4. Install the addons (CraftPin and MPU)
$userDocs = [System.Environment]::GetFolderPath([System.Environment+SpecialFolder]::MyDocuments)
$userAddons = Join-Path $userDocs "Firefall\Addons"

if (Test-Path $addonsDir) {
    Write-Host "Installing addons into: $userAddons ..." -ForegroundColor Cyan
    if (-not (Test-Path $userAddons)) {
        New-Item -ItemType Directory -Path $userAddons -Force | Out-Null
    }

    $addonItems = Get-ChildItem -Path $addonsDir -Directory
    foreach ($ai in $addonItems) {
        $destAddon = Join-Path $userAddons $ai.Name
        New-Item -ItemType Directory -Path $destAddon -Force | Out-Null
        # Copy relative contents: copying a directory into an existing directory
        # nests the addon on subsequent installs, causing duplicate components.
        foreach ($addonFile in Get-ChildItem -LiteralPath $ai.FullName -File -Recurse) {
            $relative = $addonFile.FullName.Substring($ai.FullName.Length + 1)
            $destination = Join-Path $destAddon $relative
            New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
            Copy-Item -LiteralPath $addonFile.FullName -Destination $destination -Force
        }
        Write-Host "  Addon installed: $($ai.Name)" -ForegroundColor Gray
    }
    Write-Host "[SUCCESS] Addons installed." -ForegroundColor Green
}

# 5. Remove corrupted web-icon cache entries
$webIconsCache = "$env:LOCALAPPDATA\Red 5 Studios\Firefall\cache\web-icons"
if (Test-Path $webIconsCache) {
    $cleaned = 0
    Get-ChildItem -Path $webIconsCache -Filter "*.png" -ErrorAction SilentlyContinue | ForEach-Object {
        $bytes = [System.IO.File]::ReadAllBytes($_.FullName)
        if ($bytes.Length -gt 0 -and ($bytes[0] -eq 60 -or $bytes.Length -lt 8 -or $bytes[0] -ne 137)) {
            Remove-Item -Path $_.FullName -Force -ErrorAction SilentlyContinue
            $cleaned++
        }
    }
    if ($cleaned -gt 0) {
        Write-Host "[CLEANUP] $cleaned corrupted web icons removed from the local cache." -ForegroundColor Gray
    }
}

Write-Host ""
Write-Host "=========================================================" -ForegroundColor Cyan
Write-Host "                 PATCH INSTALLATION DONE                 " -ForegroundColor Green
Write-Host "=========================================================" -ForegroundColor Cyan
Write-Host ""
Write-Host "To play:" -ForegroundColor Yellow
Write-Host "  1. Start your PIN servers (ServerManager.ps1 or ServerManager.bat)." -ForegroundColor White
Write-Host "  2. Start the client by double-clicking:" -ForegroundColor White
Write-Host "     $(Join-Path $targetDir 'LaunchClient.bat')" -ForegroundColor Cyan
Write-Host ""
