@echo off
title Capsaicin - Build and Install
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\Build-Capsaicin.ps1" -Install
echo.
pause
