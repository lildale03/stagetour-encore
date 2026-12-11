using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Encore.Songs;
using FMODUnity;
using SongAudio = RebirthClient.Common.Audio.SongAudio;

namespace Encore.Game
{
    /// Plays a custom song's audio stems through the game's own song event, so speed,
    /// stem muting on misses, whammy and star-power effects keep working.
    public static unsafe class CustomAudio
    {
        private sealed class Session
        {
            public CustomSong Song;
            public IntPtr Core;
            public readonly ConcurrentDictionary<IntPtr, StemMixer> Mixers = new ConcurrentDictionary<IntPtr, StemMixer>();
        }

        private static readonly ConcurrentDictionary<IntPtr, Session> Sessions = new ConcurrentDictionary<IntPtr, Session>();
        private static readonly HashSet<string> LoggedNames = new HashSet<string>();

        // Native callbacks are plain delegates kept alive in static fields, so FMOD's
        // function pointers stay valid for the whole session.
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int EventCallbackFn(uint type, IntPtr instance, IntPtr parameters);
        private static readonly EventCallbackFn EventCallbackDelegate = EventCallback;
        private static readonly IntPtr EventCallbackPtr = Marshal.GetFunctionPointerForDelegate(EventCallbackDelegate);

        public static SongAudio Create(CustomSong song, float speed)
        {
            var studio = RuntimeManager.StudioSystem.handle;
            Fmod.Check(Fmod.FMOD_Studio_System_GetCoreSystem(studio, out var core), "GetCoreSystem");

            var desc = FindSongEvent(studio);
            if (desc == IntPtr.Zero) throw new InvalidOperationException("Could not find the game's song FMOD event (see log for candidates; set SongEventPath in the config).");
            Fmod.Check(Fmod.FMOD_Studio_EventDescription_CreateInstance(desc, out var inst), "CreateInstance");

            Premix.Prepare(song);
            Sessions[inst] = new Session { Song = song, Core = core };
            Fmod.Check(Fmod.FMOD_Studio_EventInstance_SetCallback(inst, EventCallbackPtr,
                Fmod.CB_CREATE_PROGRAMMER_SOUND | Fmod.CB_DESTROY_PROGRAMMER_SOUND |
                Fmod.CB_STARTING | Fmod.CB_STARTED | Fmod.CB_START_FAILED), "SetCallback");

            // The game's own loader starts the event paused; gameplay then unpauses it.
            // Starting it here is what makes FMOD request the stems.
            if (Plugin.CfgStartPaused.Value)
            {
                Fmod.Check(Fmod.FMOD_Studio_EventInstance_SetPaused(inst, 1), "SetPaused");
                Fmod.Check(Fmod.FMOD_Studio_EventInstance_Start(inst), "Start");
            }

            int lengthMs = (int)Math.Max(song.SongLengthMs, MeasureLengthMs(core, song));
            var eventInstance = new FMOD.Studio.EventInstance { handle = inst };
            var audio = new SongAudio(eventInstance, $"{song.Artist} - {song.Name}", lengthMs, speed);
            try { audio.ResetStemMuting(); } catch (Exception e) { Plugin.Log.LogWarning($"ResetStemMuting: {e.Message}"); }
            Plugin.Log.LogInfo($"Audio ready for \"{song.Name}\" ({song.Stems.Count} stems, {lengthMs / 1000.0:F1}s)");
            return audio;
        }

        private static IntPtr _songEventDesc;

        /// Finds the FMOD event the game uses for song playback:
        /// 1) SongEventPath from the config, 2) the GUID stored in SongAudio._songEvent,
        /// 3) a search of all loaded banks for an event named like "song".
        private static IntPtr FindSongEvent(IntPtr studio)
        {
            if (_songEventDesc != IntPtr.Zero) return _songEventDesc;

            string cfgPath = Plugin.CfgSongEventPath.Value?.Trim();
            if (!string.IsNullOrEmpty(cfgPath) &&
                Fmod.FMOD_Studio_System_GetEvent(studio, Fmod.Utf8Z(cfgPath), out var byPath) == Fmod.OK)
            {
                Plugin.Log.LogInfo($"Song event from config: {cfgPath}");
                return _songEventDesc = byPath;
            }

            try
            {
                var klass = Il2CppInterop.Runtime.Il2CppClassPointerStore<SongAudio>.NativeClassPtr;
                Il2CppInterop.Runtime.IL2CPP.il2cpp_runtime_class_init(klass);
                var field = Il2CppInterop.Runtime.IL2CPP.il2cpp_class_get_field_from_name(klass, "_songEvent");
                byte* buf = stackalloc byte[64];
                new Span<byte>(buf, 64).Clear();
                Il2CppInterop.Runtime.IL2CPP.il2cpp_field_static_get_value(field, buf);
                var guid = *(Guid*)buf; // EventReference starts with its FMOD.GUID
                Plugin.Log.LogInfo($"SongAudio._songEvent GUID = {guid}");
                if (guid != Guid.Empty && Fmod.FMOD_Studio_System_GetEventByID(studio, ref guid, out var byId) == Fmod.OK)
                    return _songEventDesc = byId;
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Reading SongAudio._songEvent failed: {e.Message}"); }

            // Search every loaded bank.
            var candidates = new List<(string path, IntPtr desc)>();
            Fmod.FMOD_Studio_System_GetBankCount(studio, out int bankCount);
            var banks = new IntPtr[Math.Max(bankCount, 1)];
            Fmod.FMOD_Studio_System_GetBankList(studio, banks, banks.Length, out bankCount);
            var pathBuf = new byte[512];
            for (int b = 0; b < bankCount; b++)
            {
                Fmod.FMOD_Studio_Bank_GetEventCount(banks[b], out int evCount);
                if (evCount <= 0) continue;
                var events = new IntPtr[evCount];
                Fmod.FMOD_Studio_Bank_GetEventList(banks[b], events, evCount, out evCount);
                for (int e = 0; e < evCount; e++)
                {
                    if (Fmod.FMOD_Studio_EventDescription_GetPath(events[e], pathBuf, pathBuf.Length, out int got) != Fmod.OK) continue;
                    string path = System.Text.Encoding.UTF8.GetString(pathBuf, 0, Math.Max(0, got - 1));
                    if (path.IndexOf("song", StringComparison.OrdinalIgnoreCase) >= 0) candidates.Add((path, events[e]));
                }
            }
            foreach (var c in candidates) Plugin.Log.LogInfo($"FMOD event candidate: {c.path}");

            var pick = candidates.FirstOrDefault(c => c.path.Split('/').Last().Equals("song", StringComparison.OrdinalIgnoreCase));
            if (pick.desc == IntPtr.Zero)
                pick = candidates.FirstOrDefault(c => c.path.Split('/').Last().IndexOf("song", StringComparison.OrdinalIgnoreCase) >= 0
                                                    && c.path.IndexOf("preview", StringComparison.OrdinalIgnoreCase) < 0);
            if (pick.desc != IntPtr.Zero) Plugin.Log.LogInfo($"Using song event: {pick.path}");
            return _songEventDesc = pick.desc;
        }

        private static uint MeasureLengthMs(IntPtr core, CustomSong song)
        {
            uint best = Premix.LengthMs(song);
            foreach (var file in song.Stems.Values.SelectMany(l => l))
            {
                if (file.EndsWith(".opus", StringComparison.OrdinalIgnoreCase)) continue;
                if (Fmod.FMOD_System_CreateSound(core, Fmod.Utf8Z(file), Fmod.MODE_CREATESTREAM | Fmod.MODE_OPENONLY | Fmod.MODE_ACCURATETIME, IntPtr.Zero, out var s) != Fmod.OK)
                    continue;
                if (Fmod.FMOD_Sound_GetLength(s, out var ms, Fmod.TIMEUNIT_MS) == Fmod.OK) best = Math.Max(best, ms);
                Fmod.FMOD_Sound_Release(s);
            }
            return best;
        }

        private static int EventCallback(uint type, IntPtr instance, IntPtr parameters)
        {
            try
            {
                if (!Sessions.TryGetValue(instance, out var session)) return Fmod.OK;
                if (type == Fmod.CB_STARTING || type == Fmod.CB_STARTED || type == Fmod.CB_START_FAILED)
                {
                    Plugin.Log.LogInfo($"Song event: {(type == Fmod.CB_STARTED ? "started" : type == Fmod.CB_STARTING ? "starting" : "START FAILED")}");
                    return Fmod.OK;
                }
                var props = (Fmod.ProgrammerSoundProperties*)parameters;

                if (type == Fmod.CB_CREATE_PROGRAMMER_SOUND)
                {
                    string name = Marshal.PtrToStringUTF8(props->name) ?? "";
                    Raw.EnsureAttached();
                    var stem = (Stem)(int)SongAudio.ProgrammerInstrumentToStem(name);
                    lock (LoggedNames)
                        if (LoggedNames.Add(name)) Plugin.Log.LogInfo($"Programmer instrument \"{name}\" -> {stem}");

                    props->sound = IntPtr.Zero;
                    props->subsoundIndex = -1;
                    if (session.Song.Stems.TryGetValue(stem, out var files) && files.Count > 0)
                    {
                        var mixer = Premix.Needs(files) ? Premix.CreateSound(session.Core, session.Song, stem) : null;
                        if (mixer == null)  // single file, or premix unavailable: stream the first file
                            mixer = StemMixer.Open(session.Core, new List<string> { files[0] });
                        if (mixer != null)
                        {
                            props->sound = mixer.Sound;
                            session.Mixers[mixer.Sound] = mixer;
                        }
                        Plugin.Log.LogInfo($"Stem {stem}: {files.Count} file(s) -> {(mixer != null ? "playing" : "FAILED")}");
                    }
                }
                else if (type == Fmod.CB_DESTROY_PROGRAMMER_SOUND)
                {
                    if (props->sound != IntPtr.Zero && session.Mixers.TryRemove(props->sound, out var mixer))
                        mixer.Dispose();
                    else if (props->sound != IntPtr.Zero)
                        Fmod.FMOD_Sound_Release(props->sound);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"FMOD callback: {e}");
            }
            return Fmod.OK;
        }

        public static void Forget(IntPtr instance) => Sessions.TryRemove(instance, out _);
    }

    /// One programmer sound. A single file is streamed directly; several files for the
    /// same stem (drums_1..4, vocals_1..2) are decoded and summed in a user-created sound.
    internal sealed unsafe class StemMixer : IDisposable
    {
        public IntPtr Sound;
        private IntPtr[] _sources = Array.Empty<IntPtr>();
        private int[] _srcChannels, _srcFormat, _srcBits;
        private int _channels;
        private byte[] _scratch = new byte[1 << 16];
        private GCHandle _self;

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int PcmReadFn(IntPtr sound, IntPtr data, uint datalen);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int PcmSetPosFn(IntPtr sound, int subsound, uint position, uint postype);
        private static readonly PcmReadFn PcmReadDelegate = PcmRead;
        private static readonly PcmSetPosFn PcmSetPosDelegate = PcmSetPos;
        private static readonly IntPtr PcmReadPtr = Marshal.GetFunctionPointerForDelegate(PcmReadDelegate);
        private static readonly IntPtr PcmSetPosPtr = Marshal.GetFunctionPointerForDelegate(PcmSetPosDelegate);

        public static StemMixer Open(IntPtr core, List<string> files)
        {
            var m = new StemMixer();
            if (files.Count == 1)
            {
                int r = Fmod.FMOD_System_CreateSound(core, Fmod.Utf8Z(files[0]),
                    Fmod.MODE_CREATESTREAM | Fmod.MODE_LOOP_OFF | Fmod.MODE_2D | Fmod.MODE_ACCURATETIME, IntPtr.Zero, out m.Sound);
                if (r != Fmod.OK) { Plugin.Log.LogWarning($"Could not open {files[0]} (FMOD {r})"); return null; }
                return m;
            }

            var srcs = new List<IntPtr>();
            var chans = new List<int>(); var fmts = new List<int>(); var bits = new List<int>();
            float rate = 0; uint maxLen = 0;
            foreach (var f in files)
            {
                if (Fmod.FMOD_System_CreateSound(core, Fmod.Utf8Z(f), Fmod.MODE_CREATESTREAM | Fmod.MODE_OPENONLY | Fmod.MODE_ACCURATETIME, IntPtr.Zero, out var s) != Fmod.OK)
                { Plugin.Log.LogWarning($"Could not open {f}"); continue; }
                Fmod.FMOD_Sound_GetFormat(s, out _, out var fmt, out var ch, out var b);
                Fmod.FMOD_Sound_GetDefaults(s, out var freq, out _);
                Fmod.FMOD_Sound_GetLength(s, out var len, Fmod.TIMEUNIT_PCM);
                if (rate == 0) rate = freq;
                else if (Math.Abs(freq - rate) > 1) Plugin.Log.LogWarning($"{f}: sample rate {freq} differs from {rate}; it will play at the wrong speed");
                srcs.Add(s); chans.Add(ch); fmts.Add(fmt); bits.Add(b);
                maxLen = Math.Max(maxLen, len);
            }
            if (srcs.Count == 0) return null;

            m._sources = srcs.ToArray();
            m._srcChannels = chans.ToArray(); m._srcFormat = fmts.ToArray(); m._srcBits = bits.ToArray();
            m._channels = Math.Min(2, chans.Max());
            m._self = GCHandle.Alloc(m);

            var ex = new Fmod.CreateSoundExInfo
            {
                cbsize = sizeof(Fmod.CreateSoundExInfo),
                numchannels = m._channels,
                defaultfrequency = (int)rate,
                format = Fmod.FORMAT_PCMFLOAT,
                length = maxLen * (uint)m._channels * 4,
                decodebuffersize = 4096,
                userdata = GCHandle.ToIntPtr(m._self),
            };
            ex.pcmreadcallback = PcmReadPtr;
            ex.pcmsetposcallback = PcmSetPosPtr;

            int res = Fmod.FMOD_System_CreateSound(core, null,
                Fmod.MODE_OPENUSER | Fmod.MODE_CREATESTREAM | Fmod.MODE_LOOP_OFF | Fmod.MODE_2D, ref ex, out m.Sound);
            if (res != Fmod.OK) { Plugin.Log.LogWarning($"Mixer sound failed (FMOD {res})"); m.Dispose(); return null; }
            return m;
        }

        private static StemMixer From(IntPtr sound)
        {
            Fmod.FMOD_Sound_GetUserData(sound, out var ud);
            return ud == IntPtr.Zero ? null : GCHandle.FromIntPtr(ud).Target as StemMixer;
        }

        private static int PcmRead(IntPtr sound, IntPtr data, uint datalen)
        {
            try { From(sound)?.Mix((float*)data, (int)(datalen / 4)); }
            catch { new Span<byte>((void*)data, (int)datalen).Clear(); }
            return Fmod.OK;
        }

        private static int PcmSetPos(IntPtr sound, int subsound, uint position, uint postype)
        {
            try { SeekAll(sound, position, postype); }
            catch { }
            return Fmod.OK;
        }

        private static void SeekAll(IntPtr sound, uint position, uint postype)
        {
            var m = From(sound);
            if (m == null) return;
            foreach (var s in m._sources)
            {
                uint pcm = position;
                if (postype == Fmod.TIMEUNIT_MS)
                {
                    Fmod.FMOD_Sound_GetDefaults(s, out var f, out _);
                    pcm = (uint)(position / 1000.0 * f);
                }
                else if (postype == Fmod.TIMEUNIT_PCMBYTES) pcm = position / (uint)(m._channels * 4);
                Fmod.FMOD_Sound_SeekData(s, pcm);
            }
        }

        private void Mix(float* outBuf, int samples)
        {
            int frames = samples / _channels;
            new Span<float>(outBuf, samples).Clear();
            for (int i = 0; i < _sources.Length; i++)
            {
                int ch = _srcChannels[i], bytesPerSample = _srcBits[i] / 8;
                int need = frames * ch * bytesPerSample;
                if (_scratch.Length < need) _scratch = new byte[need];
                uint read;
                fixed (byte* sc = _scratch)
                {
                    Fmod.FMOD_Sound_ReadData(_sources[i], sc, (uint)need, out read);
                    int gotFrames = (int)(read / (uint)(ch * bytesPerSample));
                    for (int f = 0; f < gotFrames; f++)
                    for (int c = 0; c < _channels; c++)
                    {
                        int sc_c = Math.Min(c, ch - 1);
                        outBuf[f * _channels + c] += Sample(sc, (f * ch + sc_c), _srcFormat[i]);
                    }
                }
            }
            for (int k = 0; k < samples; k++) outBuf[k] = Math.Clamp(outBuf[k], -1f, 1f);
        }

        internal static float SampleAt(byte* p, int index, int format) => Sample(p, index, format);
        internal static StemMixer Wrap(IntPtr sound) => new StemMixer { Sound = sound };

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float Sample(byte* p, int index, int format)
        {
            switch (format)
            {
                case Fmod.FORMAT_PCMFLOAT: return ((float*)p)[index];
                case Fmod.FORMAT_PCM16: return ((short*)p)[index] / 32768f;
                case Fmod.FORMAT_PCM8: return ((sbyte*)p)[index] / 128f;
                case Fmod.FORMAT_PCM32: return ((int*)p)[index] / 2147483648f;
                case Fmod.FORMAT_PCM24:
                    byte* b = p + index * 3;
                    int v = (b[0] << 8) | (b[1] << 16) | (b[2] << 24);
                    return (v >> 8) / 8388608f;
                default: return 0;
            }
        }

        public void Dispose()
        {
            if (Sound != IntPtr.Zero)
            {
                var snd = Sound;
                Fmod.FMOD_Sound_Release(snd);
                Sound = IntPtr.Zero;
                Premix.OnSoundReleased(snd);
            }
            foreach (var s in _sources) Fmod.FMOD_Sound_Release(s);
            _sources = Array.Empty<IntPtr>();
            if (_self.IsAllocated) _self.Free();
        }
    }

    /// Stems split over several files (drums_1..4, vocals_1..2) are decoded and summed
    /// into one 16-bit PCM buffer while the song loads, then played from memory.
    /// (Decoding inside FMOD's stream thread proved unreliable.)
    internal static unsafe class Premix
    {
        private sealed class Buffer
        {
            public IntPtr Data;
            public uint Bytes;
            public int Channels;
            public int Rate;
            public int Refs;        // live FMOD sounds pointing at Data
            public bool Orphaned;   // song no longer current; free when Refs hits 0
        }

        /// FMOD can stream a single .ogg/.mp3/.wav/.flac itself. Split stems have to be
        /// mixed, and .opus has to be decoded, because FMOD can't open it.
        public static bool Needs(List<string> files) =>
            files.Count > 1 || files.Exists(f => f.EndsWith(".opus", StringComparison.OrdinalIgnoreCase));

        private static readonly object _lock = new object();
        private static string _songId;
        // Buffers of the current song, plus older ones FMOD may still be playing from.
        private static readonly Dictionary<string, Dictionary<Stem, Buffer>> _songs = new Dictionary<string, Dictionary<Stem, Buffer>>();
        private static readonly Dictionary<IntPtr, Buffer> _bySound = new Dictionary<IntPtr, Buffer>();

        /// Thread-safe; may run on a background thread (menu preview).
        public static void Prepare(CustomSong song)
        {
            lock (_lock)
            {
                if (_songId == song.Id && _songs.ContainsKey(song.Id)) return;
                // Never free memory FMOD might still read: orphan old buffers instead.
                foreach (var kv in _songs.ToList())
                {
                    if (kv.Key == song.Id) continue;
                    foreach (var b in kv.Value.Values) b.Orphaned = true;
                    FreeUnused(kv.Key);
                }
                _songId = song.Id;
                if (_songs.ContainsKey(song.Id))
                {
                    foreach (var b in _songs[song.Id].Values) b.Orphaned = false;
                    return;
                }
            }

            // Decode outside the lock (can take a couple of seconds).
            var buffers = new Dictionary<Stem, Buffer>();
            foreach (var kv in song.Stems)
            {
                if (!Needs(kv.Value)) continue;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var buf = Decode(kv.Value);
                if (buf != null)
                {
                    buffers[kv.Key] = buf;
                    Plugin.Log.LogInfo($"Decoded {kv.Value.Count} file(s) for {kv.Key} ({buf.Bytes / 1048576.0:F1} MB, {sw.ElapsedMilliseconds} ms)");
                }
            }

            lock (_lock)
            {
                if (_songs.ContainsKey(song.Id))
                {   // another thread finished first
                    foreach (var b in buffers.Values) Marshal.FreeHGlobal(b.Data);
                    return;
                }
                if (_songId != song.Id) foreach (var b in buffers.Values) b.Orphaned = true;
                _songs[song.Id] = buffers;
                FreeUnused(song.Id);
            }
        }

        private static void FreeUnused(string songId)
        {
            if (!_songs.TryGetValue(songId, out var set)) return;
            foreach (var stem in set.Keys.ToList())
            {
                var b = set[stem];
                if (b.Orphaned && b.Refs <= 0)
                {
                    Marshal.FreeHGlobal(b.Data);
                    set.Remove(stem);
                }
            }
            if (set.Count == 0 && songId != _songId) _songs.Remove(songId);
        }

        /// Length of the longest decoded stem (FMOD can't measure .opus).
        public static uint LengthMs(CustomSong song)
        {
            lock (_lock)
            {
                if (!_songs.TryGetValue(song.Id, out var set)) return 0;
                uint best = 0;
                foreach (var b in set.Values)
                    if (b.Channels > 0 && b.Rate > 0)
                        best = Math.Max(best, (uint)(b.Bytes / 2UL / (ulong)b.Channels * 1000UL / (ulong)b.Rate));
                return best;
            }
        }

        /// Called when FMOD releases a sound made by CreateSound.
        public static void OnSoundReleased(IntPtr sound)
        {
            lock (_lock)
            {
                if (!_bySound.TryGetValue(sound, out var b)) return;
                _bySound.Remove(sound);
                b.Refs--;
                foreach (var id in _songs.Keys.ToList()) FreeUnused(id);
            }
        }

        // The game's FMOD build doesn't export Sound::readData, so decode in managed code.
        private static Buffer Decode(List<string> files)
        {
            if (files.Count == 1 && files[0].EndsWith(".opus", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var data = OpusFile.DecodePcm16(files[0], out int ch, out uint bytes);
                    return new Buffer { Data = data, Bytes = bytes, Channels = ch, Rate = OpusFile.Rate };
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning($"Decoding {files[0]} failed: {e.Message}");
                    return null;
                }
            }

            var decoded = new List<(float[] pcm, int ch, int rate)>();
            foreach (var f in files)
            {
                try
                {
                    var d = DecodeFile(f);
                    if (d.pcm != null) decoded.Add(d);
                    else Plugin.Log.LogWarning($"Can't mix {System.IO.Path.GetFileName(f)} (only .ogg, .opus, .mp3 and .wav can be mixed)");
                }
                catch (Exception e) { Plugin.Log.LogWarning($"Decoding {f} failed: {e.Message}"); }
            }
            if (decoded.Count == 0) return null;

            int rate = decoded[0].rate;
            int outCh = Math.Min(2, decoded.Max(x => x.ch));
            for (int k = 0; k < decoded.Count; k++)
                if (decoded[k].rate != rate)
                    decoded[k] = (Resample(decoded[k].pcm, decoded[k].ch, decoded[k].rate, rate), decoded[k].ch, rate);
            long frames = decoded.Max(x => (long)(x.pcm.Length / x.ch));
            var mix = new float[frames * outCh];
            foreach (var (pcm, ch, r) in decoded)
            {
                long n = pcm.Length / ch;
                for (long i = 0; i < n; i++)
                    for (int c = 0; c < outCh; c++)
                        mix[i * outCh + c] += pcm[i * ch + Math.Min(c, ch - 1)];
            }

            var b = new Buffer { Channels = outCh, Rate = rate, Bytes = (uint)(mix.Length * 2) };
            b.Data = Marshal.AllocHGlobal((IntPtr)b.Bytes);
            var dst = (short*)b.Data;
            for (long i = 0; i < mix.Length; i++)
                dst[i] = (short)(Math.Clamp(mix[i], -1f, 1f) * 32767f);
            return b;
        }

        private static (float[] pcm, int ch, int rate) DecodeFile(string path)
        {
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".ogg")
            {
                using var vorbis = new NVorbis.VorbisReader(path);
                int ch = vorbis.Channels;
                var list = new List<float>((int)Math.Min(int.MaxValue / 2, vorbis.TotalSamples * ch));
                var buf = new float[ch * 8192];
                int read;
                while ((read = vorbis.ReadSamples(buf, 0, buf.Length)) > 0)
                    for (int i = 0; i < read; i++) list.Add(buf[i]);
                return (list.ToArray(), ch, vorbis.SampleRate);
            }
            if (ext == ".wav") return ReadWav(path);
            if (ext == ".opus") return OpusFile.Decode(path);
            if (ext == ".mp3")
            {
                using var mp3 = new NLayer.MpegFile(path);
                int ch = mp3.Channels;
                var list = new List<float>();
                var buf = new float[ch * 8192];
                int read;
                while ((read = mp3.ReadSamples(buf, 0, buf.Length)) > 0)
                    for (int i = 0; i < read; i++) list.Add(buf[i]);
                return (list.ToArray(), ch, mp3.SampleRate);
            }
            return (null, 0, 0);
        }

        /// Linear resampling, so stems with different sample rates stay in sync.
        private static float[] Resample(float[] pcm, int ch, int from, int to)
        {
            long inFrames = pcm.Length / ch;
            long outFrames = inFrames * to / from;
            var o = new float[outFrames * ch];
            double step = (double)from / to;
            for (long i = 0; i < outFrames; i++)
            {
                double pos = i * step;
                long a = (long)pos;
                long b = Math.Min(a + 1, inFrames - 1);
                float t = (float)(pos - a);
                for (int c = 0; c < ch; c++)
                    o[i * ch + c] = pcm[a * ch + c] + (pcm[b * ch + c] - pcm[a * ch + c]) * t;
            }
            return o;
        }

        private static (float[] pcm, int ch, int rate) ReadWav(string path)
        {
            var d = System.IO.File.ReadAllBytes(path);
            int p = 12, ch = 2, rate = 44100, bits = 16, fmt = 1;
            while (p + 8 <= d.Length)
            {
                string id = System.Text.Encoding.ASCII.GetString(d, p, 4);
                int len = BitConverter.ToInt32(d, p + 4);
                if (id == "fmt ")
                {
                    fmt = BitConverter.ToInt16(d, p + 8); ch = BitConverter.ToInt16(d, p + 10);
                    rate = BitConverter.ToInt32(d, p + 12); bits = BitConverter.ToInt16(d, p + 22);
                }
                else if (id == "data")
                {
                    int n = Math.Min(len, d.Length - p - 8) / (bits / 8);
                    var pcm = new float[n];
                    for (int i = 0; i < n; i++)
                    {
                        int o = p + 8 + i * (bits / 8);
                        pcm[i] = fmt == 3 ? BitConverter.ToSingle(d, o)
                               : bits == 16 ? BitConverter.ToInt16(d, o) / 32768f
                               : bits == 24 ? ((d[o] << 8 | d[o + 1] << 16 | d[o + 2] << 24) >> 8) / 8388608f
                               : bits == 32 ? BitConverter.ToInt32(d, o) / 2147483648f
                               : (d[o] - 128) / 128f;
                    }
                    return (pcm, ch, rate);
                }
                p += 8 + len + (len & 1);
            }
            return (null, 0, 0);
        }

        public static StemMixer CreateSound(IntPtr core, CustomSong song, Stem stem)
        {
            Buffer b;
            lock (_lock)
            {
                if (!_songs.TryGetValue(song.Id, out var set) || !set.TryGetValue(stem, out b)) return null;
                b.Refs++; // hold the memory before FMOD can touch it
            }
            var ex = new Fmod.CreateSoundExInfo
            {
                cbsize = sizeof(Fmod.CreateSoundExInfo),
                length = b.Bytes,
                numchannels = b.Channels,
                defaultfrequency = b.Rate,
                format = Fmod.FORMAT_PCM16,
            };
            const uint mode = Fmod.MODE_OPENMEMORY_POINT | Fmod.MODE_OPENRAW | Fmod.MODE_CREATESAMPLE | Fmod.MODE_LOOP_OFF | Fmod.MODE_2D;
            int res = Fmod.FMOD_System_CreateSound(core, b.Data, mode, ref ex, out var sound);
            lock (_lock)
            {
                if (res != Fmod.OK)
                {
                    b.Refs--;
                    Plugin.Log.LogWarning($"Premixed {stem} sound failed (FMOD {res})");
                    return null;
                }
                _bySound[sound] = b;
            }
            return StemMixer.Wrap(sound);
        }
    }
}
