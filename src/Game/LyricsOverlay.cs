using System;
using System.Collections.Generic;
using System.Text;
using Il2CppInterop.Runtime;
using RebirthClient.Gameplay;
using TMPro;
using UnityEngine;

namespace Encore.Game
{
    /// "Always show lyrics": a karaoke line at the top of the screen when nobody is
    /// singing. Reads the lyrics and phrases from the chart the game is playing, so it
    /// works for official and custom songs alike.
    internal static unsafe class LyricsOverlay
    {
        private sealed class Line
        {
            public long Start, End;
            public readonly List<(long us, string text, bool join)> Syllables = new List<(long, string, bool)>();
        }

        private static GameplayManager _gm;
        private static IntPtr _chartPtr;
        private static readonly List<Line> Lines = new List<Line>();
        private static float _nextSearch;
        private static bool _failed;

        private static GameObject _root;
        private static TextMeshProUGUI _text;
        private static string _shown = "";

        private const string Sung = "#4FC3F7";
        private const long ShowAheadUs = 2_500_000;

        /// Called from GameplayManager hooks so we don't have to search for it.
        public static void SetManager(GameplayManager gm)
        {
            if (gm != null) _gm = gm;
        }

        public static void Tick()
        {
            if (_failed) return;
            try
            {
                if (!Plugin.CfgAlwaysShowLyrics.Value) { Hide(); return; }
                if (!FindManager()) { Reset(); return; }
                if (_gm.SingingPlayers > 0) { Hide(); return; }

                var chart = _gm.Chart;
                IntPtr cp = chart == null ? IntPtr.Zero : chart.Pointer;
                if (cp == IntPtr.Zero) { Hide(); return; }
                if (cp != _chartPtr)
                {
                    _chartPtr = cp;
                    Load(cp);
                }
                if (Lines.Count == 0) { Hide(); return; }

                Show(Render(_gm.SongTime._Value_k__BackingField));
            }
            catch (Exception e)
            {
                _failed = true;
                Hide();
                Plugin.Log.LogWarning($"Lyrics overlay disabled: {e.Message}");
            }
        }

        private static bool FindManager()
        {
            if (!(_gm is null) && !_gm.WasCollected && _gm != null) return true;
            _gm = null;
            if (Time.realtimeSinceStartup < _nextSearch) return false;
            _nextSearch = Time.realtimeSinceStartup + 2f;
            var found = Resources.FindObjectsOfTypeAll(Il2CppType.Of<GameplayManager>());
            if (found == null) return false;
            foreach (var o in found)
            {
                var gm = o.TryCast<GameplayManager>();
                if (gm != null && gm.isActiveAndEnabled) { _gm = gm; return true; }
            }
            return false;
        }

        private static void Reset()
        {
            _chartPtr = IntPtr.Zero;
            Lines.Clear();
            Hide();
        }

        // ------------------------------------------------------------ reading the chart

        private static void Load(IntPtr chart)
        {
            Lines.Clear();
            var track = Raw.GetRef(chart, "<LeadVocals>k__BackingField");
            if (track == IntPtr.Zero) return;
            var parts = Raw.GetRef(track, "_parts");
            if (Raw.ArrayLength(parts) < 1) return;
            var part = Raw.ArrayRef(parts, 0);
            if (part == IntPtr.Zero) return;

            var syllables = ReadLyrics(Raw.GetRef(part, "<Lyrics>k__BackingField"));
            if (syllables.Count == 0) return;

            // Phrases: (start µs, end µs, type); type 2 = percussion, no lyrics.
            var phrases = new List<(long start, long end)>();
            var list = Raw.GetRef(track, "<VocalPhrases_1>k__BackingField");
            if (list != IntPtr.Zero)
            {
                int count = Raw.GetValue<int>(list, "<Count>k__BackingField");
                if (count > 0)
                {
                    int stride = Raw.CallValue<int>(list, "get_CountInBytes") / count;
                    var data = (byte*)Raw.GetValue<IntPtr>(list, "<Data>k__BackingField");
                    for (int i = 0; i < count && data != null && stride >= 20; i++)
                    {
                        byte* p = data + i * stride;
                        if (*(int*)(p + 16) == 2) continue;
                        phrases.Add((*(long*)p, *(long*)(p + 8)));
                    }
                }
            }
            phrases.Sort((a, b) => a.start.CompareTo(b.start));

            if (phrases.Count > 0)
            {
                int s = 0;
                foreach (var (start, end) in phrases)
                {
                    var line = new Line { Start = start, End = end };
                    while (s < syllables.Count && syllables[s].us < start) s++;
                    while (s < syllables.Count && syllables[s].us < end) line.Syllables.Add(syllables[s++]);
                    if (line.Syllables.Count > 0) Lines.Add(line);
                }
            }
            if (Lines.Count == 0) GroupByGaps(syllables);
            Plugin.Log.LogInfo($"Lyrics overlay: {syllables.Count} syllables in {Lines.Count} lines.");
        }

        private static List<(long us, string text, bool join)> ReadLyrics(IntPtr lyrics)
        {
            var result = new List<(long, string, bool)>();
            if (lyrics == IntPtr.Zero) return result;
            int count = Raw.CallValue<int>(lyrics, "get_Count");
            var arr = Raw.GetRef(lyrics, "_buffer");
            if (arr == IntPtr.Zero) return result;
            int len = Raw.ArrayLength(arr);
            for (int i = 0; i < count && i < len; i++)
            {
                byte* e = (byte*)arr + 4 * IntPtr.Size + i * 16;
                string text = IL2CPP.Il2CppStringToManaged(*(IntPtr*)(e + 8));
                if (string.IsNullOrWhiteSpace(text)) continue;
                text = text.Trim();
                bool join = text.EndsWith("-");
                if (join) text = text.TrimEnd('-');
                text = text.Replace("$", "").Replace("#", "").Replace("^", "").Replace("§", " ").Replace("=", "-");
                if (text.StartsWith("+")) continue;
                result.Add((*(long*)e, text, join));
            }
            result.Sort((a, b) => a.Item1.CompareTo(b.Item1));
            return result;
        }

        /// Charts without phrase markers: split where the singer pauses.
        private static void GroupByGaps(List<(long us, string text, bool join)> syllables)
        {
            Line line = null;
            for (int i = 0; i < syllables.Count; i++)
            {
                var s = syllables[i];
                bool newLine = line == null || s.us - line.End > 1_200_000 || (line.Syllables.Count >= 10 && !line.Syllables[^1].join);
                if (newLine)
                {
                    line = new Line { Start = s.us };
                    Lines.Add(line);
                }
                line.Syllables.Add(s);
                line.End = s.us + 400_000;
            }
        }

        // ------------------------------------------------------------ display

        private static string Render(long now)
        {
            int idx = Lines.FindIndex(l => l.End > now);
            if (idx < 0) return "";
            var cur = Lines[idx];
            if (cur.Start - now > ShowAheadUs) return "";

            var sb = new StringBuilder();
            sb.Append("<mark=#00000099 padding=\"24,24,8,8\">");
            AppendLine(sb, cur, now);
            sb.Append("</mark>");
            if (idx + 1 < Lines.Count && Lines[idx + 1].Start - cur.End < ShowAheadUs * 2)
            {
                sb.Append("\n<size=75%><alpha=#99><mark=#00000066 padding=\"18,18,6,6\">");
                AppendLine(sb, Lines[idx + 1], long.MinValue);
                sb.Append("</mark></alpha></size>");
            }
            return sb.ToString();
        }

        private static void AppendLine(StringBuilder sb, Line line, long now)
        {
            bool open = false;
            for (int i = 0; i < line.Syllables.Count; i++)
            {
                var s = line.Syllables[i];
                bool sung = s.us <= now;
                if (sung && !open) { sb.Append("<color=").Append(Sung).Append('>'); open = true; }
                if (!sung && open) { sb.Append("</color>"); open = false; }
                sb.Append(Escape(s.text));
                if (!s.join && i < line.Syllables.Count - 1) sb.Append(' ');
            }
            if (open) sb.Append("</color>");
        }

        private static string Escape(string s) => s.Replace("<", "<noparse><</noparse>");

        private static void Show(string text)
        {
            if (string.IsNullOrEmpty(text)) { Hide(); return; }
            if (_root == null) Create();
            if (!_root.activeSelf) _root.SetActive(true);
            if (text != _shown) { _text.text = text; _shown = text; }
        }

        private static void Hide()
        {
            if (_root != null && _root.activeSelf) _root.SetActive(false);
            _shown = "";
        }

        private static void Create()
        {
            _root = new GameObject("EncoreLyrics");
            UnityEngine.Object.DontDestroyOnLoad(_root);
            var canvas = _root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 31000;

            var go = new GameObject("EncoreLyricsText");
            go.transform.SetParent(_root.transform, false);
            _text = go.AddComponent<TextMeshProUGUI>();
            if (_text.font == null)
            {
                var fonts = Resources.FindObjectsOfTypeAll(Il2CppType.Of<TMP_FontAsset>());
                if (fonts != null && fonts.Length > 0) _text.font = fonts[0].Cast<TMP_FontAsset>();
            }
            _text.fontSize = 40;
            _text.color = Color.white;
            _text.alignment = TextAlignmentOptions.Top;
            _text.richText = true;
            _text.raycastTarget = false;

            var rt = _text.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -Plugin.CfgLyricsTopOffset.Value);
            rt.sizeDelta = new Vector2(-200f, 160f);
        }
    }
}
