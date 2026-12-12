using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using Encore.Charts;
using Encore.Songs;
using GameChart = RebirthCommon.Parsing.Chart;
using GameTimeSig = RebirthCommon.Parsing.TimeSig;

namespace Encore.Game
{
    /// Converts a parsed Clone Hero chart into Stage Tour's in-memory RebirthCommon.Parsing.Chart.
    public static unsafe class ChartBuilder
    {
        public static GameChart Build(CustomSong song)
        {
            var src = song.LoadChart();
            var tm = src.Tempo;
            long Us(long tick) => tm.ToMicros(tick);

            var chart = new GameChart(src.Resolution);
            IntPtr c = chart.Pointer;

            BuildSyncTrack(Raw.EnsureRef(c, "<SyncTrack>k__BackingField"), src);
            BuildBeatMap(Raw.EnsureRef(c, "<BeatMap>k__BackingField"), src);
            if (Plugin.CfgSections.Value) BuildSections(Raw.EnsureRef(c, "<Sections>k__BackingField"), src);

            long lastNoteUs = 0;
            if (!src.Guitar.IsEmpty)
                lastNoteUs = Math.Max(lastNoteUs, BuildGuitar(Raw.EnsureRef(c, "<FiveFretGuitar>k__BackingField"), src.Guitar, Us));
            if (!src.Bass.IsEmpty)
                lastNoteUs = Math.Max(lastNoteUs, BuildGuitar(Raw.EnsureRef(c, "<FiveFretRhythm>k__BackingField"), src.Bass, Us));
            if (!src.Drums.IsEmpty)
            {
                var drumTrack = Raw.EnsureRef(c, "<FourLaneDrums>k__BackingField");
                lastNoteUs = Math.Max(lastNoteUs, BuildDrums(drumTrack, src.Drums, Us));
                try { BuildDrummerAnimations(drumTrack, src, Us); }
                catch (Exception e) { Plugin.Log.LogWarning($"Drummer animations skipped: {e.Message}"); }
            }

            if (!src.Vocals.IsEmpty && Plugin.CfgVocals.Value)
            {
                try { lastNoteUs = Math.Max(lastNoteUs, BuildVocals(c, src.Vocals, Us)); }
                catch (Exception e) { Plugin.Log.LogWarning($"Vocals skipped for \"{song.Name}\": {e.Message}"); }
            }

            long endUs = Math.Max(lastNoteUs, Us(src.LastTick));
            if (song.SongLengthMs > 0) endUs = Math.Max(endUs, song.SongLengthMs * 1000);
            Raw.SetValue(c, "_noteEndTime", lastNoteUs);
            Raw.SetValue(c, "_endTime", endUs);

            int guitarNotes = src.Guitar.Difficulties[3].Count;
            int bassNotes = src.Bass.Difficulties[3].Count;
            int drumNotes = src.Drums.Difficulties[3].Count;
            int vocalNotes = src.Vocals.Notes.Count;
            State.CustomCampaignTrackTotalNotes = Math.Max(guitarNotes, Math.Max(bassNotes, Math.Max(drumNotes, vocalNotes)));

            Plugin.Log.LogInfo($"Built chart for \"{song.Name}\": guitar={Count(src.Guitar)} bass={Count(src.Bass)} drums={src.Drums.Difficulties[3].Count} (expert), end={endUs / 1e6:F1}s");
            return chart;
        }

        private static int Count(GuitarTrack t) => t.Difficulties[3].Count;

        // ------------------------------------------------------------------ sync

        private static void BuildSyncTrack(IntPtr sync, SongChart src)
        {
            // TempoMarkers: NativeList<(long tick, Tempo{µsPerQuarter, positionµs})>
            var tempoList = Raw.EnsureRef(sync, "<TempoMarkers>k__BackingField");
            var markers = src.Tempo.Markers;
            var p = NativeListWriter.Prepare(tempoList, markers.Count, 24, out int stride);
            for (int i = 0; i < markers.Count; i++)
            {
                byte* e = p + i * stride;
                *(long*)e = markers[i].Tick;
                *(long*)(e + 8) = markers[i].MicrosPerQuarter;
                *(long*)(e + 16) = markers[i].PositionMicros;
            }

            // TimeSigs: NativeList<(long tick, TimeSig)>; TimeSig.PositionInMeasureTicks is
            // accumulated with the game's own conversion.
            var tsList = Raw.EnsureRef(sync, "<TimeSigs>k__BackingField");
            var sigs = src.TimeSignatures;
            p = NativeListWriter.Prepare(tsList, sigs.Count, 24, out stride);
            long measurePos = 0;
            GameTimeSig prev = default;
            for (int i = 0; i < sigs.Count; i++)
            {
                var (tick, num, den) = sigs[i];
                if (i > 0)
                    measurePos += prev.QuarterTickOffsetToMeasureTicks(tick - sigs[i - 1].tick, src.Resolution);
                var ts = new GameTimeSig
                {
                    Numerator = (byte)num,
                    DenominatorExponent = (byte)Log2(den),
                    MidiClocksPerClick = 24,
                    Num32ndsPerMidiQuarter = 8,
                    PositionInMeasureTicks = measurePos,
                };
                byte* e = p + i * stride;
                *(long*)e = tick;
                *(GameTimeSig*)(e + 8) = ts;
                prev = ts;
            }
        }

        private static int Log2(int v) { int r = 0; while (v > 1) { v >>= 1; r++; } return r; }

        private static void BuildBeatMap(IntPtr beatMap, SongChart src)
        {
            var add = Raw.FindMethod(Raw.ClassOf(beatMap), "Add", 2);
            var beats = src.Beats.Count > 0 ? src.Beats : GenerateBeats(src);
            foreach (var (tick, measure) in beats)
            {
                long us = src.Tempo.ToMicros(tick);
                int type = measure ? 0 : 1; // BeatlineType.Measure / Strong (matches official charts)
                Raw.Invoke(add, beatMap, (IntPtr)(&us), (IntPtr)(&type));
            }
            Raw.Call(beatMap, "RefreshCaches");
        }

        private static List<(long, bool)> GenerateBeats(SongChart src)
        {
            var list = new List<(long, bool)>();
            long end = src.LastTick + src.Resolution * 4;
            var sigs = src.TimeSignatures;
            for (int i = 0; i < sigs.Count; i++)
            {
                var (start, num, den) = sigs[i];
                long segEnd = i + 1 < sigs.Count ? sigs[i + 1].tick : end;
                long beatLen = Math.Max(1, src.Resolution * 4 / den);
                int beat = 0;
                for (long t = start; t < segEnd; t += beatLen, beat++)
                    list.Add((t, beat % num == 0));
            }
            return list;
        }

        private static void BuildSections(IntPtr sections, SongChart src)
        {
            // ManagedList<(Microseconds, NonNullString)>: 8-byte time + 8-byte string reference.
            var add = Raw.FindMethod(Raw.ClassOf(sections), "Add", 1);
            byte* buf = stackalloc byte[16];
            foreach (var (tick, name) in src.Sections)
            {
                IntPtr str = Raw.Str(name);
                IntPtr h = Raw.Pin(str);
                try
                {
                    *(long*)buf = src.Tempo.ToMicros(tick);
                    *(IntPtr*)(buf + 8) = str;
                    Raw.Invoke(add, sections, (IntPtr)buf);
                }
                finally { Raw.Free(h); }
            }
        }

        // ------------------------------------------------------------------ guitar

        internal static readonly string[] DiffGetters = { "get_Easy", "get_Medium", "get_Hard", "get_Expert" };

        /// Returns the per-difficulty object of an InstrumentTrack, allocating it if the
        /// track constructor left the slot empty.
        internal static IntPtr GetOrCreateDifficulty(IntPtr track, int d)
        {
            IntPtr v = Raw.Call(track, DiffGetters[d]);
            if (v != IntPtr.Zero) return v;

            IntPtr arr = Raw.GetRef(track, "Difficulties");
            int len = Raw.ArrayLength(arr);
            if (arr == IntPtr.Zero || len < 4) throw new InvalidOperationException($"InstrumentTrack.Difficulties has length {len}");
            int idx = len >= 5 ? d + 1 : d; // arrays that include Beginner start one later
            IntPtr elemClass = IL2CPP.il2cpp_class_get_element_class(Raw.ClassOf(arr));
            v = Raw.New(elemClass);
            *(IntPtr*)((byte*)arr + 4 * IntPtr.Size + idx * IntPtr.Size) = v;
            if (Raw.Call(track, DiffGetters[d]) != v)
                Plugin.Log.LogWarning($"Difficulty slot mapping guess was wrong (len={len}, d={d}); check diagnostics");
            return v;
        }

        private static long BuildGuitar(IntPtr track, GuitarTrack src, Func<long, long> us)
        {
            long last = 0;
            for (int d = 0; d < 4; d++)
            {
                var notes = src.Difficulties[d];
                IntPtr diff = GetOrCreateDifficulty(track, d);

                var noteColl = Raw.EnsureRef(diff, "<Notes>k__BackingField");
                var susColl = Raw.EnsureRef(diff, "<Sustains>k__BackingField");

                int susCount = notes.Sum(n => n.Sustains.Count);
                var ne = TimedCollectionWriter.Prepare(noteColl, notes.Count, 8, out var nt, out var nu);
                var se = TimedCollectionWriter.Prepare(susColl, susCount, 3, out var st, out var su);

                int si = 0;
                for (int i = 0; i < notes.Count; i++)
                {
                    var n = notes[i];
                    nt[i] = n.Tick;
                    nu[i] = us(n.Tick);
                    byte* e = ne + i * 8;
                    e[0] = (byte)n.Frets;                       // LaneMask
                    e[1] = (byte)GuitarBuilder.PopCount((byte)n.Frets); // LaneCount
                    e[2] = (byte)n.Style;                       // Style
                    e[3] = (byte)n.Sustains.Count;              // SustainCount
                    *(int*)(e + 4) = si;                        // SustainIndex (first sustain of this note)

                    foreach (var (frets, endTick) in n.Sustains)
                    {
                        long t = Plugin.CfgSustainTimeIsLength.Value ? endTick - n.Tick : endTick;
                        st[si] = t;
                        su[si] = Plugin.CfgSustainTimeIsLength.Value ? us(endTick) - us(n.Tick) : us(endTick);
                        byte* s = se + si * 3;
                        s[0] = (byte)frets;
                        s[1] = (byte)GuitarBuilder.PopCount((byte)frets);
                        s[2] = 0; // HasFretLeniency
                        si++;
                        last = Math.Max(last, us(endTick));
                    }
                    last = Math.Max(last, nu[i]);
                }
            }

            WritePhrases(Raw.EnsureRef(track, "<Powers>k__BackingField"), src.StarPower, us);
            WritePhrases(Raw.EnsureRef(track, "<Solos>k__BackingField"), src.Solos, us);
            return last;
        }

        private static void WritePhrases(IntPtr list, List<TimedSpan> spans, Func<long, long> us)
        {
            var conv = spans.OrderBy(s => s.StartTick)
                            .Select(s => (us(s.StartTick), us(Math.Max(s.EndTick, s.StartTick))))
                            .ToList();
            NativeListWriter.WriteSpans(list, conv);
        }

        // ------------------------------------------------------------------ drummer animation

        // DrummerBodyAnimationType values (see RebirthCommon.Parsing.Drums).
        private const byte Anim_H_no_snare = 0, Anim_H_2_back = 3, Anim_H_2_front = 7, Anim_H_4_back = 11, Anim_H_4_front = 15;
        private const byte Anim_Freestyle = 31, Anim_FreestyleCymbals = 32, Anim_Idle = 200;

        /// Picks a looping body animation per measure from the Expert drum notes, the way
        /// Rock Band-style charts author them: cymbal (hi-hat/ride/crash) x snare feel.
        private static void BuildDrummerAnimations(IntPtr track, SongChart src, Func<long, long> us)
        {
            var notes = src.Drums.Difficulties[3];
            if (notes.Count == 0) notes = src.Drums.Difficulties[2];
            var measures = (src.Beats.Count > 0 ? src.Beats : GenerateBeats(src)).Where(b => b.Item2).Select(b => b.Item1).ToList();
            if (measures.Count == 0) return;
            long res = src.Resolution;

            var anims = new List<(long us, byte type)>();
            byte prev = 255;
            int ni = 0;
            for (int m = 0; m < measures.Count; m++)
            {
                long start = measures[m];
                long end = m + 1 < measures.Count ? measures[m + 1] : start + res * 4;
                int hat = 0, ride = 0, crash = 0, toms = 0, snareBack = 0, snareFront = 0, snares = 0, total = 0;
                while (ni < notes.Count && notes[ni].Tick < start) ni++;
                for (int k = ni; k < notes.Count && notes[k].Tick < end; k++)
                {
                    var n = notes[k];
                    total++;
                    if ((n.Lanes & DrumLanes.YellowCymbal) != 0) hat++;
                    if ((n.Lanes & DrumLanes.BlueCymbal) != 0) ride++;
                    if ((n.Lanes & DrumLanes.GreenCymbal) != 0) crash++;
                    if ((n.Lanes & (DrumLanes.YellowPad | DrumLanes.BluePad | DrumLanes.GreenPad)) != 0) toms++;
                    if ((n.Lanes & DrumLanes.Snare) != 0)
                    {
                        snares++;
                        long beat = (n.Tick - start) / Math.Max(1, res);
                        long off = (n.Tick - start) % Math.Max(1, res);
                        if (off < res / 8 || off > res - res / 8) { if (beat % 2 == 1) snareBack++; else snareFront++; }
                    }
                }
                bool inFill = src.Drums.Activations.Any(f => f.StartTick < end && f.EndTick > start);

                byte type;
                if (total == 0) type = Anim_Idle;
                else if (inFill || (toms > total / 2 && hat + ride + crash < total / 4)) type = hat + ride + crash > 0 ? Anim_FreestyleCymbals : Anim_Freestyle;
                else
                {
                    // 0 = hi-hat, 1 = ride, 2 = crash; the enum lays H/R/C out consecutively.
                    int cym = ride > hat && ride >= crash ? 1 : crash > hat && crash > ride ? 2 : 0;
                    bool dense = hat + ride + crash > 8;
                    if (snares == 0) type = (byte)(Anim_H_no_snare + cym);
                    else if (snareBack >= snareFront) type = (byte)((dense ? Anim_H_4_back : Anim_H_2_back) + cym);
                    else type = (byte)((dense ? Anim_H_4_front : Anim_H_2_front) + cym);
                }
                if (type != prev) { anims.Add((us(start), type)); prev = type; }
            }

            // (Microseconds, DrummerBodyAnimation{ byte Type; float Speed })
            var body = Raw.EnsureRef(track, "<BodyAnimations>k__BackingField");
            var p = NativeListWriter.Prepare(body, anims.Count, 16, out int stride);
            for (int i = 0; i < anims.Count; i++)
            {
                byte* e = p + i * stride;
                *(long*)e = anims[i].us;
                e[8] = anims[i].type;
                *(float*)(e + 12) = 1f;
            }

            // One "Auto" kick-leg mode and a closed hi-hat for the whole song.
            long first = us(measures[0]);
            var legs = Raw.EnsureRef(track, "<LegAnimations>k__BackingField");
            var lp = NativeListWriter.Prepare(legs, 1, 9, out _);
            *(long*)lp = first; lp[8] = 1; // DrummerLegMode.Auto
            var hihat = Raw.EnsureRef(track, "<HihatAnimations>k__BackingField");
            var hp = NativeListWriter.Prepare(hihat, 1, 9, out _);
            *(long*)hp = first; hp[8] = 0; // DrummerHihatMode.Close
        }

        // ------------------------------------------------------------------ vocals

        private static long BuildVocals(IntPtr chart, VocalTrack src, Func<long, long> us)
        {
            IntPtr track = Raw.GetRef(chart, "<LeadVocals>k__BackingField");
            if (track == IntPtr.Zero)
            {
                var klass = Il2CppClassPointerStore<RebirthCommon.Parsing.Vocals.VocalsTrack>.NativeClassPtr;
                track = Raw.Invoke(Raw.FindMethod(klass, "CreateLead", 0), IntPtr.Zero);
                Raw.SetRef(chart, "<LeadVocals>k__BackingField", track);
            }
            IntPtr parts = Raw.GetRef(track, "_parts");
            if (Raw.ArrayLength(parts) < 1) throw new InvalidOperationException("lead vocal track has no parts");
            IntPtr part = Raw.ArrayRef(parts, 0);
            if (part == IntPtr.Zero)
            {
                part = Raw.New(IL2CPP.il2cpp_class_get_element_class(Raw.ClassOf(parts)));
                *(IntPtr*)((byte*)parts + 4 * IntPtr.Size) = part;
            }

            // Note spline: a pitched "On" point at each note start and an "Off" point at its
            // end. A slide ("+" lyric) continues from the previous note without a gap.
            var talkie = RebirthCommon.Parsing.Vocals.SpecialPitches.Talkie;
            int min = (int)RebirthCommon.Parsing.Vocals.SpecialPitches.Minimum;
            int max = (int)RebirthCommon.Parsing.Vocals.SpecialPitches.Maximum;
            var points = new List<(long us, byte raw)>();
            long last = 0;
            VocalNote prev = null;
            foreach (var n in src.Notes)
            {
                var pitch = n.Talkie ? talkie
                    : (RebirthCommon.Parsing.Vocals.Pitch)Math.Clamp(n.Midi + Plugin.CfgVocalPitchOffset.Value, min, max);
                long start = us(n.Tick), end = us(n.EndTick);
                if (n.Slide && prev != null && points.Count > 0 && n.Tick - prev.EndTick <= src.SlideGapTicks)
                    points.RemoveAt(points.Count - 1); // drop previous Off: glide into this note
                // The spline must move forward in time, or the game loses its place in it.
                if (points.Count > 0 && start <= points[^1].us) start = points[^1].us + 1;
                if (end <= start) end = start + 1;
                points.Add((start, SplineRaw(pitch, RebirthCommon.Parsing.Vocals.VocalState.On)));
                points.Add((end, SplineRaw(pitch, RebirthCommon.Parsing.Vocals.VocalState.Off)));
                last = Math.Max(last, end);
                prev = n;
            }
            var spline = Raw.EnsureRef(part, "<NoteSpline>k__BackingField");
            var p = NativeListWriter.Prepare(spline, points.Count, 9, out int stride);
            for (int i = 0; i < points.Count; i++)
            {
                *(long*)(p + i * stride) = points[i].us;
                p[i * stride + 8] = points[i].raw;
            }

            // Lyrics: (time, text). Rock Band markers are stripped; "+" notes carry no syllable.
            var lyrics = Raw.EnsureRef(part, "<Lyrics>k__BackingField");
            var add = Raw.FindMethod(Raw.ClassOf(lyrics), "Add", 1);
            byte* buf = stackalloc byte[16];
            foreach (var n in src.Notes)
            {
                string text = CleanLyric(n.Lyric);
                if (text == null) continue;
                IntPtr str = Raw.Str(text);
                IntPtr h = Raw.Pin(str);
                try
                {
                    *(long*)buf = us(n.Tick);
                    *(IntPtr*)(buf + 8) = str;
                    Raw.Invoke(add, lyrics, (IntPtr)buf);
                }
                finally { Raw.Free(h); }
            }

            // Phrases (VocalPhrase: start µs, end µs, type), powered when inside star power.
            var phrases = Raw.EnsureRef(track, "<VocalPhrases_1>k__BackingField");
            var pp = NativeListWriter.Prepare(phrases, src.Phrases.Count, 20, out int ps);
            for (int i = 0; i < src.Phrases.Count; i++)
            {
                var ph = src.Phrases[i];
                bool powered = src.StarPower.Any(sp => sp.StartTick < ph.EndTick && sp.EndTick > ph.StartTick);
                *(long*)(pp + i * ps) = us(ph.StartTick);
                *(long*)(pp + i * ps + 8) = us(ph.EndTick);
                *(int*)(pp + i * ps + 16) = powered ? 1 : 0; // VocalPhraseType.PoweredVocal / Vocal
            }
            WritePhrases(Raw.EnsureRef(track, "<PowerPhrases>k__BackingField"), src.StarPower, us);
            WriteTimes(Raw.EnsureRef(track, "<PlayablePercussion>k__BackingField"), src.Percussion, us);
            WriteTimes(Raw.EnsureRef(track, "<SoundOnlyPercussion>k__BackingField"), src.PercussionSoundOnly, us);
            return last;
        }

        private static byte SplineRaw(RebirthCommon.Parsing.Vocals.Pitch pitch, RebirthCommon.Parsing.Vocals.VocalState state)
        {
            // Let the game's own setters encode pitch + state into RawValue.
            var pt = new RebirthCommon.Parsing.Vocals.VocalSplinePoint();
            pt.Pitch = pitch;
            pt.State = state;
            return pt.RawValue;
        }

        internal static string CleanLyric(string lyric)
        {
            if (string.IsNullOrEmpty(lyric)) return null;
            if (lyric.StartsWith("+")) return null; // slide continuation, no new syllable
            var t = lyric.Replace("$", "").Replace("#", "").Replace("^", "").Replace("=", "-").Replace("§", " ").Trim();
            return t.Length == 0 ? null : t;
        }

        private static void WriteTimes(IntPtr list, List<long> ticks, Func<long, long> us)
        {
            var p = NativeListWriter.Prepare(list, ticks.Count, 8, out int stride);
            for (int i = 0; i < ticks.Count; i++) *(long*)(p + i * stride) = us(ticks[i]);
        }

        // ------------------------------------------------------------------ drums

        private static long BuildDrums(IntPtr track, DrumTrack src, Func<long, long> us)
        {
            long last = 0;
            Raw.SetValue(track, "<Legacy>k__BackingField", src.Legacy);
            for (int d = 0; d < 4; d++)
            {
                var notes = src.Difficulties[d];
                IntPtr list = GetOrCreateDifficulty(track, d);
                // (ChartTime{long ticks, long µs}, DrumNote{lanes, dynamics, flags})
                var p = NativeListWriter.Prepare(list, notes.Count, 19, out int stride);
                for (int i = 0; i < notes.Count; i++)
                {
                    byte* e = p + i * stride;
                    var n = notes[i];
                    long t = us(n.Tick);
                    *(long*)e = n.Tick;
                    *(long*)(e + 8) = t;
                    e[16] = (byte)n.Lanes;
                    e[17] = (byte)n.Dynamics;
                    e[18] = (byte)n.Flags;
                    last = Math.Max(last, t);
                }
            }
            WritePhrases(Raw.EnsureRef(track, "<Powers>k__BackingField"), src.StarPower, us);
            WritePhrases(Raw.EnsureRef(track, "<Solos>k__BackingField"), src.Solos, us);
            WritePhrases(Raw.EnsureRef(track, "<Activations>k__BackingField"), src.Activations, us);
            return last;
        }
    }
}
