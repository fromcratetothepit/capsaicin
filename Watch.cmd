@echo off
title Capsaicin - Auto Build
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\Build-Capsaicin.ps1" -Watch -Install
pause
