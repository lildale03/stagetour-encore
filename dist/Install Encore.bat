@echo off
title Encore installer
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Install-Encore.ps1"
echo.
pause
