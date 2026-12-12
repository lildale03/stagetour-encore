using System;
using System.Collections.Generic;
using System.IO;

namespace Encore.Game
{
    /// Decodes an Ogg Opus file (.opus) to interleaved float PCM at 48 kHz.
    /// FMOD can't open .opus files, and many Clone Hero downloads use them.
    internal static class OpusFile
    {
        public static (float[] pcm, int ch, int rate) Decode(string path)
        {
            var packets = ReadOggPackets(File.ReadAllBytes(path));
            if (packets.Count < 2 || packets[0].Length < 19 ||
                System.Text.Encoding.ASCII.GetString(packets[0], 0, 8) != "OpusHead")
                throw new InvalidDataException("not an Ogg Opus file");

            var head = packets[0];
            int ch = head[9];
            int preSkip = BitConverter.ToUInt16(head, 10);
            int gainQ8 = BitConverter.ToInt16(head, 16);
            int family = head.Length > 18 ? head[18] : 0;
            if (family != 0 || ch < 1 || ch > 2)
                throw new NotSupportedException($"{ch}-channel Opus (mapping family {family}) isn't supported; re-encode as stereo");
            float gain = (float)Math.Pow(10, gainQ8 / (256.0 * 20.0));

            var decoder = Concentus.Structs.OpusDecoder.Create(48000, ch);
            const int maxFrame = 5760; // 120 ms at 48 kHz
            var frame = new short[maxFrame * ch];
            var output = new List<float>(packets.Count * 960 * ch);
            int skip = preSkip * ch;

            // packets[1] is OpusTags.
            for (int i = 2; i < packets.Count; i++)
            {
                var p = packets[i];
                if (p.Length == 0) continue;
                int n = decoder.Decode(p, 0, p.Length, frame, 0, maxFrame, false);
                int total = n * ch;
                for (int s = 0; s < total; s++)
                {
                    if (skip > 0) { skip--; continue; }
                    output.Add(frame[s] / 32768f * gain);
                }
            }
            return (output.ToArray(), ch, 48000);
        }

        /// Splits an Ogg stream (first logical stream only) into packets.
        private static List<byte[]> ReadOggPackets(byte[] d)
        {
            var packets = new List<byte[]>();
            var current = new MemoryStream();
            int serial = -1, p = 0;
            while (p + 27 <= d.Length)
            {
                if (d[p] != 'O' || d[p + 1] != 'g' || d[p + 2] != 'g' || d[p + 3] != 'S')
                {   // resync
                    p++;
                    continue;
                }
                int pageSerial = BitConverter.ToInt32(d, p + 14);
                int segs = d[p + 26];
                if (p + 27 + segs > d.Length) break;
                int bodyStart = p + 27 + segs, body = bodyStart, size = 0;
                for (int s = 0; s < segs; s++) size += d[p + 27 + s];
                if (body + size > d.Length) break;

                if (serial == -1) serial = pageSerial;
                if (pageSerial == serial)
                {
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
