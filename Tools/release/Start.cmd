@echo off
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Start-Release.ps1" %*
exit /b %errorlevel%
