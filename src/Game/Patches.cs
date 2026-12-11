using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using RebirthClient.Common.Audio;
using RebirthClient.Common.Loading;
using RebirthClient.Common.Song;
using RebirthClient.Gameplay;
using RebirthClient.Menu.MusicLibrary;
using MusicLibraryUI = RebirthClient.Menu.MusicLibrary.MusicLibrary;
using PreviewContext = RebirthClient.Menu.MusicLibrary.PreviewContext;
using RebirthCommon.Info;
using RebirthCommon.Parsing;
using RebirthCommon.Song;
using Encore.Songs;
using CancellationToken = Il2CppSystem.Threading.CancellationToken;

namespace Encore.Game
{
    internal static class State
    {
        /// True while the song being loaded/played is a custom one.
        public static volatile bool CustomSongActive;
        public static bool Injected;
        public static int LoggedUnlock;
    }

    // ---------------------------------------------------------------- song list

    // SortEntries builds the SongContainer from the parsed manifest. (Constructors of
    // IL2CPP types can't be hooked natively, so we hook this static method instead.)
    [HarmonyPatch(typeof(SongContainer), nameof(SongContainer.SortEntries))]
    internal static class Patch_SongContainer_SortEntries
    {
        internal static List<SongEntry> Official;
        internal static Il2CppSystem.Collections.Generic.List<SongEntry> Hidden;
        // The game's own genre map, and its contents before any custom genres were added.
        private static Il2CppSystem.Collections.Generic.SortedDictionary<string, Il2CppSystem.Collections.Generic.List<string>> _genres;
        private static List<KeyValuePair<string, string[]>> _originalGenres;

        /// Resets the game's genre map to its original genres (in place, to keep its comparer).
        internal static Il2CppSystem.Collections.Generic.SortedDictionary<string, Il2CppSystem.Collections.Generic.List<string>> ResetGenres()
        {
            if (_genres == null) return null;
            _genres.Clear();
            foreach (var pair in _originalGenres)
            {
                var subGenres = new Il2CppSystem.Collections.Generic.List<string>();
                foreach (var s in pair.Value) subGenres.Add(s);
                _genres.Add(pair.Key, subGenres);
            }
            return _genres;
        }

        private static List<KeyValuePair<string, string[]>> SnapshotGenres(
            Il2CppSystem.Collections.Generic.SortedDictionary<string, Il2CppSystem.Collections.Generic.List<string>> map)
        {
            var snapshot = new List<KeyValuePair<string, string[]>>();
            foreach (var pair in map)
            {
                var subGenres = new List<string>();
                if (pair.Value != null) foreach (var s in pair.Value) subGenres.Add(s);
                snapshot.Add(new KeyValuePair<string, string[]>(pair.Key, subGenres.ToArray()));
            }
            return snapshot;
        }

        private static void Prefix(ref Il2CppReferenceArray<SongEntry> songList,
            Il2CppSystem.Collections.Generic.List<SongEntry> hiddenList,
            Il2CppSystem.Collections.Generic.SortedDictionary<string, Il2CppSystem.Collections.Generic.List<string>> genreMap)
        {
            try
            {
                SongLibrary.WaitReady();
                if (songList == null || songList.Length == 0) { SongLibrary.Phase = SongLibrary.LoadPhase.Done; return; }
                if (songList.Any(e => e != null && SongLibrary.IsCustomId(e.Id))) return;
                if (Official == null)
                {
                    // Kept even when custom songs are off, so they can be turned on in game.
                    Official = songList.Where(e => e != null).ToList();
                    Hidden = hiddenList;
                    _genres = genreMap;
                    _originalGenres = genreMap == null ? null : SnapshotGenres(genreMap);
                }
                if (!Plugin.CfgLoadCustomSongs.Value || SongLibrary.All.Count == 0) { SongLibrary.Phase = SongLibrary.LoadPhase.Done; return; }
                foreach (var e in songList) if (e != null) Names.Seed(e);

                var first = songList.FirstOrDefault(e => e != null);
                if (first != null)
                {
                    EntryBuilder.TemplateSettings = first.Settings;
                    if (Plugin.CfgDiagnostics.Value) Diagnostics.DumpEntry(first);
                }

                var list = new List<SongEntry>(songList.Length + SongLibrary.All.Count);
                list.AddRange(songList);
                int added = 0;
                SongLibrary.Phase = SongLibrary.LoadPhase.Adding;
                SongLibrary.Total = SongLibrary.All.Count;
                SongLibrary.Done = 0;
                foreach (var song in SongLibrary.All)
                {
                    SongLibrary.Done++;
                    try
                    {
                        var entry = EntryBuilder.Build(song);
                        list.Add(entry);
                        added++;
                        if (genreMap != null)
                        {
                            try { SongContainer.TryAddGenres(entry.Song, genreMap); }
                            catch (Exception ge) { Plugin.Log.LogWarning($"Genre for \"{song.Name}\": {ge.Message}"); }
                        }
                    }
                    catch (Exception e) { Plugin.Log.LogWarning($"Skipping \"{song.Folder}\": {e.Message}"); }
                }
                songList = new Il2CppReferenceArray<SongEntry>(list.ToArray());
                State.Injected = true;
                SongLibrary.Phase = SongLibrary.LoadPhase.Done;
                Plugin.Log.LogInfo($"Added {added} custom song(s) to the song list ({list.Count - added} official).");
                FakeNodes.EnsureRegistered();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Song list injection failed: {e}");
                SongLibrary.Phase = SongLibrary.LoadPhase.Done;
            }
        }
    }

    [HarmonyPatch(typeof(SongManager), nameof(SongManager.GetSongNode))]
    internal static class Patch_SongManager_GetSongNode
    {
        private static bool Prefix(string id, ref SongNode __result)
        {
            if (!SongLibrary.IsCustomId(id)) return true;
            __result = FakeNodes.Get(id);
            return __result == null;
        }
    }

    // ---------------------------------------------------------------- music library UI

    // List items for songs the player hasn't unlocked/owned are locked and skipped by
    // navigation. Custom songs are always available.
    [HarmonyPatch(typeof(SongListItem), nameof(SongListItem.Initialize))]
    internal static class Patch_SongListItem_Initialize
    {
        private static void Postfix(SongListItem __instance, SongEntry entry)
        {
            if (entry == null || !SongLibrary.IsCustomId(entry.Id)) return;
            try
            {
                if (__instance.Locked)
                {
                    if (State.LoggedUnlock++ == 0) Plugin.Log.LogInfo("Custom song list item was locked by the game; unlocking it.");
                    __instance.SetLocked(false);
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Unlock list item: {e.Message}"); }
        }
    }

    // Album cover and audio preview read from the encrypted song package, which custom
    // songs don't have. Skip them for custom songs (no preview audio in the menu yet).
    // Menu previews: official songs use the game's PreviewContext; custom songs use ours.
    [HarmonyPatch(typeof(MusicLibraryUI), nameof(MusicLibraryUI.StartAudioPreview))]
    internal static class Patch_MusicLibrary_StartAudioPreview
    {
        private static bool Prefix(MusicLibraryUI __instance, SongEntry entry, float delay)
        {
            Preview.Stop("another song highlighted");
            if (entry == null || !SongLibrary.IsCustomId(entry.Id)) return true;
            try
            {
                var ctx = __instance._previewContext;
                if (ctx != null) { ctx.Stop(); __instance._previewContext = null; }
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Stopping official preview: {e.Message}"); }
            var song = SongLibrary.Get(entry.Id);
            if (song != null && Plugin.CfgPreview.Value) Preview.Request(song, delay);
            return false;
        }
    }

    // StartAudioPreview/LoadAlbumCover are inlined into OpenCurrentSongView in this build,
    // so this is where a highlighted song's view (and preview) actually starts.
    [HarmonyPatch(typeof(MusicLibraryUI), nameof(MusicLibraryUI.OpenCurrentSongView))]
    internal static class Patch_MusicLibrary_OpenCurrentSongView
    {
        private static void Prefix(MusicLibraryUI __instance, SongEntry entry, bool useDelay)
        {
            EncoreMenu.LastLibrary = __instance;
            Preview.Stop("another song highlighted");
            if (entry == null || !SongLibrary.IsCustomId(entry.Id)) return;
            var song = SongLibrary.Get(entry.Id);
            if (song == null || !Plugin.CfgPreview.Value) return;
            float delay = 0f;
            try { delay = useDelay ? PreviewContext.DEFAULT_PREVIEW_DELAY : 0f; } catch { }
            Preview.Request(song, delay);
        }
    }

    // The game's own preview loader can't read custom songs; hand it an empty result.
    [HarmonyPatch(typeof(PreviewContext), nameof(PreviewContext.Create))]
    internal static class Patch_PreviewContext_Create
    {
        private static bool Prefix(SongEntry entry, ref UniTask<PreviewContext> __result)
        {
            if (entry == null || !SongLibrary.IsCustomId(entry.Id)) return true;
            __result = new UniTask<PreviewContext>();
            return false;
        }
    }

    [HarmonyPatch(typeof(MusicLibraryUI), nameof(MusicLibraryUI.OnDisable))]
    internal static class Patch_MusicLibrary_OnDisable
    {
        private static void Prefix() => Preview.Stop("music library closed");
    }

    [HarmonyPatch(typeof(MusicLibraryUI), nameof(MusicLibraryUI.CloseCurrentSongView))]
    internal static class Patch_MusicLibrary_CloseCurrentSongView
    {
        private static void Prefix() => Preview.Stop("song view closed");
    }

    [HarmonyPatch(typeof(MusicLibraryUI), nameof(MusicLibraryUI.PlayCurrentSongSelection))]
    internal static class Patch_MusicLibrary_PlayCurrentSongSelection
    {
        private static void Prefix() => Preview.Stop("song started");
    }

    // The game's async cover loader would read from the song package; skip it for custom songs.
    [HarmonyPatch(typeof(MusicLibraryUI), nameof(MusicLibraryUI.LoadAlbumCover))]
    internal static class Patch_MusicLibrary_LoadAlbumCover
    {
        private static bool Prefix(SongEntry entry) => entry == null || !SongLibrary.IsCustomId(entry.Id);
    }

    // After the game fills in the info panel, adjust it for custom songs: album art,
    // real length, BPM (or N/A), and no sub-genre separator.
    [HarmonyPatch(typeof(MusicLibraryUI), nameof(MusicLibraryUI.SongEntrySelected))]
    internal static class Patch_MusicLibrary_SongEntrySelected
    {
        private static bool _hidSubGenre;
        private static bool _loggedOfficial;
        private static string _officialBpmText = "";

        private static void Postfix(MusicLibraryUI __instance, SongEntry entry)
        {
            if (entry == null) return;
            bool custom = SongLibrary.IsCustomId(entry.Id);
            try
            {
                if (!custom)
                {
                    CoverKeeper.Clear();
                    if (_hidSubGenre)
                    {
                        __instance._subGenreTextSeparator?.SetActive(true);
                        __instance._subGenreText?.gameObject.SetActive(true);
                        _hidSubGenre = false;
                    }
                    _officialBpmText = __instance._trackBPMText?.text ?? "";
                    if (Plugin.CfgDiagnostics.Value && !_loggedOfficial)
                    {
                        _loggedOfficial = true;
                        Plugin.Log.LogInfo($"[diag] Official info panel: length=\"{__instance._lengthText?.text}\" bpm=\"{_officialBpmText}\"");
                    }
                    return;
                }

                var song = SongLibrary.Get(entry.Id);
                if (song == null) return;

                string notice = Plugin.CfgDifficultyNotice.Value ? DifficultyNotice.For(song) : null;
                if (notice != null && __instance._subGenreText != null)
                {
                    // Use the sub-genre slot ("Genre / ...") for the notice.
                    __instance._subGenreTextSeparator?.SetActive(true);
                    __instance._subGenreText.gameObject.SetActive(true);
                    __instance._subGenreText.text = $"<color=#FFD54A>{notice}</color>";
                    _hidSubGenre = true; // restore normal behavior for the next official song
                }
                else if (string.IsNullOrEmpty(song.Ini.Get("sub_genre", "")))
                {
                    __instance._subGenreTextSeparator?.SetActive(false);
                    __instance._subGenreText?.gameObject.SetActive(false);
                    _hidSubGenre = true;
                }

                CoverKeeper.Set(__instance, FakeNodes.AlbumArt(song));

                if (__instance._lengthText != null)
                {
                    long ms = song.SongLengthMs > 0 ? song.SongLengthMs : entry.Song.SongLength;
                    var t = TimeSpan.FromMilliseconds(ms);
                    __instance._lengthText.text = t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"mm\:ss");
                }

                if (__instance._trackBPMText != null)
                {
                    // Official format: "100 <alpha=#0C>BPM" (the word BPM is faded).
                    string n = song.Bpm > 0 ? Math.Round(song.Bpm).ToString(System.Globalization.CultureInfo.InvariantCulture) : "N/A";
                    __instance._trackBPMText.text = n + " <alpha=#0C>BPM";
                    __instance._trackBPMText.gameObject.SetActive(true);
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Info panel: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(SongListItem), nameof(SongListItem.OnSelect))]
    internal static class Patch_SongListItem_OnSelect
    {
        private static void Prefix() { }
    }

    // ---------------------------------------------------------------- loading

    // Charts and lip sync are handled in the loading routines' Begin() methods. Hooking
    // SongNode.LoadChart(CancellationToken) directly crashes in Il2CppInterop's trampoline.
    [HarmonyPatch(typeof(LoadSongChartRoutine), nameof(LoadSongChartRoutine.Begin))]
    internal static class Patch_LoadSongChartRoutine_Begin
    {
        private static bool Prefix(LoadSongChartRoutine __instance, ref UniTask __result)
        {
            Preview.Stop("song loading");
            SongEntry entry = null;
            try { entry = __instance._song; } catch { }
            bool custom = entry != null && SongLibrary.IsCustomId(entry.Id);
            State.CustomSongActive = custom;
            if (!custom) return true;

            FakeNodes.EnsureRegistered();
            Plugin.Log.LogInfo($"Loading custom song {entry.Id}; online score upload is blocked for this play.");
            if (Plugin.CfgDiagnostics.Value) Diagnostics.DumpOfficialChartOnce();

            var song = SongLibrary.Get(entry.Id);
            try
            {
                __instance.ChartResult = ChartBuilder.Build(song);
                __instance.Result = RoutineResult.SuccessfulResult;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Chart build failed for \"{song?.Name}\": {e}");
                __instance.Result = RoutineResult.ErrorResult("Custom chart failed to load: " + e.Message);
            }
            __result = UniTask.CompletedTask;
            return false;
        }
    }

    [HarmonyPatch(typeof(LoadSongLipSyncRoutine), nameof(LoadSongLipSyncRoutine.Begin))]
    internal static class Patch_LoadSongLipSyncRoutine_Begin
    {
        private static bool Prefix(LoadSongLipSyncRoutine __instance, ref UniTask __result)
        {
            SongEntry entry = null;
            try { entry = __instance._song; } catch { }
            if (entry == null || !SongLibrary.IsCustomId(entry.Id)) return true;
            __instance.LipSyncResult = LipSync.Build(SongLibrary.Get(entry.Id));
            __instance.Result = RoutineResult.SuccessfulResult;
            __result = UniTask.CompletedTask;
            return false;
        }
    }

    [HarmonyPatch(typeof(SongNode), nameof(SongNode.PreloadData))]
    internal static class Patch_SongNode_PreloadData
    {
        private static bool Prefix(SongNode __instance, ref UniTask __result)
        {
            var song = FakeNodes.SongFor(__instance);
            if (song == null) return true;
            try
            {
                var art = FakeNodes.AlbumArt(song);
                if (art != null) __instance.AlbumArt = art;
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Album art: {e.Message}"); }
            __result = UniTask.CompletedTask;
            return false;
        }
    }

    [HarmonyPatch(typeof(SongNode), nameof(SongNode.Dispose))]
    internal static class Patch_SongNode_Dispose
    {
        private static bool Prefix(SongNode __instance) => FakeNodes.SongFor(__instance) == null;
    }

    [HarmonyPatch(typeof(SongNode), nameof(SongNode._Dispose))]
    internal static class Patch_SongNode__Dispose
    {
        private static bool Prefix(SongNode __instance) => FakeNodes.SongFor(__instance) == null;
    }

    // ---------------------------------------------------------------- audio
    // NOTE: never hook methods that take a CancellationToken (or other small non-blittable
    // struct) by value: Il2CppInterop's trampoline corrupts it and breaks *official* songs.

    [HarmonyPatch(typeof(LoadSongAudioRoutine), nameof(LoadSongAudioRoutine.Begin))]
    internal static class Patch_LoadSongAudioRoutine_Begin
    {
        private static bool Prefix(LoadSongAudioRoutine __instance, ref UniTask __result)
        {
            SongEntry entry = null;
            try { entry = __instance._song; } catch { }
            if (entry == null || !SongLibrary.IsCustomId(entry.Id)) return true;

            var song = SongLibrary.Get(entry.Id);
            try
            {
                __instance.SongAudioResult = CustomAudio.Create(song, 1f);
                __instance.Result = RoutineResult.SuccessfulResult;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Audio failed for \"{song?.Name}\": {e}");
                __instance.Result = RoutineResult.ErrorResult("Custom song audio failed to load: " + e.Message);
            }
            __result = UniTask.CompletedTask;
            return false;
        }
    }

    // ---------------------------------------------------------------- gameplay

    [HarmonyPatch(typeof(RebirthClient.Gameplay.Controllers.PlayerController), "PlayMissSound")]
    internal static class Patch_PlayerController_PlayMissSound
    {
        private static bool Prefix() => !Plugin.CfgMuteMissSounds.Value;
    }

    // ---------------------------------------------------------------- online safety

    [HarmonyPatch(typeof(GameplayManager), nameof(GameplayManager.StartPerformanceServer))]
    internal static class Patch_GameplayManager_StartPerformanceServer
    {
        private static bool Prefix(GameplayManager __instance, ref UniTask __result)
        {
            LyricsOverlay.SetManager(__instance);
            if (!State.CustomSongActive || !Plugin.CfgBlockOnline.Value) return true;
            Plugin.Log.LogInfo("Blocked performance upload for a custom song.");
            __result = UniTask.CompletedTask;
            return false;
        }
    }

    [HarmonyPatch(typeof(GameplayManager), nameof(GameplayManager.EndPerformanceServer))]
    internal static class Patch_GameplayManager_EndPerformanceServer
    {
        private static bool Prefix(ref UniTask __result)
        {
            if (!State.CustomSongActive || !Plugin.CfgBlockOnline.Value) return true;
            __result = UniTask.CompletedTask;
            return false;
        }
    }
}
