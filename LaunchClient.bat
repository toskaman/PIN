@echo off
setlocal enabledelayedexpansion
title Lancement Client Firefall (prod-1962)

set TARGET_HOST=127.0.0.1
if not "%~1"=="" set TARGET_HOST=%~1

set CLIENT_PATH=E:\SteamLibrary\steamapps\common\Firefall\system\bin\FirefallClient.exe
set GAME_DIR=E:\SteamLibrary\steamapps\common\Firefall

if not exist "!CLIENT_PATH!" (
    for %%D in (E D C) do (
        if exist "%%D:\SteamLibrary\steamapps\common\Firefall\system\bin\FirefallClient.exe" (
            set CLIENT_PATH=%%D:\SteamLibrary\steamapps\common\Firefall\system\bin\FirefallClient.exe
            set GAME_DIR=%%D:\SteamLibrary\steamapps\common\Firefall
        )
    )
)
if not exist "!CLIENT_PATH!" (
    if exist "%ProgramFiles(x86)%\Steam\steamapps\common\Firefall\system\bin\FirefallClient.exe" (
        set CLIENT_PATH=%ProgramFiles(x86)%\Steam\steamapps\common\Firefall\system\bin\FirefallClient.exe
        set GAME_DIR=%ProgramFiles(x86)%\Steam\steamapps\common\Firefall
    )
)

if not exist "!CLIENT_PATH!" (
    echo [ERREUR] FirefallClient.exe introuvable dans :
    echo !CLIENT_PATH!
    pause
    exit /b 1
)

echo =========================================================
echo    Lancement de Firefall prod-1962 sur %TARGET_HOST%
echo =========================================================
echo Repertoire detecte : !GAME_DIR!
echo Assurez-vous que WebHostManager, MatrixServer et GameServer
echo sont actifs avant de vous connecter (via ServerManager.ps1).
echo.

rem Nettoyage preventif du cache web-icons corrompu
set ICONS_CACHE=%LOCALAPPDATA%\Red 5 Studios\Firefall\cache\web-icons
if exist "%ICONS_CACHE%" (
    powershell -NoProfile -Command "Get-ChildItem -Path '%ICONS_CACHE%' -Filter '*.png' -ErrorAction SilentlyContinue | ForEach-Object { $b = [System.IO.File]::ReadAllBytes($_.FullName); if ($b.Length -gt 0 -and ($b[0] -eq 60 -or $b.Length -lt 8 -or $b[0] -ne 137)) { Remove-Item -Path $_.FullName -Force -ErrorAction SilentlyContinue } }" 2>nul
)

cd /d "!GAME_DIR!"
start "" "!CLIENT_PATH!" --host %TARGET_HOST% %2 %3 %4 %5 %6 %7 %8 %9
echo Client lance avec succes.
