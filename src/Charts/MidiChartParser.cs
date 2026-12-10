using System;
using System.Collections.Generic;
using System.Linq;
using Encore.Songs;

namespace Encore.Charts
{
    /// Parses Rock Band / Guitar Hero / Clone Hero style notes.mid files.
    public static class MidiChartParser
    {
        private static readonly int[] DiffBase = { 60, 72, 84, 96 }; // Easy, Medium, Hard, Expert

        public static SongChart Parse(string path, SongIni ini)
        {
            var mf = MidiFile.Load(path);
            var chart = new SongChart { Resolution = mf.Division };

            // --- Tempo map and time signatures (normally track 0, but accept any track) ---
            var tempos = new List<(long, long)>();
            foreach (var tr in mf.Tracks)
                foreach (var e in tr.Events)
                {
                    if (e.Type == MidiFile.Kind.Tempo) tempos.Add((e.Tick, e.Value));
                    else if (e.Type == MidiFile.Kind.TimeSig)
                    {
                        int num = (int)(e.Value >> 8) & 0xFF;
                        int denPow = (int)e.Value & 0xFF;
                        if (num > 0) chart.TimeSignatures.Add((e.Tick, num, 1 << Math.Min(denPow, 6)));
                    }
                }
            chart.Tempo = new TempoMap(chart.Resolution, tempos);
            chart.TimeSignatures.Sort((a, b) => a.tick.CompareTo(b.tick));
            if (chart.TimeSignatures.Count == 0 || chart.TimeSignatures[0].tick != 0)
                chart.TimeSignatures.Insert(0, (0, 4, 4));

            long res = chart.Resolution;
            long hopo = ini.Has("hopo_frequency")
                ? ini.GetLong("hopo_frequency", 170) * res / 480
                : ini.GetBool("eighthnote_hopo", false) ? res / 2 + 1 : 170 * res / 480;
            long sustainCutoff = ini.Has("sustain_cutoff_threshold")
                ? ini.GetLong("sustain_cutoff_threshold", res / 3) * res / 480
                : res / 3;
            int spNote = ini.GetInt("multiplier_note", 116);

            foreach (var tr in mf.Tracks)
            {
                string name = tr.Name.Trim().ToUpperInvariant();
                switch (name)
                {
                    case "EVENTS":
                        foreach (var e in tr.Events)
                            if (e.Type == MidiFile.Kind.Text && TryParseSection(e.Text, out var sec))
                                chart.Sections.Add((e.Tick, sec));
                        break;
                    case "BEAT":
                        foreach (var n in MidiFile.PairNotes(tr))
                            if (n.note == 12 || n.note == 13) chart.Beats.Add((n.start, n.note == 12));
                        break;
                    case "PART GUITAR":
                        ParseGuitar(tr, chart.Guitar, hopo, sustainCutoff, spNote);
                        break;
                    case "PART BASS":
                        ParseGuitar(tr, chart.Bass, hopo, sustainCutoff, spNote);
                        break;
                    case "PART DRUMS":
                        ParseDrums(tr, chart.Drums, ini, spNote);
                        break;
                    case "PART VOCALS":
                        ParseVocals(tr, chart.Vocals, spNote);
                        break;
                }
                foreach (var e in tr.Events) chart.LastTick = Math.Max(chart.LastTick, e.Tick);
            }

            // Fall back to PART RHYTHM for the groove part when there is no bass chart.
            if (chart.Bass.IsEmpty)
            {
                var rhythm = mf.Tracks.FirstOrDefault(t => t.Name.Trim().Equals("PART RHYTHM", StringComparison.OrdinalIgnoreCase));
                if (rhythm != null) ParseGuitar(rhythm, chart.Bass, hopo, sustainCutoff, spNote);
            }
            return chart;
        }

        internal static bool TryParseSection(string text, out string name)
        {
            name = null;
            var t = text.Trim().Trim('[', ']').Trim();
            if (t.StartsWith("section ", StringComparison.OrdinalIgnoreCase)) name = t.Substring(8).Trim();
            else if (t.StartsWith("prc_", StringComparison.OrdinalIgnoreCase)) name = t.Substring(4).Replace('_', ' ').Trim();
            return !string.IsNullOrEmpty(name);
        }

        private static void ParseGuitar(MidiFile.Track tr, GuitarTrack track, long hopo, long sustainCutoff, int spNote)
        {
            var notes = MidiFile.PairNotes(tr);
            bool enhancedOpens = tr.Events.Any(e => e.Type == MidiFile.Kind.Text &&
                                                    e.Text.Trim().Trim('[', ']').Equals("ENHANCED_OPENS", StringComparison.OrdinalIgnoreCase));
            var builders = new GuitarBuilder[4];
            for (int d = 0; d < 4; d++) builders[d] = new GuitarBuilder();

            foreach (var (note, start, end, _) in notes)
            {
                if (note == spNote) { track.StarPower.Add(new TimedSpan(start, end)); continue; }
                if (note == 103 && spNote != 103) { track.Solos.Add(new TimedSpan(start, end)); continue; }
                if (note == 104)
                {
                    foreach (var b in builders) b.Tap.Add(new TimedSpan(start, end));
                    continue;
                }
                for (int d = 0; d < 4; d++)
                {
                    int rel = note - DiffBase[d];
                    if (rel == -1 && enhancedOpens)
                        builders[d].Notes.Add(new GuitarBuilder.RawNote { Tick = start, End = end, Fret = Fret.Open });
                    else if (rel >= 0 && rel <= 4)
                        builders[d].Notes.Add(new GuitarBuilder.RawNote { Tick = start, End = end, Fret = (Fret)(2 << rel) });
                    else if (rel == 5) builders[d].ForceHopo.Add(new TimedSpan(start, end));
                    else if (rel == 6) builders[d].ForceStrum.Add(new TimedSpan(start, end));
                }
            }

            // Phase Shift sysex: 50 53 00 00 <diff> <type> <on/off> F7
            //   diff: 0..3 (Easy..Expert), 0xFF = all.  type: 1 = open notes, 4 = tap.
            var openStart = new long?[4, 2];
            foreach (var e in tr.Events)
            {
                if (e.Type != MidiFile.Kind.SysEx || e.Data == null || e.Data.Length < 7) continue;
                var x = e.Data;
                if (x[0] != 0x50 || x[1] != 0x53 || x[2] != 0x00 || x[3] != 0x00) continue;
                int diff = x[4], type = x[5]; bool on = x[6] != 0;
                int slot = type == 1 ? 0 : type == 4 ? 1 : -1;
                if (slot < 0) continue;
                for (int d = 0; d < 4; d++)
                {
                    if (diff != 0xFF && diff != d) continue;
                    if (on) openStart[d, slot] = e.Tick;
                    else if (openStart[d, slot].HasValue)
                    {
                        var span = new TimedSpan(openStart[d, slot].Value, e.Tick);
                        if (slot == 0) builders[d].GreenToOpen.Add(span); else builders[d].Tap.Add(span);
                        openStart[d, slot] = null;
                    }
                }
            }

            for (int d = 0; d < 4; d++)
                track.Difficulties[d].AddRange(builders[d].Build(hopo, sustainCutoff));
        }

        private static void ParseVocals(MidiFile.Track tr, VocalTrack track, int spNote)
        {
            // Lyrics are text events placed on the same tick as the note they belong to.
            var lyrics = new Dictionary<long, string>();
            foreach (var e in tr.Events)
            {
                if (e.Type != MidiFile.Kind.Text || string.IsNullOrEmpty(e.Text)) continue;
                var t = e.Text.Trim();
                if (t.StartsWith("[")) continue; // [play], [idle] etc. are animation events
                lyrics[e.Tick] = t;
            }

            foreach (var (note, start, end, _) in MidiFile.PairNotes(tr))
            {
                if (note >= 36 && note <= 84)
                {
                    lyrics.TryGetValue(start, out var lyric);
                    track.Notes.Add(new VocalNote { Tick = start, EndTick = Math.Max(end, start + 1), Midi = note, Lyric = lyric ?? "" });
                }
                else if (note == 105 || note == 106) track.Phrases.Add(new TimedSpan(start, end));
                else if (note == spNote) track.StarPower.Add(new TimedSpan(start, end));
                else if (note == 96) track.Percussion.Add(start);
                else if (note == 97) track.PercussionSoundOnly.Add(start);
            }
            track.Notes.Sort((x, y) => x.Tick.CompareTo(y.Tick));

            // Merge overlapping 105/106 phrase markers into one list.
            track.Phrases.Sort((x, y) => x.StartTick.CompareTo(y.StartTick));
            for (int i = track.Phrases.Count - 1; i > 0; i--)
            {
                var a = track.Phrases[i - 1]; var b = track.Phrases[i];
                if (b.StartTick < a.EndTick)
                {
                    track.Phrases[i - 1] = new TimedSpan(a.StartTick, Math.Max(a.EndTick, b.EndTick));
                    track.Phrases.RemoveAt(i);
                }
            }
        }

        private static void ParseDrums(MidiFile.Track tr, DrumTrack track, SongIni ini, int spNote)
        {
            var notes = MidiFile.PairNotes(tr);
            bool fiveLaneIni = ini.GetBool("five_lane_drums", false);
            bool hasLane5 = notes.Any(n => n.note == 101 || n.note == 89 || n.note == 77 || n.note == 65);
            bool fiveLane = fiveLaneIni || hasLane5;
            bool hasTomMarkers = notes.Any(n => n.note >= 110 && n.note <= 112);
            bool pro = !fiveLane && (ini.GetBool("pro_drums", false) || hasTomMarkers);
            var mode = fiveLane ? DrumBuilder.Mode.FiveLane : pro ? DrumBuilder.Mode.FourLanePro : DrumBuilder.Mode.FourLane;
            track.Legacy = mode == DrumBuilder.Mode.FourLane;

            bool dynamics = tr.Events.Any(e => e.Type == MidiFile.Kind.Text &&
                                              e.Text.Trim().Trim('[', ']').Equals("ENABLE_CHART_DYNAMICS", StringComparison.OrdinalIgnoreCase));

            var builders = new DrumBuilder[4];
            for (int d = 0; d < 4; d++) builders[d] = new DrumBuilder();
            var toms = new List<(int lane, TimedSpan span)>();
            var flams = new List<TimedSpan>();

            foreach (var (note, start, end, vel) in notes)
            {
                if (note == spNote) { track.StarPower.Add(new TimedSpan(start, end)); continue; }
                if (note == 103 && spNote != 103) { track.Solos.Add(new TimedSpan(start, end)); continue; }
                if (note >= 120 && note <= 124) { if (note == 120) track.Activations.Add(new TimedSpan(start, end)); continue; }
                if (note >= 110 && note <= 112) { toms.Add((note - 108, new TimedSpan(start, end))); continue; }
                if (note == 109) { flams.Add(new TimedSpan(start, end)); continue; }
                if (note == 95) { builders[3].At(start).DoubleKick = true; continue; }

                for (int d = 0; d < 4; d++)
                {
                    int rel = note - DiffBase[d];
                    if (rel < 0 || rel > 5) continue;
                    if (rel == 5 && !fiveLane) continue;
                    var hit = builders[d].At(start);
                    hit.Lanes[rel] = true;
                    if (dynamics && rel >= 1)
                        hit.Dyn[rel] = (sbyte)(vel == 127 ? 1 : vel == 1 ? -1 : 0);
                }
            }

            for (int d = 0; d < 4; d++)
            {
                foreach (var hit in builders[d].Hits.Values)
                {
                    foreach (var (lane, span) in toms)
                    {
                        if (hit.Tick < span.StartTick || hit.Tick >= Math.Max(span.EndTick, span.StartTick + 1)) continue;
                        if (lane == 2) hit.YellowTom = true;
                        else if (lane == 3) hit.BlueTom = true;
                        else if (lane == 4) hit.GreenTom = true;
                    }
                    foreach (var f in flams)
                        if (hit.Tick >= f.StartTick && hit.Tick < Math.Max(f.EndTick, f.StartTick + 1)) hit.Flam = true;
                }
                track.Difficulties[d].AddRange(builders[d].Build(mode, cymbalsDefault: true, isExpert: d == 3));
            }
        }
    }
}
