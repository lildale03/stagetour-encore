using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Encore.Charts;

namespace Encore.Songs
{
    /// Stem names match RebirthCommon.Info.SongStem.
    public enum Stem { BackingTrack = 0, Guitar = 1, Bass = 2, Rhythm = 3, Keys = 4, Drums = 5, Vocals = 6, Crowd = 7, CountIn = 8 }

    public sealed class CustomSong
    {
        public const string IdPrefix = "encore_";

        public string Id;              // the game's song id, from ContentId (set by SongLibrary)
        public string LegacyId;        // the old path-based id, still in saves (setlists, stats)
        public string Folder;
        public string ChartPath;
        public bool IsMidi;
        public SongIni Ini;
        public string AlbumArtPath;
        /// Chart summary (parts, difficulties, tempo), from the cache or a parse at startup.
        public SongMeta Meta;
        public double Bpm => Meta?.Bpm ?? 0;
        public readonly Dictionary<Stem, List<string>> Stems = new Dictionary<Stem, List<string>>();

        public string Name => Ini.Get("name", Path.GetFileName(Folder));
        public string Artist => Ini.Get("artist", "Unknown Artist");
        public string Album => Ini.Get("album", "");
        public string Genre => Ini.Get("genre", "");
        public string Charter => Ini.Get("charter", Ini.Get("frets", ""));
        public int Year
        {
            get
            {
                var y = Ini.Get("year", "").Trim().TrimStart(',', ' ');
                return y.Length >= 4 && int.TryParse(y.Substring(0, 4), out var v) ? v : 0;
            }
        }
        public long SongLengthMs => Ini.GetLong("song_length", 0);
        public long PreviewStartMs => Math.Max(0, Ini.GetLong("preview_start_time", 0));
        public long DelayMs => Ini.GetLong("delay", 0);

        private SongChart _chart;
        private readonly object _lock = new object();

        public SongChart LoadChart()
        {
            lock (_lock)
            {
                if (_chart != null) return _chart;
                _chart = IsMidi ? MidiChartParser.Parse(ChartPath, Ini) : DotChartParser.Parse(ChartPath, Ini);
                DifficultyFill.RecordCharted(_chart);
                if (Plugin.CfgFillDifficulties.Value) DifficultyFill.Apply(_chart);
                return _chart;
            }
        }

        public void UnloadChart() { lock (_lock) _chart = null; }

        // ---------------------------------------------------------------------------------

        private static readonly string[] AudioExt = { ".ogg", ".opus", ".mp3", ".wav", ".flac" };

        public static CustomSong TryCreate(string folder)
        {
            string mid = Path.Combine(folder, "notes.mid");
            string chart = Path.Combine(folder, "notes.chart");
            bool isMidi = File.Exists(mid);
            if (!isMidi && !File.Exists(chart)) return null;

            var song = new CustomSong
            {
                Folder = folder,
                ChartPath = isMidi ? mid : chart,
                IsMidi = isMidi,
                Ini = SongIni.Load(Path.Combine(folder, "song.ini")),
                LegacyId = IdPrefix + ShortHash(Encoding.UTF8.GetBytes(Path.GetFullPath(folder).ToLowerInvariant())),
            };

            foreach (var file in Directory.EnumerateFiles(folder))
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                string stemName = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
                if (Array.IndexOf(AudioExt, ext) >= 0)
                {
                    var stem = MapStem(stemName);
                    if (stem == null) continue;
                    if (!song.Stems.TryGetValue(stem.Value, out var list)) song.Stems[stem.Value] = list = new List<string>();
                    list.Add(file);
                }
                else if ((ext == ".png" || ext == ".jpg" || ext == ".jpeg") &&
                         (stemName == "album" || stemName == "cover" || stemName == "folder"))
                {
                    if (song.AlbumArtPath == null || stemName == "album") song.AlbumArtPath = file;
                }
            }

            // Guitar Hero conversions keep bass in rhythm.ogg. Stage Tour's groove part plays
            // the Bass stem, so move it there when the song has no bass.ogg.
            if (!song.Stems.ContainsKey(Stem.Bass) && song.Stems.TryGetValue(Stem.Rhythm, out var rh))
            {
                song.Stems[Stem.Bass] = rh;
                song.Stems.Remove(Stem.Rhythm);
            }

            foreach (var l in song.Stems.Values) l.Sort(StringComparer.OrdinalIgnoreCase);
            if (song.Stems.Count == 0) return null; // no audio at all
            return song;
        }

        private static Stem? MapStem(string n)
        {
            if (n == "song" || n == "backing") return Stem.BackingTrack;
            if (n == "guitar") return Stem.Guitar;
            if (n == "bass") return Stem.Bass;
            if (n == "rhythm") return Stem.Rhythm;
            if (n == "keys") return Stem.Keys;
            if (n == "crowd") return Stem.Crowd;
            if (n == "drums" || n.StartsWith("drums_")) return Stem.Drums;
            if (n == "vocals" || n.StartsWith("vocals_")) return Stem.Vocals;
            return null; // preview.ogg etc.
        }

        /// The song's id, from its chart file: the same chart gets the same id on every PC,
        /// so players in a multiplayer room agree on the song.
        public static string ContentId(string chartPath) => IdPrefix + ShortHash(File.ReadAllBytes(chartPath));

        private static string ShortHash(byte[] data)
        {
            using var sha = SHA1.Create();
            return string.Concat(sha.ComputeHash(data).Take(8).Select(b => b.ToString("x2")));
        }
    }
}
