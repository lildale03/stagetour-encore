# Builds Encore and creates release\Encore-<version>.zip:
#   Install Encore.bat / Uninstall Encore.bat / scripts\  (automatic install)
#   game\   (manual install: copy its contents into the Stage Tour folder)
#   README.txt, LICENSE.txt, THIRD-PARTY-NOTICES.txt
# BepInEx is bundled from the official be.793 zip (the version Encore is tested with).
param(
    [string]$GameDir = "D:\SteamLibrary\steamapps\common\STAGE TOUR",
    [string]$BepInExZip = ""
)
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
Add-Type -AssemblyName System.IO.Compression.FileSystem
try {
    # --- find the BepInEx zip --------------------------------------------------------
    if (-not $BepInExZip) {
        $search = @($PSScriptRoot, (Join-Path $env:USERPROFILE "Downloads"))
        $found = $search | Where-Object { Test-Path $_ } |
            ForEach-Object { Get-ChildItem -Path $_ -Filter "BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793*.zip" -ErrorAction SilentlyContinue } |
            Select-Object -First 1
        if ($found) { $BepInExZip = $found.FullName }
    }
    if (-not $BepInExZip -or -not (Test-Path $BepInExZip)) {
        throw "BepInEx be.793 zip not found. Download 'BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793+dbc82f0.zip' from https://builds.bepinex.dev/projects/bepinex_be into this folder or Downloads, or pass -BepInExZip <path>."
    }
    Write-Host "Using $BepInExZip"

    # --- build -----------------------------------------------------------------------
    dotnet build -c Release -p:GameDir="$GameDir"
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed (see errors above)" }
    $version = (Select-String -Path src\Plugin.cs -Pattern 'Version = "([^"]+)"').Matches[0].Groups[1].Value
    $out = "bin\Release\net6.0"

    # --- stage -----------------------------------------------------------------------
    $name = "Encore-$version"
    $stage = Join-Path "release" $name
    Remove-Item -Recurse -Force release -ErrorAction SilentlyContinue
    $game = Join-Path $stage "game"
    New-Item -ItemType Directory -Force $game | Out-Null

    [System.IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path $BepInExZip), (Resolve-Path $game))

    $plugin = Join-Path $game "BepInEx\plugins\Encore"
    New-Item -ItemType Directory -Force $plugin | Out-Null
    Copy-Item "$out\Encore.dll", "$out\NVorbis.dll", "$out\StbImageSharp.dll", "$out\Concentus.dll", "$out\NLayer.dll" $plugin

    $songs = Join-Path $game "CustomSongs"
    New-Item -ItemType Directory -Force $songs | Out-Null
    Copy-Item "dist\Put Clone Hero songs here.txt" $songs

    Copy-Item "dist\Install Encore.bat", "dist\Uninstall Encore.bat", "dist\README.txt", "dist\THIRD-PARTY-NOTICES.txt" $stage
    Copy-Item "dist\scripts" (Join-Path $stage "scripts") -Recurse
    Copy-Item LICENSE (Join-Path $stage "LICENSE.txt")
    Copy-Item CHANGELOG.md (Join-Path $stage "CHANGELOG.txt")

    # --- zip (ZipFile keeps dot-files like .doorstop_version) --------------------------
    $zip = Join-Path "release" "$name.zip"
    [System.IO.Compression.ZipFile]::CreateFromDirectory((Resolve-Path $stage), (Join-Path (Resolve-Path "release") "$name.zip"), [System.IO.Compression.CompressionLevel]::Optimal, $true)
    Write-Host ""
    Write-Host "Created $zip" -ForegroundColor Green
}
catch {
    Write-Host ""
    Write-Host "Packaging failed: $_" -ForegroundColor Red
    exit 1
}
