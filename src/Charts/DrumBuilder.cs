using System.Collections.Generic;

namespace Encore.Charts
{
    /// Collects raw drum hits and converts them to Stage Tour's 4-lane (pro) layout.
    public sealed class DrumBuilder
    {
        // Source lanes as Clone Hero charts them.
        public enum Src { Kick = 0, Red = 1, Yellow = 2, Blue = 3, Lane4 = 4, Lane5 = 5 }
        // Lane4 = orange (5-lane) or green (4-lane); Lane5 = green (5-lane only)

        public enum Mode { FourLane, FourLanePro, FiveLane }

        public sealed class Hit
        {
            public long Tick;
            public bool[] Lanes = new bool[6];
            public bool DoubleKick;  // only the 2x-kick note, no regular kick
            public bool Flam;
            public bool YellowTom, BlueTom, GreenTom;          // MIDI pro tom markers
            public bool YellowCym, BlueCym, GreenCym;          // .chart pro cymbal markers
            public sbyte[] Dyn = new sbyte[6];                 // +1 accent, -1 ghost
        }

        public readonly SortedDictionary<long, Hit> Hits = new SortedDictionary<long, Hit>();

        public Hit At(long tick)
        {
            if (!Hits.TryGetValue(tick, out var h)) Hits[tick] = h = new Hit { Tick = tick };
            return h;
        }

        /// cymbalsDefault: true for MIDI pro drums (toms are marked), false for .chart (cymbals are marked).
        public List<DrumNote> Build(Mode mode, bool cymbalsDefault, bool isExpert)
        {
            var list = new List<DrumNote>(Hits.Count);
            foreach (var h in Hits.Values)
            {
                var n = new DrumNote { Tick = h.Tick };
                bool kick = h.Lanes[(int)Src.Kick];
                if (kick) n.Lanes |= DrumLanes.Kick;
                if (h.DoubleKick && !kick)
                {
                    if (!isExpert) goto skipKick;
                    n.Lanes |= DrumLanes.Kick;
                    n.Flags |= DrumNoteFlags.PlusKickOnly;
                }
                skipKick:
                if (h.Lanes[(int)Src.Red]) { n.Lanes |= DrumLanes.Snare; ApplyDyn(n, h.Dyn[1], DrumDynamics.SnareAccent, DrumDynamics.SnareGhost); }

                bool y = h.Lanes[(int)Src.Yellow], b = h.Lanes[(int)Src.Blue], l4 = h.Lanes[4], l5 = h.Lanes[5];
                switch (mode)
                {
                    case Mode.FiveLane:
                        // 5-lane: R Y(cym) B(tom) O(cym) G(tom)
                        if (y) { n.Lanes |= DrumLanes.YellowCymbal; ApplyDyn(n, h.Dyn[2], DrumDynamics.YellowAccent, DrumDynamics.YellowGhost); }
                        if (b) { n.Lanes |= DrumLanes.BluePad; ApplyDyn(n, h.Dyn[3], DrumDynamics.BlueAccent, DrumDynamics.BlueGhost); }
                        if (l5) { n.Lanes |= DrumLanes.GreenPad; ApplyDyn(n, h.Dyn[5], DrumDynamics.GreenAccent, DrumDynamics.GreenGhost); }
                        if (l4)
                        {
                            // Orange cymbal -> green cymbal, unless a green cymbal can't coexist
                            // with what is already there; then fall back to blue cymbal.
                            if (l5 && !b) n.Lanes |= DrumLanes.BlueCymbal;
                            else n.Lanes |= DrumLanes.GreenCymbal;
                            ApplyDyn(n, h.Dyn[4], DrumDynamics.GreenAccent, DrumDynamics.GreenGhost);
                        }
                        break;

                    case Mode.FourLanePro:
                        if (y) n.Lanes |= IsCym(cymbalsDefault, h.YellowTom, h.YellowCym) ? DrumLanes.YellowCymbal : DrumLanes.YellowPad;
                        if (b) n.Lanes |= IsCym(cymbalsDefault, h.BlueTom, h.BlueCym) ? DrumLanes.BlueCymbal : DrumLanes.BluePad;
                        if (l4) n.Lanes |= IsCym(cymbalsDefault, h.GreenTom, h.GreenCym) ? DrumLanes.GreenCymbal : DrumLanes.GreenPad;
                        if (y) ApplyDyn(n, h.Dyn[2], DrumDynamics.YellowAccent, DrumDynamics.YellowGhost);
                        if (b) ApplyDyn(n, h.Dyn[3], DrumDynamics.BlueAccent, DrumDynamics.BlueGhost);
                        if (l4) ApplyDyn(n, h.Dyn[4], DrumDynamics.GreenAccent, DrumDynamics.GreenGhost);
                        break;

                    default: // plain 4-lane: everything is a pad
                        if (y) { n.Lanes |= DrumLanes.YellowPad; ApplyDyn(n, h.Dyn[2], DrumDynamics.YellowAccent, DrumDynamics.YellowGhost); }
                        if (b) { n.Lanes |= DrumLanes.BluePad; ApplyDyn(n, h.Dyn[3], DrumDynamics.BlueAccent, DrumDynamics.BlueGhost); }
                        if (l4) { n.Lanes |= DrumLanes.GreenPad; ApplyDyn(n, h.Dyn[4], DrumDynamics.GreenAccent, DrumDynamics.GreenGhost); }
                        break;
                }
                if (h.Flam) n.Flags |= DrumNoteFlags.Flam;
                if (n.Lanes != DrumLanes.None) list.Add(n);
            }
            return list;
        }

        private static bool IsCym(bool cymbalsDefault, bool tomMarker, bool cymMarker)
            => cymbalsDefault ? !tomMarker : cymMarker;

        private static void ApplyDyn(DrumNote n, sbyte d, DrumDynamics accent, DrumDynamics ghost)
        {
            if (d > 0) n.Dynamics |= accent;
            else if (d < 0) n.Dynamics |= ghost;
        }
    }
}
