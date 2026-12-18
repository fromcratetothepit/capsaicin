@echo off
REM Capsaicin one-click release:
REM builds the installer, pushes the code, tags the version and publishes a GitHub Release
REM with dist\Capsaicin-Setup.exe attached, so "Check Update" on other PCs finds it.
REM One-time setup: install GitHub CLI (winget install GitHub.cli) and run "gh auth login".
setlocal
cd /d "%~dp0"

for /f "usebackq delims=" %%v in (`powershell -NoProfile -Command "([xml](Get-Content 'Capsaicin.csproj')).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1"`) do set VER=%%v
if "%VER%"=="" (
  echo Could not read the version from Capsaicin.csproj.
  goto :fail
)

echo.
echo About to release Capsaicin v%VER%
echo   1. Build the installer
echo   2. Push the code to GitHub
echo   3. Tag v%VER% and publish the release with Capsaicin-Setup.exe
echo.
choice /m "Go ahead"
if errorlevel 2 exit /b 0

gh release view v%VER% >nul 2>&1
if not errorlevel 1 (
  echo Release v%VER% already exists on GitHub. Bump the Version in Capsaicin.csproj first.
  goto :fail
)

echo.
echo === Building ===
call Build.cmd
if errorlevel 1 goto :fail
if not exist "dist\Capsaicin-Setup.exe" (
  echo Build finished but dist\Capsaicin-Setup.exe is missing.
  goto :fail
)

echo.
echo === Pushing code ===
git add -A
git commit -m "v%VER%" >nul 2>&1
git push
if errorlevel 1 goto :fail
git tag v%VER% 2>nul
git push origin v%VER%
if errorlevel 1 goto :fail

echo.
echo === Publishing release ===
gh release create v%VER% "dist\Capsaicin-Setup.exe" --title "v%VER%" --generate-notes --latest
if errorlevel 1 goto :fail

echo.
echo Done! v%VER% is live. Click "Check Update" in Capsaicin on your other PCs.
pause
exit /b 0

:fail
echo.
echo Release stopped. Nothing after the failed step ran.
pause
exit /b 1
