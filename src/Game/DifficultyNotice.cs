using System.Collections.Generic;
using Encore.Songs;

namespace Encore.Game
{
    /// Short "which difficulties are really charted" text for the song info panel.
    internal static class DifficultyNotice
    {
        private static readonly string[] Names = { "Easy", "Medium", "Hard", "Expert" };

        /// Returns null when every part that exists has all four difficulties charted.
        public static string For(CustomSong song)
        {
            var m = song?.Meta;
            if (m == null) return null;
            var parts = new List<(string name, byte charted)>();
            if (m.GuitarDiffs != 0) parts.Add(("Guitar", m.ChartedGuitar));
            if (m.BassDiffs != 0) parts.Add(("Bass", m.ChartedBass));
            if (m.DrumDiffs != 0) parts.Add(("Drums", m.ChartedDrums));
            var incomplete = parts.FindAll(p => p.charted != 0b1111);
            if (incomplete.Count == 0) return null;

            string suffix = Plugin.CfgFillDifficulties.Value ? " (others auto-generated)" : " (others unavailable)";
            bool allSame = incomplete.Count == parts.Count && incomplete.TrueForAll(p => p.charted == incomplete[0].charted);
            if (allSame) return Describe(incomplete[0].charted) + suffix;

            var bits = new List<string>();
            foreach (var p in incomplete) bits.Add($"{p.name}: {Describe(p.charted)}");
            return string.Join(" \u00b7 ", bits) + suffix;
        }

        private static string Describe(byte charted)
        {
            var have = new List<string>();
            for (int d = 0; d < 4; d++) if ((charted & (1 << d)) != 0) have.Add(Names[d]);
            if (have.Count == 0) return "none";
            if (have.Count == 1) return have[0] + " only";
            return string.Join(", ", have.GetRange(0, have.Count - 1)) + " & " + have[have.Count - 1];
        }
    }
}
