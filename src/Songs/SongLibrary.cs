using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Encore.Songs
{
    /// Finds Clone Hero song folders and reads their metadata on a background thread,
    /// using a cache so later launches don't re-parse every chart.
    public static class SongLibrary
    {
        public enum LoadPhase { Idle, Scanning, Reading, Adding, Done }

        // Progress, read by the on-screen overlay.
        public static volatile LoadPhase Phase = LoadPhase.Idle;
        public static int Done;
        public static int Total;

        // Replaced wholesale on rescan, so readers never see a half-built library.
        private static volatile Dictionary<string, CustomSong> _byId = new Dictionary<string, CustomSong>();
        private static volatile Dictionary<string, CustomSong> _byLegacyId = new Dictionary<string, CustomSong>();
        private static Task _task;
        private static List<string> _roots;
        private static string _cachePath;

        public static bool IsBusy => _task != null && !_task.IsCompleted;

        public static IReadOnlyCollection<CustomSong> All => _byId.Values;

        public static bool IsCustomId(string id) => id != null && id.StartsWith(CustomSong.IdPrefix, StringComparison.Ordinal);

        /// Also resolves old path-based ids, which saved setlists and stats still use.
        public static CustomSong Get(string id) =>
            id == null ? null : _byId.TryGetValue(id, out var s) || _byLegacyId.TryGetValue(id, out s) ? s : null;

        public static void StartScan(IEnumerable<string> roots, string cachePath)
        {
            _roots = roots.ToList();
            _cachePath = cachePath;
            Rescan();
        }

        /// Scans again in the background (used by the in-game Refresh action).
        public static Task Rescan()
        {
            if (IsBusy) return _task;
            var list = _roots ?? new List<string>();
            string cachePath = _cachePath;
            return _task = Task.Run(() =>
            {
                try { Scan(list, cachePath); }
                catch (Exception e) { Plugin.Log.LogError($"Song scan failed: {e}"); }
            });
        }

        /// Blocks until scanning finishes (called from the game's song-list loader thread).
        public static void WaitReady()
        {
            try { _task?.Wait(); } catch { }
        }

        private static void Scan(List<string> roots, string cachePath)
        {
            var sw = Stopwatch.StartNew();
            Phase = LoadPhase.Scanning;
            var found = new List<CustomSong>();
            foreach (var root in roots)
            {
                if (string.IsNullOrWhiteSpace(root)) continue;
                if (!Directory.Exists(root)) { Plugin.Log.LogWarning($"Song folder not found: {root}"); continue; }
                Plugin.Log.LogInfo($"Scanning {root} ...");
                Walk(root, 0, found);
            }
            Plugin.Log.LogInfo($"Found {found.Count} song folder(s) in {sw.ElapsedMilliseconds} ms.");

            // Read chart metadata (cached, otherwise parsed in parallel).
            Phase = LoadPhase.Reading;
            Total = found.Count;
            Done = 0;
            var cache = SongMeta.LoadCache(cachePath);
            int parsed = 0;
            Parallel.ForEach(found, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, song =>
            {
                try
                {
                    string stamp = SongMeta.Stamp(song);
                    if (cache.TryGetValue(song.ChartPath, out var c) && c.stamp == stamp)
                        song.Meta = c.meta;
                    else
                    {
                        Interlocked.Increment(ref parsed);
                        try { song.Meta = SongMeta.FromChart(song.LoadChart()); }
                        catch (Exception e)
                        {
                            Plugin.Log.LogWarning($"Chart error in {song.Folder}: {e.Message}");
                            song.Meta = new SongMeta { Failed = true };
                        }
                        finally { song.UnloadChart(); }
                    }
                    song.Meta.ContentId ??= CustomSong.ContentId(song.ChartPath);
                    song.Id = song.Meta.ContentId;
                }
                catch (Exception e) { Plugin.Log.LogWarning($"Skipping {song.Folder}: {e.Message}"); }
                Interlocked.Increment(ref Done);
            });

            int ok = 0;
            var byId = new Dictionary<string, CustomSong>();
            var byLegacyId = new Dictionary<string, CustomSong>();
            foreach (var s in found)
            {
                if (s.Meta == null || s.Meta.Failed || s.Id == null) continue;
                if ((s.Meta.GuitarDiffs | s.Meta.BassDiffs | s.Meta.DrumDiffs) == 0 && !s.Meta.HasVocals) continue; // nothing playable
                if (byId.TryGetValue(s.Id, out var first))
                {
                    Plugin.Log.LogInfo($"Same chart in two folders, using the first: {first.Folder} | {s.Folder}");
                    byLegacyId[s.LegacyId] = first;
                    continue;
                }
                byId[s.Id] = s;
                byLegacyId[s.LegacyId] = s;
                ok++;
            }
            _byLegacyId = byLegacyId;
            _byId = byId;
            SongMeta.SaveCache(cachePath, found);
            Plugin.Log.LogInfo($"{ok} playable custom song(s) ready ({parsed} chart(s) parsed, {found.Count - parsed} from cache) in {sw.ElapsedMilliseconds} ms.");
            Phase = LoadPhase.Adding;
        }

        private static void Walk(string dir, int depth, List<CustomSong> found)
        {
            if (depth > 8) return;
            try
            {
                var song = CustomSong.TryCreate(dir);
                if (song != null) { found.Add(song); Total = found.Count; return; }
                foreach (var sub in Directory.EnumerateDirectories(dir))
                    Walk(sub, depth + 1, found);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Skipping {dir}: {e.Message}");
            }
        }
    }
}
