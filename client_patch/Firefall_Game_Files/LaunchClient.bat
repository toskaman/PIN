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
    echo [ERREUR] FirefallClient.exe introuvable dans :
    echo %CD%\%CLIENT_EXE%
    echo.
    echo Assurez-vous d'avoir extrait ce script a la racine du jeu Firefall.
    echo =========================================================
    echo.
    pause
    exit /b 1
)

echo =========================================================
echo    Lancement Client Firefall prod-1962 (Serveur PIN)
echo    Serveur cible : %TARGET_HOST%
echo =========================================================
echo.
echo Verification des serveurs PIN :
echo Assurez-vous que WebHostManager, MatrixServer et GameServer
echo sont bien demarres avant de vous connecter.
echo.

rem Nettoyage automatique du cache web-icons corrompu si present
set ICONS_CACHE=%LOCALAPPDATA%\Red 5 Studios\Firefall\cache\web-icons
if exist "%ICONS_CACHE%" (
    powershell -NoProfile -Command "Get-ChildItem -Path '%ICONS_CACHE%' -Filter '*.png' -ErrorAction SilentlyContinue | ForEach-Object { $b = [System.IO.File]::ReadAllBytes($_.FullName); if ($b.Length -gt 0 -and ($b[0] -eq 60 -or $b.Length -lt 8 -or $b[0] -ne 137)) { Remove-Item -Path $_.FullName -Force -ErrorAction SilentlyContinue } }" 2>nul
)

echo Lancement en cours...
start "" "%CLIENT_EXE%" --host %TARGET_HOST% %2 %3 %4 %5 %6 %7 %8 %9
echo Client demarre avec succes !
timeout /t 3 >nul
