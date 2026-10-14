@echo off
rem Portable launcher: packaged layout (%~dp0MatrixServer), then Release, then Debug build output.
set "EXE_DIR="
if exist "%~dp0release-manifest.json" set "PIN_ROOT=%~dp0."
if exist "%~dp0release-manifest.json" set "ASPNETCORE_ENVIRONMENT=Production"
if exist "%~dp0MatrixServer\MatrixServer.exe" set "EXE_DIR=%~dp0MatrixServer"
if not defined EXE_DIR if exist "%~dp0UdpHosts\MatrixServer\bin\Release\net10.0\MatrixServer.exe" set "EXE_DIR=%~dp0UdpHosts\MatrixServer\bin\Release\net10.0"
if not defined EXE_DIR if exist "%~dp0UdpHosts\MatrixServer\bin\Debug\net10.0\MatrixServer.exe" set "EXE_DIR=%~dp0UdpHosts\MatrixServer\bin\Debug\net10.0"
if not defined EXE_DIR (
  echo [ERREUR] MatrixServer.exe introuvable. Compilez la solution ^(dotnet build PIN.sln -c Release^) ou utilisez le paquet publie.
  pause
  exit /b 1
)
start "MatrixServer" /D "%EXE_DIR%" "%EXE_DIR%\MatrixServer.exe"
exit /b 0
