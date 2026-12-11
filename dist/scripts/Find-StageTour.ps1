# Shared by the installer and uninstaller: finds Stage Tour's game folder.
#   Steam:                      ...\steamapps\common\STAGE TOUR     (StageTour.exe)
#   Microsoft Store / Xbox app: <drive>:\XboxGames\Stage Tour\Content (ProjectRebirth.exe)
$exeNames = "StageTour.exe", "ProjectRebirth.exe"
$processNames = $exeNames | ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_) }

# String-only path join: unlike Join-Path it doesn't throw for a missing drive (an unplugged
# Steam library, a mistyped paste). Returns $null for a path with illegal characters.
function Join-PathText([string]$a, [string]$b) {
    try { return [IO.Path]::Combine($a, $b) } catch { return $null }
}

function Test-StageTourFolder([string]$dir) {
    if (-not $dir) { return $false }
    foreach ($exe in $exeNames) {
        $file = Join-PathText $dir $exe
        if ($file -and [IO.File]::Exists($file)) { return $true }
    }
    return $false
}

# Accepts the folder holding the game's exe, or an Xbox app install folder that holds it in "Content".
function Resolve-StageTourFolder([string]$dir) {
    if (-not $dir) { return $null }
    foreach ($candidate in $dir, (Join-PathText $dir "Content")) {
        if (Test-StageTourFolder $candidate) { return $candidate }
    }
    return $null
}

function Get-SteamLibraries {
    $steam = $null
    foreach ($key in "HKCU:\Software\Valve\Steam", "HKLM:\SOFTWARE\WOW6432Node\Valve\Steam", "HKLM:\SOFTWARE\Valve\Steam") {
        try {
            $p = Get-ItemProperty -Path $key -ErrorAction Stop
            if ($p.SteamPath) { $steam = $p.SteamPath; break }
            if ($p.InstallPath) { $steam = $p.InstallPath; break }
        } catch { }
    }
    if (-not $steam) { return @() }
    $steam = $steam -replace '/', '\'
    $libraries = @($steam)
    $vdf = Join-PathText $steam "steamapps\libraryfolders.vdf"
    if ($vdf -and [IO.File]::Exists($vdf)) {
        foreach ($m in [regex]::Matches((Get-Content $vdf -Raw), '"path"\s+"([^"]+)"')) {
            $libraries += ($m.Groups[1].Value -replace '\\\\', '\')
        }
    }
    return $libraries | Select-Object -Unique
}

# The Xbox app lists its install folders in a hidden .GamingRoot file at each drive's root:
# "RGBX", a 4-byte count, then null-terminated UTF-16 paths relative to the drive.
# Only local drives that are ready: a disconnected network drive can block for minutes.
function Get-XboxLibraries {
    $drives = [IO.DriveInfo]::GetDrives() | Where-Object { $_.DriveType -in 'Fixed', 'Removable' -and $_.IsReady }
    foreach ($drive in $drives) {
        $root = $drive.RootDirectory.FullName
        $folders = @("XboxGames")
        try {
            $bytes = [IO.File]::ReadAllBytes((Join-PathText $root ".GamingRoot"))
            if ($bytes.Length -gt 8 -and [Text.Encoding]::ASCII.GetString($bytes, 0, 4) -eq "RGBX") {
                $folders += [Text.Encoding]::Unicode.GetString($bytes, 8, $bytes.Length - 8).Split([char]0) | Where-Object { $_ }
            }
        } catch { }
        foreach ($folder in ($folders | Select-Object -Unique)) { Join-PathText $root $folder }
    }
}

# Every install found, Steam first. Each has a Path and a Store label.
function Find-StageTourInstalls {
    $candidates = @()
    foreach ($lib in Get-SteamLibraries) {
        $candidates += [pscustomobject]@{ Path = Resolve-StageTourFolder (Join-PathText $lib "steamapps\common\STAGE TOUR"); Store = "Steam" }
    }
    foreach ($lib in Get-XboxLibraries) {
        $candidates += [pscustomobject]@{ Path = Resolve-StageTourFolder (Join-PathText $lib "Stage Tour"); Store = "Microsoft Store" }
    }
    $seen = @{}
    return @($candidates | Where-Object { $_.Path -and -not $seen.ContainsKey($_.Path) } | ForEach-Object { $seen[$_.Path] = $true; $_ })
}

function Read-StageTourFolder {
    while ($true) {
        Write-Host ""
        Write-Host "  Paste the Stage Tour folder (the one containing $($exeNames -join ' or '))."
        Write-Host "  Steam: right-click Stage Tour > Manage > Browse local files, then copy the address bar."
        Write-Host "  Microsoft Store: Xbox app > Stage Tour > ... > Manage > Files > Browse (usually C:\XboxGames\Stage Tour\Content)."
        $game = Resolve-StageTourFolder (Read-Host "  Folder").Trim('"', ' ')
        if ($game) { return $game }
        Write-Host "  Stage Tour isn't in that folder. Try again." -ForegroundColor Red
    }
}

# Asks which install to use. $action is the prompt's verb: "Install" or "Uninstall".
function Select-StageTour([string]$action, [object[]]$installs) {
    if ($installs.Count -eq 0) {
        Write-Host "  Couldn't find Stage Tour automatically."
        return Read-StageTourFolder
    }
    if ($installs.Count -eq 1) {
        Write-Host "  Found Stage Tour ($($installs[0].Store)) at:"
        Write-Host "    $($installs[0].Path)" -ForegroundColor Cyan
        if ((Read-Host "  $action here? (Y/n)") -match '^[nN]') { return Read-StageTourFolder }
        return $installs[0].Path
    }
    Write-Host "  Found more than one Stage Tour install:"
    for ($i = 0; $i -lt $installs.Count; $i++) {
        Write-Host ("    {0}. {1}  ({2})" -f ($i + 1), $installs[$i].Path, $installs[$i].Store)
    }
    $other = $installs.Count + 1
    Write-Host "    $other. Somewhere else (paste a folder)"
    while ($true) {
        $answer = (Read-Host "  $action which one? [1]").Trim()
        if (-not $answer) { $answer = "1" }
        $n = 0
        if ([int]::TryParse($answer, [ref]$n)) {
            if ($n -ge 1 -and $n -le $installs.Count) { return $installs[$n - 1].Path }
            if ($n -eq $other) { return Read-StageTourFolder }
        }
        Write-Host "  Type a number from 1 to $other." -ForegroundColor Red
    }
}

function Test-StageTourRunning {
    return [bool](Get-Process -Name $processNames -ErrorAction SilentlyContinue)
}
