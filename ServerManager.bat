@echo off
chcp 65001 >nul
title Firefall Server Manager
if "%1"=="--cli" goto :run_cli
if "%1"=="-c" goto :run_cli
if exist "%~dp0FirefallServerManager.exe" (
    start "" "%~dp0FirefallServerManager.exe"
    exit /b 0
)

:run_cli
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0ServerManager.ps1"
pause
