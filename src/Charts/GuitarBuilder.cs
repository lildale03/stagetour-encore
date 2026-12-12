using System;
using System.Collections.Generic;
using System.Linq;

namespace Encore.Charts
{
    /// Turns raw fret events into finished guitar notes, applying Clone Hero's
    /// HOPO / tap / open / sustain rules. Used by both the .mid and .chart parsers.
    public sealed class GuitarBuilder
    {
        public struct RawNote
        {
            public long Tick;
            public long End;
            public Fret Fret; // single lane
        }

        public readonly List<RawNote> Notes = new List<RawNote>();
        public readonly List<TimedSpan> ForceHopo = new List<TimedSpan>();
        public readonly List<TimedSpan> ForceStrum = new List<TimedSpan>();
        public readonly List<TimedSpan> Tap = new List<TimedSpan>();
        /// Spans where green notes become open notes (Phase Shift sysex).
        public readonly List<TimedSpan> GreenToOpen = new List<TimedSpan>();
        /// .chart "N 5": flip the natural HOPO state at this tick.
        public readonly HashSet<long> FlipTicks = new HashSet<long>();
        /// .chart "N 6": tap at this tick.
        public readonly HashSet<long> TapTicks = new HashSet<long>();

        public List<GuitarNote> Build(long hopoThreshold, long sustainCutoff)
        {
            var byTick = new SortedDictionary<long, List<RawNote>>();
            foreach (var n in Notes)
            {
                var r = n;
                if (r.Fret == Fret.Green && InSpan(GreenToOpen, r.Tick)) r.Fret = Fret.Open;
                if (!byTick.TryGetValue(r.Tick, out var l)) byTick[r.Tick] = l = new List<RawNote>();
                if (!l.Any(x => x.Fret == r.Fret)) l.Add(r);
            }

            var result = new List<GuitarNote>(byTick.Count);
            long prevTick = long.MinValue;
            Fret prevFrets = Fret.None;

            foreach (var kv in byTick)
            {
                var chord = kv.Value;
                Fret frets = Fret.None;
                foreach (var r in chord) frets |= r.Fret;
                // An open note sharing a tick with fretted notes: the frets win.
                if ((frets & ~Fret.Open) != Fret.None) frets &= ~Fret.Open;

                bool isChord = PopCount((byte)frets) > 1;
                bool natural = prevTick != long.MinValue
                               && !isChord
                               && kv.Key - prevTick <= hopoThreshold
                               && frets != prevFrets
                               && (prevFrets & frets) == Fret.None; // single note contained in previous chord = strum

                if (FlipTicks.Contains(kv.Key)) natural = !natural;

                var style = natural ? GuitarStyle.Hopo : GuitarStyle.Strum;
                if (InSpan(ForceHopo, kv.Key)) style = GuitarStyle.Hopo;
                if (InSpan(ForceStrum, kv.Key)) style = GuitarStyle.Strum;
                if (InSpan(Tap, kv.Key) || TapTicks.Contains(kv.Key)) style = GuitarStyle.Tap;
                if (style == GuitarStyle.Hopo && prevTick == long.MinValue && !InSpan(ForceHopo, kv.Key))
                    style = GuitarStyle.Strum;

                var note = new GuitarNote { Tick = kv.Key, Frets = frets, Style = style };

                // Group sustains by end tick (disjoint chord sustains).
                var sus = new SortedDictionary<long, Fret>();
                foreach (var r in chord)
                {
                    if ((r.Fret & frets) == Fret.None) continue;
                    if (r.End - r.Tick <= sustainCutoff) continue;
                    sus.TryGetValue(r.End, out var f);
                    sus[r.End] = f | r.Fret;
                }
                foreach (var s in sus) note.Sustains.Add((s.Value, s.Key));

                result.Add(note);
                prevTick = kv.Key;
                prevFrets = frets;
            }
            return result;
        }

        private static bool InSpan(List<TimedSpan> spans, long tick)
        {
            foreach (var s in spans)
                if (tick >= s.StartTick && (tick < s.EndTick || (s.EndTick == s.StartTick && tick == s.StartTick)))
                    return true;
            return false;
        }

        public static int PopCount(byte b)
        {
            int c = 0;
            while (b != 0) { c += b & 1; b >>= 1; }
            return c;
        }
    }
}
