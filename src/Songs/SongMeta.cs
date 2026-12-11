using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Encore.Charts;

namespace Encore.Songs
{
    /// What the song list needs from a chart, without keeping the chart in memory.
    public sealed class SongMeta
    {
        public byte GuitarDiffs, BassDiffs, DrumDiffs; // bit d set = difficulty d has notes
        public bool DrumsLegacy;
        public bool HasVocals;
        public byte ChartedGuitar, ChartedBass, ChartedDrums;
        public double Bpm;
        public bool Failed;
        public string ContentId; // CustomSong.ContentId, cached so charts aren't re-hashed every launch

        public static SongMeta FromChart(SongChart c)
        {
            var m = new SongMeta { DrumsLegacy = c.Drums.Legacy, HasVocals = !c.Vocals.IsEmpty,
                                   ChartedGuitar = c.ChartedGuitar, ChartedBass = c.ChartedBass, ChartedDrums = c.ChartedDrums };
            for (int d = 0; d < 4; d++)
            {
                if (c.Guitar.Difficulties[d].Count > 0) m.GuitarDiffs |= (byte)(1 << d);
                if (c.Bass.Difficulties[d].Count > 0) m.BassDiffs |= (byte)(1 << d);
                if (c.Drums.Difficulties[d].Count > 0) m.DrumDiffs |= (byte)(1 << d);
            }
            m.Bpm = DominantBpm(c);
            return m;
        }

        private static double DominantBpm(SongChart c)
        {
            var markers = c.Tempo.Markers;
            if (markers.Count == 0) return 0;
            long end = Math.Max(c.LastTick, markers[markers.Count - 1].Tick + 1);
            var weight = new Dictionary<int, long>();
            for (int i = 0; i < markers.Count; i++)
            {
                long next = i + 1 < markers.Count ? markers[i + 1].Tick : end;
                int bpm = (int)Math.Round(60_000_000.0 / markers[i].MicrosPerQuarter);
                weight.TryGetValue(bpm, out var w);
                weight[bpm] = w + Math.Max(0, next - markers[i].Tick);
            }
            return weight.OrderByDescending(kv => kv.Value).First().Key;
        }

        // ----- on-disk cache: one line per song, keyed by chart path + file timestamps -----

        public static ConcurrentDictionary<string, (string stamp, SongMeta meta)> LoadCache(string path)
        {
            var d = new ConcurrentDictionary<string, (string, SongMeta)>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(path)) return d;
            try
            {
                foreach (var line in File.ReadLines(path))
                {
                    var p = line.Split('\t');
                    if (p.Length < 12) continue; // older cache format: re-read the song
                    var m = new SongMeta
                    {
                        GuitarDiffs = byte.Parse(p[2]), BassDiffs = byte.Parse(p[3]), DrumDiffs = byte.Parse(p[4]),
                        DrumsLegacy = p[5] == "1",
                        Bpm = double.Parse(p[6], CultureInfo.InvariantCulture),
                        Failed = p[7] == "1",
                        HasVocals = p[8] == "1",
                        ChartedGuitar = byte.Parse(p[9]), ChartedBass = byte.Parse(p[10]), ChartedDrums = byte.Parse(p[11]),
                        ContentId = p.Length > 12 && p[12].Length > 0 ? p[12] : null, // older caches: hashed on load
                    };
                    d[p[0]] = (p[1], m);
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Song cache unreadable, rebuilding: {e.Message}"); d.Clear(); }
            return d;
        }

        public static void SaveCache(string path, IEnumerable<CustomSong> songs)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var lines = songs.Where(s => s.Meta != null).Select(s => string.Join("\t",
                    s.ChartPath, Stamp(s), s.Meta.GuitarDiffs, s.Meta.BassDiffs, s.Meta.DrumDiffs,
                    s.Meta.DrumsLegacy ? "1" : "0", s.Meta.Bpm.ToString(CultureInfo.InvariantCulture), s.Meta.Failed ? "1" : "0",
                    s.Meta.HasVocals ? "1" : "0", s.Meta.ChartedGuitar, s.Meta.ChartedBass, s.Meta.ChartedDrums,
                    s.Meta.ContentId ?? ""));
                File.WriteAllLines(path, lines);
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Could not save song cache: {e.Message}"); }
        }

        /// Changes whenever the chart or song.ini is edited.
        public static string Stamp(CustomSong s)
        {
            long chart = File.GetLastWriteTimeUtc(s.ChartPath).Ticks;
            string ini = Path.Combine(s.Folder, "song.ini");
            long iniT = File.Exists(ini) ? File.GetLastWriteTimeUtc(ini).Ticks : 0;
            // "v2" = metadata includes generated difficulties; bump when meta meaning changes.
            return "v3:" + (Plugin.CfgFillDifficulties.Value ? "f:" : "") +
                   chart.ToString(CultureInfo.InvariantCulture) + ":" + iniT.ToString(CultureInfo.InvariantCulture);
        }
    }
}
