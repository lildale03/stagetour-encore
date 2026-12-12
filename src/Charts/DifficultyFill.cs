using System;
using System.Collections.Generic;
using System.Linq;

namespace Encore.Charts
{
    /// Many custom charts only have Expert. Fill missing difficulties from the nearest one
    /// that exists, thinned out the usual way, so every difficulty has notes.
    public static class DifficultyFill
    {
        // Minimum spacing (in quarter notes) and max chord size per difficulty: Easy, Medium, Hard, Expert.
        private static readonly double[] MinGap = { 1.0, 0.5, 0.0, 0.0 };
        private static readonly int[] MaxChord = { 1, 2, 5, 5 };

        public static byte Mask<T>(List<T>[] diffs)
        {
            byte m = 0;
            for (int d = 0; d < 4; d++) if (diffs[d].Count > 0) m |= (byte)(1 << d);
            return m;
        }

        /// Records what the chart really has; call before Apply.
        public static void RecordCharted(SongChart chart)
        {
            chart.ChartedGuitar = Mask(chart.Guitar.Difficulties);
            chart.ChartedBass = Mask(chart.Bass.Difficulties);
            chart.ChartedDrums = Mask(chart.Drums.Difficulties);
        }

        public static void Apply(SongChart chart)
        {
            Guitar(chart.Guitar, chart.Resolution);
            Guitar(chart.Bass, chart.Resolution);
            Drums(chart.Drums, chart.Resolution);
        }

        private static int Source(int d, Func<int, bool> has)
        {
            for (int s = d + 1; s < 4; s++) if (has(s)) return s; // prefer harder, then thin it out
            for (int s = d - 1; s >= 0; s--) if (has(s)) return s;
            return -1;
        }

        private static void Guitar(GuitarTrack t, long res)
        {
            if (t.IsEmpty) return;
            for (int d = 3; d >= 0; d--)
            {
                if (t.Difficulties[d].Count > 0) continue;
                int src = Source(d, i => t.Difficulties[i].Count > 0);
                if (src < 0) continue;
                long gap = (long)(MinGap[d] * res);
                long last = long.MinValue;
                foreach (var n in t.Difficulties[src])
                {
                    if (last != long.MinValue && n.Tick - last < gap) continue;
                    var frets = LimitChord(n.Frets, MaxChord[d]);
                    var copy = new GuitarNote
                    {
                        Tick = n.Tick,
                        Frets = frets,
                        Style = d == 0 ? GuitarStyle.Strum : n.Style,
                    };
                    foreach (var (f, end) in n.Sustains)
                    {
                        var kept = f & frets;
                        if (kept != Fret.None) copy.Sustains.Add((kept, end));
                    }
                    t.Difficulties[d].Add(copy);
                    last = n.Tick;
                }
            }
        }

        /// Keeps the lowest `max` frets of a chord (open notes stay open).
        private static Fret LimitChord(Fret frets, int max)
        {
            if (GuitarBuilder.PopCount((byte)frets) <= max) return frets;
            Fret result = Fret.None;
            int kept = 0;
            foreach (var f in new[] { Fret.Green, Fret.Red, Fret.Yellow, Fret.Blue, Fret.Orange })
            {
                if ((frets & f) == 0) continue;
                result |= f;
                if (++kept == max) break;
            }
            return result;
        }

        private static void Drums(DrumTrack t, long res)
        {
            if (t.IsEmpty) return;
            for (int d = 3; d >= 0; d--)
            {
                if (t.Difficulties[d].Count > 0) continue;
                int src = Source(d, i => t.Difficulties[i].Count > 0);
                if (src < 0) continue;
                long gap = (long)(MinGap[d] * res);
                long last = long.MinValue;
                foreach (var n in t.Difficulties[src])
                {
                    var lanes = n.Lanes;
                    var flags = n.Flags;
                    if (d < 3 && (flags & DrumNoteFlags.PlusKickOnly) != 0)
                    {
                        lanes &= ~DrumLanes.Kick;           // 2x kick is Expert+ only
                        flags &= ~DrumNoteFlags.PlusKickOnly;
                    }
                    if (lanes == DrumLanes.None) continue;
                    if (last != long.MinValue && n.Tick - last < gap) continue;
                    if (d == 0)
                    {
                        // Easy: one pad/cymbal at a time, plus kick.
                        var hands = lanes & ~DrumLanes.Kick;
                        if (hands != DrumLanes.None)
                        {
                            byte b = (byte)hands;
                            hands = (DrumLanes)(b & -b); // lowest set lane
                        }
                        lanes = hands | (lanes & DrumLanes.Kick);
                    }
                    t.Difficulties[d].Add(new DrumNote { Tick = n.Tick, Lanes = lanes, Dynamics = n.Dynamics, Flags = flags });
                    last = n.Tick;
                }
            }
        }
    }
}
