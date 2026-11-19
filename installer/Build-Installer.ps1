$ErrorActionPreference = "Stop"

$projectRoot = Split-Path -Parent $PSScriptRoot
$runtimeSrc  = Join-Path $projectRoot "bin\preview-0.2-art-win-x64"
$releaseBuild= Join-Path $projectRoot "bin\Release\net10.0-windows\win-x64"
$publishDir  = Join-Path $projectRoot "bin\preview-premium-0.2-win-x64"
$distDir     = Join-Path $projectRoot "dist"
$payloadZip  = Join-Path $PSScriptRoot "payload.zip"
$logoJpg     = Join-Path $projectRoot "CapsaicinLogo.jpg"
$iconPath    = Join-Path $PSScriptRoot "Capsaicin.ico"
$setupCs     = Join-Path $PSScriptRoot "SetupProgram.cs"
$setupExe    = Join-Path $distDir "Capsaicin-Setup.exe"

New-Item -ItemType Directory -Force -Path $distDir | Out-Null
New-Item -ItemType Directory -Force -Path $publishDir | Out-Null

# 0. Remove program files from builds made under the old "Strugglz Media" name so they never ship again
Get-ChildItem -Path $publishDir -File -Filter "StrugglzMedia.*" -ErrorAction SilentlyContinue | Remove-Item -Force
Get-ChildItem -Path $distDir -File -Filter "*StrugglzMedia*" -ErrorAction SilentlyContinue | Remove-Item -Force

# Ensure publishDir has the complete self-contained .NET 10 runtime + latest compiled Capsaicin.dll
if (Test-Path (Join-Path $runtimeSrc "coreclr.dll")) {
    Write-Host "Syncing self-contained .NET 10 runtime into $publishDir..."
    # Copy only the .NET runtime files; never overwrite the freshly published Capsaicin.exe/.dll/.json
    # (the old copies in this folder have no pepper icon and stale code).
    Get-ChildItem -Path $runtimeSrc -Recurse -File | Where-Object { $_.Name -notlike "StrugglzMedia.*" -and $_.Name -notlike "Capsaicin.*" } | ForEach-Object {
        $rel = $_.FullName.Substring($runtimeSrc.Length).TrimStart('\')
        $dest = Join-Path $publishDir $rel
        if (-not (Test-Path $dest)) {
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $dest) | Out-Null
            Copy-Item -Path $_.FullName -Destination $dest -Force
        }
    }
}
if (Test-Path (Join-Path $releaseBuild "Capsaicin.dll")) {
    Copy-Item -Path (Join-Path $releaseBuild "Capsaicin.dll") -Destination $publishDir -Force
    Copy-Item -Path (Join-Path $releaseBuild "Capsaicin.pdb") -Destination $publishDir -Force -ErrorAction SilentlyContinue
}
if (-not (Test-Path (Join-Path $publishDir "Capsaicin.exe"))) {
    throw "Capsaicin.exe not found in $publishDir. Run dotnet publish first."
}

# 1. Use the multi-size pepper icon (16-256px) that ships with the app for the installer too
$appIcon = Join-Path $projectRoot "CapsaicinIcon.ico"
if (Test-Path $appIcon) { Copy-Item -Path $appIcon -Destination $iconPath -Force }

Write-Host "Packing self-contained application into payload.zip..."
if (Test-Path $payloadZip) { Remove-Item $payloadZip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($publishDir, $payloadZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)

Write-Host "Compiling single-file Capsaicin-Setup.exe..."
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$wpfRef1 = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.IO.Compression.dll"
$wpfRef2 = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.IO.Compression.FileSystem.dll"

& $csc /nologo /target:winexe /optimize+ `
    "/out:$setupExe" `
    "/win32icon:$iconPath" `
    "/r:$wpfRef1" `
    "/r:$wpfRef2" `
    "/resource:$payloadZip,payload.zip" `
    $setupCs

if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed with exit code $LASTEXITCODE"
}

Remove-Item $payloadZip -Force

# The same exe doubles as the uninstaller when its file name starts with "Uninstall"
Copy-Item -Path $setupExe -Destination (Join-Path $distDir "Uninstall-Capsaicin.exe") -Force

$sizeMB = [math]::Round((Get-Item $setupExe).Length / 1MB, 2)
Write-Host "Successfully built self-contained installer ($sizeMB MB): $setupExe"
