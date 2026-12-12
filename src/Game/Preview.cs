using System;
using System.Threading.Tasks;
using Encore.Songs;
using UnityEngine;
using PreviewContext = RebirthClient.Menu.MusicLibrary.PreviewContext;
using SongAudio = RebirthClient.Common.Audio.SongAudio;

namespace Encore.Game
{
    /// Menu audio preview for custom songs. Mirrors the game's PreviewContext: waits the
    /// hover delay, plays from the preview start at preview volume and loops a window.
    /// Split stems are premixed on a background thread so scrolling never stalls.
    public static class Preview
    {
        private static volatile int _request;
        private static CustomSong _pending;
        private static float _startAfter;
        private static volatile int _preparedRequest = -1;

        private static SongAudio _audio;
        private static bool _playing;
        private static int _startMs, _endMs;

        private static float _readySince;
        private static bool _tickLogged;

        public static void Request(CustomSong song, float delaySeconds)
        {
            Stop("new request");
            Plugin.Log.LogInfo($"Preview requested: \"{song.Name}\" (delay {delaySeconds:F2}s)");
            int id = ++_request;
            _pending = song;
            _startAfter = Time.realtimeSinceStartup + Math.Max(0f, delaySeconds);
            int delayMs = (int)(Math.Max(0f, delaySeconds) * 1000);
            Task.Run(async () =>
            {
                // Wait out the hover delay first: if the player has already scrolled on,
                // don't spend seconds decoding stems nobody will hear.
                if (delayMs > 0) await Task.Delay(delayMs);
                if (id != _request) return;
                try { Premix.Prepare(song); }
                catch (Exception e) { Plugin.Log.LogWarning($"Preview premix: {e.Message}"); }
                if (id == _request) _preparedRequest = id;
            });
        }

        public static void Stop(string reason = null)
        {
            _request++;
            if (_pending != null && reason != null) Plugin.Log.LogInfo($"Preview cancelled before playing ({reason})");
            _pending = null;
            if (_audio == null) return;
            if (reason != null) Plugin.Log.LogInfo($"Preview stopped ({reason})");
            try { _audio.SetPlaying(false); _audio.Dispose(); }
            catch (Exception e) { Plugin.Log.LogWarning($"Preview stop: {e.Message}"); }
            _audio = null;
            _playing = false;
        }

        /// Called every frame from EncoreRunner.Update (main thread).
        public static void Tick()
        {
            if (!_tickLogged) { _tickLogged = true; Plugin.Log.LogInfo("Preview driver running."); }
            try
            {
                if (_pending != null && _preparedRequest == _request && Time.realtimeSinceStartup >= _startAfter)
                {
                    var song = _pending;
                    _pending = null;
                    _audio = CustomAudio.Create(song, 1f);
                    _audio.SetVolume((float)PreviewContext.PREVIEW_VOLUME);

                    int length = Math.Max(1, _audio.LengthMS);
                    int duration = PreviewContext.DEFAULT_PREVIEW_DURATION;
                    _startMs = song.PreviewStartMs > 0 ? (int)song.PreviewStartMs : Math.Min(PreviewContext.DEFAULT_START_TIME, length / 3);
                    if (_startMs >= length) _startMs = 0;
                    _endMs = Math.Min(length, _startMs + duration);
                    _playing = false;
                    _readySince = Time.realtimeSinceStartup;
                    Plugin.Log.LogInfo($"Preview audio created for \"{song.Name}\" ({_startMs / 1000.0:F1}s-{_endMs / 1000.0:F1}s)");
                }

                if (_audio == null) return;
                bool ready = false;
                try { ready = _audio.IsReady(); } catch { }
                if (!_playing && (ready || Time.realtimeSinceStartup - _readySince > 2f))
                {
                    Plugin.Log.LogInfo($"Preview playing (ready={ready})");
                    _audio.SetPositionMS(_startMs);
                    _audio.SetPlaying(true);
                    _playing = true;
                }
                else if (_playing && _audio.GetPositionMS() >= _endMs)
                {
                    _audio.SetPositionMS(_startMs);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Preview: {e.Message}");
                Stop();
            }
        }
    }

    /// Per-frame driver for the plugin (registered with BasePlugin.AddComponent).
    public class EncoreRunner : MonoBehaviour
    {
        public EncoreRunner(IntPtr ptr) : base(ptr) { }

        private void Update()
        {
            Overlay.Tick();
            Preview.Tick();
            CoverKeeper.Tick();
            EncoreMenu.Tick();
            LyricsOverlay.Tick();
        }
    }
}
