<#
.SYNOPSIS
    Script autonome pour patcher le binaire original FirefallClient.exe (Steam prod-1962).
.DESCRIPTION
    Applique les 5 correctifs d'octets indispensables pour contourner les blocages Steam,
    les vérifications RedHanded et les vérifications d'adresses d'hôte Matrix.
#>

param(
    [string]$TargetFile = "FirefallClient.exe"
)

$targetPath = $TargetFile
if (-not [System.IO.Path]::IsPathRooted($targetPath)) {
    $targetPath = Join-Path $PSScriptRoot $TargetFile
}

if (-not (Test-Path $targetPath)) {
    Write-Host "[ERREUR] Fichier cible introuvable : $targetPath" -ForegroundColor Red
    exit 1
}

$expectedOriginalHash = "B04C7CB98868FD0DD09FBB1BFE10C879F88748CB89142A977B33AEBBE3DCD10A"
$expectedPatchedHash  = "9EB5EAE9A2ED14D16B8C92D5BCD65C716CBF021C5F9635DBBD8FCB1FFC2627E9"

$currentHash = (Get-FileHash -Path $targetPath -Algorithm SHA256).Hash.ToUpper()

if ($currentHash -eq $expectedPatchedHash) {
    Write-Host "[INFO] Le binaire est DEJA patche (SHA256: $currentHash)." -ForegroundColor Green
    exit 0
}

Write-Host "Verification de l'integrite du binaire original..." -ForegroundColor Cyan
$bytes = [System.IO.File]::ReadAllBytes($targetPath)

if ($bytes.Length -ne 40197848) {
    Write-Host "[ATTENTION] Taille inattendue : $($bytes.Length) octets (attendu: 40197848)." -ForegroundColor Yellow
}

# Sauvegarde pre-patch
$backupPath = "$targetPath.original"
if (-not (Test-Path $backupPath)) {
    [System.IO.File]::WriteAllBytes($backupPath, $bytes)
    Write-Host "[BACKUP] Fichier original sauvegarde sous : $backupPath" -ForegroundColor Gray
}

# 1. Bypass SteamAPI initialization check
$bytes[0x002BB8D5] = 0x70
$bytes[0x002BB8D6] = 0x41

# 2. RedHanded anti-cheat check bypass 1 (NOP NOP)
$bytes[0x002EAD58] = 0x90
$bytes[0x002EAD59] = 0x90

# 3. RedHanded anti-cheat check bypass 2 (MOV AL, 1)
$bytes[0x002FB508] = 0xB0
$bytes[0x002FB509] = 0x01

# 4. Matrix Host redirection check bypass (JMP)
$bytes[0x0030682D] = 0xEB

# 5. Operator endpoint string patch
$bytes[0x0188072E] = 0x53

[System.IO.File]::WriteAllBytes($targetPath, $bytes)

$newHash = (Get-FileHash -Path $targetPath -Algorithm SHA256).Hash.ToUpper()
if ($newHash -eq $expectedPatchedHash) {
    Write-Host "[SUCCES] FirefallClient.exe patche avec succes ! SHA256 conforme ($newHash)." -ForegroundColor Green
} else {
    Write-Host "[ATTENTION] Binaire patche, mais empreinte SHA256 differente ($newHash)." -ForegroundColor Yellow
}
