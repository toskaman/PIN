<#
.SYNOPSIS
    End-to-end test of PIN-Launcher.exe (headless mode) on a throw-away copy of a Firefall install.
.DESCRIPTION
    Builds a fake game folder with the REAL original FirefallClient.exe (prod-1962) plus fake "original"
    files, then checks: install -> status Installed, firefall.ini rendered for the host, host change,
    restore -> tree identical byte for byte to the starting state (added files and addons removed),
    reinstall, Steam-verify simulation (repair), patch-version upgrade detection, legacy patched exe
    without manifest, refusal of an unknown exe. Nothing outside -WorkDir is touched.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OriginalExe,
    [string]$Launcher = '',
    [string]$WorkDir = ''
)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $Launcher) { $Launcher = Join-Path $here 'bin\Release\net48\PIN-Launcher.exe' }
if (-not $WorkDir) { $WorkDir = Join-Path $here 'obj\launcher-test' }
$script:fail = 0
$script:pass = 0
function Check([bool]$cond, [string]$name) {
    if ($cond) { $script:pass++; Write-Output "PASS  $name" } else { $script:fail++; Write-Output "FAIL  $name" }
}
function Snapshot([string]$root) {
    $h = @{}
    if (Test-Path $root) {
        foreach ($f in Get-ChildItem -LiteralPath $root -Recurse -File -Force) {
            if ($f.FullName -like '*\_PIN_Backup\*') { continue }
            $h[$f.FullName.Substring($root.Length)] = (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash
        }
    }
    return $h
}
function SameTree($a, $b) {
    if ($a.Count -ne $b.Count) { return $false }
    foreach ($k in $a.Keys) { if (-not $b.ContainsKey($k) -or $b[$k] -ne $a[$k]) { return $false } }
    return $true
}
function Run([string[]]$launcherArgs) {
    $out = "$WorkDir.out.txt"
    if (Test-Path $out) { Remove-Item $out -Force }
    $p = Start-Process -FilePath $Launcher -ArgumentList ($launcherArgs + @("--game=$game", "--addons=$addons", "--out=$out")) -Wait -PassThru -WindowStyle Hidden
    $text = ''
    if (Test-Path $out) { $text = Get-Content $out -Raw }
    $state = ''
    if ($text -match 'STATE=(\w+)') { $state = $Matches[1] }
    return [pscustomobject]@{ Code = $p.ExitCode; State = $state; Text = $text }
}

if (Test-Path $WorkDir) { Remove-Item $WorkDir -Recurse -Force }
$game = Join-Path $WorkDir 'Firefall'
$addons = Join-Path $WorkDir 'Documents\Firefall\Addons'
New-Item -ItemType Directory -Force -Path "$game\system\bin", "$game\system\db", "$game\system\gui\components\LoginUI\AccountLogin", "$addons\MPU", "$addons\OtherAddon" | Out-Null
Copy-Item -LiteralPath $OriginalExe -Destination "$game\system\bin\FirefallClient.exe"
Set-Content "$game\system\db\clientdb.sd2" 'vanilla sdb' -NoNewline
Set-Content "$game\firefall.ini" "[Config]`r`nOperatorHost = `"http://operator.firefall.com`"`r`n" -NoNewline
Set-Content "$game\system\bin\firefall.ini" "[Config]`r`nvanilla=1`r`n" -NoNewline
Set-Content "$game\steam_appid.txt" '227700' -NoNewline
Set-Content "$game\system\gui\components\LoginUI\AccountLogin\AccountLogin.lua" '-- vanilla AccountLogin' -NoNewline
Set-Content "$addons\MPU\MPU.lua" '-- player own old MPU' -NoNewline
Set-Content "$addons\OtherAddon\x.lua" '-- unrelated addon' -NoNewline
$before = Snapshot $WorkDir

$r = Run @('--status')
Check ($r.State -eq 'Original') "vanilla install reported Original ($($r.State))"

$r = Run @('--install', '--host=play.test.org')
Check ($r.Code -eq 0 -and $r.State -eq 'Installed') "install -> Installed ($($r.State)) $($r.Text -split "`n" | Select-String ERROR)"
Check ((Get-FileHash "$game\system\bin\FirefallClient.exe").Hash -eq '9EB5EAE9A2ED14D16B8C92D5BCD65C716CBF021C5F9635DBBD8FCB1FFC2627E9') 'exe byte-patched to the known patched SHA-256'
$ini = Get-Content "$game\system\bin\firefall.ini" -Raw
Check ($ini -match 'play\.test\.org:4400' -and $ini -match 'MatrixOverride = "play\.test\.org:25000"' -and $ini -notmatch '127\.0\.0\.1|localhost') 'bin\firefall.ini points to the server'
Check ((Get-Content "$game\firefall.ini" -Raw) -match 'OperatorHost = "http://play\.test\.org:4400"') 'root firefall.ini points to the server'
Check (Test-Path "$game\system\bin\d3d9.dll") 'patch file added (d3d9.dll)'
Check (Test-Path "$addons\CraftPin\CraftPin.lua") 'addon CraftPin installed'
Check (Test-Path "$game\_PIN_Backup\originals\system\gui\components\LoginUI\AccountLogin\AccountLogin.lua") 'original AccountLogin.lua backed up'
Check (Test-Path "$game\_PIN_Backup\addons\MPU\MPU.lua") "player's own MPU addon backed up"

$r = Run @('--install', '--host=play.test.org')
Check ($r.State -eq 'Installed' -and (Get-Content "$game\_PIN_Backup\originals\system\gui\components\LoginUI\AccountLogin\AccountLogin.lua" -Raw) -eq '-- vanilla AccountLogin') 'second install is idempotent and keeps the true original'

$r = Run @('--set-host', '--host=10.0.0.5')
Check ($r.State -eq 'Installed' -and (Get-Content "$game\system\bin\firefall.ini" -Raw) -match '10\.0\.0\.5:25000' -and (Get-Content "$game\system\bin\firefall.ini" -Raw) -notmatch 'play\.test\.org') 'server change rewrites both ini'

$r = Run @('--restore')
$after = Snapshot $WorkDir
Check ($r.Code -eq 0 -and $r.State -eq 'Original') "restore -> Original ($($r.State))"
Check (SameTree $before $after) 'after restore the game and addons are byte-identical to the start (added files removed)'

$r = Run @('--install', '--host=play.test.org')
Check ($r.State -eq 'Installed') 'reinstall after restore'
# Simulate Steam "verify integrity": originals come back over the patch.
Copy-Item -LiteralPath $OriginalExe -Destination "$game\system\bin\FirefallClient.exe" -Force
Set-Content "$game\system\gui\components\LoginUI\AccountLogin\AccountLogin.lua" '-- vanilla AccountLogin' -NoNewline
$r = Run @('--status')
Check ($r.State -eq 'Damaged') "Steam verify detected ($($r.State))"
$r = Run @('--install', '--host=play.test.org')
Check ($r.State -eq 'Installed') 'repair after Steam verify'
$r = Run @('--restore')
Check ((SameTree $before (Snapshot $WorkDir)) -and $r.State -eq 'Original') 'restore after repair is byte-identical'

# Older patch version recorded in the manifest -> update offered.
$r = Run @('--install', '--host=play.test.org')
$manifest = "$game\_PIN_Backup\manifest.tsv"
(Get-Content $manifest -Raw) -replace '#payload=.*', '#payload=0000.old' | Set-Content $manifest -NoNewline
$lua = "$game\system\gui\components\LoginUI\AccountLogin\AccountLogin.lua"
Set-Content $lua '-- older PIN patch' -NoNewline
$r = Run @('--status')
Check ($r.State -eq 'UpdateAvailable') "older patch version -> UpdateAvailable ($($r.State))"
$r = Run @('--restore')

# Legacy: exe patched by the old installer, no launcher manifest.
Remove-Item "$game\_PIN_Backup" -Recurse -Force
$r = Run @('--install', '--host=x.org'); $r = Run @('--restore')
Remove-Item "$game\_PIN_Backup" -Recurse -Force
$bytes = [IO.File]::ReadAllBytes($OriginalExe)
$bytes[0x002BB8D5] = 0x70; $bytes[0x002BB8D6] = 0x41; $bytes[0x002EAD58] = 0x90; $bytes[0x002EAD59] = 0x90
$bytes[0x002FB508] = 0xB0; $bytes[0x002FB509] = 0x01; $bytes[0x0030682D] = 0xEB; $bytes[0x0188072E] = 0x53
[IO.File]::WriteAllBytes("$game\system\bin\FirefallClient.exe", $bytes)
$r = Run @('--status')
Check ($r.State -eq 'LegacyPatched') "legacy patched exe detected ($($r.State))"
$r = Run @('--restore')
Check ($r.State -eq 'Original' -and (Get-FileHash "$game\system\bin\FirefallClient.exe").Hash -eq 'B04C7CB98868FD0DD09FBB1BFE10C879F88748CB89142A977B33AEBBE3DCD10A') 'legacy exe reverse-patched to the original SHA-256'

# Unknown exe: nothing may be modified.
[IO.File]::WriteAllBytes("$game\system\bin\FirefallClient.exe", [byte[]](1, 2, 3))
$snap = Snapshot $WorkDir
$r = Run @('--install', '--host=x.org')
Check ($r.Code -ne 0 -and $r.State -eq 'UnknownVersion' -and (SameTree $snap (Snapshot $WorkDir))) 'unknown exe refused, nothing modified'

Write-Output ""
Write-Output "RESULT: $script:pass passed, $script:fail failed"
if ($script:fail -gt 0) { exit 1 }
