$ErrorActionPreference = "Stop"

$projectRoot = Split-Path -Parent $PSScriptRoot
$runtimeSrc  = Join-Path $projectRoot "bin\preview-0.2-art-win-x64"
# Newest Release build output, whatever the target framework folder is called (net10.0-windows, net10.0-windows10.0.19041.0, ...)
$releaseBuild= Get-ChildItem -Path (Join-Path $projectRoot "bin\Release") -Directory -Filter "net*" -ErrorAction SilentlyContinue |
    ForEach-Object { Join-Path $_.FullName "win-x64" } |
    Where-Object { Test-Path (Join-Path $_ "Capsaicin.dll") } |
    Sort-Object { (Get-Item (Join-Path $_ "Capsaicin.dll")).LastWriteTime } -Descending |
    Select-Object -First 1
if (-not $releaseBuild) { $releaseBuild = Join-Path $projectRoot "bin\Release\net10.0-windows\win-x64" }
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

# 2. Version (from Capsaicin.csproj <Version>) and a unique build id, so Check Update can tell builds apart
[xml]$proj = Get-Content (Join-Path $projectRoot "Capsaicin.csproj")
$version = ($proj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1)
if (-not $version) { throw "No <Version> found in Capsaicin.csproj" }
$buildId = [guid]::NewGuid().ToString()
Set-Content -Path (Join-Path $publishDir "build-id.txt") -Value $buildId -Encoding ASCII
Write-Host "Building Capsaicin v$version (build $buildId)"

Write-Host "Packing self-contained application into payload.zip..."
if (Test-Path $payloadZip) { Remove-Item $payloadZip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($publishDir, $payloadZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)

Write-Host "Compiling single-file Capsaicin-Setup.exe..."
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$wpfRef1 = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.IO.Compression.dll"
$wpfRef2 = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.IO.Compression.FileSystem.dll"

# The installer reports the same version as the app
$setupSource = Get-Content $setupCs -Raw
$setupSource = $setupSource -replace 'public const string Version = "[^"]*";', ('public const string Version = "' + $version + '";')
$setupSource = $setupSource -replace 'AssemblyVersion\("[^"]*"\)', ('AssemblyVersion("' + $version + '.0")')
$setupSource = $setupSource -replace 'AssemblyFileVersion\("[^"]*"\)', ('AssemblyFileVersion("' + $version + '.0")')
$setupCsVersioned = Join-Path $env:TEMP "CapsaicinSetupProgram.cs"
Set-Content -Path $setupCsVersioned -Value $setupSource -Encoding UTF8

& $csc /nologo /target:winexe /optimize+ `
    "/out:$setupExe" `
    "/win32icon:$iconPath" `
    "/r:$wpfRef1" `
    "/r:$wpfRef2" `
    "/resource:$payloadZip,payload.zip" `
    $setupCsVersioned

if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed with exit code $LASTEXITCODE"
}

Remove-Item $payloadZip -Force

# The same exe doubles as the uninstaller when its file name starts with "Uninstall"
Copy-Item -Path $setupExe -Destination (Join-Path $distDir "Uninstall-Capsaicin.exe") -Force

# Lets the app on this PC recognise a fresh local build that hasn't been installed yet
Set-Content -Path (Join-Path $distDir "Capsaicin-Setup.build-id.txt") -Value $buildId -Encoding ASCII

$sizeMB = [math]::Round((Get-Item $setupExe).Length / 1MB, 2)
Write-Host "Successfully built Capsaicin v$version installer ($sizeMB MB): $setupExe"
Write-Host "To publish: GitHub > Releases > Draft a new release > tag v$version > attach dist\Capsaicin-Setup.exe"
