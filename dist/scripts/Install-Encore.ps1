# Encore installer: copies the contents of the "game" folder into Stage Tour's folder.
# Nothing is downloaded and nothing outside the game folder is changed.
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$payload = Join-Path $root "game"
$exeName = "StageTour.exe"

function Find-StageTour {
    $candidates = @()
    $steam = $null
    foreach ($key in "HKCU:\Software\Valve\Steam", "HKLM:\SOFTWARE\WOW6432Node\Valve\Steam", "HKLM:\SOFTWARE\Valve\Steam") {
        try {
            $p = Get-ItemProperty -Path $key -ErrorAction Stop
            if ($p.SteamPath) { $steam = $p.SteamPath; break }
            if ($p.InstallPath) { $steam = $p.InstallPath; break }
        } catch { }
    }
    if ($steam) {
        $steam = $steam -replace '/', '\'
        $candidates += $steam
        $vdf = Join-Path $steam "steamapps\libraryfolders.vdf"
        if (Test-Path $vdf) {
            foreach ($m in [regex]::Matches((Get-Content $vdf -Raw), '"path"\s+"([^"]+)"')) {
                $candidates += ($m.Groups[1].Value -replace '\\\\', '\')
            }
        }
    }
    foreach ($lib in ($candidates | Select-Object -Unique)) {
        $dir = Join-Path $lib "steamapps\common\STAGE TOUR"
        if (Test-Path (Join-Path $dir $exeName)) { return $dir }
    }
    return $null
}

try {
    Write-Host ""
    Write-Host "  ENCORE - custom songs for Stage Tour" -ForegroundColor Yellow
    Write-Host "  ------------------------------------"
    Write-Host ""

    if (-not (Test-Path $payload)) { throw "The 'game' folder is missing. Extract the whole Encore zip first, then run this again." }

    $game = Find-StageTour
    if ($game) {
        Write-Host "  Found Stage Tour at:"
        Write-Host "    $game" -ForegroundColor Cyan
        $answer = Read-Host "  Install here? (Y/n)"
        if ($answer -match '^[nN]') { $game = $null }
    } else {
        Write-Host "  Couldn't find Stage Tour automatically."
    }
    while (-not $game) {
        Write-Host ""
        Write-Host "  Paste the Stage Tour folder (the one containing $exeName)."
        Write-Host "  Steam: right-click Stage Tour > Manage > Browse local files, then copy the address bar."
        $path = (Read-Host "  Folder").Trim('"', ' ')
        if ($path -and (Test-Path (Join-Path $path $exeName))) { $game = $path }
        else { Write-Host "  $exeName isn't in that folder. Try again." -ForegroundColor Red }
    }

    if (Get-Process -Name "StageTour" -ErrorAction SilentlyContinue) {
        throw "Stage Tour is running. Close the game, then run the installer again."
    }

    # Another mod loader that hooks the same way would conflict with BepInEx.
    foreach ($other in "version.dll", "MelonLoader") {
        if (Test-Path (Join-Path $game $other)) {
            Write-Host "  Warning: '$other' found - another mod loader may be installed and could conflict." -ForegroundColor Yellow
        }
    }
    if (Test-Path (Join-Path $game "BepInEx\core")) {
        Write-Host "  BepInEx is already installed; it will be updated to the version Encore was tested with." -ForegroundColor Yellow
    }

    Write-Host ""
    Write-Host "  Installing..."
    $installed = New-Object System.Collections.Generic.List[string]
    Get-ChildItem -Path $payload -Recurse -Force -File | ForEach-Object {
        $rel = $_.FullName.Substring($payload.Length).TrimStart('\')
        $dest = Join-Path $game $rel
        $destDir = Split-Path -Parent $dest
        if (-not (Test-Path $destDir)) { New-Item -ItemType Directory -Force -Path $destDir | Out-Null }
        Copy-Item -LiteralPath $_.FullName -Destination $dest -Force
        $installed.Add($rel)
    }
    New-Item -ItemType Directory -Force -Path (Join-Path $game "CustomSongs") | Out-Null

    # Remember exactly what was installed so the uninstaller removes only that.
    $manifest = Join-Path $game "BepInEx\plugins\Encore\installed-files.txt"
    $installed | Set-Content -Path $manifest -Encoding UTF8

    Write-Host ""
    Write-Host "  Done!" -ForegroundColor Green
    Write-Host ""
    Write-Host "  Next:"
    Write-Host "   1. Put Clone Hero song folders in:"
    Write-Host "        $(Join-Path $game 'CustomSongs')" -ForegroundColor Cyan
    Write-Host "   2. Launch Stage Tour. The FIRST launch takes 2-5 minutes and needs internet"
    Write-Host "      while BepInEx sets itself up (a console window shows progress). That's normal."
    Write-Host "   3. In game, press F8 for the Encore menu."
    Write-Host ""
    $open = Read-Host "  Open the CustomSongs folder now? (Y/n)"
    if ($open -notmatch '^[nN]') { Start-Process explorer.exe (Join-Path $game "CustomSongs") }
}
catch {
    Write-Host ""
    Write-Host "  Install failed: $_" -ForegroundColor Red
    exit 1
}
