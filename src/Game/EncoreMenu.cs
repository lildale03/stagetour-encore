using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using Encore.Songs;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using RebirthClient.Common;
using RebirthCommon.Song;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using MusicLibraryUI = RebirthClient.Menu.MusicLibrary.MusicLibrary;

namespace Encore.Game
{
    /// In-game Encore panel. F8 (configurable) shows/hides it; number keys pick an item.
    /// Number keys are used so the game's own menus underneath don't react.
    internal static class EncoreMenu
    {
        private sealed class Item
        {
            public string Label;
            public Func<string> Value;   // null = action
            public Action Run;
        }

        private static GameObject _root;
        private static TextMeshProUGUI _text;
        private static bool _open, _failed;
        private static string _status = "";
        private static float _statusUntil;
        private static bool _refreshPending;
        private static readonly List<Item> Items = new List<Item>();

        internal static MusicLibraryUI LastLibrary;

        private static void BuildItems()
        {
            if (Items.Count > 0) return;
            Items.Add(new Item { Label = "Refresh custom song list", Run = StartRefresh });
            Items.Add(Toggle("Miss note sounds", Plugin.CfgMuteMissSounds, invert: true));
            Items.Add(Toggle("Always show lyrics (when nobody sings)", Plugin.CfgAlwaysShowLyrics));
            Items.Add(new Item { Label = "Move / resize lyrics", Run = () => { _open = false; LyricsOverlay.StartAdjust(); } });
            Items.Add(Toggle("Song previews in the music library", Plugin.CfgPreview));
            Items.Add(Toggle("Loading progress text", Plugin.CfgOverlay));
            Items.Add(Toggle("\"Custom Songs\" genre tag (applies on refresh)", Plugin.CfgCustomGenre));
            Items.Add(Toggle("Import vocals (applies on next song load)", Plugin.CfgVocals));
            Items.Add(Toggle("Block online score upload for custom songs", Plugin.CfgBlockOnline));
            Items.Add(new Item
            {
                Label = "Custom songs (turn off for the campaign)",
                Value = () => Plugin.CfgLoadCustomSongs.Value ? "<color=#7CFC00>ON</color>" : "<color=#FF6666>OFF</color>",
                Run = ToggleCustomSongs,
            });
        }

        private static Item Toggle(string label, ConfigEntry<bool> cfg, bool invert = false) => new Item
        {
            Label = label,
            Value = () => (cfg.Value ^ invert) ? "<color=#7CFC00>ON</color>" : "<color=#FF6666>OFF</color>",
            Run = () => { cfg.Value = !cfg.Value; },
        };

        public static void Tick()
        {
            if (_failed) return;
            try
            {
                var kb = Keyboard.current;
                if (kb == null) return;
                BuildItems();

                if (LyricsOverlay.Adjusting) return;
                if (KeyPressed(kb, Plugin.CfgMenuKey.Value)) { _open = !_open; Render(); }

                if (_open)
                {
                    for (int i = 0; i < Items.Count && i < 10; i++)
                        if (DigitPressed(kb, KeyNumber(i))) { Items[i].Run(); Render(); }
                }

                if (_refreshPending && !SongLibrary.IsBusy && Patch_SongContainer_SortEntries.Official != null) FinishRefresh();
                if (_open && _status.Length > 0 && Time.realtimeSinceStartup > _statusUntil) { _status = ""; Render(); }
            }
            catch (Exception e)
            {
                _failed = true;
                Plugin.Log.LogWarning($"Encore menu disabled: {e.Message}");
            }
        }

        internal static bool KeyPressed(Keyboard kb, string name)
        {
            switch ((name ?? "F8").ToUpperInvariant())
            {
                case "F6": return kb.f6Key.wasPressedThisFrame;
                case "F7": return kb.f7Key.wasPressedThisFrame;
                case "F9": return kb.f9Key.wasPressedThisFrame;
                case "F10": return kb.f10Key.wasPressedThisFrame;
                case "F11": return kb.f11Key.wasPressedThisFrame;
                default: return kb.f8Key.wasPressedThisFrame;
            }
        }

        // Items are numbered 1-9, then 0 for the tenth.
        private static int KeyNumber(int index) => (index + 1) % 10;

        private static bool DigitPressed(Keyboard kb, int n)
        {
            switch (n)
            {
                case 0: return kb.digit0Key.wasPressedThisFrame || kb.numpad0Key.wasPressedThisFrame;
                case 1: return kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame;
                case 2: return kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame;
                case 3: return kb.digit3Key.wasPressedThisFrame || kb.numpad3Key.wasPressedThisFrame;
                case 4: return kb.digit4Key.wasPressedThisFrame || kb.numpad4Key.wasPressedThisFrame;
                case 5: return kb.digit5Key.wasPressedThisFrame || kb.numpad5Key.wasPressedThisFrame;
                case 6: return kb.digit6Key.wasPressedThisFrame || kb.numpad6Key.wasPressedThisFrame;
                case 7: return kb.digit7Key.wasPressedThisFrame || kb.numpad7Key.wasPressedThisFrame;
                case 8: return kb.digit8Key.wasPressedThisFrame || kb.numpad8Key.wasPressedThisFrame;
                case 9: return kb.digit9Key.wasPressedThisFrame || kb.numpad9Key.wasPressedThisFrame;
                default: return false;
            }
        }

        // ------------------------------------------------------------------ refresh

        private static void StartRefresh()
        {
            if (SongLibrary.IsBusy) { SetStatus("A scan is already running..."); return; }
            if (Patch_SongContainer_SortEntries.Official == null) { SetStatus("Song list not loaded yet."); return; }
            Preview.Stop("refreshing song list");
            SongLibrary.Rescan();
            _refreshPending = true;
            SetStatus("Scanning song folders...", 999);
        }

        private static void ToggleCustomSongs()
        {
            bool on = !Plugin.CfgLoadCustomSongs.Value;
            // Turning off never needs a scan, so it works during one.
            if (on && SongLibrary.IsBusy) { SetStatus("A scan is already running..."); return; }
            Plugin.CfgLoadCustomSongs.Value = on;
            Preview.Stop("custom songs toggled");

            // Off at launch means nothing was scanned yet.
            if (on && SongLibrary.All.Count == 0)
            {
                SongLibrary.Rescan();
                _refreshPending = true;
                SetStatus("Scanning song folders...", 999);
                return;
            }
            if (SongLibrary.IsBusy || Patch_SongContainer_SortEntries.Official == null)
            {
                _refreshPending = true;
                SetStatus(on ? "Custom songs on." : "Custom songs off.");
                return;
            }
            RebuildSongList();
        }

        private static void FinishRefresh()
        {
            _refreshPending = false;
            RebuildSongList();
        }

        /// Rebuilds the song list; the list hook adds custom songs unless they're off.
        private static void RebuildSongList()
        {
            try
            {
                var official = Patch_SongContainer_SortEntries.Official;
                var container = SongContainer.SortEntries(
                    new Il2CppReferenceArray<SongEntry>(official.ToArray()),
                    Patch_SongContainer_SortEntries.Hidden,
                    Patch_SongContainer_SortEntries.ResetGenres());
                var mgr = GlobalVariables.Songs;
                mgr.Cache = container;
                if (Plugin.CfgLoadCustomSongs.Value) FakeNodes.EnsureRegistered();
                else FakeNodes.Unregister();

                var lib = LastLibrary;
                if (lib != null && !lib.WasCollected && lib.isActiveAndEnabled) lib.RefreshSongList();

                string summary = Plugin.CfgLoadCustomSongs.Value ? $"{SongLibrary.All.Count} custom songs" : "custom songs off";
                SetStatus($"Song list refreshed: {summary}.");
                Plugin.Log.LogInfo($"Song list refreshed in game ({summary}).");
            }
            catch (Exception e)
            {
                SetStatus("Refresh failed (see log).");
                Plugin.Log.LogError($"Refresh failed: {e}");
            }
        }

        private static void SetStatus(string s, float seconds = 4f)
        {
            _status = s;
            _statusUntil = Time.realtimeSinceStartup + seconds;
            Render();
        }

        // ------------------------------------------------------------------ drawing

        private static void Render()
        {
            if (!_open)
            {
                if (_root != null) _root.SetActive(false);
                return;
            }
            if (_root == null) Create();
            _root.SetActive(true);

            var sb = new System.Text.StringBuilder();
            sb.AppendLine("<b><size=120%>ENCORE</size></b>   <alpha=#88>custom songs for Stage Tour<alpha=#FF>");
            sb.AppendLine();
            for (int i = 0; i < Items.Count; i++)
            {
                var it = Items[i];
                sb.Append($"<color=#FFD54A>[{KeyNumber(i)}]</color>  {it.Label}");
                if (it.Value != null) sb.Append($"   {it.Value()}");
                sb.AppendLine();
            }
            sb.AppendLine();
            if (_status.Length > 0) sb.AppendLine($"<color=#9FD8FF>{_status}</color>");
            string loaded = Plugin.CfgLoadCustomSongs.Value ? $"{SongLibrary.All.Count} custom songs loaded" : "Custom songs off";
            sb.Append($"<alpha=#88>{loaded}  ·  press {Plugin.CfgMenuKey.Value} to close<alpha=#FF>");
            _text.text = sb.ToString();
        }

        private static void Create()
        {
            _root = new GameObject("EncoreMenu");
            UnityEngine.Object.DontDestroyOnLoad(_root);
            var canvas = _root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32001;

            var bg = new GameObject("EncoreMenuBackground");
            bg.transform.SetParent(_root.transform, false);
            var img = bg.AddComponent<UnityEngine.UI.Image>();
            img.color = new Color(0f, 0f, 0f, 0.82f);
            img.raycastTarget = false;
            var brt = img.rectTransform;
            brt.anchorMin = new Vector2(0.5f, 0.5f);
            brt.anchorMax = new Vector2(0.5f, 0.5f);
            brt.sizeDelta = new Vector2(900f, 560f);

            var go = new GameObject("EncoreMenuText");
            go.transform.SetParent(bg.transform, false);
            _text = go.AddComponent<TextMeshProUGUI>();
            if (_text.font == null)
            {
                var fonts = Resources.FindObjectsOfTypeAll(Il2CppType.Of<TMP_FontAsset>());
                if (fonts != null && fonts.Length > 0) _text.font = fonts[0].Cast<TMP_FontAsset>();
            }
            _text.fontSize = 28;
            _text.color = Color.white;
            _text.alignment = TextAlignmentOptions.TopLeft;
            _text.raycastTarget = false;
            var rt = _text.rectTransform;
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.offsetMin = new Vector2(40f, 30f);
            rt.offsetMax = new Vector2(-40f, -30f);
        }
    }
}
