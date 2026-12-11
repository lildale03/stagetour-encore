using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace Encore.Game
{
    /// Decodes an Ogg Opus file (.opus) to interleaved PCM at 48 kHz.
    /// FMOD can't open .opus files, and many Clone Hero downloads use them.
    internal static class OpusFile
    {
        public const int Rate = 48000;
        private const int MaxFrame = 5760; // 120 ms at 48 kHz

        private sealed class OpusStream
        {
            public List<byte[]> Packets;
            public int Channels;
            public int PreSkip;
            public float Gain;
            public long Frames;
        }

        public static (float[] pcm, int ch, int rate) Decode(string path)
        {
            var s = Open(path);
            if (s.Frames * s.Channels > Array.MaxLength) throw TooLong(path, s.Frames);
            var output = new float[s.Frames * s.Channels];
            long used = 0;
            Run(s, (frame, offset, count) =>
            {
                if (used + count > output.LongLength)
                {
                    if (used + count > Array.MaxLength) throw TooLong(path, (used + count) / s.Channels);
                    Array.Resize(ref output, (int)Math.Min(Array.MaxLength, Math.Max(used + count, output.LongLength * 5 / 4)));
                }
                for (int i = 0; i < count; i++) output[used + i] = frame[offset + i] / 32768f;
                used += count;
            });
            used = TrimPadding(s, used);
            if (used != output.LongLength) Array.Resize(ref output, (int)used);
            return (output, s.Channels, Rate);
        }

        // Drop the padding after the final granule position.
        private static long TrimPadding(OpusStream s, long usedSamples)
        {
            long end = s.Frames * s.Channels;
            return end > 0 && usedSamples > end && usedSamples - end <= MaxFrame * s.Channels ? end : usedSamples;
        }

        /// Decodes into a native 16-bit buffer. The caller frees it with FreeHGlobal.
        public static IntPtr DecodePcm16(string path, out int channels, out uint bytes)
        {
            var s = Open(path);
            channels = s.Channels;
            long capacity = Math.Max(MaxFrame, s.Frames) * s.Channels;
            if (capacity * 2 > uint.MaxValue) throw TooLong(path, s.Frames);

            IntPtr data = Marshal.AllocHGlobal((IntPtr)(capacity * 2));
            long used = 0;
            try
            {
                Run(s, (frame, offset, count) =>
                {
                    if (used + count > capacity)
                    {
                        capacity = Math.Max(used + count, capacity * 5 / 4);
                        if (capacity * 2 > uint.MaxValue) throw TooLong(path, capacity / s.Channels);
                        data = Marshal.ReAllocHGlobal(data, (IntPtr)(capacity * 2));
                    }
                    Marshal.Copy(frame, offset, (IntPtr)((nint)data + (nint)(used * 2)), count);
                    used += count;
                });
            }
            catch
            {
                Marshal.FreeHGlobal(data);
                throw;
            }
            bytes = (uint)(TrimPadding(s, used) * 2);
            return data;
        }

        private static NotSupportedException TooLong(string path, long frames) =>
            new NotSupportedException($"{Path.GetFileName(path)} is too long to load ({frames / (double)Rate / 3600:F1} h)");

        private static OpusStream Open(string path)
        {
            var packets = ReadOggPackets(File.ReadAllBytes(path), out long lastGranule);
            if (packets.Count < 2 || packets[0].Length < 19 ||
                System.Text.Encoding.ASCII.GetString(packets[0], 0, 8) != "OpusHead")
                throw new InvalidDataException("not an Ogg Opus file");

            var head = packets[0];
            int ch = head[9];
            int preSkip = BitConverter.ToUInt16(head, 10);
            int gainQ8 = BitConverter.ToInt16(head, 16);
            int family = head[18];
            if (family != 0 || ch < 1 || ch > 2)
                throw new NotSupportedException($"{ch}-channel Opus (mapping family {family}) isn't supported; re-encode as stereo");

            // Granules may start above zero (RFC 7845 §4), so cap by packet count.
            long maxFrames = (long)(packets.Count - 2) * MaxFrame;
            long frames = lastGranule > preSkip ? Math.Min(lastGranule - preSkip, maxFrames) : 0;

            return new OpusStream
            {
                Packets = packets,
                Channels = ch,
                PreSkip = preSkip,
                Gain = (float)Math.Pow(10, gainQ8 / (256.0 * 20.0)),
                Frames = frames,
            };
        }

        private static void Run(OpusStream s, Action<short[], int, int> sink)
        {
            int ch = s.Channels;
            var decoder = Concentus.Structs.OpusDecoder.Create(Rate, ch);
            var frame = new short[MaxFrame * ch];
            long skip = (long)s.PreSkip * ch;
            bool applyGain = Math.Abs(s.Gain - 1f) > 1e-4f;

            // packets[1] is OpusTags.
            for (int i = 2; i < s.Packets.Count; i++)
            {
                var p = s.Packets[i];
                if (p.Length == 0) continue;
                int n = decoder.Decode(p, 0, p.Length, frame, 0, MaxFrame, false) * ch;
                int start = 0;
                if (skip > 0)
                {
                    int drop = (int)Math.Min(skip, n);
                    skip -= drop;
                    start = drop;
                }
                int count = n - start;
                if (count <= 0) continue;
                if (applyGain)
                    for (int k = start; k < start + count; k++)
                        frame[k] = (short)Math.Clamp(frame[k] * s.Gain, short.MinValue, short.MaxValue);
                sink(frame, start, count);
            }
        }

        /// Splits an Ogg stream (first logical stream only) into packets.
        private static List<byte[]> ReadOggPackets(byte[] d, out long lastGranule)
        {
            var packets = new List<byte[]>();
            var current = new MemoryStream();
            int serial = -1, p = 0;
            lastGranule = 0;
            while (p + 27 <= d.Length)
            {
                if (d[p] != 'O' || d[p + 1] != 'g' || d[p + 2] != 'g' || d[p + 3] != 'S')
                {   // resync
                    p++;
                    continue;
                }
                long granule = BitConverter.ToInt64(d, p + 6);
                int pageSerial = BitConverter.ToInt32(d, p + 14);
                int segs = d[p + 26];
                if (p + 27 + segs > d.Length) break;
                int bodyStart = p + 27 + segs, body = bodyStart, size = 0;
                for (int s = 0; s < segs; s++) size += d[p + 27 + s];
                if (body + size > d.Length) break;

                if (serial == -1) serial = pageSerial;
                if (pageSerial == serial)
                {
                    if (granule > 0) lastGranule = granule;
                    for (int s = 0; s < segs; s++)
                    {
                        int len = d[p + 27 + s];
                        current.Write(d, body, len);
                        body += len;
                        if (len < 255)
                        {
                            packets.Add(current.ToArray());
                            current.SetLength(0);
                        }
                    }
                }
                p = bodyStart + size;
            }
            return packets;
        }
    }
}
