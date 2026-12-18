<#
  Builds Capsaicin: publish + installer (the same steps as the README), and optionally installs it.

    Build.cmd  -> build once, then install and restart Capsaicin
    Watch.cmd  -> keep watching the source files; rebuild + install a few seconds after any change

  Run from anywhere; paths are relative to the project folder (the parent of this tools folder).
#>
param(
    [switch]$Watch,
    [switch]$Install
)

$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

function Invoke-CapsaicinBuild {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    Write-Host ''
    Write-Host ("=== Building Capsaicin ({0}) ===" -f (Get-Date -Format 'h:mm:ss tt')) -ForegroundColor Cyan

    dotnet publish -c Release -r win-x64 -o "bin\preview-premium-0.2-win-x64" --nologo -v minimal | Out-Host
    if ($LASTEXITCODE -ne 0) {
        Write-Host 'BUILD FAILED - see the errors above.' -ForegroundColor Red
        [console]::Beep(400, 400)
        return $false
    }

    powershell -NoProfile -ExecutionPolicy Bypass -File "installer\Build-Installer.ps1" | Out-Host
    if ($LASTEXITCODE -ne 0) {
        Write-Host 'INSTALLER BUILD FAILED - see the errors above.' -ForegroundColor Red
        [console]::Beep(400, 400)
        return $false
    }

    Write-Host ("Build OK in {0:n0}s -> dist\Capsaicin-Setup.exe" -f $sw.Elapsed.TotalSeconds) -ForegroundColor Green
    [console]::Beep(900, 150)
    return $true
}

function Install-Latest {
    $setup = Join-Path $root 'dist\Capsaicin-Setup.exe'
    if (-not (Test-Path $setup)) { Write-Host 'No installer found in dist.' -ForegroundColor Red; return }
    Write-Host 'Installing the new build and restarting Capsaicin...' -ForegroundColor Yellow

    # Close Capsaicin the normal way first so it saves your library. The installer's own shutdown
    # force-closes the app, which skips that save.
    $running = @(Get-Process -Name 'Capsaicin' -ErrorAction SilentlyContinue)
    foreach ($p in $running) { [void]$p.CloseMainWindow() }
    foreach ($p in $running) {
        if (-not $p.WaitForExit(15000)) {
            Write-Host 'Capsaicin did not close within 15 seconds; skipping the install so nothing is lost.' -ForegroundColor Red
            Write-Host 'Close Capsaicin yourself, then run Build.cmd.' -ForegroundColor Red
            return
        }
    }

    # Copies the new files and starts Capsaicin again.
    Start-Process -FilePath $setup -ArgumentList '--silent-update'
}

# Newest change time of the files that go into a build (top-level code/XAML/assets + installer scripts).
# bin, obj, dist, backups and .git are never looked at, so the build itself doesn't retrigger the watcher.
function Get-SourceStamp {
    $files = @(Get-ChildItem -Path (Join-Path $root '*') -File -Include *.cs, *.xaml, *.csproj, *.ico, *.jpg -ErrorAction SilentlyContinue) +
             @(Get-ChildItem -Path (Join-Path $root 'installer\*') -File -Include *.cs, *.ps1 -ErrorAction SilentlyContinue)
    if ($files.Count -eq 0) { return [datetime]::MinValue }
    return ($files | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1).LastWriteTimeUtc
}

if (-not $Watch) {
    $ok = Invoke-CapsaicinBuild
    if ($ok -and $Install) { Install-Latest }
    if (-not $ok) { exit 1 }
    exit 0
}

Write-Host 'Capsaicin auto-build is watching for changes.' -ForegroundColor Cyan
Write-Host 'Leave this window open. Close it (or press Ctrl+C) to stop.' -ForegroundColor DarkGray
if ($Install) { Write-Host 'Each good build is installed right away (Capsaicin restarts).' -ForegroundColor DarkGray }

$last = Get-SourceStamp
while ($true) {
    Start-Sleep -Seconds 2
    $now = Get-SourceStamp
    if ($now -le $last) { continue }

    # Wait until edits settle (several files are usually saved together).
    do {
        Start-Sleep -Seconds 4
        $settled = Get-SourceStamp
        $stillChanging = $settled -gt $now
        $now = $settled
    } while ($stillChanging)
    $last = $now

    Write-Host ''
    Write-Host 'Change detected.' -ForegroundColor Yellow
    if (Invoke-CapsaicinBuild) {
        if ($Install) { Install-Latest }
        else { Write-Host 'Click ... > Check Update in Capsaicin when you are ready.' -ForegroundColor Green }
    }
    Write-Host ''
    Write-Host 'Watching for the next change...' -ForegroundColor DarkGray
}
