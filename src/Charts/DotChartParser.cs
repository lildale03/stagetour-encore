using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Encore.Songs;

namespace Encore.Charts
{
    /// Parses Feedback/Moonscraper/Clone Hero ".chart" files.
    public static class DotChartParser
    {
        private static readonly string[] DiffNames = { "Easy", "Medium", "Hard", "Expert" };

        public static SongChart Parse(string path, SongIni ini)
        {
            var sections = ReadSections(path);
            var chart = new SongChart();

            if (sections.TryGetValue("Song", out var song))
                foreach (var (_, key, val) in song)
                {
                    if (key.Equals("Resolution", StringComparison.OrdinalIgnoreCase) &&
                        long.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var r) && r > 0)
                        chart.Resolution = r;
                    // Fill gaps in song.ini from the [Song] block (older charts carry metadata here).
                    string k = key.ToLowerInvariant();
                    string v = val.Trim().Trim('"');
                    string iniKey = k switch { "name" => "name", "artist" => "artist", "album" => "album", "genre" => "genre", "year" => "year", "charter" => "charter", _ => null };
                    if (iniKey != null && !ini.Has(iniKey) && v.Length > 0) ini.Set(iniKey, v.TrimStart(',', ' '));
                }

            var tempos = new List<(long, long)>();
            if (sections.TryGetValue("SyncTrack", out var sync))
                foreach (var (tick, key, val) in sync)
                {
                    var parts = val.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (key == "B" && parts.Length >= 1 && long.TryParse(parts[0], out var milliBpm) && milliBpm > 0)
                        tempos.Add((tick, (long)Math.Round(60_000_000_000.0 / milliBpm)));
                    else if (key == "TS" && parts.Length >= 1 && int.TryParse(parts[0], out var num) && num > 0)
                    {
                        int denPow = parts.Length >= 2 && int.TryParse(parts[1], out var dp) ? dp : 2;
                        chart.TimeSignatures.Add((tick, num, 1 << Math.Min(denPow, 6)));
                    }
                }
            chart.Tempo = new TempoMap(chart.Resolution, tempos);
            chart.TimeSignatures.Sort((a, b) => a.tick.CompareTo(b.tick));
            if (chart.TimeSignatures.Count == 0 || chart.TimeSignatures[0].tick != 0)
                chart.TimeSignatures.Insert(0, (0, 4, 4));

            if (sections.TryGetValue("Events", out var events))
                foreach (var (tick, key, val) in events)
                    if (key == "E" && MidiChartParser.TryParseSection(val.Trim().Trim('"'), out var sec))
                        chart.Sections.Add((tick, sec));

            long res = chart.Resolution;
            long hopo = ini.Has("hopo_frequency")
                ? ini.GetLong("hopo_frequency", 170) * res / 480
                : ini.GetBool("eighthnote_hopo", false) ? res / 2 + 1 : (long)(65.0 / 192.0 * res);
            long sustainCutoff = ini.Has("sustain_cutoff_threshold")
                ? ini.GetLong("sustain_cutoff_threshold", 0) * res / 480
                : 0;

            for (int d = 0; d < 4; d++)
            {
                if (sections.TryGetValue(DiffNames[d] + "Single", out var g))
                    ParseGuitar(g, chart.Guitar, d, hopo, sustainCutoff);
                if (sections.TryGetValue(DiffNames[d] + "DoubleBass", out var b))
                    ParseGuitar(b, chart.Bass, d, hopo, sustainCutoff);
                else if (sections.TryGetValue(DiffNames[d] + "DoubleRhythm", out var rh))
                    ParseGuitar(rh, chart.Bass, d, hopo, sustainCutoff);
            }
            ParseDrums(sections, chart.Drums, ini);

            foreach (var s in sections.Values)
                foreach (var (tick, _, _) in s) chart.LastTick = Math.Max(chart.LastTick, tick);
            return chart;
        }

        private static Dictionary<string, List<(long tick, string key, string val)>> ReadSections(string path)
        {
            var result = new Dictionary<string, List<(long, string, string)>>(StringComparer.OrdinalIgnoreCase);
            List<(long, string, string)> cur = null;
            foreach (var raw in File.ReadAllLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    var name = line.Substring(1, line.Length - 2);
                    if (!result.TryGetValue(name, out cur)) result[name] = cur = new List<(long, string, string)>();
                    continue;
                }
                if (cur == null || line == "{" || line == "}") continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string left = line.Substring(0, eq).Trim();
                string right = line.Substring(eq + 1).Trim();
                if (long.TryParse(left, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tick))
                {
                    int sp = right.IndexOf(' ');
                    string key = sp < 0 ? right : right.Substring(0, sp);
                    string val = sp < 0 ? "" : right.Substring(sp + 1);
                    cur.Add((tick, key, val));
                }
                else cur.Add((0, left, right)); // [Song] key = value
            }
            return result;
        }

        private static void ParseGuitar(List<(long tick, string key, string val)> lines, GuitarTrack track, int diff, long hopo, long sustainCutoff)
        {
            var b = new GuitarBuilder();
            foreach (var (tick, key, val) in lines)
            {
                var p = val.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (key == "N" && p.Length >= 2 && int.TryParse(p[0], out var n) && long.TryParse(p[1], out var len))
                {
                    if (n >= 0 && n <= 4) b.Notes.Add(new GuitarBuilder.RawNote { Tick = tick, End = tick + len, Fret = (Fret)(2 << n) });
                    else if (n == 7) b.Notes.Add(new GuitarBuilder.RawNote { Tick = tick, End = tick + len, Fret = Fret.Open });
                    else if (n == 5) b.FlipTicks.Add(tick);
                    else if (n == 6) b.TapTicks.Add(tick);
                }
                else if (key == "S" && p.Length >= 2 && int.TryParse(p[0], out var s) && long.TryParse(p[1], out var slen))
                {
                    // Phrases are shared by all difficulties; only take them from Expert to avoid duplicates.
                    if (diff != 3 && track.StarPower.Count > 0) continue;
                    if (s == 2) AddUnique(track.StarPower, new TimedSpan(tick, tick + slen));
                }
                else if (key == "E" && diff == 3)
                {
                    var ev = val.Trim();
                    if (ev == "solo") track.Solos.Add(new TimedSpan(tick, tick));
                    else if (ev == "soloend" && track.Solos.Count > 0)
                    {
                        var last = track.Solos[track.Solos.Count - 1];
                        track.Solos[track.Solos.Count - 1] = new TimedSpan(last.StartTick, tick);
                    }
                }
            }
            track.Difficulties[diff].AddRange(b.Build(hopo, sustainCutoff));
        }

        private static void ParseDrums(Dictionary<string, List<(long, string, string)>> sections, DrumTrack track, SongIni ini)
        {
            var builders = new DrumBuilder[4];
            bool fiveLane = ini.GetBool("five_lane_drums", false);
            bool hasCymbals = false;

            for (int d = 0; d < 4; d++)
            {
                builders[d] = new DrumBuilder();
                if (!sections.TryGetValue(DiffNames[d] + "Drums", out var lines)) continue;
                foreach (var (tick, key, val) in lines)
                {
                    var p = val.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (key == "N" && p.Length >= 1 && int.TryParse(p[0], out var n))
                    {
                        var hit = builders[d].At(tick);
                        if (n >= 0 && n <= 5) { hit.Lanes[n] = true; if (n == 5) fiveLane = true; }
                        else if (n == 32) hit.DoubleKick = true;
                        else if (n >= 34 && n <= 38) hit.Dyn[n - 33] = 1;
                        else if (n >= 40 && n <= 44) hit.Dyn[n - 39] = -1;
                        else if (n == 66) { hit.YellowCym = true; hasCymbals = true; }
                        else if (n == 67) { hit.BlueCym = true; hasCymbals = true; }
                        else if (n == 68) { hit.GreenCym = true; hasCymbals = true; }
                        else if (n == 109) hit.Flam = true;
                    }
                    else if (key == "S" && d == 3 && p.Length >= 2 && int.TryParse(p[0], out var s) && long.TryParse(p[1], out var slen))
                    {
                        if (s == 2) AddUnique(track.StarPower, new TimedSpan(tick, tick + slen));
                        else if (s == 64) track.Activations.Add(new TimedSpan(tick, tick + slen));
                    }
                }
            }

            bool pro = !fiveLane && (hasCymbals || ini.GetBool("pro_drums", false));
            var mode = fiveLane ? DrumBuilder.Mode.FiveLane : pro ? DrumBuilder.Mode.FourLanePro : DrumBuilder.Mode.FourLane;
            track.Legacy = mode == DrumBuilder.Mode.FourLane;
            for (int d = 0; d < 4; d++)
                track.Difficulties[d].AddRange(builders[d].Build(mode, cymbalsDefault: false, isExpert: d == 3));
        }

        private static void AddUnique(List<TimedSpan> list, TimedSpan s)
        {
            foreach (var x in list) if (x.StartTick == s.StartTick) return;
            list.Add(s);
        }
    }
}
