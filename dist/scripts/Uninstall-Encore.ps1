# Encore uninstaller: removes Encore, and optionally BepInEx. Your CustomSongs folder is kept.
$ErrorActionPreference = "Stop"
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
    Write-Host "  ENCORE uninstaller" -ForegroundColor Yellow
    Write-Host ""

    $game = Find-StageTour
    if ($game) {
        Write-Host "  Found Stage Tour at: $game" -ForegroundColor Cyan
        if ((Read-Host "  Uninstall from here? (Y/n)") -match '^[nN]') { $game = $null }
    }
    while (-not $game) {
        $path = (Read-Host "  Paste the Stage Tour folder (the one containing $exeName)").Trim('"', ' ')
        if ($path -and (Test-Path (Join-Path $path $exeName))) { $game = $path }
        else { Write-Host "  $exeName isn't in that folder. Try again." -ForegroundColor Red }
    }
    if (Get-Process -Name "StageTour" -ErrorAction SilentlyContinue) {
        throw "Stage Tour is running. Close the game, then run the uninstaller again."
    }

    $plugins = Join-Path $game "BepInEx\plugins"
    $encore = Join-Path $plugins "Encore"
    if (Test-Path $encore) { Remove-Item -Recurse -Force $encore }
    Remove-Item -Force (Join-Path $game "BepInEx\config\com.encore.stagetour.cfg") -ErrorAction SilentlyContinue
    Remove-Item -Force (Join-Path $game "BepInEx\cache\encore_songs.tsv") -ErrorAction SilentlyContinue
    Write-Host "  Encore removed." -ForegroundColor Green

    # Offer to remove BepInEx too, but only when no other mods use it.
    $others = @()
    if (Test-Path $plugins) { $others = Get-ChildItem -Path $plugins -Force | Where-Object { $_.Name -ne "Encore" } }
    if ($others.Count -gt 0) {
        Write-Host "  Other BepInEx mods are installed, so BepInEx was left in place."
    }
    elseif ((Read-Host "  Also remove BepInEx (the mod loader)? (Y/n)") -notmatch '^[nN]') {
        foreach ($item in "BepInEx", "dotnet", "winhttp.dll", "doorstop_config.ini", ".doorstop_version", "changelog.txt") {
            $p = Join-Path $game $item
            if (Test-Path $p) { Remove-Item -Recurse -Force $p }
        }
        Write-Host "  BepInEx removed. Stage Tour is back to unmodded." -ForegroundColor Green
    }

    Write-Host ""
    Write-Host "  Your songs in CustomSongs were not touched; delete that folder yourself if you want."
    Write-Host "  If anything looks wrong, Steam > Stage Tour > Properties > Installed Files > Verify integrity."
}
catch {
    Write-Host ""
    Write-Host "  Uninstall failed: $_" -ForegroundColor Red
    exit 1
}
