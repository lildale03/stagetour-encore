@echo off
rem Double-click this to build Encore and create release\Encore-<version>.zip.
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0package.ps1"
echo.
pause
