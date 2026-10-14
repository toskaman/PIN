<#
.SYNOPSIS
    Installs (or removes) the PIN TestDrive in-client agent in a Firefall test installation.
.DESCRIPTION
    TEST INSTALLS ONLY. Copies client_testdrive/system/** (lib_PINTestDrive.lua and the PINTestDrive /
    PINTestDriveLogin components) into <Firefall>/system/**. The agent stays inert unless the client is started
    with --testdrive=<hub url> --testdrive_token=<token> (python -m Tools.testdrive run --launch does that).
    Existing files are backed up to <Firefall>/_backups/testdrive/<timestamp>; a manifest of what was installed
    lets -Uninstall remove exactly those files and restore the backups. Never ship these files to players: the
    release preflight blocks a package or client patch that contains them.
.PARAMETER FirefallPath
    Firefall folder (the one containing system\bin\FirefallClient.exe). Default: PIN_FIREFALL_DIR, then the
    usual Steam libraries.
.PARAMETER Uninstall
    Removes the files listed in the last install manifest and restores what they replaced.
.PARAMETER CheckOnly
    Reports whether the agent is installed and up to date; changes nothing (exit 0 = installed and current).
.EXAMPLE
    ./client_testdrive/Install-TestDrive.ps1 -FirefallPath 'E:\SteamLibrary\steamapps\common\Firefall'
.EXAMPLE
    ./client_testdrive/Install-TestDrive.ps1 -Uninstall
#>
[CmdletBinding()]
param(
    [string]$FirefallPath = '',
    [switch]$Uninstall,
    [switch]$CheckOnly
)

$ErrorActionPreference = 'Stop'
$sourceRoot = Join-Path $PSScriptRoot 'system'

function Resolve-Firefall([string]$explicit) {
    # An explicit path is the only candidate: a typo must not fall through to another (real) installation.
    $candidates = if ($explicit) { @($explicit) } else {
        @($env:PIN_FIREFALL_DIR,
            'E:\SteamLibrary\steamapps\common\Firefall',
            'D:\SteamLibrary\steamapps\common\Firefall',
            'C:\SteamLibrary\steamapps\common\Firefall',
            "${env:ProgramFiles(x86)}\Steam\steamapps\common\Firefall",
            "$env:ProgramFiles\Steam\steamapps\common\Firefall") | Where-Object { $_ }
    }
    foreach ($c in $candidates) {
        $path = $c.Trim().Trim('"')
        if ((Split-Path -Leaf $path) -ieq 'FirefallClient.exe') { $path = Split-Path (Split-Path (Split-Path $path)) }
        # [IO.Path]::Combine: Join-Path throws for a drive letter that does not exist on this machine.
        if (Test-Path -LiteralPath ([IO.Path]::Combine($path, 'system', 'bin', 'FirefallClient.exe'))) {
            return (Resolve-Path -LiteralPath $path).Path
        }
    }
    return $null
}

function Get-Sha256([string]$path) {
    return (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
}

$target = Resolve-Firefall $FirefallPath
if (-not $target) {
    Write-Error 'Firefall installation not found. Pass -FirefallPath <folder containing system\bin\FirefallClient.exe> or set PIN_FIREFALL_DIR.'
    exit 1
}
$backupRoot = Join-Path $target '_backups/testdrive'
$manifestPath = Join-Path $backupRoot 'manifest.json'

if (-not (Test-Path -LiteralPath $sourceRoot) -and -not $Uninstall) {
    Write-Error "Agent sources not found next to this script ($sourceRoot)."
    exit 1
}

$sources = @()
if (Test-Path -LiteralPath $sourceRoot) {
    $sources = @(Get-ChildItem -LiteralPath $sourceRoot -Recurse -File | ForEach-Object {
        $relative = 'system/' + $_.FullName.Substring($sourceRoot.Length).TrimStart('\', '/').Replace('\', '/')
        [pscustomobject]@{ Source = $_.FullName; Relative = $relative; Destination = Join-Path $target $relative }
    })
}

if ($CheckOnly) {
    $missing = @($sources | Where-Object { -not (Test-Path -LiteralPath $_.Destination) })
    $stale = @($sources | Where-Object { (Test-Path -LiteralPath $_.Destination) -and (Get-Sha256 $_.Destination) -ne (Get-Sha256 $_.Source) })
    if ($missing.Count -eq 0 -and $stale.Count -eq 0) {
        Write-Host "[TestDrive] agent installed and current in $target ($($sources.Count) files)"
        exit 0
    }
    Write-Host "[TestDrive] agent missing or outdated in ${target}: $($missing.Count) missing, $($stale.Count) different"
    exit 2
}

if ($Uninstall) {
    if (-not (Test-Path -LiteralPath $manifestPath)) {
        # No manifest: remove only files that are byte-identical to ours (never a file we cannot vouch for).
        $removed = 0
        foreach ($s in $sources) {
            if ((Test-Path -LiteralPath $s.Destination) -and (Get-Sha256 $s.Destination) -eq (Get-Sha256 $s.Source)) {
                Remove-Item -LiteralPath $s.Destination -Force
                $removed++
            }
        }
        Write-Host "[TestDrive] no install manifest; removed $removed file(s) identical to the agent sources"
        exit 0
    }
    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    $removed = 0; $restored = 0; $kept = 0
    foreach ($f in @($manifest.files)) {
        $dest = Join-Path $target $f.relative
        if (Test-Path -LiteralPath $dest) {
            if ((Get-Sha256 $dest) -ne $f.sha256) {
                Write-Warning "Keeping $($f.relative): it changed after the TestDrive install"
                $kept++
                continue
            }
            Remove-Item -LiteralPath $dest -Force
            $removed++
        }
        if ($f.backup) {
            $backup = Join-Path $backupRoot $f.backup
            if (Test-Path -LiteralPath $backup) {
                Copy-Item -LiteralPath $backup -Destination $dest -Force
                $restored++
            }
        }
    }
    # Remove the component folders we created when they are empty again.
    foreach ($dir in @($manifest.created_dirs) | Sort-Object { $_.Length } -Descending) {
        $full = Join-Path $target $dir
        if ((Test-Path -LiteralPath $full) -and -not (Get-ChildItem -LiteralPath $full -Force)) {
            Remove-Item -LiteralPath $full -Force
        }
    }
    Remove-Item -LiteralPath $manifestPath -Force
    Write-Host "[TestDrive] uninstalled from ${target}: $removed removed, $restored restored, $kept kept"
    exit 0
}

# Install
$stamp = (Get-Date).ToString('yyyyMMdd_HHmmss')
$backupDir = "backup_$stamp"
$files = [Collections.Generic.List[object]]::new()
$createdDirs = [Collections.Generic.HashSet[string]]::new()
$previous = $null
if (Test-Path -LiteralPath $manifestPath) { $previous = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json }
if ($previous) { foreach ($d in @($previous.created_dirs)) { if ($d) { [void]$createdDirs.Add($d) } } }

function Save-Manifest {
    New-Item -ItemType Directory -Path $backupRoot -Force | Out-Null
    $entries = @($files)
    if ($previous) {
        # Keep entries of an earlier install that this run did not reach (interrupted install).
        $entries += @($previous.files | Where-Object { $p = $_.relative; -not ($files | Where-Object { $_.relative -eq $p }) })
    }
    [ordered]@{
        tool = 'pin-testdrive'
        installed = (Get-Date).ToString('o')
        source = (Resolve-Path -LiteralPath $PSScriptRoot).Path
        files = $entries
        created_dirs = @($createdDirs)
    } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $manifestPath -Encoding UTF8
}

try {
    foreach ($s in $sources) {
        $destDir = Split-Path -Parent $s.Destination
        $walk = $destDir
        while (-not (Test-Path -LiteralPath $walk)) {
            [void]$createdDirs.Add($walk.Substring($target.Length).TrimStart('\', '/').Replace('\', '/'))
            $walk = Split-Path -Parent $walk
        }
        New-Item -ItemType Directory -Path $destDir -Force | Out-Null
        $backup = $null
        $earlier = if ($previous) { @($previous.files) | Where-Object { $_.relative -eq $s.Relative } | Select-Object -First 1 } else { $null }
        $current = if (Test-Path -LiteralPath $s.Destination) { Get-Sha256 $s.Destination } else { $null }
        if ($earlier -and (-not $current -or $current -eq $earlier.sha256 -or $current -eq (Get-Sha256 $s.Source))) {
            # Our own earlier copy (or nothing) is there: keep the backup of the original file from the first install.
            $backup = $earlier.backup
        } elseif ($current) {
            # A file we did not put there (first install, or changed since): back it up before replacing it.
            $backup = "$backupDir/$($s.Relative)"
            $backupPath = Join-Path $backupRoot $backup
            New-Item -ItemType Directory -Path (Split-Path -Parent $backupPath) -Force | Out-Null
            Copy-Item -LiteralPath $s.Destination -Destination $backupPath -Force
        }
        Copy-Item -LiteralPath $s.Source -Destination $s.Destination -Force
        $files.Add([ordered]@{ relative = $s.Relative; sha256 = (Get-Sha256 $s.Destination); backup = $backup })
    }
} finally {
    # Written even when a copy fails, so -Uninstall can undo a partial install.
    Save-Manifest
}

Write-Host "[TestDrive] agent installed in $target ($($files.Count) files). TEST INSTALL ONLY."
Write-Host '  Inert unless the client is started with: --testdrive=<hub url> --testdrive_token=<token>'
Write-Host '  Drive it with:  python -m Tools.testdrive run --launch      (from the PIN repository)'
Write-Host '  Remove it with: ./client_testdrive/Install-TestDrive.ps1 -Uninstall'
exit 0
