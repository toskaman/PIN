param([string]$Root = $PSScriptRoot, [int]$TimeoutSeconds = 45)
$ErrorActionPreference = 'Stop'
# TestDrive (2026-10-03): test-only variables never reach released servers.
foreach ($variable in @(Get-ChildItem Env: | Where-Object Name -like 'PIN_TESTDRIVE*')) {
    Write-Warning "Ignoring $($variable.Name): TestDrive is a development tool and stays disabled in released servers."
    Remove-Item -LiteralPath "Env:$($variable.Name)"
}
$env:PIN_ROOT = [IO.Path]::GetFullPath($Root)
$env:ASPNETCORE_ENVIRONMENT = 'Production'
$children = [Collections.Generic.List[object]]::new()
$logs = New-Item -ItemType Directory -Force -Path (Join-Path $Root 'smoke-logs')
$startupLogs = @(
    'WebHostManager.stdout.log', 'WebHostManager.stderr.log',
    'MatrixServer.stdout.log', 'MatrixServer.stderr.log'
) | ForEach-Object { Join-Path $logs.FullName $_ }
if ($env:OS -eq 'Windows_NT') {
    if (Get-NetUDPEndpoint -LocalPort 25000 -ErrorAction SilentlyContinue) { throw 'Matrix port 25000 already in use; refusing ambiguous smoke evidence.' }
    if (Get-NetTCPConnection -LocalPort 4402 -State Listen -ErrorAction SilentlyContinue) { throw 'Client API port 4402 already in use; refusing ambiguous smoke evidence.' }
}
try {
    foreach ($name in @('WebHostManager','MatrixServer')) {
        $appDirectory = Join-Path $Root $name
        $options = @{ WorkingDirectory = $appDirectory; PassThru = $true; RedirectStandardOutput = (Join-Path $logs.FullName "$name.stdout.log"); RedirectStandardError = (Join-Path $logs.FullName "$name.stderr.log") }
        if ($env:OS -eq 'Windows_NT') {
            $options.FilePath = Join-Path $appDirectory "$name.exe"
            $options.WindowStyle = 'Hidden'
        } else {
            $options.FilePath = (Get-Command dotnet).Source
            $options.ArgumentList = "$name.dll"
        }
        $children.Add((Start-Process @options))
    }
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $ready = $false
    do {
        foreach ($process in $children) { $process.Refresh(); if ($process.HasExited) { throw "Packaged process $($process.Id) exited ($($process.ExitCode))" } }
        try {
            $response = Invoke-WebRequest 'http://127.0.0.1:4402/api/v2/characters/list' -UseBasicParsing -TimeoutSec 2
            throw "Unsigned character list unexpectedly returned HTTP $($response.StatusCode); strict authentication gate failed."
        } catch {
            if ($_.Exception.Message -like 'Unsigned character*') { throw }
            $httpReady = $null -ne $_.Exception.Response -and [int]$_.Exception.Response.StatusCode -eq 401
        }
        $udpReady = if ($env:OS -eq 'Windows_NT') { @(Get-NetUDPEndpoint -LocalPort 25000 -ErrorAction SilentlyContinue | Where-Object { $_.OwningProcess -eq $children[1].Id }).Count -gt 0 } else { $true }
        if ($httpReady -and $udpReady) { $ready = $true; break }
        Start-Sleep -Milliseconds 250
    } while ([DateTime]::UtcNow -lt $deadline)
    if (!$ready) { throw 'Packaged web/Matrix startup timeout; inspect smoke-logs.' }

    $serverListDenied = $false
    try {
        $serverListResponse = Invoke-WebRequest 'http://127.0.0.1:4402/api/v1/server/list' -UseBasicParsing -TimeoutSec 2
        throw "Unsigned server list unexpectedly returned HTTP $($serverListResponse.StatusCode); account signature gate failed."
    } catch {
        if ($_.Exception.Message -like 'Unsigned server list unexpectedly*') { throw }
        $serverListDenied = $null -ne $_.Exception.Response -and [int]$_.Exception.Response.StatusCode -eq 401
    }
    if (!$serverListDenied) { throw 'Packaged server list did not reject an unsigned request with HTTP401.' }

    foreach ($logPath in $startupLogs) {
        if ((Test-Path -LiteralPath $logPath) -and (Select-String -LiteralPath $logPath -Pattern 'Host terminated unexpectedly|Unhandled exception|\bFTL\b' -Quiet)) {
            throw "Fatal startup error in $([IO.Path]::GetFileName($logPath))"
        }
    }
    Write-Output 'PASS packaged WebHostManager rejects unsigned character and server lists (HTTP401), and Matrix binds UDP 25000. Request-host Matrix advertisement is covered by ServerListAddressTests; GameServer asset-dependent startup remains a separate check.'
} finally {
    foreach ($process in $children) { $process.Refresh(); if (!$process.HasExited) { Stop-Process -Id $process.Id -ErrorAction Continue } }
}
