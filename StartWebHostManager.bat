@echo off
rem Portable launcher: packaged layout (%~dp0WebHostManager), then Release, then Debug build output.
set "EXE_DIR="
if exist "%~dp0release-manifest.json" set "PIN_ROOT=%~dp0."
if exist "%~dp0release-manifest.json" set "ASPNETCORE_ENVIRONMENT=Production"
if exist "%~dp0WebHostManager\WebHostManager.exe" set "EXE_DIR=%~dp0WebHostManager"
if not defined EXE_DIR if exist "%~dp0WebHosts\WebHostManager\bin\Release\net10.0\WebHostManager.exe" set "EXE_DIR=%~dp0WebHosts\WebHostManager\bin\Release\net10.0"
if not defined EXE_DIR if exist "%~dp0WebHosts\WebHostManager\bin\Debug\net10.0\WebHostManager.exe" set "EXE_DIR=%~dp0WebHosts\WebHostManager\bin\Debug\net10.0"
if not defined EXE_DIR (
  echo [ERROR] WebHostManager.exe not found. Build the solution ^(dotnet build PIN.sln -c Release^) or use the published package.
  pause
  exit /b 1
)
start "WebHostManager" /D "%EXE_DIR%" "%EXE_DIR%\WebHostManager.exe"
exit /b 0
