using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Encore.Songs;

namespace Encore
{
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BasePlugin
    {
        public const string Guid = "com.encore.stagetour";
        public const string Name = "Encore";
        public const string Version = "0.5.1";

        internal static new ManualLogSource Log;

        internal static ConfigEntry<string> CfgSongFolders;
        internal static ConfigEntry<bool> CfgBlockOnline;
        internal static ConfigEntry<bool> CfgDiagnostics;
        internal static ConfigEntry<bool> CfgSections;
        internal static ConfigEntry<bool> CfgSustainTimeIsLength;
        internal static ConfigEntry<float> CfgRatingScale;
        internal static ConfigEntry<bool> CfgUnloadAfterScan;
        internal static ConfigEntry<string> CfgSongEventPath;
        internal static ConfigEntry<bool> CfgStartPaused;
        internal static ConfigEntry<bool> CfgCustomGenre;
        internal static ConfigEntry<bool> CfgLoadCustomSongs;
        internal static ConfigEntry<bool> CfgPreview;
        internal static ConfigEntry<bool> CfgOverlay;
        internal static ConfigEntry<bool> CfgVocals;
        internal static ConfigEntry<bool> CfgMuteMissSounds;
        internal static ConfigEntry<bool> CfgHideConsole;
        internal static ConfigEntry<bool> CfgFillDifficulties;
        internal static ConfigEntry<bool> CfgDifficultyNotice;
        internal static ConfigEntry<bool> CfgAlwaysShowLyrics;
        internal static ConfigEntry<float> CfgLyricsX, CfgLyricsY, CfgLyricsSize;
        internal static ConfigEntry<string> CfgMenuKey;
        internal static ConfigEntry<int> CfgVocalPitchOffset;
        internal const string CustomGenreName = "Custom Songs";

        internal static Plugin Instance;

        public override void Load()
        {
            Log = base.Log;
            Instance = this;

            string gameDir = Paths.GameRootPath;
            CfgSongFolders = Config.Bind("Songs", "SongFolders", Path.Combine(gameDir, "CustomSongs"),
                "Folders to scan for Clone Hero songs (a folder with notes.mid or notes.chart plus audio). Separate several with ';'.");
            CfgLoadCustomSongs = Config.Bind("Songs", "LoadCustomSongs", true,
                "Add custom songs to the music library. Turn off (F8, then 0) to play with only the official songs, e.g. for the campaign.");
            CfgBlockOnline = Config.Bind("Safety", "BlockOnlineScoreUpload", true,
                "Do not send performances/scores to Stage Tour's servers while a custom song is playing. Strongly recommended.");
            CfgDiagnostics = Config.Bind("Debug", "Diagnostics", false,
                "Log the internal layout of the first official song and chart that load. Send this log when reporting problems.");
            CfgSections = Config.Bind("Charts", "ImportSections", true,
                "Import practice sections from the chart. Turn off if loading a custom song crashes.");
            CfgSustainTimeIsLength = Config.Bind("Charts", "SustainTimeIsLength", false,
                "Advanced: store sustain times as lengths instead of end positions. Only change if sustains look wrong.");
            CfgRatingScale = Config.Bind("Songs", "DifficultyRatingScale", 1.0f,
                "Multiplier from song.ini difficulty (0-6) to the game's difficulty rating.");
            CfgUnloadAfterScan = Config.Bind("Songs", "UnloadChartsAfterScan", true,
                "Free parsed charts after building the song list (they are re-read when played).");

            CfgDifficultyNotice = Config.Bind("Songs", "ShowChartedDifficulties", true,
                "In the music library, note when a custom song doesn't chart every difficulty (e.g. \"Expert only\").");
                        CfgFillDifficulties = Config.Bind("Charts", "GenerateMissingDifficulties", true,
                "Many custom charts only have Expert. Fill missing difficulties from the nearest one, thinned out.");
                        CfgHideConsole = Config.Bind("General", "HideBepInExConsole", true,
                "Turn off BepInEx's console window after the first launch (it shows setup progress the first time).");
                        CfgMuteMissSounds = Config.Bind("Gameplay", "MuteMissSounds", false,
                "Silence the miss/overstrum sound effects (all songs).");
            CfgAlwaysShowLyrics = Config.Bind("Gameplay", "AlwaysShowLyrics", false,
                "Show the song's lyrics at the top of the screen when nobody is playing vocals (all songs).");
            CfgLyricsY = Config.Bind("Lyrics", "PositionFromTop", 160f,
                "Pixels from the top of the screen to the lyrics. Easiest to set in game: F8, then 4.");
            CfgLyricsX = Config.Bind("Lyrics", "PositionSideways", 0f,
                "Pixels left (negative) or right (positive) of the center of the screen.");
            CfgLyricsSize = Config.Bind("Lyrics", "TextSize", 40f,
                "Size of the lyrics text.");
            CfgMenuKey = Config.Bind("General", "MenuKey", "F8",
                "Key that opens the Encore menu in game.");
                        CfgVocals = Config.Bind("Charts", "ImportVocals", true,
                "Import PART VOCALS (lyrics and pitches) so custom songs can be sung.");
            CfgVocalPitchOffset = Config.Bind("Charts", "VocalPitchOffset", 0,
                "Advanced: semitones added to every vocal note (e.g. -12 or 12) if the pitch line sits an octave off.");
                        CfgOverlay = Config.Bind("Songs", "ShowLoadingProgress", true,
                "Show \"Encore: loading custom song N / M\" on screen while songs load.");
                        CfgPreview = Config.Bind("Audio", "MenuPreview", true,
                "Play a looping preview of custom songs when they are highlighted in the music library.");
                        CfgCustomGenre = Config.Bind("Songs", "AddCustomSongsGenre", true,
                "Also tag custom songs with the genre \"Custom Songs\" so they can be picked out with the Genre filter.");
                        CfgStartPaused = Config.Bind("Audio", "StartEventPaused", true,
                "Start the song's FMOD event paused when it loads (the game unpauses it when the song begins).");
                        CfgSongEventPath = Config.Bind("Audio", "SongEventPath", "",
                "Advanced: FMOD event path used for song playback (e.g. event:/Music/Song). Leave empty to detect automatically.");

                        Directory.CreateDirectory(Path.Combine(gameDir, "CustomSongs"));

            // Scan on a background thread; the song list loader waits for it.
            var roots = CfgSongFolders.Value.Split(';').Select(s => s.Trim()).Where(s => s.Length > 0);
            // With custom songs off, skip the scan; turning them on in game scans then.
            SongLibrary.StartScan(roots, Path.Combine(Paths.CachePath, "encore_songs.tsv"), scanNow: CfgLoadCustomSongs.Value);

            var harmony = new Harmony(Guid);
            foreach (var type in typeof(Plugin).Assembly.GetTypes())
            {
                if (type.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0) continue;
                try { harmony.CreateClassProcessor(type).Patch(); }
                catch (Exception e) { Log.LogError($"Patch {type.Name} failed: {e.Message}"); }
            }
            HideConsoleForNextLaunch();
            AddComponent<Game.EncoreRunner>();
            Log.LogInfo($"{Name} {Version} loaded.");
        }

        /// The console is useful on the very first launch (BepInEx spends a few minutes
        /// setting itself up), then just clutter. Switch it off for later launches.
        private void HideConsoleForNextLaunch()
        {
            if (!CfgHideConsole.Value) return;
            try
            {
                var core = ConfigFile.CoreConfig;
                if (core != null && core.TryGetEntry<bool>("Logging.Console", "Enabled", out var entry) && entry.Value)
                {
                    entry.Value = false;
                    core.Save();
                    Log.LogInfo("BepInEx console hidden from the next launch (set HideBepInExConsole = false in Encore's config to keep it).");
                }
            }
            catch (Exception e) { Log.LogWarning($"Could not update BepInEx console setting: {e.Message}"); }
        }
    }
}
