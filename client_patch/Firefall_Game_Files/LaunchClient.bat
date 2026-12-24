@echo off
setlocal enabledelayedexpansion
title Firefall (prod-1962) - PIN Client Launcher
cd /d "%~dp0"

set TARGET_HOST=127.0.0.1
if not "%~1"=="" set TARGET_HOST=%~1

set CLIENT_EXE=system\bin\FirefallClient.exe
if not exist "%CLIENT_EXE%" (
    echo.
    echo =========================================================
    echo [ERROR] FirefallClient.exe not found in:
    echo %CD%\%CLIENT_EXE%
    echo.
    echo Make sure this script was extracted to the root of the Firefall folder.
    echo =========================================================
    echo.
    pause
    exit /b 1
)

echo =========================================================
echo    Starting the Firefall prod-1962 client (PIN server)
echo    Server: %TARGET_HOST%
echo =========================================================
echo.
echo PIN servers:
echo Make sure WebHostManager, MatrixServer and GameServer
echo are running before you log in.
echo.

rem Remove corrupted web-icon cache entries, if any
set ICONS_CACHE=%LOCALAPPDATA%\Red 5 Studios\Firefall\cache\web-icons
if exist "%ICONS_CACHE%" (
    powershell -NoProfile -Command "Get-ChildItem -Path '%ICONS_CACHE%' -Filter '*.png' -ErrorAction SilentlyContinue | ForEach-Object { $b = [System.IO.File]::ReadAllBytes($_.FullName); if ($b.Length -gt 0 -and ($b[0] -eq 60 -or $b.Length -lt 8 -or $b[0] -ne 137)) { Remove-Item -Path $_.FullName -Force -ErrorAction SilentlyContinue } }" 2>nul
)

echo Starting...
start "" "%CLIENT_EXE%" --host=%TARGET_HOST% %2 %3 %4 %5 %6 %7 %8 %9
echo Client started.
timeout /t 3 >nul
