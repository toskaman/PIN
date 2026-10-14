<#
.SYNOPSIS
    Installateur automatique du patch client Firefall prod-1962 pour le serveur PIN.
.DESCRIPTION
    Detecte automatiquement l'installation Steam de Firefall, effectue une sauvegarde,
    deploie tous les fichiers patches (binaire, configurations, proxys d3d9/dxvk, scripts Lua/XML de l'UI),
    installe les addons recquis (CraftPin, MPU) dans Documents\Firefall\Addons, et assainit le cache.
#>

[CmdletBinding()]
param(
    [string]$FirefallPath = "",
    # Release 2026-10-03: adresse publique (IP ou nom DNS) du serveur PIN. Vide = serveur local (127.0.0.1).
    [string]$ServerHost = ""
)

Write-Host "=========================================================" -ForegroundColor Cyan
Write-Host "     PIN - INSTALLATEUR DE PATCH CLIENT FIREFALL         " -ForegroundColor Cyan
Write-Host "=========================================================" -ForegroundColor Cyan
Write-Host ""

$patchRoot = $PSScriptRoot
$gameFilesDir = Join-Path $patchRoot "Firefall_Game_Files"
$addonsDir = Join-Path $patchRoot "Addons"

if (-not (Test-Path $gameFilesDir)) {
    Write-Host "[ERREUR CRITIQUE] Dossier 'Firefall_Game_Files' introuvable dans : $patchRoot" -ForegroundColor Red
    exit 1
}

# 1. Detection automatique du repertoire d'installation Firefall
$targetDir = $FirefallPath

if (-not $targetDir) {
    # Candidats potentiels
    $candidates = @(
        "E:\SteamLibrary\steamapps\common\Firefall",
        "D:\SteamLibrary\steamapps\common\Firefall",
        "C:\SteamLibrary\steamapps\common\Firefall",
        "${env:ProgramFiles(x86)}\Steam\steamapps\common\Firefall",
        "$env:ProgramFiles\Steam\steamapps\common\Firefall"
    )

    # Verification si le script est execute directement a l'interieur du dossier de jeu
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
    Write-Host "[INFO] Repertoire Firefall non detecte automatiquement." -ForegroundColor Yellow
    $promptPath = Read-Host "Veuillez entrer le chemin complet vers votre dossier Firefall (ex: E:\SteamLibrary\steamapps\common\Firefall)"
    if ($promptPath) {
        $targetDir = $promptPath.Trim('"').Trim()
    }
}

if (-not $targetDir -or -not (Test-Path (Join-Path $targetDir "system\bin\FirefallClient.exe"))) {
    Write-Host "[ERREUR] Dossier Firefall invalide ou FirefallClient.exe introuvable dans : $targetDir" -ForegroundColor Red
    exit 1
}

Write-Host "[CIBLE DETECTEE] Dossier Firefall valide : $targetDir" -ForegroundColor Green
Write-Host ""

# 2. Sauvegarde de securite des fichiers originaux
$timestamp = (Get-Date).ToString("yyyy-MM-dd_HH-mm-ss")
$backupDir = Join-Path $targetDir "_backups\patch_$timestamp"
New-Item -ItemType Directory -Path $backupDir -Force | Out-Null
Write-Host "[BACKUP] Creation du dossier de sauvegarde : $backupDir" -ForegroundColor Gray

# Sauvegarde speciale du binaire original si pas encore archive
$stockBackup = Join-Path $targetDir "_backups\bin\FirefallClient.exe.original"
$targetExe = Join-Path $targetDir "system\bin\FirefallClient.exe"
if (Test-Path $targetExe) {
    $currentHash = (Get-FileHash -Path $targetExe -Algorithm SHA256).Hash.ToUpper()
    if ($currentHash -eq "B04C7CB98868FD0DD09FBB1BFE10C879F88748CB89142A977B33AEBBE3DCD10A" -and -not (Test-Path $stockBackup)) {
        New-Item -ItemType Directory -Path (Split-Path $stockBackup) -Force | Out-Null
        Copy-Item -Path $targetExe -Destination $stockBackup -Force
        Write-Host "[BACKUP] Binaire vanilla d'origine archive sous : $stockBackup" -ForegroundColor Gray
    }
}

# 3. Copie des fichiers de jeu (Firefall_Game_Files)
Write-Host "Deploiement des fichiers du patch..." -ForegroundColor Cyan
$sourceFiles = Get-ChildItem -Path $gameFilesDir -Recurse | Where-Object { -not $_.PSIsContainer }
$totalCopied = 0

foreach ($f in $sourceFiles) {
    $relPath = $f.FullName.Substring($gameFilesDir.Length).TrimStart('\', '/')
    $destPath = Join-Path $targetDir $relPath
    $destDir = Split-Path $destPath

    # Sauvegarde prealable du fichier existant cible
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

Write-Host "[SUCCES] $totalCopied fichiers du patch decores/copies dans le jeu." -ForegroundColor Green

# 3b. Release 2026-10-03 : pointer le client vers un serveur distant (firefall.ini et lanceurs).
if ($ServerHost) {
    $ServerHost = $ServerHost.Trim()
    if ($ServerHost -notmatch '^[A-Za-z0-9][A-Za-z0-9.\-]*$') {
        Write-Host "[ERREUR] Adresse serveur invalide : $ServerHost" -ForegroundColor Red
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
            Write-Host "  Serveur $ServerHost configure dans : $hf" -ForegroundColor Gray
        }
    }
    Write-Host "[SUCCES] Client configure pour le serveur $ServerHost." -ForegroundColor Green
}

# 4. Deploiement des Addons (CraftPin & MPU)
$userDocs = [System.Environment]::GetFolderPath([System.Environment+SpecialFolder]::MyDocuments)
$userAddons = Join-Path $userDocs "Firefall\Addons"

if (Test-Path $addonsDir) {
    Write-Host "Deploiement des Addons vers : $userAddons ..." -ForegroundColor Cyan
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
        Write-Host "  Addon installe : $($ai.Name)" -ForegroundColor Gray
    }
    Write-Host "[SUCCES] Addons installes avec succes." -ForegroundColor Green
}

# 5. Nettoyage du cache web-icons corrompu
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
        Write-Host "[NETTOYAGE] $cleaned icones web corrompues supprimees du cache local." -ForegroundColor Gray
    }
}

Write-Host ""
Write-Host "=========================================================" -ForegroundColor Cyan
Write-Host "             INSTALLATION DU PATCH TERMINEE !            " -ForegroundColor Green
Write-Host "=========================================================" -ForegroundColor Cyan
Write-Host ""
Write-Host "Pour lancer le jeu :" -ForegroundColor Yellow
Write-Host "  1. Lancez vos serveurs PIN (via ServerManager.ps1 ou ServerManager.bat)." -ForegroundColor White
Write-Host "  2. Lancez le client en double-cliquant sur :" -ForegroundColor White
Write-Host "     $(Join-Path $targetDir 'LaunchClient.bat')" -ForegroundColor Cyan
Write-Host ""
