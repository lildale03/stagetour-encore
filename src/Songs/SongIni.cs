using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Encore.Songs
{
    /// Reads Clone Hero / Phase Shift song.ini files ([song] or [Song] section).
    public sealed class SongIni
    {
        private readonly Dictionary<string, string> _values =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static SongIni Load(string path)
        {
            var ini = new SongIni();
            if (!File.Exists(path)) return ini;
            bool inSong = false;
            foreach (var raw in File.ReadAllLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#") || line.StartsWith("//")) continue;
                if (line.StartsWith("["))
                {
                    inSong = line.Equals("[song]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                if (!inSong) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                ini._values[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            return ini;
        }

        public void Set(string key, string value) => _values[key] = value;

        public string Get(string key, string def = "")
        {
            return _values.TryGetValue(key, out var v) && v.Length > 0 ? StripTags(v) : def;
        }

        public bool Has(string key) => _values.ContainsKey(key) && _values[key].Length > 0;

        public int GetInt(string key, int def)
        {
            return _values.TryGetValue(key, out var v) &&
                   int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : def;
        }

        public long GetLong(string key, long def)
        {
            return _values.TryGetValue(key, out var v) &&
                   long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : def;
        }

        public bool GetBool(string key, bool def)
        {
            if (!_values.TryGetValue(key, out var v)) return def;
            v = v.Trim().ToLowerInvariant();
            if (v == "1" || v == "true" || v == "yes") return true;
            if (v == "0" || v == "false" || v == "no") return false;
            return def;
        }

        /// Removes Clone Hero rich-text tags like &lt;color=#fff&gt; and &lt;b&gt;.
        public static string StripTags(string s)
        {
            if (s.IndexOf('<') < 0) return s;
            var sb = new System.Text.StringBuilder(s.Length);
            int depth = 0;
            foreach (char c in s)
            {
                if (c == '<') { depth++; continue; }
                if (c == '>' && depth > 0) { depth--; continue; }
                if (depth == 0) sb.Append(c);
            }
            return sb.ToString().Trim();
        }
    }
}
