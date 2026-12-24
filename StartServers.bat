@echo off
chcp 65001 >nul
title Starting the Firefall servers
cd /d "%~dp0"

echo [1/3] Stopping any previous server processes...
taskkill /F /IM WebHostManager.exe 2>nul
taskkill /F /IM MatrixServer.exe 2>nul
taskkill /F /IM GameServer.exe 2>nul

echo [2/3] Starting the servers in separate windows...
call "%~dp0StartWebHostManager.bat" || exit /b 1
ping -n 3 127.0.0.1 >nul
call "%~dp0StartMatrixServer.bat" || exit /b 1
ping -n 2 127.0.0.1 >nul
call "%~dp0StartGameServer.bat" || exit /b 1
ping -n 3 127.0.0.1 >nul

echo [3/3] Servers started.
