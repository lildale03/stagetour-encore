using System;
using System.Collections.Generic;

namespace Encore.Charts
{
    /// Makes a vocal part safe for the game's vocal engine, which expects notes that
    /// never overlap and phrases that never overlap. Custom charts often break both
    /// rules slightly, and the pitch line and lyrics then drift away from the music.
    internal static class VocalCleanup
    {
        public static void Apply(VocalTrack track, long resolution)
        {
            var notes = track.Notes;
            notes.Sort((x, y) => x.Tick.CompareTo(y.Tick));

            // Two notes on the same tick: keep one (prefer the one with a lyric).
            for (int i = notes.Count - 1; i > 0; i--)
            {
                if (notes[i].Tick != notes[i - 1].Tick) continue;
                bool keepLater = string.IsNullOrEmpty(notes[i - 1].Lyric) && !string.IsNullOrEmpty(notes[i].Lyric);
                notes.RemoveAt(keepLater ? i - 1 : i);
            }

            // A note must end before the next one starts.
            for (int i = 0; i + 1 < notes.Count; i++)
            {
                var a = notes[i];
                long next = notes[i + 1].Tick;
                if (a.EndTick >= next) a.EndTick = Math.Max(a.Tick + 1, next - 1);
            }

            // Phrases: sort, then merge any that overlap (105 and 106 often both mark
            // the same phrase, and some charts nest them).
            var ph = track.Phrases;
            ph.Sort((x, y) => x.StartTick.CompareTo(y.StartTick));
            var merged = new List<TimedSpan>();
            foreach (var p in ph)
            {
                if (merged.Count > 0 && p.StartTick < merged[^1].EndTick)
                {
                    var last = merged[^1];
                    merged[^1] = new TimedSpan(last.StartTick, Math.Max(last.EndTick, p.EndTick));
                }
                else merged.Add(p);
            }
            ph.Clear();
            ph.AddRange(merged);

            // No phrase markers at all: make phrases where the singer pauses.
            if (ph.Count == 0 && notes.Count > 0)
            {
                long gap = resolution * 2; // two beats of silence starts a new phrase
                long start = notes[0].Tick, end = notes[0].EndTick;
                for (int i = 1; i < notes.Count; i++)
                {
                    if (notes[i].Tick - end > gap)
                    {
                        ph.Add(new TimedSpan(start, end + 1));
                        start = notes[i].Tick;
                    }
                    end = Math.Max(end, notes[i].EndTick);
                }
                ph.Add(new TimedSpan(start, end + 1));
            }
            else
            {
                // Stretch a phrase to cover a note that starts inside it but runs past its end.
                int n = 0;
                for (int i = 0; i < ph.Count; i++)
                {
                    var p = ph[i];
                    long end = p.EndTick;
                    while (n < notes.Count && notes[n].Tick < p.StartTick) n++;
                    while (n < notes.Count && notes[n].Tick < p.EndTick) { end = Math.Max(end, notes[n].EndTick + 1); n++; }
                    if (i + 1 < ph.Count) end = Math.Min(end, ph[i + 1].StartTick);
                    if (end != p.EndTick) ph[i] = new TimedSpan(p.StartTick, end);
                }
            }
        }
    }
}
