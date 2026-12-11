using System;
using Encore.Songs;
using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;

namespace Encore.Game
{
    /// Small on-screen status line while custom songs are being scanned and added.
    internal static class Overlay
    {
        private static GameObject _root;
        private static TextMeshProUGUI _text;
        private static bool _failed;
        private static float _hideAt = -1;
        private static bool _offNoticeShown;

        public static void Tick()
        {
            if (_failed || !Plugin.CfgOverlay.Value) return;
            var phase = SongLibrary.Phase;
            try
            {
                if (phase == SongLibrary.LoadPhase.Idle) return;
                if (phase == SongLibrary.LoadPhase.Done)
                {
                    // Off at launch there's no scan to report, so say why no songs appear.
                    bool off = !Plugin.CfgLoadCustomSongs.Value;
                    if (_root == null && off && !_offNoticeShown) Create();
                    if (_root == null) return;
                    if (_hideAt < 0)
                    {
                        _offNoticeShown = true;
                        _hideAt = Time.realtimeSinceStartup + (off ? 6f : 3f);
                        _text.text = off
                            ? $"Encore: custom songs off ({Plugin.CfgMenuKey.Value}, then 0 to turn on)"
                            : $"Encore: {SongLibrary.All.Count} custom songs added";
                    }
                    else if (Time.realtimeSinceStartup >= _hideAt)
                    {
                        UnityEngine.Object.Destroy(_root);
                        _root = null;
                        _text = null;
                        _hideAt = -1;
                    }
                    return;
                }

                _hideAt = -1;
                if (_root == null) Create();
                int done = SongLibrary.Done, total = SongLibrary.Total;
                _text.text = phase switch
                {
                    SongLibrary.LoadPhase.Scanning => $"Encore: finding custom songs... {total}",
                    SongLibrary.LoadPhase.Reading => $"Encore: reading custom songs {done} / {total}",
                    _ => $"Encore: loading custom song {done} / {total}",
                };
            }
            catch (Exception e)
            {
                _failed = true;
                Plugin.Log.LogWarning($"Loading overlay disabled: {e.Message}");
            }
        }

        private static void Create()
        {
            _root = new GameObject("EncoreOverlay");
            UnityEngine.Object.DontDestroyOnLoad(_root);
            var canvas = _root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;

            var go = new GameObject("EncoreOverlayText");
            go.transform.SetParent(_root.transform, false);
            _text = go.AddComponent<TextMeshProUGUI>();
            if (_text.font == null)
            {
                var fonts = Resources.FindObjectsOfTypeAll(Il2CppType.Of<TMP_FontAsset>());
                if (fonts != null && fonts.Length > 0) _text.font = fonts[0].Cast<TMP_FontAsset>();
            }
            _text.fontSize = 26;
            _text.color = Color.white;
            _text.alignment = TextAlignmentOptions.BottomRight;
            _text.raycastTarget = false;

            var rt = _text.rectTransform;
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0f);
            rt.anchoredPosition = new Vector2(-40f, 30f);
            rt.sizeDelta = new Vector2(-80f, 50f);
        }
    }
}
