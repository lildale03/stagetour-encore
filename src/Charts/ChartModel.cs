using System;
using System.Collections.Generic;

namespace Encore.Charts
{
    // Engine-neutral chart model. Everything here is plain managed data; the game
    // bridge (Game/ChartBuilder.cs) converts it into Stage Tour's native structures.

    public enum Diff { Easy = 0, Medium = 1, Hard = 2, Expert = 3 }

    public enum GuitarStyle : byte { Strum = 0, Hopo = 1, Tap = 2 }

    [Flags]
    public enum Fret : byte
    {
        None = 0, Open = 1, Green = 2, Red = 4, Yellow = 8, Blue = 16, Orange = 32
    }

    public struct TimedSpan
    {
        public long StartTick;
        public long EndTick;
        public TimedSpan(long s, long e) { StartTick = s; EndTick = e; }
    }

    public sealed class GuitarNote
    {
        public long Tick;
        public Fret Frets;
        public GuitarStyle Style;
        // One entry per distinct sustain length inside the chord (disjoint sustains).
        public List<(Fret frets, long endTick)> Sustains = new List<(Fret, long)>();
    }

    public sealed class GuitarTrack
    {
        public readonly List<GuitarNote>[] Difficulties =
            { new List<GuitarNote>(), new List<GuitarNote>(), new List<GuitarNote>(), new List<GuitarNote>() };
        public readonly List<TimedSpan> StarPower = new List<TimedSpan>();
        public readonly List<TimedSpan> Solos = new List<TimedSpan>();

        public bool IsEmpty
        {
            get { foreach (var d in Difficulties) if (d.Count > 0) return false; return true; }
        }
    }

    [Flags]
    public enum DrumLanes : byte
    {
        None = 0, Kick = 1, Snare = 2, YellowPad = 4, BluePad = 8, GreenPad = 16,
        YellowCymbal = 32, BlueCymbal = 64, GreenCymbal = 128
    }

    [Flags]
    public enum DrumDynamics : byte
    {
        None = 0, SnareAccent = 1, YellowAccent = 2, BlueAccent = 4, GreenAccent = 8,
        SnareGhost = 16, YellowGhost = 32, BlueGhost = 64, GreenGhost = 128
    }

    [Flags]
    public enum DrumNoteFlags : byte { None = 0, PlusKickOnly = 1, NonPlusKickOnly = 2, Flam = 4 }

    public sealed class DrumNote
    {
        public long Tick;
        public DrumLanes Lanes;
        public DrumDynamics Dynamics;
        public DrumNoteFlags Flags;
    }

    public sealed class DrumTrack
    {
        public readonly List<DrumNote>[] Difficulties =
            { new List<DrumNote>(), new List<DrumNote>(), new List<DrumNote>(), new List<DrumNote>() };
        public readonly List<TimedSpan> StarPower = new List<TimedSpan>();
        public readonly List<TimedSpan> Solos = new List<TimedSpan>();
        public readonly List<TimedSpan> Activations = new List<TimedSpan>(); // drum fills
        /// True when the chart has no cymbal information (plain 4-lane, all pads).
        public bool Legacy;

        public bool IsEmpty
        {
            get { foreach (var d in Difficulties) if (d.Count > 0) return false; return true; }
        }
    }

    public sealed class VocalNote
    {
        public long Tick, EndTick;
        public int Midi;         // MIDI note number (36-84 in Rock Band charts)
        public string Lyric;     // raw lyric with Rock Band symbols (- + # ^ $ =)
        public bool Talkie => Lyric != null && (Lyric.EndsWith("#") || Lyric.EndsWith("^"));
        public bool Slide => Lyric != null && Lyric.StartsWith("+");
    }

    public sealed class VocalTrack
    {
        public readonly List<VocalNote> Notes = new List<VocalNote>();
        public readonly List<TimedSpan> Phrases = new List<TimedSpan>();
        public readonly List<TimedSpan> StarPower = new List<TimedSpan>();
        public readonly List<long> Percussion = new List<long>();          // note 96 (played)
        public readonly List<long> PercussionSoundOnly = new List<long>(); // note 97
        public bool IsEmpty => Notes.Count == 0;
        /// Max gap between two notes for a "+" slide to glide instead of re-attacking.
        public long SlideGapTicks = 60;
    }

    public sealed class SongChart
    {
        public long Resolution = 480;
        public TempoMap Tempo;
        public readonly List<(long tick, int numerator, int denominator)> TimeSignatures =
            new List<(long, int, int)>();
        public readonly List<(long tick, string name)> Sections = new List<(long, string)>();
        /// Explicit beat lines from a BEAT track: (tick, isMeasureStart). Empty = generate.
        public readonly List<(long tick, bool measure)> Beats = new List<(long, bool)>();

        public GuitarTrack Guitar = new GuitarTrack();
        public GuitarTrack Bass = new GuitarTrack();
        public DrumTrack Drums = new DrumTrack();
        public VocalTrack Vocals = new VocalTrack();

        public long LastTick;
        /// Bit d set = difficulty d was in the original chart (before any were generated).
        public byte ChartedGuitar, ChartedBass, ChartedDrums;
    }
}
