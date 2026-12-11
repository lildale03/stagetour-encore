# Encore uninstaller: removes Encore, and optionally BepInEx. Your CustomSongs folder is kept.
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "Find-StageTour.ps1")

try {
    Write-Host ""
    Write-Host "  ENCORE uninstaller" -ForegroundColor Yellow
    Write-Host ""

    # Offer installs that have Encore first, so the default choice is the right one.
    $installs = Find-StageTourInstalls
    $withEncore = @($installs | Where-Object { Test-Path (Join-Path $_.Path "BepInEx\plugins\Encore") } |
        ForEach-Object { [pscustomobject]@{ Path = $_.Path; Store = "$($_.Store), Encore installed" } })
    $withoutEncore = @($installs | Where-Object { -not (Test-Path (Join-Path $_.Path "BepInEx\plugins\Encore")) })
    $game = Select-StageTour "Uninstall from" ($withEncore + $withoutEncore)
    if (Test-StageTourRunning) {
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
    Write-Host "  If anything looks wrong, Steam > Stage Tour > Properties > Installed Files > Verify integrity,"
    Write-Host "  or for the Microsoft Store version, Xbox app > Stage Tour > ... > Manage > Files > Verify and repair."
}
catch {
    Write-Host ""
    Write-Host "  Uninstall failed: $_" -ForegroundColor Red
    exit 1
}
