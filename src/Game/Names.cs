using System;
using System.Collections.Generic;
using RebirthCommon.Song;

namespace Encore.Game
{
    /// Clone Hero libraries spell the same genre/artist/album many ways ("Alternative Rock",
    /// "alternative rock "). The game groups these by a normalized key and crashes when two
    /// spellings share a key, so every name is mapped to one canonical spelling per key,
    /// preferring the spelling the official songs use.
    internal static class Names
    {
        private static readonly Dictionary<string, string> Genres = new Dictionary<string, string>();
        private static readonly Dictionary<string, string> Artists = new Dictionary<string, string>();
        private static readonly Dictionary<string, string> Albums = new Dictionary<string, string>();

        private static string Key(string s)
        {
            try { return StringGroup.ToSearchString(s) ?? s.ToLowerInvariant(); }
            catch { return s.ToLowerInvariant(); }
        }

        private static string Canon(Dictionary<string, string> map, string s)
        {
            s = Clean(s);
            if (s.Length == 0) return s;
            string k = Key(s);
            if (map.TryGetValue(k, out var existing)) return existing;
            map[k] = s;
            return s;
        }

        private static string Clean(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            return string.Join(" ", s.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
        }

        public static void Seed(SongEntry official)
        {
            try
            {
                var info = official.Song;
                if (info.Genre != null) foreach (var g in info.Genre) Canon(Genres, g);
                if (info.SubGenre != null) foreach (var g in info.SubGenre) Canon(Genres, g);
                if (info.Artist != null) foreach (var a in info.Artist) Canon(Artists, a.Original);
                if (info.Album != null) Canon(Albums, info.Album.Original);
            }
            catch { }
        }

        public static string Genre(string s) => Canon(Genres, s);
        public static string Artist(string s) => Canon(Artists, s);
        public static string Album(string s) => Canon(Albums, s);
    }
}
