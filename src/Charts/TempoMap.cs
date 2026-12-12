using System;
using System.Collections.Generic;

namespace Encore.Charts
{
    /// Converts chart ticks to microseconds.
    public sealed class TempoMap
    {
        public struct Marker
        {
            public long Tick;
            public long MicrosPerQuarter;
            public long PositionMicros; // absolute time of this marker
        }

        public readonly long Resolution;
        public readonly List<Marker> Markers = new List<Marker>();

        public TempoMap(long resolution, IEnumerable<(long tick, long microsPerQuarter)> tempos)
        {
            Resolution = resolution <= 0 ? 480 : resolution;
            var list = new List<(long tick, long mpq)>(tempos);
            list.Sort((a, b) => a.tick.CompareTo(b.tick));
            if (list.Count == 0 || list[0].tick != 0)
                list.Insert(0, (0, 500000)); // 120 BPM default

            long pos = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0)
                {
                    var prev = Markers[Markers.Count - 1];
                    pos = prev.PositionMicros + TicksToMicros(list[i].tick - prev.Tick, prev.MicrosPerQuarter);
                }
                // A later marker at the same tick replaces the earlier one.
                if (Markers.Count > 0 && Markers[Markers.Count - 1].Tick == list[i].tick)
                    Markers.RemoveAt(Markers.Count - 1);
                Markers.Add(new Marker { Tick = list[i].tick, MicrosPerQuarter = Math.Max(1, list[i].mpq), PositionMicros = pos });
            }
        }

        private long TicksToMicros(long ticks, long mpq) => (long)Math.Round((double)ticks * mpq / Resolution);

        public long ToMicros(long tick)
        {
            int lo = 0, hi = Markers.Count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (Markers[mid].Tick <= tick) lo = mid; else hi = mid - 1;
            }
            var m = Markers[lo];
            return m.PositionMicros + TicksToMicros(tick - m.Tick, m.MicrosPerQuarter);
        }
    }
}
