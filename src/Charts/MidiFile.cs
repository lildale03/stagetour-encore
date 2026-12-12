using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Encore.Charts
{
    /// Small, dependency-free Standard MIDI File reader (formats 0 and 1).
    public sealed class MidiFile
    {
        public enum Kind { NoteOn, NoteOff, Tempo, TimeSig, Text, SysEx, TrackName }

        public struct Event
        {
            public long Tick;
            public Kind Type;
            public byte Note;
            public byte Velocity;
            public byte Channel;
            public long Value;     // tempo (µs/quarter) or packed time sig
            public string Text;
            public byte[] Data;    // sysex payload (without leading F0)
        }

        public sealed class Track
        {
            public string Name = "";
            public readonly List<Event> Events = new List<Event>();
        }

        public int Division;
        public readonly List<Track> Tracks = new List<Track>();

        public static MidiFile Load(string path) => Parse(File.ReadAllBytes(path));

        public static MidiFile Parse(byte[] d)
        {
            var mf = new MidiFile();
            int p = 0;
            if (d.Length < 14 || Encoding.ASCII.GetString(d, 0, 4) != "MThd")
                throw new InvalidDataException("Not a MIDI file");
            int hdrLen = BE32(d, 4);
            int ntr = BE16(d, 10);
            mf.Division = BE16(d, 12);
            if ((mf.Division & 0x8000) != 0)
                throw new InvalidDataException("SMPTE time division is not supported");
            p = 8 + hdrLen;

            for (int t = 0; t < ntr && p + 8 <= d.Length; t++)
            {
                string id = Encoding.ASCII.GetString(d, p, 4);
                int len = BE32(d, p + 4);
                int q = p + 8, end = Math.Min(d.Length, q + len);
                p = q + len;
                if (id != "MTrk") { t--; continue; }

                var tr = new Track();
                long tick = 0;
                byte running = 0;
                while (q < end)
                {
                    tick += ReadVar(d, ref q);
                    if (q >= end) break;
                    byte status = d[q];
                    if (status < 0x80) status = running; else q++;

                    if (status == 0xFF)
                    {
                        byte type = d[q++];
                        int l = (int)ReadVar(d, ref q);
                        int s = q; q += l;
                        switch (type)
                        {
                            case 0x51 when l >= 3:
                                tr.Events.Add(new Event { Tick = tick, Type = Kind.Tempo, Value = (d[s] << 16) | (d[s + 1] << 8) | d[s + 2] });
                                break;
                            case 0x58 when l >= 2:
                                tr.Events.Add(new Event { Tick = tick, Type = Kind.TimeSig, Value = (d[s] << 8) | d[s + 1] });
                                break;
                            case 0x03:
                                tr.Name = Latin1(d, s, l);
                                break;
                            case 0x01: case 0x05: case 0x06: case 0x07:
                                tr.Events.Add(new Event { Tick = tick, Type = Kind.Text, Text = Latin1(d, s, l) });
                                break;
                        }
                    }
                    else if (status == 0xF0 || status == 0xF7)
                    {
                        int l = (int)ReadVar(d, ref q);
                        var data = new byte[l];
                        Array.Copy(d, q, data, 0, Math.Min(l, d.Length - q));
                        q += l;
                        tr.Events.Add(new Event { Tick = tick, Type = Kind.SysEx, Data = data });
                    }
                    else
                    {
                        running = status;
                        int hi = status & 0xF0;
                        byte ch = (byte)(status & 0x0F);
                        if (hi == 0xC0 || hi == 0xD0) { q += 1; continue; }
                        byte a = d[q], b = d[q + 1]; q += 2;
                        if (hi == 0x90 && b > 0)
                            tr.Events.Add(new Event { Tick = tick, Type = Kind.NoteOn, Note = a, Velocity = b, Channel = ch });
                        else if (hi == 0x80 || (hi == 0x90 && b == 0))
                            tr.Events.Add(new Event { Tick = tick, Type = Kind.NoteOff, Note = a, Channel = ch });
                    }
                }
                mf.Tracks.Add(tr);
            }
            return mf;
        }

        private static long ReadVar(byte[] d, ref int q)
        {
            long v = 0;
            for (int i = 0; i < 4 && q < d.Length; i++)
            {
                byte b = d[q++];
                v = (v << 7) | (uint)(b & 0x7F);
                if ((b & 0x80) == 0) break;
            }
            return v;
        }

        private static int BE32(byte[] d, int o) => (d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3];
        private static int BE16(byte[] d, int o) => (d[o] << 8) | d[o + 1];
        private static string Latin1(byte[] d, int s, int l) => Encoding.Latin1.GetString(d, s, Math.Max(0, Math.Min(l, d.Length - s)));

        /// Pairs note-ons with note-offs. Returns (note, startTick, endTick, velocity).
        public static List<(byte note, long start, long end, byte vel)> PairNotes(Track tr)
        {
            var open = new Dictionary<int, Stack<(long tick, byte vel)>>();
            var result = new List<(byte, long, long, byte)>();
            foreach (var e in tr.Events)
            {
                if (e.Type == Kind.NoteOn)
                {
                    if (!open.TryGetValue(e.Note, out var st)) open[e.Note] = st = new Stack<(long, byte)>();
                    st.Push((e.Tick, e.Velocity));
                }
                else if (e.Type == Kind.NoteOff)
                {
                    if (open.TryGetValue(e.Note, out var st) && st.Count > 0)
                    {
                        var (t, v) = st.Pop();
                        result.Add((e.Note, t, e.Tick, v));
                    }
                }
            }
            // Unterminated notes become zero-length.
            foreach (var kv in open)
                foreach (var (t, v) in kv.Value)
                    result.Add(((byte)kv.Key, t, t, v));
            result.Sort((x, y) => x.Item2 != y.Item2 ? x.Item2.CompareTo(y.Item2) : x.Item1.CompareTo(y.Item1));
            return result;
        }
    }
}
