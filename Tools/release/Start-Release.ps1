param([ValidateSet('All','GameServer','MatrixServer','WebHostManager')][string]$Component = 'All', [switch]$CheckOnly)
$ErrorActionPreference = 'Stop'
# TestDrive (2026-10-03): test-only variables never reach released servers.
foreach ($variable in @(Get-ChildItem Env: | Where-Object Name -like 'PIN_TESTDRIVE*')) {
    Write-Warning "Ignoring $($variable.Name): TestDrive is a development tool and stays disabled in released servers."
    Remove-Item -LiteralPath "Env:$($variable.Name)"
}
$env:PIN_ROOT = $PSScriptRoot
$env:ASPNETCORE_ENVIRONMENT = 'Production'
if (!(Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'Install the supported .NET and ASP.NET Core 10 runtimes before starting this framework-dependent package.' }
$runtimes = @(& dotnet --list-runtimes)
if ($LASTEXITCODE -ne 0 -or !($runtimes -match '^Microsoft.NETCore.App 10\.') -or !($runtimes -match '^Microsoft.AspNetCore.App 10\.')) {
    throw 'The .NET 10 and ASP.NET Core 10 runtimes are both required.'
}
$components = if ($Component -eq 'All') { @('WebHostManager','MatrixServer','GameServer') } else { @($Component) }
foreach ($name in $components) {
    foreach ($suffix in @('.dll','.runtimeconfig.json','.deps.json')) {
        if (!(Test-Path -LiteralPath (Join-Path $PSScriptRoot "$name/$name$suffix"))) { throw "Missing published application file: $name/$name$suffix" }
    }
    if ($env:OS -eq 'Windows_NT' -and !(Test-Path -LiteralPath (Join-Path $PSScriptRoot "$name/$name.exe"))) {
        throw "Missing Windows application host: $name/$name.exe"
    }
}
& (Join-Path $PSScriptRoot 'release-preflight.ps1') -Root $PSScriptRoot -Package -RequireAssets
if ($LASTEXITCODE -ne 0) { throw 'Package preflight blocked startup. See findings above.' }
if ($CheckOnly) { Write-Output 'Package startup checks passed.'; exit 0 }
if ($Component -ne 'All') {
    Push-Location (Join-Path $PSScriptRoot $Component)
    try {
        if ($env:OS -eq 'Windows_NT') { & (Join-Path $PSScriptRoot "$Component/$Component.exe") } else { & dotnet "$Component.dll" }
        $exitCode = $LASTEXITCODE
        exit $exitCode
    } finally { Pop-Location }
}
$started = [Collections.Generic.List[object]]::new()
try {
    foreach ($name in $components) {
        $appDirectory = Join-Path $PSScriptRoot $name
        $options = @{ WorkingDirectory = $appDirectory; PassThru = $true }
        if ($env:OS -eq 'Windows_NT') {
            $options.FilePath = Join-Path $appDirectory "$name.exe"
        } else {
            $options.FilePath = (Get-Command dotnet).Source
            $options.ArgumentList = "$name.dll"
        }
        if ($env:OS -eq 'Windows_NT') { $options.WindowStyle = 'Hidden' }
        $started.Add((Start-Process @options))
    }
    Write-Output 'Servers running. Keep this supervisor open; Ctrl+C stops only its child processes.'
    while ($true) {
        foreach ($process in $started) { $process.Refresh(); if ($process.HasExited) { throw "Server process $($process.Id) exited ($($process.ExitCode))." } }
        Start-Sleep -Seconds 1
    }
} finally {
    foreach ($process in $started) { $process.Refresh(); if (!$process.HasExited) { Stop-Process -Id $process.Id -ErrorAction Continue } }
}
