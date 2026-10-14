@echo off
rem Portable launcher: packaged layout (%~dp0GameServer), then Release, then Debug build output.
set "EXE_DIR="
if exist "%~dp0release-manifest.json" set "PIN_ROOT=%~dp0."
if exist "%~dp0release-manifest.json" set "ASPNETCORE_ENVIRONMENT=Production"
if exist "%~dp0GameServer\GameServer.exe" set "EXE_DIR=%~dp0GameServer"
if not defined EXE_DIR if exist "%~dp0UdpHosts\GameServer\bin\Release\net10.0\GameServer.exe" set "EXE_DIR=%~dp0UdpHosts\GameServer\bin\Release\net10.0"
if not defined EXE_DIR if exist "%~dp0UdpHosts\GameServer\bin\Debug\net10.0\GameServer.exe" set "EXE_DIR=%~dp0UdpHosts\GameServer\bin\Debug\net10.0"
if not defined EXE_DIR (
  echo [ERREUR] GameServer.exe introuvable. Compilez la solution ^(dotnet build PIN.sln -c Release^) ou utilisez le paquet publie.
  pause
  exit /b 1
)
start "GameServer" /D "%EXE_DIR%" "%EXE_DIR%\GameServer.exe"
exit /b 0
