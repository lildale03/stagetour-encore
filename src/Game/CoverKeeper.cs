using System;
using UnityEngine;
using MusicLibraryUI = RebirthClient.Menu.MusicLibrary.MusicLibrary;

namespace Encore.Game
{
    /// Keeps a custom song's album art on the music library's cover while that song is
    /// selected. The game's async cover loader can't read custom songs and would otherwise
    /// leave the default (or a faded-out) cover after its fade animation finishes.
    internal static class CoverKeeper
    {
        private static MusicLibraryUI _library;
        private static Texture2D _texture;
        private static bool _failed;

        private static int _diagFrames;

        public static void Set(MusicLibraryUI library, Texture2D texture)
        {
            _library = library;
            _texture = texture;
            _diagFrames = 0;
            if (texture == null) Plugin.Log.LogInfo("[diag] cover: custom song has no album art loaded");
            Apply();
        }

        public static void Clear()
        {
            _library = null;
            _texture = null;
        }

        public static void Tick()
        {
            if (_library != null && !_failed) Apply();
        }

        private static void Apply()
        {
            try
            {
                if (_library == null || _library.WasCollected || !_library.isActiveAndEnabled) return;
                var cover = _library._albumCover;
                if (cover == null) return;
                Texture want = _texture != null ? _texture : _library._defaultAlbumCover;
                if (want == null) return;
                if (cover.texture == null || cover.texture.Pointer != want.Pointer) cover.texture = want;
                // The game tints the cover black while it loads art and fades it to white when
                // the art arrives. Its loader never finishes for custom songs, so set white here.
                var c = cover.color;
                if (c.r < 1f || c.g < 1f || c.b < 1f || c.a < 1f) cover.color = Color.white;
                var pc = cover.primaryColor;
                if (pc.a < 1f) { pc.a = 1f; cover.primaryColor = pc; }

                if (_diagFrames > 0 && --_diagFrames % 30 == 0)
                {
                    var t = cover.texture;
                    var cg = cover.GetComponentInParent<CanvasGroup>();
                    Plugin.Log.LogInfo($"[diag] cover: active={cover.isActiveAndEnabled} tex={(t == null ? "null" : $"{t.name} {t.width}x{t.height}")} " +
                                       $"color={cover.color} primary={cover.primaryColor} canvasGroupAlpha={(cg == null ? "n/a" : cg.alpha.ToString("F2"))} mat={(cover.material == null ? "null" : cover.material.name)}");
                }
            }
            catch (Exception e)
            {
                _failed = true;
                Plugin.Log.LogWarning($"Album cover: {e.Message}");
            }
        }
    }
}
