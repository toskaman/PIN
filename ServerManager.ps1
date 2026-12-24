# =====================================================================
# Firefall Server Manager (prod-1962)
# =====================================================================

[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$host.UI.RawUI.WindowTitle = "Firefall Server Manager"

$pinRoot = $PSScriptRoot
$buildConfig = if (Test-Path (Join-Path $pinRoot "WebHosts\WebHostManager\bin\Release\net10.0\WebHostManager.exe")) { "Release" } else { "Debug" }
$webHostPath = Join-Path $pinRoot "WebHosts\WebHostManager\bin\$buildConfig\net10.0"
$matrixPath  = Join-Path $pinRoot "UdpHosts\MatrixServer\bin\$buildConfig\net10.0"
$gamePath    = Join-Path $pinRoot "UdpHosts\GameServer\bin\$buildConfig\net10.0"

$servers = @(
    @{
        Name = "WebHostManager"
        Exe  = Join-Path $webHostPath "WebHostManager.exe"
        Dir  = $webHostPath
        Pattern = "WebHostManager"
        DelayAfterStart = 2
    },
    @{
        Name = "MatrixServer"
        Exe  = Join-Path $matrixPath "MatrixServer.exe"
        Dir  = $matrixPath
        Pattern = "MatrixServer"
        DelayAfterStart = 1
    },
    @{
        Name = "GameServer"
        Exe  = Join-Path $gamePath "GameServer.exe"
        Dir  = $gamePath
        Pattern = "GameServer"
        DelayAfterStart = 1
    }
)

function Get-ServerProcesses {
    param([string]$pattern)
    $procs = @()
    $native = Get-Process -Name $pattern -ErrorAction SilentlyContinue
    if ($native) { $procs += $native }

    $cimProcs = Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | 
        Where-Object { $_.Name -match "dotnet" -and $_.CommandLine -match $pattern -and $_.CommandLine -match "PIN" }
    foreach ($cp in $cimProcs) {
        $p = Get-Process -Id $cp.ProcessId -ErrorAction SilentlyContinue
        if ($p -and ($procs.Id -notcontains $p.Id)) {
            $procs += $p
        }
    }
    return $procs
}

function Stop-AllServersGracefully {
    Write-Host ""
    Write-Host ">>> Stopping the servers cleanly..." -ForegroundColor Cyan

    $anyFound = $false
    foreach ($server in $servers) {
        $procs = Get-ServerProcesses $server.Pattern
        if ($procs -and $procs.Count -gt 0) {
            $anyFound = $true
            foreach ($p in $procs) {
                Write-Host "  -> Asking $($server.Name) to stop (PID: $($p.Id))..." -ForegroundColor Yellow
                try {
                    $p.CloseMainWindow() | Out-Null
                } catch {}

                try {
                    Start-Process -FilePath "taskkill.exe" -ArgumentList "/PID $($p.Id)" -NoNewWindow -Wait | Out-Null
                } catch {}
            }
        }
    }

    if (-not $anyFound) {
        Write-Host "  No server was running." -ForegroundColor DarkGray
        return
    }

    Write-Host "  Waiting for the processes to exit..." -ForegroundColor Yellow
    $timeout = 5
    $elapsed = 0
    while ($elapsed -lt $timeout) {
        $stillRunning = 0
        foreach ($server in $servers) {
            $remaining = Get-ServerProcesses $server.Pattern
            if ($remaining -and $remaining.Count -gt 0) {
                $stillRunning += $remaining.Count
            }
        }
        if ($stillRunning -eq 0) { break }
        Start-Sleep -Milliseconds 500
        $elapsed += 0.5
    }

    foreach ($server in $servers) {
        $remaining = Get-ServerProcesses $server.Pattern
        if ($remaining -and $remaining.Count -gt 0) {
            foreach ($rp in $remaining) {
                Write-Host "  -> Forcing $($server.Name) to stop (PID: $($rp.Id))..." -ForegroundColor DarkYellow
                try {
                    Stop-Process -Id $rp.Id -Force -ErrorAction SilentlyContinue
                } catch {}
            }
        }
    }

    Start-Sleep -Milliseconds 500
    Write-Host "  [OK] All servers stopped." -ForegroundColor Green
}

function Start-AllServers {
    $anyRunning = $false
    foreach ($server in $servers) {
        $p = Get-ServerProcesses $server.Pattern
        if ($p -and $p.Count -gt 0) {
            $anyRunning = $true
            break
        }
    }

    if ($anyRunning) {
        Write-Host ""
        Write-Host "Some servers are already running: stopping them first..." -ForegroundColor Yellow
        Stop-AllServersGracefully
    }

    Write-Host ""
    Write-Host ">>> Starting all servers one after the other..." -ForegroundColor Cyan

    foreach ($server in $servers) {
        if (-not (Test-Path $server.Exe)) {
            Write-Host "  [ERROR] File not found: $($server.Exe)" -ForegroundColor Red
            continue
        }

        Write-Host "  -> Starting $($server.Name)..." -ForegroundColor White
        Start-Process -FilePath $server.Exe -WorkingDirectory $server.Dir

        if ($server.DelayAfterStart -gt 0) {
            Start-Sleep -Seconds $server.DelayAfterStart
        }

        $running = Get-ServerProcesses $server.Pattern
        if ($running -and $running.Count -gt 0) {
            $pids = ($running | ForEach-Object { $_.Id }) -join ", "
            Write-Host "     [OK] $($server.Name) online (PID: $pids)" -ForegroundColor Green
        } else {
            Write-Host "     [WARNING] $($server.Name) does not seem to have started." -ForegroundColor Yellow
        }
    }

    Write-Host ""
    Write-Host "  [SUCCESS] All Firefall servers are started." -ForegroundColor Green
}

while ($true) {
    Clear-Host
    Write-Host "==================================================================" -ForegroundColor DarkCyan
    Write-Host "                FIREFALL SERVER MANAGER (PROD-1962)               " -ForegroundColor Cyan
    Write-Host "==================================================================" -ForegroundColor DarkCyan
    Write-Host ""
    Write-Host "Current server status:" -ForegroundColor White

    $activeCount = 0
    foreach ($server in $servers) {
        $procs = Get-ServerProcesses $server.Pattern
        if ($procs -and $procs.Count -gt 0) {
            $activeCount++
            $pids = ($procs | ForEach-Object { $_.Id }) -join ", "
            Write-Host "  - $($server.Name.PadRight(18)) : " -NoNewline
            Write-Host "[ RUNNING ] (PID: $pids)" -ForegroundColor Green
        } else {
            Write-Host "  - $($server.Name.PadRight(18)) : " -NoNewline
            Write-Host "[ STOPPED ]" -ForegroundColor DarkGray
        }
    }

    Write-Host ""
    Write-Host "------------------------------------------------------------------" -ForegroundColor DarkGray
    Write-Host "What do you want to do?" -ForegroundColor Yellow
    Write-Host "  [1] " -NoNewline -ForegroundColor Cyan
    Write-Host "Restart all (stops running servers cleanly, then starts everything)"
    Write-Host "  [2] " -NoNewline -ForegroundColor Red
    Write-Host "Stop all servers (clean shutdown)"
    Write-Host "  [Q] " -NoNewline -ForegroundColor Gray
    Write-Host "Quit this manager"
    Write-Host "------------------------------------------------------------------" -ForegroundColor DarkGray
    Write-Host ""

    $choice = Read-Host "Your choice [1/2/Q]"

    switch ($choice.Trim().ToUpper()) {
        "1" {
            Start-AllServers
            Write-Host ""
            Write-Host "Press any key to return to the menu..." -ForegroundColor Gray
            [Console]::ReadKey($true) | Out-Null
        }
        "2" {
            Stop-AllServersGracefully
            Write-Host ""
            Write-Host "Press any key to return to the menu..." -ForegroundColor Gray
            [Console]::ReadKey($true) | Out-Null
        }
        "Q" {
            Write-Host "Closing the manager." -ForegroundColor Gray
            exit 0
        }
        Default {
            Write-Host "Unknown choice. Type 1, 2 or Q." -ForegroundColor Red
            Start-Sleep -Seconds 1
        }
    }
}
