using System;
using Encore.Songs;
using RebirthCommon.Info;
using RebirthCommon.Parsing;

namespace Encore.Game
{
    /// Builds simple lip-sync data from the vocal chart so the on-stage singer mouths the
    /// lyrics. The game's lip-sync controller also expects at least one entry: an empty list
    /// made it throw an error every frame.
    internal static class LipSync
    {
        public static LipSyncData Build(CustomSong song)
        {
            var data = new LipSyncData();
            if (data.Visemes == null) data.Visemes = new Il2CppSystem.Collections.Generic.List<LipSyncViseme>();
            try
            {
                var chart = song?.LoadChart();
                if (chart != null && !chart.Vocals.IsEmpty)
                {
                    var tm = chart.Tempo;
                    foreach (var n in chart.Vocals.Notes)
                    {
                        string word = ChartBuilder.CleanLyric(n.Lyric) ?? "";
                        Add(data, tm.ToMicros(n.Tick), VowelOf(word, n.Talkie), 1f, word);
                        Add(data, tm.ToMicros(n.EndTick), Viseme.Mbp, 0.3f, "");
                    }
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Lip sync: {e.Message}"); }

            if (data.Visemes.Count == 0) Add(data, 0, Viseme.Mbp, 0f, "");
            return data;
        }

        private static void Add(LipSyncData data, long us, Viseme v, float weight, string word)
        {
            var e = new LipSyncViseme();
            e.Position = Microseconds.FromMicroseconds(us);
            e.Viseme = new Il2CppSystem.Nullable<Viseme>(v);
            e.Weight = weight;
            e.OriginalWord = word;
            data.Visemes.Add(e);
        }

        private static Viseme VowelOf(string word, bool talkie)
        {
            foreach (char ch in word.ToLowerInvariant())
            {
                switch (ch)
                {
                    case 'a': return Viseme.Ahh;
                    case 'e': return Viseme.Eh;
                    case 'i': case 'y': return Viseme.Iee;
                    case 'o': return Viseme.Ohh;
                    case 'u': return Viseme.Uuu;
                }
            }
            return talkie ? Viseme.Schwa : Viseme.Ahh;
        }
    }
}
