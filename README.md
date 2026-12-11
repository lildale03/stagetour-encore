# Encore: custom songs for Stage Tour

Encore is a [BepInEx 6](https://github.com/BepInEx/BepInEx) plugin that loads **Clone Hero–format songs** into Stage Tour's music library. You can play guitar, groove (bass), drums and vocals, with previews, album art and full stems.

> **Fan-made and unofficial.** Encore isn't affiliated with or endorsed by RedOctane Games. "Stage Tour" is a trademark of RedOctane Games LLC. Encore doesn't include, download or unlock any official or copyrighted songs, and it never touches the game's song package.

> **Just want to play custom charts?** [Clone Hero](https://clonehero.net) and [YARG](https://yarg.in) are free, built for exactly that, and are the best place to do it.
> Encore is for people who **already own Stage Tour** and want their existing Clone Hero charts to work in it too. It doesn't include, download or unlock any songs.

**Status:** 0.5.1 beta. Built and tested against Stage Tour `v0.4+c004559` (Steam, Windows).

## Features

**Songs**
- Loads any Clone Hero song folder: `song.ini` plus `notes.mid` or `notes.chart`, with `.ogg`, `.opus`, `.mp3`, `.wav` or `.flac` audio.
- Handles large libraries. Charts are read in parallel on a background thread and cached, and a progress counter shows while they load.
- Normalizes inconsistent genre, artist and album spellings ("Alternative Rock" / "alternative rock") so they don't break the game's sorting.
- Adds a **Custom Songs** genre, so the Genre filter can show only your custom songs.

**Gameplay**
- **Lead guitar** (`PART GUITAR`) and **Groove** (`PART BASS`, falling back to `PART RHYTHM`).
- **Drums:** 4-lane, pro drums with cymbals, and **5-lane converted to 4-lane pro**. Supports accents, ghost notes, flams, 2x kick and drum fills.
- **Vocals** from `PART VOCALS`: pitch line, lyrics, talkies, slides, phrases, overdrive and percussion.
- HOPOs (natural and forced), taps, open notes (including Phase Shift sysex), disjoint sustains, star power and solos.
- The on-stage drummer and singer animate from the chart.

**Audio**
- All Clone Hero stems play through the game's own mixer, so stem muting on misses, whammy and speed changes all work.
- Split stems (`drums_1-4`, `vocals_1-2`) are mixed together while the song loads.
- Songs preview when highlighted in the music library.

**In game**
- Album art, real song length and BPM show on the song info panel.
- Press **F8** to open the Encore menu, where you can refresh the song list, toggle miss sounds, previews and more.

## Install

Download `Encore-<version>.zip` from [Releases](../../releases) and extract the **whole** zip.
BepInEx (the mod loader) is included, so players don't need to install anything else.

### Option A: automatic
Close Stage Tour, then double-click **`Install Encore.bat`**. It finds Stage Tour through Steam
(or asks for the folder), copies the files and creates `CustomSongs`. The script is plain
PowerShell in `scripts\`, so you can read it first.

### Option B: manual (no scripts)
1. Open the Stage Tour folder: Steam → right-click Stage Tour → Manage → Browse local files.
2. Copy **everything inside the zip's `game` folder** into it, replacing files if Windows asks.
3. You should now have `winhttp.dll`, `doorstop_config.ini`, `.doorstop_version`, `dotnet\`,
   `BepInEx\` and `CustomSongs\` next to `StageTour.exe`.

### First launch
**The first launch takes 2–5 minutes and needs internet.** BepInEx downloads Unity support
files and builds its interop assemblies, and a console window shows progress. Later launches
are normal speed, and Encore hides that console after the first run. This one slow launch
happens again after each Stage Tour update.

### Add songs
Put Clone Hero song folders in `STAGE TOUR\CustomSongs\`, or point `SongFolders` at an existing
library (see Configuration). In game, press **F8**, then **1** to refresh after adding songs.

### Uninstall
Double-click **`Uninstall Encore.bat`**. It removes Encore and, if no other mods use it, BepInEx.
To uninstall manually, delete `BepInEx\plugins\Encore`. To remove the loader too, delete
`winhttp.dll`, `doorstop_config.ini`, `.doorstop_version`, `dotnet\` and `BepInEx\`.
`CustomSongs` is never deleted for you.

## In-game menu (F8)

| Key | Action |
|---|---|
| 1 | Refresh the custom song list (rescans folders, no restart needed) |
| 2 | Turn miss note sounds on or off |
| 3 | Always show lyrics (when nobody is playing vocals) |
| 4 | Move or resize the lyrics: arrow keys move them, `-` / `+` change the size, Shift goes faster, R resets, F8 saves |
| 5 | Turn song previews on or off |
| 6 | Turn the loading progress text on or off |
| 7 | Turn the "Custom Songs" genre tag on or off |
| 8 | Turn vocal import on or off |
| 9 | Turn online score upload blocking on or off |
| 0 | Turn custom songs on or off (see below) |

The menu uses number keys so the game's own menus underneath don't move while it's open.

### Playing the campaign without custom songs
Press **F8**, then **0** to turn custom songs off. The music library goes back to only the
official songs straight away, and the setting is remembered: with it off, Encore doesn't even
scan your song folders at startup. Press **0** again to bring them back.

Encore's other patches stay loaded but leave official songs alone, apart from the settings you
turn on yourself (such as muting miss sounds). For a completely unmodded game, open
`doorstop_config.ini` in the game folder and set `enabled = false`; BepInEx and Encore then
don't load at all on the next launch. Set it back to `true` to play with Encore again.

## Configuration

Settings are stored in `BepInEx\config\com.encore.stagetour.cfg`. That file is created on first launch.

| Setting | Default | What it does |
|---|---|---|
| `SongFolders` | `CustomSongs` | Folders to scan. Separate several with `;`, e.g. `D:\CloneHero\Songs;E:\More Songs`. |
| `LoadCustomSongs` | `true` | Add custom songs to the music library. Turn off (F8, 0) to play with only the official songs. |
| `BlockOnlineScoreUpload` | `true` | Never send custom-song performances to Stage Tour's servers. |
| `MuteMissSounds` | `false` | Silence miss and overstrum sounds in all songs. |
| `AlwaysShowLyrics` | `false` | Show lyrics at the top of the screen when nobody is playing vocals. |
| `PositionFromTop` | `160` | Lyrics: pixels from the top of the screen (easier to set with F8, 4). |
| `PositionSideways` | `0` | Lyrics: pixels left (negative) or right (positive) of center. |
| `TextSize` | `40` | Lyrics: text size. |
| `MenuPreview` | `true` | Preview custom songs in the music library. |
| `ImportVocals` | `true` | Load `PART VOCALS`. |
| `VocalPitchOffset` | `0` | Shift the vocal pitch line by this many semitones (try `12` or `-12` if a song sits an octave off). |
| `AddCustomSongsGenre` | `true` | Tag custom songs with the "Custom Songs" genre. |
| `ShowLoadingProgress` | `true` | Show the loading counter while songs load. |
| `MenuKey` | `F8` | Key that opens the Encore menu. |
| `HideBepInExConsole` | `true` | Hide BepInEx's console after the first launch. |
| `GenerateMissingDifficulties` | `true` | Fill difficulties a chart doesn't have (e.g. Expert-only charts) from the nearest one. |
| `ShowChartedDifficulties` | `true` | Show "Expert only" and similar notes in the music library. |
| `Diagnostics` | `false` | Write detailed internal data to the log, for bug reports. |

## Online play and your account

- Encore blocks performance and score uploads while a custom song is playing. Leave that on.
- **Don't pick custom songs in online lobbies.** Other players don't have them.
- Mods aren't officially supported. Use Encore at your own risk. Playing custom songs offline is the safest option.

## Known limitations

- Harmonies, keys and pro guitar/bass aren't supported. `.sng` packages, `.opus` audio and video backgrounds aren't supported either.
- Custom songs have no online leaderboards.
- Drummer and singer animations are generated from the chart, so they aren't hand-authored.
- **Game updates can break Encore.** Stage Tour is a live-service game. After an update, BepInEx regenerates its interop files, and Encore may need a new release.

## Troubleshooting

- **Nothing happens or no songs appear.** Check `BepInEx\LogOutput.log` for lines starting with `[Encore]`. The log is only complete once the game is closed.
- **A song is missing.** The log says why: no audio, no playable parts, or a chart error.
- **Reporting a bug.** Set `Diagnostics = true`, reproduce the problem, close the game, then attach `BepInEx\LogOutput.log` to a GitHub issue along with the song's `song.ini`.

## Building from source

You need the .NET 6+ SDK. You also need a Stage Tour install where BepInEx has already generated `BepInEx\interop`, because Encore compiles against those files and they can't be redistributed.

```
dotnet build -c Release -p:GameDir="C:\Path\To\STAGE TOUR"
```

The build copies the plugin into `BepInEx\plugins\Encore`. To make a release, put the official
`BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793+dbc82f0.zip` in the project folder or Downloads, then
run `package.bat`. It creates `release\Encore-<version>.zip` with BepInEx bundled.

## Credits

- The concept, features, design decisions and in-game testing are mine; much of the code was written with AI assistance (Claude) under my direction. The full source is here for anyone to review.
- Bundles [BepInEx](https://github.com/BepInEx/BepInEx) be.793 (LGPL-2.1, unmodified); see THIRD-PARTY-NOTICES.
- Built with [BepInEx](https://github.com/BepInEx/BepInEx), [Il2CppInterop](https://github.com/BepInEx/Il2CppInterop) and [HarmonyX](https://github.com/BepInEx/HarmonyX).
- [NVorbis](https://github.com/NVorbis/NVorbis) (MIT) decodes Ogg Vorbis stems.
- [StbImageSharp](https://github.com/StbSharp/StbImageSharp) (public domain) decodes album art.
- [Concentus](https://github.com/lostromb/concentus) (BSD) decodes Opus stems.
- [NLayer](https://github.com/naudio/NLayer) (MIT) decodes MP3 stems that need mixing.
- Encore follows the chart formats documented by the Clone Hero, YARG and Moonscraper communities.

## License

MIT. See [LICENSE](LICENSE).
