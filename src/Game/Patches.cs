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
        public static int CustomCampaignTrackTotalNotes;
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
        internal static Il2CppSystem.Collections.Generic.SortedDictionary<string, Il2CppSystem.Collections.Generic.List<string>> Genres;

        private static void Prefix(ref Il2CppReferenceArray<SongEntry> songList,
            Il2CppSystem.Collections.Generic.List<SongEntry> hiddenList,
            Il2CppSystem.Collections.Generic.SortedDictionary<string, Il2CppSystem.Collections.Generic.List<string>> genreMap)
        {
            try
            {
                SongLibrary.WaitReady();
                if (songList == null || songList.Length == 0 || SongLibrary.All.Count == 0) { SongLibrary.Phase = SongLibrary.LoadPhase.Done; return; }
                if (songList.Any(e => e != null && SongLibrary.IsCustomId(e.Id))) return;
                if (Official == null)
                {
                    Official = songList.Where(e => e != null).ToList();
                    Hidden = hiddenList;
                    Genres = genreMap;
                }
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

    [HarmonyPatch(typeof(RebirthClient.Campaign.TourTimeline.SongSelection.SongSelectionItem),
        "LoadAlbumCover")]
    internal static class Patch_TourSongSelection_LoadAlbumCover
    {
        private static bool Prefix(
            RebirthClient.Campaign.TourTimeline.SongSelection.SongSelectionItem __instance,
            SongEntry entry)
        {
            if (entry == null || !SongLibrary.IsCustomId(entry.Id)) return true;
            var song = SongLibrary.Get(entry.Id);
            if (song == null) return true;
            try
            {
                var art = FakeNodes.AlbumArt(song);
                if (art == null) return true;
                __instance._view?.UpdateAlbumCover(art);
                __instance._selectedView?.UpdateAlbumCover(art);
                Plugin.Log.LogDebug($"Applied Tour selection album art for \"{song.Name}\"");
                return false;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Tour selection album art: {e}");
                return true;
            }
        }
    }

    internal static class TourCustomFilter
    {
        public static void RemoveCustomSongs(
            Il2CppSystem.Collections.Generic.List<SongEntry> offered)
        {
            if (!Plugin.CfgExcludeCustomsFromTour.Value || offered == null) return;
            for (int i = offered.Count - 1; i >= 0; i--)
            {
                var entry = offered[i];
                if (entry != null && SongLibrary.IsCustomId(entry.Id))
                    offered.RemoveAt(i);
            }
        }

        public static void RemoveCustomCandidates(
            Il2CppSystem.Collections.Generic.List<Il2CppSystem.ValueTuple<SongEntry, float>> candidates)
        {
            if (!Plugin.CfgExcludeCustomsFromTour.Value || candidates == null) return;
            for (int i = candidates.Count - 1; i >= 0; i--)
            {
                var candidate = candidates[i];
                var entry = candidate.Item1;
                if (entry != null && SongLibrary.IsCustomId(entry.Id))
                    candidates.RemoveAt(i);
            }
        }
    }

    [HarmonyPatch(typeof(RebirthClient.Campaign.TourTimeline.SongSelection.SongSelectionSubMenu),
        "GetCandidates")]
    internal static class Patch_Tour_GetCandidates
    {
        private static void Postfix(
            ref Il2CppSystem.Collections.Generic.List<Il2CppSystem.ValueTuple<SongEntry, float>> __result)
        {
            TourCustomFilter.RemoveCustomCandidates(__result);
        }
    }

    [HarmonyPatch(typeof(RebirthClient.Campaign.TourTimeline.SongSelection.SongSelectionSubMenu),
        "AddClosestSongs")]
    internal static class Patch_Tour_AddClosestSongs
    {
        private static void Postfix(
            Il2CppSystem.Collections.Generic.List<SongEntry> songs)
        {
            TourCustomFilter.RemoveCustomSongs(songs);
        }
    }

    [HarmonyPatch(typeof(RebirthClient.Campaign.TourTimeline.SongSelection.SongSelectionSubMenu),
        "AddRandomUnratedSongs")]
    internal static class Patch_Tour_AddRandomUnratedSongs
    {
        private static void Postfix(
            Il2CppSystem.Collections.Generic.List<SongEntry> songs)
        {
            TourCustomFilter.RemoveCustomSongs(songs);
        }
    }

    [HarmonyPatch(typeof(RebirthClient.Campaign.TourTimeline.SongSelection.SongSelectionSubMenu),
        "Initialize")]
    internal static class Patch_TourSelection_Initialize
    {
        private static void Postfix(
            RebirthClient.Campaign.TourTimeline.SongSelection.SongSelectionSubMenu __instance)
        {
            if (__instance == null) return;
            TourCustomFilter.RemoveCustomSongs(__instance._offeredSongs);
        }
    }

    [HarmonyPatch(typeof(RebirthClient.Campaign.TourTimeline.SongSelection.SongSelectionSubMenu),
        "ShowSongsList")]
    internal static class Patch_TourSelection_ShowSongsList
    {
        private static void Postfix(
            RebirthClient.Campaign.TourTimeline.SongSelection.SongSelectionSubMenu __instance)
        {
            if (__instance == null) return;
            TourCustomFilter.RemoveCustomSongs(__instance._offeredSongs);
        }
    }

    [HarmonyPatch(typeof(RebirthClient.Campaign.TourTimeline.SongSelection.SongSelectionItem),
        "Initialize")]
    internal static class Patch_TourSongSelection_Initialize
    {
        private static readonly Dictionary<IntPtr, SongEntry> Entries =
            new Dictionary<IntPtr, SongEntry>();

        internal static bool TryGetEntry(IntPtr ptr, out SongEntry entry)
            => Entries.TryGetValue(ptr, out entry);

        private static void Postfix(
            RebirthClient.Campaign.TourTimeline.SongSelection.SongSelectionItem __instance,
            SongEntry entry)
        {
            if (__instance == null) return;
            if (entry == null)
            {
                Entries.Remove(__instance.Pointer);
                return;
            }
            Entries[__instance.Pointer] = entry;
            if (!SongLibrary.IsCustomId(entry.Id)) return;
            var song = SongLibrary.Get(entry.Id);
            if (song == null) return;
            try
            {
                var art = FakeNodes.AlbumArt(song);
                if (art != null)
                {
                    __instance._view?.UpdateAlbumCover(art);
                    __instance._selectedView?.UpdateAlbumCover(art);
                }

                var src = song.LoadChart();
                int guitar = src.Guitar.Difficulties[3].Count;
                int bass = src.Bass.Difficulties[3].Count;
                int drums = src.Drums.Difficulties[3].Count;
                int vocals = src.Vocals.Notes.Count;

                ApplyNoteCounts(__instance._view, guitar, bass, drums, vocals);
                ApplyNoteCounts(__instance._selectedView, guitar, bass, drums, vocals);
                Plugin.Log.LogDebug($"Applied Tour selection chart counts for \"{song.Name}\": guitar={guitar}, bass={bass}, drums={drums}, vocals={vocals}");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Tour selection Initialize: {e}");
            }
        }

        private static void ApplyNoteCounts(
            RebirthClient.Campaign.TourTimeline.SongSelection.SongSelectionItemView view,
            int guitar, int bass, int drums, int vocals)
        {
            if (view == null || view._notesValues == null) return;

            var tracks = new List<(string name, int count)>();
            if (guitar > 0) tracks.Add(("Lead Guitar", guitar));
            if (bass > 0) tracks.Add(("Bass / Groove", bass));
            if (drums > 0) tracks.Add(("Drums", drums));
            if (vocals > 0) tracks.Add(("Vocals", vocals));

            int limit = view._notesValues.Length;
            if (view._notesTitles != null && view._notesTitles.Length < limit)
                limit = view._notesTitles.Length;

            for (int i = 0; i < limit; i++)
            {
                if (i < tracks.Count)
                {
                    if (view._notesTitles != null) view._notesTitles[i].text = tracks[i].name;
                    view._notesValues[i].text = tracks[i].count.ToString();
                }
                else
                {
                    if (view._notesTitles != null) view._notesTitles[i].gameObject.SetActive(false);
                    view._notesValues[i].gameObject.SetActive(false);
                }
            }
        }
    }

    [HarmonyPatch(typeof(RebirthClient.Campaign.TourTimeline.SongSelection.SongSelectionItemView),
        "Initialize")]
    internal static class Patch_TourSongSelectionItemView_Initialize
    {
        private static readonly Dictionary<IntPtr, SongEntry> Entries =
            new Dictionary<IntPtr, SongEntry>();

        private static void Postfix(
            RebirthClient.Campaign.TourTimeline.SongSelection.SongSelectionItemView __instance,
            SongEntry entry)
        {
            if (__instance == null) return;
            if (entry == null)
            {
                Entries.Remove(__instance.Pointer);
                return;
            }
            Entries[__instance.Pointer] = entry;
        }

        internal static bool TryGetEntry(IntPtr ptr, out SongEntry entry)
            => Entries.TryGetValue(ptr, out entry);
    }

    [HarmonyPatch(typeof(RebirthClient.Campaign.TourTimeline.SongSelection.SongSelectionItemView),
        "UpdateNotesCount")]
    internal static class Patch_TourSongSelectionItemView_UpdateNotesCount
    {
        private static void Postfix(
            RebirthClient.Campaign.TourTimeline.SongSelection.SongSelectionItemView __instance,
            Chart chart)
        {
            if (__instance == null || chart == null) return;
            if (!Patch_TourSongSelectionItemView_Initialize.TryGetEntry(__instance.Pointer, out var entry) ||
                entry == null || !SongLibrary.IsCustomId(entry.Id)) return;

            var song = SongLibrary.Get(entry.Id);
            if (song == null) return;
            try
            {
                var src = song.LoadChart();
                int count = 0;
                foreach (var d in src.Guitar.Difficulties) count = Math.Max(count, d.Count);
                foreach (var d in src.Bass.Difficulties) count = Math.Max(count, d.Count);
                foreach (var d in src.Drums.Difficulties) count = Math.Max(count, d.Count);
                count = Math.Max(count, src.Vocals.Notes.Count);
                if (count <= 0 || __instance._notesValues == null) return;

                for (int i = 0; i < __instance._notesValues.Length; i++)
                    __instance._notesValues[i].text = count.ToString();
                Plugin.Log.LogDebug($"Applied Tour custom chart note count={count} for \"{song.Name}\"");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Tour custom chart note count: {e.Message}");
            }
        }
    }

    [HarmonyPatch(typeof(RebirthClient.Campaign.TourTimeline.SongSelection.SongSelectionItem),
        "SetSelected")]
    internal static class Patch_TourSongSelection_SetSelected
    {
        private static IntPtr _selectedItem;

        private static void Postfix(
            RebirthClient.Campaign.TourTimeline.SongSelection.SongSelectionItem __instance,
            bool isSelected)
        {
            if (__instance == null) return;
            IntPtr ptr = __instance.Pointer;

            if (isSelected)
            {
                _selectedItem = ptr;
                if (!Patch_TourSongSelection_Initialize.TryGetEntry(ptr, out var entry) || entry == null) return;
                if (!SongLibrary.IsCustomId(entry.Id))
                {
                    Preview.Stop("Tour selected an official song");
                    return;
                }

                var song = SongLibrary.Get(entry.Id);
                if (song != null && Plugin.CfgPreview.Value)
                    Preview.Request(song, PreviewContext.DEFAULT_PREVIEW_DELAY);
                else
                    Preview.Stop("Tour preview disabled");
            }
            else if (_selectedItem == ptr)
            {
                _selectedItem = IntPtr.Zero;
                Preview.Stop("Tour selection changed");
            }
        }
    }

    [HarmonyPatch(typeof(RebirthClient.Campaign.TourTimeline.SongInfo.NextTrackView),
        "LoadAlbumCover")]
    internal static class Patch_TourNextTrack_LoadAlbumCover
    {
        private static bool Prefix(
            RebirthClient.Campaign.TourTimeline.SongInfo.NextTrackView __instance,
            SongEntry entry)
        {
            if (entry == null || !SongLibrary.IsCustomId(entry.Id)) return true;
            var song = SongLibrary.Get(entry.Id);
            if (song == null) return true;
            try
            {
                var art = FakeNodes.AlbumArt(song);
                if (art == null) return true;
                if (__instance._albumCover != null) __instance._albumCover.texture = art;
                Plugin.Log.LogDebug($"Applied Tour next-track album art for \"{song.Name}\"");
                return false;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Tour next-track album art: {e}");
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(RebirthClient.Campaign.TourTimeline.SongInfo.NextTrackView),
        "Initialize")]
    internal static class Patch_TourNextTrack_Initialize
    {
        private static void Postfix(
            RebirthClient.Campaign.TourTimeline.SongInfo.NextTrackView __instance,
            SongEntry entry)
        {
            if (entry == null || !SongLibrary.IsCustomId(entry.Id)) return;
            var song = SongLibrary.Get(entry.Id);
            if (song == null) return;
            try
            {
                var art = FakeNodes.AlbumArt(song);
                if (art == null) return;
                if (__instance._albumCover != null) __instance._albumCover.texture = art;
                Plugin.Log.LogDebug($"Applied Tour next-track Initialize album art for \"{song.Name}\"");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Tour next-track Initialize album art: {e}");
            }
        }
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

    [HarmonyPatch(typeof(RebirthClient.Common.Campaign.Definitions.ActorFactory),
        "CreatePopulatedCrowdDesire")]
    internal static class Patch_ActorFactory_CreatePopulatedCrowdDesire
    {
        private static void Prefix(
            RebirthCommon.Engine.CampaignTrackData data)
        {
            if (!State.CustomSongActive || State.CustomCampaignTrackTotalNotes <= 0 || data == null) return;
            try
            {
                Raw.CallVoidInt(data.Pointer, "set_TotalNotes", State.CustomCampaignTrackTotalNotes);
                Raw.CallVoidInt(data.Pointer, "set_TotalChords", State.CustomCampaignTrackTotalNotes);
                Raw.CallVoidInt(data.Pointer, "set_StrumNoteCount", State.CustomCampaignTrackTotalNotes);
                Raw.CallVoidInt(data.Pointer, "set_StagePowerNoteCount", State.CustomCampaignTrackTotalNotes);
                Plugin.Log.LogDebug($"Applied custom CampaignTrackData total notes={State.CustomCampaignTrackTotalNotes}");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not populate Tour challenge track data: {e.Message}");
            }
        }

        private static void Postfix(
            RebirthClient.Common.Campaign.Definitions.CrowdDesireDefinition definition,
            RebirthCommon.Engine.CampaignTrackData data,
            RebirthCommon.Engine.ITour tour,
            RebirthCommon.Engine.CrowdDesire __result)
        {
            if (__result == null || !State.CustomSongActive || State.CustomCampaignTrackTotalNotes <= 0) return;
            try
            {
                int placeholderBase = 1000;
                int scale = State.CustomCampaignTrackTotalNotes;

                if (__result is RebirthCommon.Engine.Desires.DesireMaxOverhit overhit)
                {
                    int threshold = Raw.CallValue<int>(overhit.Pointer, "get_Threshold");
                    int corrected = Math.Max(1, (threshold * scale + placeholderBase / 2) / placeholderBase);
                    Raw.CallVoidInt(overhit.Pointer, "set__maxOverhit", corrected);
                    Plugin.Log.LogDebug($"Scaled Tour overhit challenge {threshold} -> {corrected}");
                }
                else if (__result is RebirthCommon.Engine.Desires.DesireMaxStreakBreaks streaks)
                {
                    int threshold = Raw.CallValue<int>(streaks.Pointer, "get_Threshold");
                    int corrected = Math.Max(1, (threshold * scale + placeholderBase / 2) / placeholderBase);
                    Raw.CallVoidInt(streaks.Pointer, "set__maxStreakBreaks", corrected);
                    Plugin.Log.LogDebug($"Scaled Tour streak-break challenge {threshold} -> {corrected}");
                }
                else if (__result is RebirthCommon.Engine.Desires.DesireTotalNotesHitSuccessfully notes)
                {
                    int threshold = Raw.CallValue<int>(notes.Pointer, "get_Threshold");
                    int corrected = Math.Max(1, (threshold * scale + placeholderBase / 2) / placeholderBase);
                    Raw.CallVoidInt(notes.Pointer, "set__notesRequired", corrected);
                    Plugin.Log.LogDebug($"Scaled Tour total-notes challenge {threshold} -> {corrected}");
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not scale Tour challenge thresholds: {e.Message}");
            }
        }
    }

    [HarmonyPatch(typeof(RebirthClient.Gameplay.HUD.Campaign.CrowdDesireProgressView),
        "Initialize")]
    internal static class Patch_CrowdDesireProgressView_Initialize
    {
        private static void Postfix(
            RebirthClient.Gameplay.HUD.Campaign.CrowdDesireProgressView __instance,
            RebirthCommon.Engine.CrowdDesire crowdDesire)
        {
            if (__instance == null || crowdDesire == null ||
                !State.CustomSongActive || State.CustomCampaignTrackTotalNotes <= 0) return;

            try
            {
                int count = State.CustomCampaignTrackTotalNotes;
                if (crowdDesire is RebirthCommon.Engine.Desires.DesireMaxOverhit overhit)
                {
                    int threshold = Math.Max(1, count / 100);
                    Raw.CallVoidInt(overhit.Pointer, "set__maxOverhit", threshold);
                    if (__instance._goalDescriptionText != null)
                        __instance._goalDescriptionText.text = $"Perform fewer than {threshold} Note overhits";
                    Plugin.Log.LogDebug($"Custom Tour overhit threshold set to {threshold}");
                }
                else if (crowdDesire is RebirthCommon.Engine.Desires.DesireMaxStreakBreaks streaks)
                {
                    int threshold = Math.Max(1, count / 100);
                    Raw.CallVoidInt(streaks.Pointer, "set__maxStreakBreaks", threshold);
                    if (__instance._goalDescriptionText != null)
                        __instance._goalDescriptionText.text = $"Perform fewer than {threshold} Note Streak breaks";
                    Plugin.Log.LogDebug($"Custom Tour streak-break threshold set to {threshold}");
                }
                else if (crowdDesire is RebirthCommon.Engine.Desires.DesireTotalNotesHitSuccessfully notes)
                {
                    int threshold = Math.Max(1, count * 9 / 10);
                    Raw.CallVoidInt(notes.Pointer, "set__notesRequired", threshold);
                    Plugin.Log.LogDebug($"Custom Tour total-notes threshold set to {threshold}");
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not update Tour challenge UI threshold: {e.Message}");
            }
        }
    }

    [HarmonyPatch(typeof(RebirthClient.Gameplay.HUD.Campaign.CrowdDesireProgressView),
        "Update")]
    internal static class Patch_CrowdDesireProgressView_Update
    {
        private static bool _logged;

        private static void Postfix(
            RebirthClient.Gameplay.HUD.Campaign.CrowdDesireProgressView __instance)
        {
            if (!State.CustomSongActive || State.CustomCampaignTrackTotalNotes <= 0 ||
                __instance?._goalDescriptionText == null) return;

            try
            {
                int count = State.CustomCampaignTrackTotalNotes;
                int threshold = Math.Max(1, count / 100);
                var text = __instance._goalDescriptionText.text ?? "";

                if (text.IndexOf("overhit", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    __instance._goalDescriptionText.text =
                        $"Perform fewer than {threshold} Note overhits";
                }
                else if (text.IndexOf("streak", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    __instance._goalDescriptionText.text =
                        $"Perform fewer than {threshold} Note Streak breaks";
                }

                if (!_logged)
                {
                    _logged = true;
                    Plugin.Log.LogInfo(
                        $"Tour custom challenge correction active (chart total={count}, scaled threshold={threshold}).");
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not maintain Tour challenge text: {e.Message}");
            }
        }
    }

    [HarmonyPatch(typeof(RebirthClient.Gameplay.Controllers.PlayerController), "PlayMissSound")]
    internal static class Patch_PlayerController_PlayMissSound
    {
        private static bool Prefix()
        {
            if (Plugin.CfgMuteMissSounds.Value)
            {
                Plugin.Log.LogDebug("Blocked PlayerController.PlayMissSound");
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(RebirthClient.Gameplay.Controllers.PlayerController), "PlaySound")]
    internal static class Patch_PlayerController_PlaySound
    {
        private static bool Prefix(string soundName)
        {
            if (!Plugin.CfgMuteMissSounds.Value || string.IsNullOrEmpty(soundName)) return true;

            var lowered = soundName.ToLowerInvariant();
            if (lowered.Contains("miss") || lowered.Contains("overstrum") || lowered.Contains("streakloss") || lowered.Contains("streak loss"))
            {
                Plugin.Log.LogDebug($"Blocked PlayerController.PlaySound({soundName})");
                return false;
            }
            return true;
        }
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
