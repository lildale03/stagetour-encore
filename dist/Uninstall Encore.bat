@echo off
title Encore uninstaller
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Uninstall-Encore.ps1"
echo.
pause
