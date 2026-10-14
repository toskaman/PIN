@echo off
setlocal
title PIN - Installateur Patch Client Firefall
cd /d "%~dp0"

echo =========================================================
echo    PIN - Installation Automatique du Patch Client
echo =========================================================
echo.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install-ClientPatch.ps1"
echo.
echo Appuyez sur une touche pour fermer cette fenetre...
pause >nul
