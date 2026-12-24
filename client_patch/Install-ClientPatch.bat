@echo off
setlocal
title PIN - Firefall client patch installer
cd /d "%~dp0"

echo =========================================================
echo    PIN - Firefall client patch installation
echo =========================================================
echo.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install-ClientPatch.ps1"
echo.
echo Press any key to close this window...
pause >nul
